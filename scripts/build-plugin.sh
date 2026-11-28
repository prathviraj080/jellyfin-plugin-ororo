#!/usr/bin/env bash
# Builds the plugin zip for manual install: artifacts/ororo_<version>.zip with the two DLLs and meta.json.
# Install by hand: unzip into <Jellyfin data>/plugins/Ororo.tv_<version>/ and restart Jellyfin.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="$(sed -n 's/^version: "\(.*\)"/\1/p' "$ROOT/build.yaml")"
OUT="$ROOT/artifacts"
rm -rf "$OUT/publish" "$OUT/Ororo.tv_$VERSION"
mkdir -p "$OUT/Ororo.tv_$VERSION"
dotnet publish "$ROOT/src/Jellyfin.Plugin.Ororo/Jellyfin.Plugin.Ororo.csproj" -c Release -o "$OUT/publish" --nologo -v quiet
cp "$OUT/publish/Jellyfin.Plugin.Ororo.dll" "$OUT/publish/Ororo.Client.dll" "$OUT/Ororo.tv_$VERSION/"
cat > "$OUT/Ororo.tv_$VERSION/meta.json" <<JSON
{
  "category": "General",
  "changelog": "Manual build $(git -C "$ROOT" rev-parse --short HEAD 2>/dev/null || echo unknown)",
  "description": "Unofficial. Adds Ororo.tv movies and shows as Jellyfin libraries, streamed on demand. Requires a paid Ororo.tv account. No telemetry.",
  "guid": "e60dfb0e-aca0-441c-a662-c202436bfd22",
  "name": "Ororo.tv (unofficial)",
  "overview": "Stream the Ororo.tv catalogue in Jellyfin with your own Ororo subscription.",
  "owner": "prathviraj080",
  "targetAbi": "12.4.0.0",
  "timestamp": "$(date -u +%Y-%m-%dT%H:%M:%S.0000000Z)",
  "version": "$VERSION",
  "status": "Active",
  "autoUpdate": false,
  "imagePath": "",
  "assemblies": []
}
JSON
(cd "$OUT/Ororo.tv_$VERSION" && rm -f "$OUT/ororo_$VERSION.zip" && zip -q -j "$OUT/ororo_$VERSION.zip" Jellyfin.Plugin.Ororo.dll Ororo.Client.dll meta.json)
( cd "$OUT" && shasum -a 256 "ororo_$VERSION.zip" )
echo "Built $OUT/ororo_$VERSION.zip and $OUT/Ororo.tv_$VERSION/"
