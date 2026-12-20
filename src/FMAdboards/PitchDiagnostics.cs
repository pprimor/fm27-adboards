using System;
using System.Linq;
using System.Reflection;
using FM.Graphics.StadiumBuilder;
using HarmonyLib;
using Il2CppInterop.Common.XrefScans;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.XrefScans;
using UnityEngine;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;
using SCG = System.Collections.Generic;

namespace FMAdboards;

/// <summary>
/// Temporary: finds what builds the touchline boards when AdboardController.SetupBoards is never called
/// (seen on Windows). Logs which board steps run, what the generator's board material list holds at each,
/// the AdsPlaced event, and the native call graph around SetupBoards (to show whether it was inlined).
/// Only active with Tools.DiagnosePitchSide = true. Every line starts with "[diag]".
/// </summary>
[HarmonyPatch]
internal static class PitchDiagnostics
{
    static bool _graphDumped;
    static readonly SCG.HashSet<IntPtr> Subscribed = new();
    // Keeps the managed callbacks alive while the game holds them.
    static readonly SCG.List<Delegate> Keep = new();

    static void Log(string msg) => Plugin.Log.LogInfo("[diag] " + msg);

    // ---- Generator steps ----

    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.SetMatchDetails)), HarmonyPostfix]
    static void AfterSetMatchDetails(AdboardsGenerator __instance)
    {
        Step(__instance, "AdboardsGenerator.SetMatchDetails");
        DumpCallGraphOnce();
        SubscribeAdsPlaced(__instance);
    }

    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.Setup)), HarmonyPostfix]
    static void AfterSetup(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.Setup");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.TryProceedWithAdLoading)), HarmonyPostfix]
    static void AfterTryProceed(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.TryProceedWithAdLoading");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.CheckAllLoaded)), HarmonyPostfix]
    static void AfterCheckAllLoaded(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.CheckAllLoaded");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.CreateStaticAdMaterials)), HarmonyPostfix]
    static void AfterCreateStatic(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.CreateStaticAdMaterials");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.AllAdsLoaded)), HarmonyPostfix]
    static void AfterAllAdsLoaded(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.AllAdsLoaded");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.PlaceAds)), HarmonyPostfix]
    static void AfterPlaceAds(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.PlaceAds");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.PlaceAdPrefabs)), HarmonyPostfix]
    static void AfterPlaceAdPrefabs(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.PlaceAdPrefabs");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.FillStandAds)), HarmonyPostfix]
    static void AfterFillStandAds(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.FillStandAds");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.SetVisualsMode)), HarmonyPostfix]
    static void AfterGenVisuals(AdboardsGenerator __instance, bool is3D) => Step(__instance, $"AdboardsGenerator.SetVisualsMode({is3D})");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.DestroyBoardsAndMaterials)), HarmonyPrefix]
    static void BeforeDestroy(AdboardsGenerator __instance) => Step(__instance, "AdboardsGenerator.DestroyBoardsAndMaterials (before)");

    static void Step(AdboardsGenerator gen, string step)
    {
        try
        {
            var ctl = gen.m_controller;
            Log($"{step} · gen.m_boardMaterials={Describe(gen.m_boardMaterials)} · " +
                $"gen.m_standAdMaterials={gen.m_standAdMaterials?.Count.ToString() ?? "null"} · " +
                $"animated={gen.m_useAnimatedAds} · gen.m_renderTexture={Rt(gen.m_renderTexture)} · " +
                $"gen.m_videoAdProvider={(gen.m_videoAdProvider == null ? "null" : "set")} · controller={(ctl == null ? "null" : "set")}" +
                (ctl != null ? $" · controller.m_boardMaterials={Describe(ctl.m_boardMaterials)}" +
                               $" · controller.m_renderTexture={Rt(ctl.m_renderTexture)}" : ""));
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] {step}: {e.Message}"); }
    }

    // ---- Controller steps ----

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.Initialise)), HarmonyPostfix]
    static void AfterInitialise(AdboardController __instance) => CtlStep(__instance, "AdboardController.Initialise");
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetupBoards)), HarmonyPostfix]
    static void AfterSetupBoards(AdboardController __instance) => CtlStep(__instance, "AdboardController.SetupBoards");
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetVisualsMode)), HarmonyPostfix]
    static void AfterCtlVisuals(AdboardController __instance, bool is3D) => CtlStep(__instance, $"AdboardController.SetVisualsMode({is3D})");
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.Shutdown)), HarmonyPrefix]
    static void BeforeShutdown(AdboardController __instance) => CtlStep(__instance, "AdboardController.Shutdown (before)");

    static void CtlStep(AdboardController ctl, string step)
    {
        try
        {
            Log($"{step} · m_boardMaterials={Describe(ctl.m_boardMaterials)} · is3D={ctl.m_is3D} · " +
                $"m_renderTexture={Rt(ctl.m_renderTexture)} · m_videoAdProvider={(ctl.m_videoAdProvider == null ? "null" : "set")}");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] {step}: {e.Message}"); }
    }

    static string Rt(RenderTexture rt) => rt == null ? "null" : $"{rt.name} {rt.width}x{rt.height}";

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetVisualsMode)), HarmonyPrefix]
    static void BeforeCtlVisuals(AdboardController __instance, bool is3D) => CtlStep(__instance, $"AdboardController.SetVisualsMode({is3D}) (before)");

    // Logs (a few times per match) when the touchline's first _BaseMap changes outside the steps above,
    // to show which call puts the video render texture back.
    static IntPtr _lastBase;
    static int _changes;

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.OnAdChanged)), HarmonyPostfix]
    static void AfterOnAdChanged(AdboardController __instance) => Watch(__instance, "AdboardController.OnAdChanged");
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.Update)), HarmonyPostfix]
    static void AfterCtlUpdate(AdboardController __instance) => Watch(__instance, "AdboardController.Update");

    static void Watch(AdboardController ctl, string step)
    {
        try
        {
            var mats = ctl.m_boardMaterials;
            if (mats == null || mats.Count == 0 || mats[0] == null) return;
            var t = mats[0].GetTexture(Shader.PropertyToID("_BaseMap"));
            var p = t == null ? IntPtr.Zero : t.Pointer;
            if (p == _lastBase) return;
            _lastBase = p;
            if (_changes++ < 6) CtlStep(ctl, $"{step}: first _BaseMap changed to {(t == null ? "null" : t.name)}");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] {step}: {e.Message}"); }
    }

    // ---- Touchline layout: every material's shader settings, to compare a Windows video ground with macOS ----

    static int _layoutDumps;

    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.SetMatchDetails)), HarmonyPostfix]
    static void ResetLayoutDumps() => _layoutDumps = 0;

    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.AllAdsLoaded)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
    static void LayoutAfterAllAdsLoaded(AdboardsGenerator __instance) => DumpLayout(__instance, "after AllAdsLoaded");

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetupBoards)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
    static void LayoutAfterSetupBoards(AdboardController __instance) => DumpLayout(null, "after SetupBoards", __instance);

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetVisualsMode)), HarmonyPostfix, HarmonyPriority(Priority.Last)]
    static void LayoutAfterVisuals(AdboardController __instance, bool is3D)
    {
        if (!is3D) DumpLayout(null, "after first SetVisualsMode(False)", __instance);
    }

    static void DumpLayout(AdboardsGenerator gen, string when, AdboardController ctl = null)
    {
        try
        {
            ctl ??= gen?.m_controller;
            var mats = ctl?.m_boardMaterials ?? gen?.m_boardMaterials;
            if (mats == null || mats.Count == 0 || _layoutDumps >= 2) return;
            _layoutDumps++;
            var sb = new System.Text.StringBuilder($"layout {when}: {mats.Count} materials");
            if (gen != null)
                sb.Append($" · gen: dynamicBoardsStart={gen.m_dynamicBoardsStart} numAdsInStrip={gen.m_numAdsInStrip} " +
                          $"offsets={gen.m_offsets?.Count.ToString() ?? "null"} staticHoardingSize={gen.m_staticHoardingSize} " +
                          $"videoHoardingSize={gen.m_videoHoardingSize} animated={gen.m_useAnimatedAds}");
            if (ctl != null)
            {
                sb.Append($" · controller: dynamicBoardsStart={ctl.m_dynamicBoardsStart} numAdsInStrip={ctl.m_numAdsInStrip} " +
                          $"videoHoardingSize={ctl.m_videoHoardingSize} offsets=");
                var offs = ctl.m_offsets;
                if (offs == null) sb.Append("null");
                else for (int i = 0; i < offs.Count; i++) sb.Append(offs[i].ToString("0.###")).Append(' ');
            }
            var props = new (string label, int id)[]
            {
                ("numAds", AdboardsGenerator.s_numAdsProperty), ("offset", AdboardsGenerator.s_offsetProperty),
                ("hasTwo", AdboardsGenerator.s_hasTwoAdsProperty), ("totalLen", AdboardsGenerator.s_totalLengthProperty),
                ("boardSize", AdboardsGenerator.s_boardSizeProperty), ("indent", AdboardsGenerator.s_indentProperty),
            };
            int baseId = Shader.PropertyToID("_BaseMap"), twoId = Shader.PropertyToID("_AdTexture2");
            for (int i = 0; i < mats.Count; i++)
            {
                var m = mats[i];
                if (m == null) { sb.Append($"\n    [{i}] null"); continue; }
                sb.Append($"\n    [{i}] '{m.name}' shader='{m.shader?.name}'");
                foreach (var id in new[] { baseId, twoId })
                {
                    if (!m.HasProperty(id)) continue;
                    var t = m.GetTexture(id);
                    sb.Append(id == baseId ? " base=" : " two=").Append(t == null ? "null" : t.name);
                    if (id == baseId) sb.Append($" st={m.GetTextureScale(id)}/{m.GetTextureOffset(id)}");
                }
                foreach (var (label, id) in props)
                    if (m.HasProperty(id)) sb.Append($" {label}={m.GetFloat(id):0.###}");
                var kw = m.shaderKeywords;
                sb.Append(" keywords=[");
                if (kw != null) for (int k = 0; k < kw.Length; k++) sb.Append(k == 0 ? "" : ",").Append(kw[k]);
                sb.Append(']');
            }
            Log(sb.ToString());
            DumpGeometry(gen, ctl, mats, when);
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] layout {when}: {e}"); }
    }

    /// <summary>Where each touchline piece sits and how big it is, to compare platforms.</summary>
    static void DumpGeometry(AdboardsGenerator gen, AdboardController ctl, Il2CppGeneric.List<Material> mats, string when)
    {
        try
        {
            var parent = ctl?.m_boardsParent ?? gen?.m_boardsParent;
            if (parent == null) { Log($"geometry {when}: no boards parent"); return; }
            var index = new SCG.Dictionary<IntPtr, int>();
            for (int i = 0; i < mats.Count; i++) if (mats[i] != null) index[mats[i].Pointer] = i;
            var rends = parent.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
            var sb = new System.Text.StringBuilder($"geometry {when}: parent '{parent.name}' at {parent.transform.position} " +
                                                   $"scale {parent.transform.lossyScale} · {rends.Length} renderers");
            for (int r = 0; r < rends.Length; r++)
            {
                var rend = rends[r].TryCast<Renderer>();
                if (rend == null) continue;
                var shared = rend.sharedMaterials;
                var idx = new SCG.List<string>();
                for (int k = 0; k < shared.Length; k++)
                {
                    var sm = shared[k];
                    idx.Add(sm == null ? "null" : index.TryGetValue(sm.Pointer, out var mi) ? $"#{mi}" : $"'{sm.name}'");
                }
                var mf = rend.GetComponent(Il2CppType.Of<MeshFilter>())?.TryCast<MeshFilter>();
                var mesh = mf?.sharedMesh;
                var t = rend.transform;
                var b = rend.bounds;
                sb.Append($"\n    r{r} '{rend.gameObject.name}' active={rend.gameObject.activeInHierarchy} enabled={rend.enabled} " +
                          $"pos={t.position} rot={t.eulerAngles} scale={t.lossyScale} bounds={b.size} " +
                          $"mesh={(mesh == null ? "null" : $"'{mesh.name}' v{mesh.vertexCount}")} mats={string.Join(",", idx)}");
            }
            Log(sb.ToString());
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] geometry {when}: {e}"); }
    }

    // ---- AdsPlaced event: raised through a delegate, so it cannot be inlined away ----

    static void SubscribeAdsPlaced(AdboardsGenerator gen)
    {
        try
        {
            if (!Subscribed.Add(gen.Pointer)) return;
            var managed = new Action<Il2CppGeneric.IReadOnlyList<Material>>(list =>
            {
                try
                {
                    int n = list == null ? -1 : list.Cast<Il2CppGeneric.IReadOnlyCollection<Material>>().Count;
                    Log($"AdsPlaced event · {n} materials · first _BaseMap: {FirstBaseMap(list, n)}");
                }
                catch (Exception e) { Plugin.Log.LogWarning($"[diag] AdsPlaced: {e.Message}"); }
            });
            Keep.Add(managed);
            var cb = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Il2CppGeneric.IReadOnlyList<Material>>>(managed);
            gen.AdsPlaced = Il2CppSystem.Delegate.Combine(gen.AdsPlaced, cb)
                .Cast<Il2CppSystem.Action<Il2CppGeneric.IReadOnlyList<Material>>>();
            Log("Subscribed to AdsPlaced.");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] Could not subscribe to AdsPlaced: {e.Message}"); }
    }

    // ---- Native call graph (from the game binary, via Il2CppInterop's cached xref scan) ----

    static void DumpCallGraphOnce()
    {
        if (_graphDumped) return;
        _graphDumped = true;
        // The xref scanner disassembles x86 code only. On Apple Silicon it reads arm64 code as x86 and
        // crashes the game (seen on macOS with 0.1.2-test5), so skip it there.
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture !=
            System.Runtime.InteropServices.Architecture.X64)
        {
            Log($"xref: skipped (the scanner only reads x64 code; this process is " +
                $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}).");
            return;
        }
        try
        {
            foreach (var (type, name) in new[]
                     {
                         (typeof(AdboardController), nameof(AdboardController.SetupBoards)),
                         (typeof(AdboardController), nameof(AdboardController.Initialise)),
                     })
            {
                var m = AccessTools.Method(type, name);
                var users = XrefScanner.UsedBy(m).Select(Resolve).Where(s => s != null).Distinct().ToList();
                Log($"xref: {type.Name}.{name} is called by: " +
                    (users.Count == 0 ? "nothing (not called directly in the game binary: inlined, or unused)" : string.Join(", ", users)));
            }

            foreach (var name in new[]
                     {
                         nameof(AdboardsGenerator.Setup), nameof(AdboardsGenerator.TryProceedWithAdLoading),
                         nameof(AdboardsGenerator.CheckAllLoaded), nameof(AdboardsGenerator.AllAdsLoaded),
                         nameof(AdboardsGenerator.PlaceAds), nameof(AdboardsGenerator.PlaceAdPrefabs),
                         nameof(AdboardsGenerator.FillStandAds),
                     })
            {
                var m = AccessTools.Method(typeof(AdboardsGenerator), name);
                var calls = XrefScanner.XrefScan(m).Where(x => x.Type == XrefType.Method)
                    .Select(Resolve).Where(s => s != null && !s.StartsWith("UnityEngine.") && !s.StartsWith("Il2CppSystem."))
                    .Distinct().ToList();
                Log($"xref: AdboardsGenerator.{name} calls: " + (calls.Count == 0 ? "(none resolved)" : string.Join(", ", calls)));
            }
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] Call graph dump failed: {e}"); }
    }

    static string Resolve(XrefInstance x)
    {
        try
        {
            MethodBase mb = x.TryResolve();
            return mb == null ? null : $"{mb.DeclaringType?.FullName}.{mb.Name}";
        }
        catch { return null; }
    }

    // ---- Helpers ----

    static string Describe(Il2CppGeneric.List<Material> mats)
    {
        if (mats == null) return "null";
        int n = mats.Count;
        return $"{n} (first _BaseMap: {FirstBaseMap(mats.Cast<Il2CppGeneric.IReadOnlyList<Material>>(), n)}" +
               $" · video _BaseMaps: {VideoCount(mats)})";
    }

    static int VideoCount(Il2CppGeneric.List<Material> mats)
    {
        int baseId = Shader.PropertyToID("_BaseMap"), video = 0;
        for (int i = 0; i < mats.Count; i++)
        {
            var m = mats[i];
            if (m == null || !m.HasProperty(baseId)) continue;
            var t = m.GetTexture(baseId);
            if (t != null && t.TryCast<Texture2D>() == null) video++;
        }
        return video;
    }

    static string FirstBaseMap(Il2CppGeneric.IReadOnlyList<Material> mats, int n)
    {
        if (mats == null || n <= 0) return "-";
        int baseId = Shader.PropertyToID("_BaseMap");
        for (int i = 0; i < n; i++)
        {
            var m = mats[i];
            if (m == null || !m.HasProperty(baseId)) continue;
            var t = m.GetTexture(baseId);
            if (t == null) return "null";
            return $"{t.name} [{(t.TryCast<Texture2D>() != null ? "Texture2D" : "RenderTexture/other")} {t.width}x{t.height}]";
        }
        return "no material has _BaseMap";
    }
}
