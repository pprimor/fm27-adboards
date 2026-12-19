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
                $"animated={gen.m_useAnimatedAds} · controller={(ctl == null ? "null" : "set")}" +
                (ctl != null ? $" · controller.m_boardMaterials={Describe(ctl.m_boardMaterials)}" : ""));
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
        try { Log($"{step} · m_boardMaterials={Describe(ctl.m_boardMaterials)} · is3D={ctl.m_is3D}"); }
        catch (Exception e) { Plugin.Log.LogWarning($"[diag] {step}: {e.Message}"); }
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
        return $"{n} (first _BaseMap: {FirstBaseMap(mats.Cast<Il2CppGeneric.IReadOnlyList<Material>>(), n)})";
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
