#!/bin/bash
set -euo pipefail

launch_app=true
case "${1:-}" in
  "") ;;
  --no-launch) launch_app=false ;;
  *) echo "Usage: $0 [--no-launch]" >&2; exit 1 ;;
esac

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$repo_root/artifacts/.staging"
stage_path="$(mktemp -d "$repo_root/artifacts/.staging/macos.XXXXXX")"
trap 'rm -rf "$stage_path"' EXIT
app_path="$stage_path/HisabPro.app"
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
  --self-contained true \
  --output "$app_path/Contents/MacOS"

cp "$repo_root/src/HisabPro.Desktop/Assets/hisabpro-app.icns" \
  "$app_path/Contents/Resources/HisabPro.icns"
cp "$repo_root/src/HisabPro.Desktop/Platform/macOS/Info.plist" \
  "$app_path/Contents/Info.plist"
app_version="$(python3 "$repo_root/scripts/desktop_release.py" version)"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $app_version" "$app_path/Contents/Info.plist"
chmod +x "$app_path/Contents/MacOS/HisabPro.Desktop"
codesign --force --deep --sign - "$app_path"
codesign --verify --deep --strict "$app_path"
archive_path="$stage_path/HisabPro-$app_version-mac-${runtime_identifier#osx-}.zip"
ditto -c -k --sequesterRsrc --keepParent "$app_path" "$archive_path"
python3 "$repo_root/scripts/desktop_release.py" record --platform macos --runtime "$runtime_identifier" \
  --file "$archive_path" --directory "$stage_path"
python3 "$repo_root/scripts/desktop_release.py" promote --staged "$stage_path" --destination "$repo_root/artifacts/macos"
app_path="$repo_root/artifacts/macos/HisabPro.app"

echo "Packaged $app_path"
if [[ "$launch_app" == true ]]; then
  echo "Launching $app_path"
  open "$app_path"
fi
