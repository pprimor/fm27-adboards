#!/usr/bin/env bash
# Dev helper: build and copy the DLL into the local FM27 BepInEx plugins folder. Leaves installed packs alone.
set -euo pipefail
cd "$(dirname "$0")/.."
bepinex="${FM27_BEPINEX:-$HOME/Library/Application Support/Steam/steamapps/common/Football Manager 27/FM27-BepInEx}"
dotnet build src/FMAdboards -c Release -nologo -v q
dest="$bepinex/BepInEx/plugins/FMAdboards"
mkdir -p "$dest/packs"
cp src/FMAdboards/bin/Release/net6.0/FMAdboards.dll "$dest/"
[ -d "$dest/packs/_Example" ] || cp -R packs/_Example "$dest/packs/"
echo "Installed to $dest"
