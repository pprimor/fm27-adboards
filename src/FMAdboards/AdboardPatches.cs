using System;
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

    /// <summary>The touchline boards are set up after the stand boards; their materials each hold one game texture.</summary>
    [HarmonyPatch(typeof(AdboardController), nameof(AdboardController.SetupBoards))]
    [HarmonyPostfix]
    static void AfterSetupBoards(List<Material> boardMaterials)
    {
        try
        {
            if (Plugin.Enabled.Value) Boards.ApplyPitchSide(boardMaterials);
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
