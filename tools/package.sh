#!/usr/bin/env bash
# Builds the plugin and makes dist/FMAdboards-v<version>.zip laid out as BepInEx/plugins/FMAdboards/.
set -euo pipefail
cd "$(dirname "$0")/.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/FMAdboards/FMAdboards.csproj)
dotnet build src/FMAdboards -c Release -nologo -v q "$@"
stage=$(mktemp -d)
dest="$stage/BepInEx/plugins/FMAdboards"
mkdir -p "$dest/packs"
cp src/FMAdboards/bin/Release/net6.0/FMAdboards.dll "$dest/"
cp README.md LICENSE "$dest/"
cp -R packs/_Example "$dest/packs/"
mkdir -p dist
rm -f "dist/FMAdboards-v$version.zip"
(cd "$stage" && zip -qr -X "$OLDPWD/dist/FMAdboards-v$version.zip" BepInEx -x '*.DS_Store')
rm -rf "$stage"
echo "dist/FMAdboards-v$version.zip"
