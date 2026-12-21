# Contributing to FM Adboards

Thanks for helping. Bug reports, fixes and pack ideas are all welcome.

## Reporting a bug

Open an issue on GitHub or comment on the [sortitoutsi listing](https://sortitoutsi.net/content/82087/fm-adboards-your-own-images-on-the-match-engine-ad-boards-bepinex-plugin). Please include:

- the FM Adboards version (the `FM Adboards x.y.z loaded` line)
- your FM27 version, and whether it's Steam, Epic or Game Pass
- the BepInEx build (the first line of `BepInEx/LogOutput.log`)
- Windows or macOS
- any other BepInEx plugins you use, especially stadium mods
- the lines from `BepInEx/LogOutput.log` that contain `FM Adboards`, from one match

Paste those lines rather than the whole log. Full logs contain your username and folder paths.

## Pull requests

`AGENTS.md` explains how to build, test and install the plugin, and the IL2CPP pitfalls that have caught us before. Read it first.

- Keep one change per pull request, and make sure `dotnet test tests/FMAdboards.Tests` passes.
- Say which OS you tested on in-game. For Windows-only behaviour, include a log excerpt from a match that shows it working.
- Keep the rules the plugin is built on: never touch game files, fall back to the game's own boards when anything goes wrong, and log every decision.
- If a change affects pack layout or config, update `README.md` too.

## Packs

Board packs don't go in this repo. Share them on sortitoutsi as their own download, and they can be linked from the plugin's listing. The README explains the pack layout.

## Feature ideas

Open an issue first, so we can agree on the approach before you write code. The open issues show what's already planned.
