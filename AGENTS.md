# AGENTS.md

Notes for agents working on FM Adboards, a BepInEx 6 IL2CPP plugin for Football Manager 27.
`README.md` is the user-facing spec (pack layout, board order, config). This file covers how to work
on the code, and the patterns that similar plugins (FM26/FM27 BepInEx mods and Unity texture
replacers) have settled on.

## Ground rules

- **Never touch game files.** Change behaviour at runtime with Harmony patches. That is why the plugin
  survives game updates, and it is a promise the README makes.
- **Fail back to the game.** Every patch body runs in `try/catch`. On error, log it and leave the game's
  own boards in place. A broken board is acceptable; a crash or an empty pitch is not.
- **Log every decision.** Pack, folder, IDs, and the number of boards applied. Users debug from
  `BepInEx/LogOutput.log`, and so do we when we can't reproduce something.
- **Default to realism.** When a feature is open, copy how real grounds and broadcasts do it.

## Patterns from similar plugins

### Plugin shape
- Register patches in `Load()` and do no game-state work there. The game isn't ready yet. Read game
  state lazily inside patches. This repo already does this.
- Use one `Harmony` instance keyed by the plugin GUID. Patch developer-only diagnostics classes only
  when their config flag is on (`VideoDiagnostics`, `PitchDiagnostics`), so they cost nothing in
  normal play.
- Keep game-independent logic (pack resolution, ordering, `pack.json` parsing) in plain .NET with no
  Il2Cpp types, so `dotnet test` can cover it without the game (`PackLibrary`). FMMatchLens takes the
  same split further: a plugin project, a separate tests project, and shared metadata.

### IL2CPP gotchas (reported by other FM26/FM27 plugin authors)
- **Methods get inlined on some platforms.** A postfix on an inlined method never runs. This bit us
  on Windows with `ApplyExtendedOptions` and `SetupBoards`. Patch the caller as well, or use a
  prefix/finalizer pair around the caller that undoes its own changes ("however it returns").
- Harmony does not patch generic methods or static constructors reliably under IL2CPP. Pick a
  concrete, non-generic hook point.
- `RuntimeHelpers.GetHashCode` does not give a stable identity for Il2Cpp proxy objects. Key
  dictionaries on `obj.Pointer` instead (FM26 UltrawideFix).
- Interface-dispatched properties can throw silently under IL2CPP, while plain struct fields are
  reliable (UltrawideFix). If a value looks wrong, read it a different way before deciding the logic
  is wrong.
- Use `TryCast<T>()` and `Il2CppType.Of<T>()` for Il2Cpp casts and type lookups, never C# `as`/`is`
  on Il2Cpp objects.
- FM's UI is UI Toolkit (`VisualElement`, `PanelSettings`), not uGUI. Fixes written for other Unity
  games (`CanvasScaler`, etc.) don't apply.
- The game can redo work after a one-shot hook: scene changes, or values reset later in the same
  call chain. Either re-apply at each step (as `KeepPrinted` does) or, as UltrawideFix does, re-apply
  on a polling loop. Prefer step hooks; poll only as a last resort.

### Texture-replacement conventions (Valheim CustomTextures, FM26 ManagerPortrait, asset redirectors)
- **Content goes in folders next to the DLL** (`BepInEx/plugins/<Mod>/…`), with subfolders so packs
  install and uninstall cleanly. Leave a disabled example pack in place. Ours: `packs/`, `_` prefix
  turns a pack off.
- **Most specific match wins, with a fallback file.** ManagerPortrait uses `<id>.png`, then
  `manager.png`. We use team+competition, then team, stadium, competition, nation, default. Keep the
  cascade documented in one place (README) and covered by tests.
- **IDs come from the log.** Mods tell users to read the IDs from `LogOutput.log` (or FM's "show
  screen IDs" preference) rather than an external database. Keep the per-match `Match:` log line
  stable; pack makers rely on it.
- **Ship a dump mode.** A config flag that writes out the originals and their exact sizes
  (`DumpTemplates`; CustomTextures' `DumpSceneTextures`), with a note to turn it off again.
- **Scale and pad mismatched images** instead of rejecting them, and warn once per image.
- **Each row can have its own set.** `Selection.TeamShare(row, …)` is the only place that decides a row's split:
  the row's `team`/`competition` setting, then `competition.json`, `pack.json`, config. `TurnCounter` keeps image
  turns separate per kind of row.
- Hot reload (CustomTextures' "Page Down" key) is a common nice-to-have. It only adds textures,
  never restores vanilla ones. Not implemented here.

### Config
- Bind everything in `Load()`, with a section (`General`, `Boards`, `Tools`), a plain-language
  description, and `AcceptableValueRange` for numbers. BepInEx writes these descriptions into the
  `.cfg` file, so they are user documentation. Keep them consistent with the README table.
- Settings that only matter at startup (which patches load) need a restart. Say so in the description.
- Use a two-level logging switch (release vs. debug or diagnostics) instead of always-on verbose
  logs. FMMatchLens uses `Logging.Mode = release|debug`; we use per-area `Diagnose*` flags with a
  `[diag]` / `[video]` line prefix.

### Packaging and distribution
- The release zip mirrors the install tree (`BepInEx/plugins/FMAdboards/…`), so users unzip it into
  the BepInEx parent folder. `tools/package.sh` produces it. Don't ship BepInEx, interop DLLs, or
  game files.
- sortitoutsi listings often offer two zips, **FULL** (with BepInEx) and **PLUGIN-ONLY**. We ship only
  the plugin, because macOS BepInEx comes from a separate package.
- Thunderstore (r2modman) has an FM26 community. A Thunderstore package needs `manifest.json`
  (`name` limited to `[A-Za-z0-9_]`, `version_number` strictly `Major.Minor.Patch`, `dependencies`
  as `Team-Package-x.y.z`, `website_url`), `README.md`, and a 256×256 `icon.png` at the zip root. Not
  done yet. If added, it needs the BepInExPack dependency and a strict semver version (no `-testN`).
- Install docs that work name the folder by what's in it ("the folder that contains `fm.exe`", not
  your Documents folder) and give Steam, Epic, and Game Pass paths. Most support questions on
  sortitoutsi are about putting files in the wrong folder.
- Bug reports should ask for: plugin version, FM version, BepInEx build number, OS, other installed
  plugins, and the relevant `LogOutput.log` excerpt. Logs contain usernames and paths, so ask for
  excerpts, not whole files.

## This repo

### Layout
| Path | What |
|---|---|
| `src/FMAdboards/Plugin.cs` | Entry point, config binding, patch registration |
| `src/FMAdboards/AdboardPatches.cs` | Harmony patches on `AdboardsGenerator` (stand boards, video vs. printed) and `AdboardController` (touchline) |
| `src/FMAdboards/Boards.cs` | Per-match state and applying textures |
| `src/FMAdboards/PackLibrary.cs` | Pack discovery and match cascade (no Il2Cpp; unit-tested) |
| `src/FMAdboards/Png.cs` | Image loading |
| `src/FMAdboards/*Diagnostics.cs` | Opt-in developer patches |
| `tests/FMAdboards.Tests` | xUnit tests for `PackLibrary` |
| `tools/` | `package.sh`, `install-local.sh`, board-making Swift scripts |
| `packs/_Example` | Example pack shipped in the zip |

### Build, test, install
```
dotnet build src/FMAdboards -c Release -p:FM27_BEPINEX="<folder containing BepInEx/>"
dotnet test tests/FMAdboards.Tests
tools/install-local.sh     # build and copy the DLL into the local FM27 install
tools/package.sh           # dist/FMAdboards-v<Version>.zip
```
The build needs an install where BepInEx has run once (`BepInEx/interop/`). On macOS,
`FM27_BEPINEX` defaults to the Steam `FM27-BepInEx` folder.

### Versions and releases
- The version is in three places: `<Version>` in the csproj (used for the zip name), and
  `Plugin.Version` and `Plugin.Build` in `Plugin.cs`. `Version` must be plain `x.y.z` (BepInEx
  attribute). `Build` carries `-testN` and is what the log prints. Bump all three together.
- Fixes we can't reproduce locally (Windows-only behaviour, in practice) go to the reporter as a
  GitHub **pre-release** `x.y.z-testN` before a real release. Each test build logs every relevant
  step, so one log answers the question.
- Commit subject style: `FM Adboards <version>: <what changed, in user terms>`.

### Testing in-game
- macOS only, locally. Windows behaviour (inlining, video touchlines) is verified through test
  builds sent to reporters.
- Check `LogOutput.log` for `FM Adboards <Build> loaded`, the `Match:` line, and
  `Applied n/n boards`.
- Known conflict: stadium replacement mods (Stadium Injection) hide FM's stands, and so the stand
  boards, at grounds they replace, even though the log says the boards were applied. FM's touchline
  boards stay and get the pack (confirmed on Windows with 0.1.2). Boards built into the custom model
  are not reached (issue #2).

## Sources
- FMMatchLens: https://github.com/osnsyc/FMMatchLens (README, CONTRIBUTING)
- FM26 UltrawideFix: https://thunderstore.io/c/football-manager-26/p/wobs/FM26_UltrawideFix/
- FM26 ManagerPortrait: https://sortitoutsi.net/content/76638/fm26-managerportrait-plugin
- Valheim Custom Textures: https://www.nexusmods.com/valheim/mods/48
- Thunderstore package format: https://wiki.thunderstore.io/mods/creating-a-package
- BepInExPack for FM26: https://thunderstore.io/c/football-manager-26/p/BepInEx/BepInExPack_FootballManager26/
