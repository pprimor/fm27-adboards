using System;
using FM.Graphics;
using FM.Graphics.StadiumBuilder;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppSystem.Collections.Generic;
using UnityEngine;

namespace FMAdboards;

[HarmonyPatch]
internal static class AdboardPatches
{
    /// <summary>
    /// The game hands the static board textures it has loaded for this match to CreateStaticAdMaterials,
    /// which turns them into board materials. We swap the textures in that list for the pack's images first.
    /// </summary>
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.CreateStaticAdMaterials))]
    [HarmonyPrefix]
    static void BeforeCreateStaticAdMaterials(AdboardsGenerator __instance, IList<Texture2D> textureArray)
    {
        try
        {
            if (!Plugin.Enabled.Value || textureArray == null) return;
            var ctx = new MatchContext(
                __instance.m_teamId, __instance.m_competitionId, __instance.m_subCompetitionId,
                __instance.m_nationId, StadiumId(__instance));
            Boards.Apply(textureArray, ctx, __instance);
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"Swapping boards failed; the game's own boards are used for this match. {e}");
        }
    }

    /// <summary>
    /// The match details arrive before the game decides between video and printed touchline boards.
    /// If a pack covers this match, ask for printed boards (see the two patches below), so the pack can fill them.
    /// </summary>
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.SetMatchDetails))]
    [HarmonyPostfix]
    static void AfterSetMatchDetails(AdboardsGenerator __instance, int teamId, int competitionId, int subCompetitionId, int nationId)
    {
        try
        {
            Boards.SuppressVideo = false;
            if (!Plugin.Enabled.Value) return;
            var ctx = new MatchContext(teamId, competitionId, subCompetitionId, nationId, StadiumId(__instance));
            bool covered = Boards.BeginMatch(ctx);
            Boards.SuppressVideo = covered && Plugin.ReplaceVideoBoards.Value && Plugin.PitchSide.Value;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Could not check packs before the touchline was set up; video boards stay. {e.Message}");
        }
    }

    /// <summary>Some competitions force video touchline boards through the game's ad data.</summary>
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.ApplyExtendedOptions))]
    [HarmonyPostfix]
    static void AfterApplyExtendedOptions(ref bool forceAnimated)
    {
        if (Boards.SuppressVideo && forceAnimated)
        {
            forceAnimated = false;
            Plugin.Log.LogInfo("Video touchline forced by the competition's ad data; using printed boards for the pack.");
        }
    }

    /// <summary>
    /// The game sets its video flag again while it loads and places the boards, so keep it off at each step.
    /// Each step also logs the flag (with Tools.DiagnoseVideoBoards on), to show where the game decides.
    /// </summary>
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.LoadAdsFromOptions)), HarmonyPrefix]
    static void BeforeLoadAdsFromOptions(AdboardsGenerator __instance) => KeepPrinted(__instance, "LoadAdsFromOptions");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.TryProceedWithAdLoading)), HarmonyPrefix]
    static void BeforeTryProceed(AdboardsGenerator __instance) => KeepPrinted(__instance, "TryProceedWithAdLoading");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.AllAdsLoaded)), HarmonyPrefix]
    static void BeforeAllAdsLoaded(AdboardsGenerator __instance) => KeepPrinted(__instance, "AllAdsLoaded");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.PlaceAds)), HarmonyPrefix]
    static void BeforePlaceAds(AdboardsGenerator __instance) => KeepPrinted(__instance, "PlaceAds");
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.FillStandAds)), HarmonyPrefix]
    static void BeforeFillStandAds(AdboardsGenerator __instance) => KeepPrinted(__instance, "FillStandAds");

    static void KeepPrinted(AdboardsGenerator gen, string step)
    {
        try
        {
            bool was = gen.UseAnimatedAds;
            if (Boards.SuppressVideo && was) gen.UseAnimatedAds = false;
            if (Plugin.DiagnoseVideoBoards.Value)
                Plugin.Log.LogInfo($"[video] {step}: animated={was}" + (Boards.SuppressVideo && was ? " → false" : ""));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[video] {step}: {e.Message}");
        }
    }

    /// <summary>Higher graphics quality levels allow video touchline boards.</summary>
    [HarmonyPatch(typeof(URPQualityManager), nameof(URPQualityManager.AllowVideoAds), MethodType.Getter)]
    [HarmonyPostfix]
    static void AfterAllowVideoAds(ref bool __result)
    {
        if (Plugin.DiagnoseVideoBoards.Value) Plugin.Log.LogInfo($"[video] AllowVideoAds read: {__result}");
        if (Boards.SuppressVideo) __result = false;
    }

    /// <summary>The touchline boards are set up after the stand boards; their materials each hold one game texture.</summary>
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetupBoards))]
    [HarmonyPostfix]
    static void AfterSetupBoards(List<Material> boardMaterials)
    {
        try
        {
            if (Plugin.Enabled.Value) Boards.ApplyPitchSide(boardMaterials, "SetupBoards");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"Swapping pitch-side boards failed; the game's own are used for them. {e}");
        }
    }

    /// <summary>
    /// On Windows the game's build inlines SetupBoards into AllAdsLoaded, so the patch above never runs there.
    /// AllAdsLoaded builds the touchline (PlaceAdPrefabs), then the stand boards, then hands the touchline
    /// materials to the controller; afterwards they are in m_boardMaterials. Where SetupBoards is a real call
    /// (macOS) it has already run by now, and this does nothing.
    /// </summary>
    [HarmonyPatch(typeof(AdboardsGenerator), nameof(AdboardsGenerator.AllAdsLoaded))]
    [HarmonyPostfix]
    static void AfterAllAdsLoaded(AdboardsGenerator __instance)
    {
        try
        {
            if (!Plugin.Enabled.Value || Boards.PitchDone) return;
            var mats = __instance.m_boardMaterials;
            if (mats == null || mats.Count == 0) return; // nothing placed yet; SetupBoards or a later call will handle it
            Boards.ApplyPitchSide(mats, "AllAdsLoaded");
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"Swapping pitch-side boards failed; the game's own are used for them. {e}");
        }
    }

    static int StadiumId(AdboardsGenerator gen)
    {
        try
        {
            var comp = gen.GetComponentInParent(Il2CppType.Of<Stadium>());
            var stadium = comp != null ? comp.TryCast<Stadium>() : null;
            if (stadium == null)
            {
                var obj = UnityEngine.Object.FindFirstObjectByType(Il2CppType.Of<Stadium>());
                stadium = obj != null ? obj.TryCast<Stadium>() : null;
            }
            return stadium != null ? stadium.StadiumID : 0;
        }
        catch
        {
            return 0;
        }
    }
}
