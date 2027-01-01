using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace FMAdboards;

[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "io.github.pprimor.fmadboards";
    public const string Name = "FM Adboards";
    public const string Version = "0.3.0";
    /// <summary>What the log and templates show; carries the test-build suffix BepInEx's version field may not accept.</summary>
    public const string Build = "0.3.0";

    internal static new ManualLogSource Log;
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<string> PacksPath;
    internal static ConfigEntry<bool> DumpTemplates;
    internal static ConfigEntry<bool> Shuffle;
    internal static ConfigEntry<bool> ReplaceVideoBoards;
    internal static ConfigEntry<bool> DiagnoseVideoBoards;
    internal static ConfigEntry<bool> DiagnosePitchSide;
    internal static ConfigEntry<int> MixTeamShare;
    internal static ConfigEntry<bool> PitchSide;
    internal static string PluginDir;

    public override void Load()
    {
        Log = base.Log;
        PluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Paths.PluginPath;

        Enabled = Config.Bind("General", "Enabled", true,
            "Turn the plugin off without uninstalling it. When off, the game's own boards are shown.");
        PacksPath = Config.Bind("General", "PacksPath", "",
            "Folder that holds board packs. Empty = the 'packs' folder next to FMAdboards.dll.");
        DumpTemplates = Config.Bind("Tools", "DumpTemplates", false,
            "Save the game's original boards as PNGs, plus TEMPLATE.txt with their exact size, to the 'templates' folder " +
            "next to FMAdboards.dll. Use this to make boards that fit. Turn it off again afterwards.");
        DiagnoseVideoBoards = Config.Bind("Tools", "DiagnoseVideoBoards", false,
            "Developer aid: log how the pitch-side video boards are set up and save snapshots of them to 'templates'.");
        DiagnosePitchSide = Config.Bind("Tools", "DiagnosePitchSide", false,
            "Developer aid: log which steps build the touchline boards, as lines starting with [diag].");
        Shuffle = Config.Bind("Boards", "Shuffle", false,
            "Shuffle the boards for each match. Off = boards go round in filename order (2 before 10), each match continuing where the last stopped.");
        PitchSide = Config.Bind("Boards", "PitchSide", true,
            "Also replace the boards along the touchline. Off = only the boards on the stands are replaced.");
        ReplaceVideoBoards = Config.Bind("Boards", "ReplaceVideoBoards", true,
            "At grounds where the game plays video ads along the touchline, switch them to printed boards when a pack " +
            "covers the match, so the pack's images go there too. Off = those grounds keep their video ads.");
        MixTeamShare = Config.Bind("Boards", "MixTeamShare", 60,
            new ConfigDescription("In 'mix' packs: percentage of boards that show the club's sponsors (or the nation or default boards filling in for them); the rest show competition partners. " +
                                  "A pack's own \"mixTeamShare\" in pack.json overrides this, and a competition's in competition.json overrides both.",
                new AcceptableValueRange<int>(0, 100)));

        if (!Enabled.Value)
        {
            Log.LogInfo($"{Name} {Build} is disabled in the config; the game's own boards are used.");
            return;
        }

        try
        {
            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(AdboardPatches));
            if (DiagnoseVideoBoards.Value) harmony.PatchAll(typeof(VideoDiagnostics));
            if (DiagnosePitchSide.Value) harmony.PatchAll(typeof(PitchDiagnostics));
            Log.LogInfo($"{Name} {Build} loaded. Packs folder: {Boards.PacksDir()}");
        }
        catch (Exception e)
        {
            Log.LogError($"Could not patch the ad boards; the game's own boards will be used. {e}");
        }
    }
}
