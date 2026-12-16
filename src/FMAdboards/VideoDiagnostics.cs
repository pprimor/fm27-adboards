using System;
using System.IO;
using System.Text;
using AdProvider;
using FM.Graphics.StadiumBuilder;
using HarmonyLib;
using UnityEngine;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace FMAdboards;

/// <summary>
/// Temporary: logs how the pitch-side video boards are set up and saves what they render,
/// so replacing them can be designed from facts. Only active with Tools.DiagnoseVideoBoards = true.
/// </summary>
[HarmonyPatch]
internal static class VideoDiagnostics
{
    static AdboardController _controller;
    static int _frames;
    static int _dumps;

    [HarmonyPatch(typeof(VideoAdProvider), nameof(VideoAdProvider.Populate))]
    [HarmonyPrefix]
    static void BeforePopulate(Il2CppGeneric.List<string> adList)
    {
        if (!Plugin.DiagnoseVideoBoards.Value || adList == null) return;
        try
        {
            var sb = new StringBuilder($"[video] Populate: {adList.Count} clips:");
            for (int i = 0; i < adList.Count; i++) sb.Append("\n    ").Append(adList[i]);
            Plugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[video] Populate log failed: {e}"); }
    }

    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetupBoards))]
    [HarmonyPostfix]
    static void AfterSetupBoards(AdboardController __instance, RenderTexture renderTexture, RenderTexture externalRenderTexture,
        Il2CppGeneric.List<Material> boardMaterials, Il2CppGeneric.List<float> offsets, int dynamicBoardsStart, int numAdsInStrip)
    {
        if (!Plugin.DiagnoseVideoBoards.Value) return;
        try
        {
            _controller = __instance;
            _frames = 0;
            _dumps = 0;
            var sb = new StringBuilder("[video] SetupBoards:");
            sb.Append($"\n  renderTexture: {Rt(renderTexture)}");
            sb.Append($"\n  externalRenderTexture: {Rt(externalRenderTexture)}");
            sb.Append($"\n  dynamicBoardsStart={dynamicBoardsStart} numAdsInStrip={numAdsInStrip} videoHoardingSize={__instance.m_videoHoardingSize}");
            if (offsets != null)
            {
                sb.Append($"\n  offsets ({offsets.Count}):");
                for (int i = 0; i < offsets.Count; i++) sb.Append(' ').Append(offsets[i].ToString("0.###"));
            }
            if (boardMaterials != null)
            {
                sb.Append($"\n  boardMaterials ({boardMaterials.Count}):");
                for (int i = 0; i < boardMaterials.Count; i++)
                {
                    var m = boardMaterials[i];
                    if (m == null) { sb.Append($"\n    [{i}] null"); continue; }
                    sb.Append($"\n    [{i}] '{m.name}' shader='{m.shader?.name}'");
                    TryTex(sb, m, "baseMap", AdboardController.s_baseMapProperty);
                    TryFloat(sb, m, "numAds", AdboardController.s_numAdsProperty);
                    TryFloat(sb, m, "offset", AdboardController.s_offsetProperty);
                    var names = m.GetTexturePropertyNames();
                    if (names != null) { sb.Append(" texProps="); for (int k = 0; k < names.Length; k++) sb.Append(names[k]).Append(','); }
                }
            }
            Plugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Plugin.Log.LogWarning($"[video] SetupBoards log failed: {e}"); }
    }

    /// <summary>Saves the video render texture a few times during the match, to see its layout.</summary>
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.Update))]
    [HarmonyPostfix]
    static void AfterUpdate(AdboardController __instance)
    {
        if (!Plugin.DiagnoseVideoBoards.Value || _controller == null || __instance.Pointer != _controller.Pointer || _dumps >= 3) return;
        _frames++;
        if (_frames != 300 && _frames != 900 && _frames != 1800) return;
        try
        {
            var rt = __instance.m_renderTexture;
            if (rt == null) { Plugin.Log.LogInfo("[video] m_renderTexture is null"); _dumps = 3; return; }
            var dir = Path.Combine(Plugin.PluginDir, "templates");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"video-rt-frame{_frames}.png");
            File.WriteAllBytes(file, Boards.ReadBack(rt));
            _dumps++;
            Plugin.Log.LogInfo($"[video] saved {file} ({Rt(rt)})");
        }
        catch (Exception e)
        {
            _dumps = 3;
            Plugin.Log.LogWarning($"[video] RT dump failed: {e}");
        }
    }

    static string Rt(RenderTexture rt) => rt == null ? "null" : $"'{rt.name}' {rt.width}x{rt.height} {rt.format}";

    static void TryTex(StringBuilder sb, Material m, string label, int id)
    {
        try
        {
            if (!m.HasProperty(id)) return;
            var t = m.GetTexture(id);
            sb.Append($" {label}={(t == null ? "null" : $"'{t.name}' {t.width}x{t.height}")}");
        }
        catch (Exception e) { sb.Append($" {label}=<{e.GetType().Name}>"); }
    }

    static void TryFloat(StringBuilder sb, Material m, string label, int id)
    {
        try { if (m.HasProperty(id)) sb.Append($" {label}={m.GetFloat(id):0.###}"); }
        catch (Exception e) { sb.Append($" {label}=<{e.GetType().Name}>"); }
    }
}
