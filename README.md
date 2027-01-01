# FM Adboards

A BepInEx plugin for **Football Manager 27** that puts your own images on the pitch-side ad boards in the 3D match engine.

Boards come from **packs**: plain folders of PNG/JPG files, organised by team, competition, stadium or nation ID. Anyone can make a pack for their club, league or ground and share it as a zip. The plugin never touches game files, so it keeps working after game updates.

- Club boards for your team's home matches, with different sets per competition if you want (league vs cup).
- Competition partner boards, either instead of club boards or mixed with them.
- Falls back to the game's own boards when no pack matches, or when anything goes wrong.

> Tested on macOS (Apple Silicon) with FM27 27.0.1. On Windows, players have confirmed it works on Steam and Game Pass (FM27 27.2.1), at grounds with printed and with video touchline boards. Reports welcome.

## Install

You need BepInEx 6 (IL2CPP, bleeding edge) working with FM27 first.

- **macOS:** codexx01's FM27 BepInEx package for Apple Silicon (on sortitoutsi, built on sptndc's [FM26 macOS BepInEx](https://sortitoutsi.net/content/77878/bepinex-6-be-unity-il2cpp-macos-intel-apple-silicon)). BepInEx lives in `Football Manager 27/FM27-BepInEx/BepInEx/`.
- **Windows:** BepInEx 6 bleeding-edge IL2CPP x64, unzipped next to `fm.exe`. BepInEx lives in `Football Manager 27\BepInEx\`.

Then download `FMAdboards-vX.Y.Z.zip` from [Releases](https://github.com/pprimor/fm27-adboards/releases) (also on [sortitoutsi](https://sortitoutsi.net/content/82087/fm-adboards-your-own-images-on-the-match-engine-ad-boards-bepinex-plugin)) and unzip it so you end up with:

```
BepInEx/plugins/FMAdboards/
  FMAdboards.dll
  packs/
    _Example/          ← disabled (starts with _). Rename to "Example" to try it.
```

Start the game and check `BepInEx/LogOutput.log` for `FM Adboards 0.3.0 loaded`.

The game can also show sponsored ads of its own on some boards (served by a third-party ad service). FM Adboards can't control those yet, and FM has no setting to turn them off: **Preferences → Third Party → Targeted Advertising** only decides whether they are personalised.

## Packs

Packs go in `BepInEx/plugins/FMAdboards/packs/`. One folder per pack:

```
packs/
  Portugal-Lower-Leagues/
    pack.json
    team/2430/*.png                       ← this club's boards, any competition
    team/2430/competition/<compId>/*.png  ← this club's boards in one competition only
    competition/<compId>/*.png            ← competition partners
    competition/<compId>/competition.json ← optional: see below
    stadium/<stadiumId>/*.png
    nation/<nationId>/*.png               ← clubs from this country without a better match
    default/*.png                         ← optional: every match without a better match
```

Every folder is optional. Images inside a folder are used in filename order, with numbers compared by value (`2.png` before `10.png`). Subfolders are not included in their parent (`team/2430/` does not pick up `team/2430/competition/…`).

To show an image more often than the others, add `.xN` before the extension:

```
competition/11/
  01-title-sponsor.x3.png   ← three turns for every one the others get
  02-partner.png
  03-partner.png
```

N goes from 1 to 10, and a name without `.xN` counts as 1. The repeats are spread out, and the image with the highest number comes first. In a `mix` pack, the numbers only compare images in the same folder; `mixTeamShare` still decides the split between the sets.

A folder whose name starts with `_` or `.` is ignored. That is the easy way to switch a pack off.

### Which boards a match gets

The **home team** decides. For each match the plugin uses the first of these that has images:

1. **Exclusive competition**: `competition/<id>/` with `competition.json` saying `"exclusive": true`. It replaces club boards completely, like a cup final or UEFA match.
2. **Home team in this competition**: `team/<id>/competition/<compId>/`.
3. **Home team**: `team/<id>/`.
4. **Stadium**: `stadium/<id>/`.
5. **Competition**: `competition/<id>/`.
6. **Nation**: `nation/<id>/`, for clubs from that country.
7. **Default**: `default/`.

A country and its men's national team share the same ID in FM. National teams never use `nation/<id>/`, which is meant for clubs: give them their own boards in `team/<id>/`. Women's and youth national teams may have other IDs, which hasn't been checked yet; if so, they get the nation's boards unless they have a `team/<id>/` folder.

With several packs installed, the most specific match across all of them wins. If two packs match at the same level, the pack whose folder name sorts first wins. The log says which pack and folder were used.

The game has a fixed number of board slots per match (on a standard ground, 5 on the stands and about 40 ads along the touchline). If a set has fewer images than slots, they repeat in order. If it has more, the next match carries on where the last one stopped, so every image gets its turn.

Where the game has a sub-competition (a stage or group of a competition), its ID is tried before the main competition ID.

### competition.json

An optional file in a `competition/<compId>/` folder:

| Key | Meaning |
|---|---|
| `exclusive` | `true`: this competition's boards replace club boards completely. |
| `mixTeamShare` | 0 to 100. In a `mix` pack, the team share for this competition, instead of the one in `pack.json`. It also applies when a team set from another pack is mixed with this competition. No effect when `exclusive` is `true`. |

For example, a cup with only two sponsors can leave more boards to the club, so its two images don't repeat all match:

```json
{ "mixTeamShare": 80 }
```

### pack.json

```json
{
  "name": "Portugal Lower Leagues",
  "author": "you",
  "version": "1.0",
  "game": "FM27",
  "mode": "mix",
  "mixTeamShare": 60,
  "background": "auto"
}
```

| Key | Meaning |
|---|---|
| `mode` | `replace` (default): use one set. `mix`: when a team set is used, mix in the competition's partner set as well, like domestic cups where club sponsors and competition partners share the boards. The partner set comes from the same pack first, then any other pack. If the team has no boards and a competition set is used, the team's share goes to `nation/<id>/`, or to `default/` if there isn't one, so a competition with few images doesn't repeat them all match. It looks for a nation set in the same pack, then in any other pack, then for a default set in the same order. |
| `mixTeamShare` | In `mix` mode, the percentage of boards that show the team set (or the nation or default set filling in for it). Default 60 (from the config). A competition can set its own in `competition.json`. |
| `touchline`, `stands` | In `mix` mode, what each row of boards shows. `mix` (default): both sets, split by `mixTeamShare`. `team`: only the team set (or the nation or default set filling in for it). `competition`: only the competition set. If the match has just one set, it fills both rows. |
| `background` | Colour for the empty space when an image has a different shape from the board, e.g. `"#FFFFFF"`. `auto` (default) takes the colour of the image's top-left pixel. |

`pack.json` is optional. Without it a pack behaves as `replace`.

For competition boards along the touchline and club boards on the stands:

```json
{ "mode": "mix", "touchline": "competition", "stands": "team" }
```

### Finding IDs

They are FM's standard unique IDs, the same ones sortitoutsi and FM editors use.

The easy way: play a match. The plugin writes the IDs of every match to `BepInEx/LogOutput.log`:

```
[Info   :FM Adboards] Match: Team 2430 · Competition 55065454 (sub 55065660) · Nation 788 · Stadium 1523 · 5 static boards of 728x90 · animated=False
```

### Board size

Set `DumpTemplates = true` in `BepInEx/config/io.github.pprimor.fmadboards.cfg` and play a match. The game's own boards (stand and touchline, usually 728x90 in FM27; the Champions League touchline is 1012x90) are saved to `BepInEx/plugins/FMAdboards/templates/`, with a `TEMPLATE.txt` that gives the exact pixel size. Make your boards that size and in the same orientation. Turn it off again afterwards.

Images of another size still work. They are scaled to fit, keeping their aspect ratio, and the empty space is filled with the `background` colour. The log warns about each one.

On a Mac, `tools/make-board.swift` makes a plain text board:

```
swift tools/make-board.swift out.png 1024 128 "#B3001B" "#FFFFFF" "CLUB SPONSOR" "small line"
```

### Sharing packs

Zip the pack folder. Users unzip it into `packs/`. Real company logos are trademarks of their owners, so share packs that use them the way graphics packs are usually shared (as fan-made, non-commercial downloads), and keep them separate from this plugin.

## Config

`BepInEx/config/io.github.pprimor.fmadboards.cfg` is created on first run.

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Off = game's own boards, plugin does nothing. |
| `PacksPath` | empty | Packs folder. Empty = `packs` next to `FMAdboards.dll`. |
| `DumpTemplates` | `false` | Save the game's boards and their size to `templates/`. |
| `Shuffle` | `false` | Shuffle each match's boards instead of going round in filename order. |
| `MixTeamShare` | `60` | Default team share for `mix` packs. |
| `ReplaceVideoBoards` | `true` | Where the touchline plays video ads, switch it to printed boards when a pack covers the match. |
| `PitchSide` | `true` | Also replace the touchline boards, not just the stand boards. |
| `DiagnoseVideoBoards` | `false` | Developer aid: log how the touchline video boards are set up and save snapshots to `templates/`. |
| `DiagnosePitchSide` | `false` | Developer aid: log which steps build the touchline boards, as `[diag]` lines. |

## Limits

- Both the stand boards and the touchline boards are replaced (set `PitchSide = false` to keep the game's touchline boards). At grounds that play **video** ads on the touchline (the Premier League, for example), the plugin switches the touchline to printed boards when a pack covers the match, so the pack fills it too. Set `ReplaceVideoBoards = false` to keep the video ads.
- The competition logo boards the game adds on its own are left alone.
- Only the home team's boards are chosen. Away teams don't affect them.
- Along the touchline, each ad on the strip gets its own image, and the same image never appears on two ads in a row (unless one image is more than half of what's shown, as in a set with a single image). On a standard ground that is around 40 ads, so most sets show all their images in one match.

## Known conflicts

- **Stadium replacement mods** (such as Stadium Injection, or BassyBoyYT's 3D stadiums): at a ground that one of these replaces with a custom 3D stadium, FM's stands are hidden, and with them the stand boards. The touchline boards stay, and the pack fills them (needs 0.1.2 or later on Windows). Boards built into the custom model itself keep their own images. If Stadium Injection's `DisableAdboards` setting is on, it hides the touchline boards too. The log still says `Applied 10/10 boards` for the stand boards, because the swap happens before the stadium is replaced. Grounds the stadium mod leaves alone are not affected.

## Build

Needs the .NET SDK (6 or newer) and an FM27 install where BepInEx has run once (it generates `BepInEx/interop/`).

```
dotnet build src/FMAdboards -c Release -p:FM27_BEPINEX="<folder that contains BepInEx/>"
dotnet test tests/FMAdboards.Tests
tools/package.sh          # builds dist/FMAdboards-vX.Y.Z.zip
```

On macOS `FM27_BEPINEX` defaults to the Steam location of `FM27-BepInEx`.

## Support

FM Adboards is free and always will be. If it made your matchdays better, you can [buy me a coffee on Ko-fi](https://ko-fi.com/pprimor).

## License

MIT. See `LICENSE`.
