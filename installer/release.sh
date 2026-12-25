#!/usr/bin/env bash
# Builds Tempo, wraps it in the installer and prints the text to paste into the GitHub release.
# Usage: installer/release.sh 1.3.0
# Then: create a release tagged v1.3.0 on GitHub, attach installer/Tempo-Setup-1.3.0.exe and
# paste the printed notes. The app only installs updates whose SHA-256 matches the notes.
set -euo pipefail
VER="${1:?version, e.g. 1.3.0}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
sed -i "s#<Version>.*</Version>#<Version>${VER}</Version>#" "$ROOT/Tempo/Tempo.csproj"
dotnet publish "$ROOT/Tempo" -c Release -o "$ROOT/out"
cp "$ROOT/out/Tempo.exe" "$ROOT/installer/Tempo.exe"
(cd "$ROOT/installer" && makensis -V2 -DVERSION="$VER" tempo.nsi)
SUM=$(sha256sum "$ROOT/installer/Tempo-Setup-$VER.exe" | cut -d' ' -f1)
echo
echo "---- release notes ----"
echo "Tempo $VER"
echo
echo "SHA-256: $SUM"
