#!/bin/bash
set -euo pipefail

launch_app=true
case "${1:-}" in
  "") ;;
  --no-launch) launch_app=false ;;
  *) echo "Usage: $0 [--no-launch]" >&2; exit 1 ;;
esac

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
app_path="$repo_root/artifacts/macos/HisabPro.app"
runtime_identifier="osx-arm64"

if [[ "$(uname -m)" == "x86_64" ]]; then
  runtime_identifier="osx-x64"
fi

dotnet_command="$(command -v dotnet || true)"
if [[ -z "$dotnet_command" && -x /usr/local/share/dotnet/dotnet ]]; then
  dotnet_command="/usr/local/share/dotnet/dotnet"
fi

if [[ -z "$dotnet_command" ]]; then
  echo "The .NET 10 SDK is required to package HisabPro." >&2
  exit 1
fi

mkdir -p "$app_path/Contents/MacOS" "$app_path/Contents/Resources"

"$dotnet_command" publish \
  "$repo_root/src/HisabPro.Desktop/HisabPro.Desktop.csproj" \
  --configuration Release \
  --runtime "$runtime_identifier" \
  --disable-build-servers -m:1 -p:UseSharedCompilation=false \
  --self-contained false \
  --output "$app_path/Contents/MacOS"

cp "$repo_root/src/HisabPro.Desktop/Assets/hisabpro-app.icns" \
  "$app_path/Contents/Resources/HisabPro.icns"
cp "$repo_root/src/HisabPro.Desktop/Platform/macOS/Info.plist" \
  "$app_path/Contents/Info.plist"
chmod +x "$app_path/Contents/MacOS/HisabPro.Desktop"
codesign --force --deep --sign - "$app_path"
codesign --verify --deep --strict "$app_path"

echo "Packaged $app_path"
if [[ "$launch_app" == true ]]; then
  echo "Launching $app_path"
  open "$app_path"
fi
