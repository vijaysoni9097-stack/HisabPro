#!/bin/bash
set -euo pipefail

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
mode="${1:-simulator}"
case "$mode" in
  check|simulator|device) ;;
  *) echo "Usage: $0 [check|simulator|device]" >&2; exit 1 ;;
esac

dotnet_command="${HISABPRO_DOTNET:-$(command -v dotnet || true)}"
missing=0
if [[ -z "$dotnet_command" || ! -x "$dotnet_command" ]]; then
  echo "Missing .NET SDK. Install .NET 10, or set HISABPRO_DOTNET to its executable." >&2
  missing=1
elif ! "$dotnet_command" workload list | awk '$1 == "ios" { found=1 } END { exit !found }'; then
  echo "Missing iOS workload. Install the .NET 10 iOS workload matching your Xcode version." >&2
  missing=1
fi

developer_directory="${DEVELOPER_DIR:-$(xcode-select -p 2>/dev/null || true)}"
if [[ ! -x "$developer_directory/usr/bin/xcodebuild" ]]; then
  echo "Missing full Xcode. Install Xcode, open it to finish setup, and select it in Xcode Settings > Locations." >&2
  echo "Command Line Tools alone cannot build an iPhone app." >&2
  missing=1
elif ! xcrun --sdk iphoneos --show-sdk-path >/dev/null 2>&1; then
  echo "Xcode's iPhone SDK is unavailable. Finish Xcode setup and accept its license." >&2
  missing=1
fi

if [[ "$mode" == check || "$mode" == device ]]; then
  identities="$(security find-identity -v -p codesigning 2>/dev/null || true)"
  if ! [[ "$identities" =~ [1-9][0-9]*\ valid\ identities\ found ]]; then
    echo "No Apple signing identity. Configure your Apple Account, certificate and provisioning profile in Xcode for physical iPhone testing." >&2
    [[ "$mode" != device ]] || missing=1
  fi
fi
[[ "$missing" == 0 ]] || exit 1
if [[ "$mode" == check ]]; then
  echo "Xcode and the iOS workload are available. The build will verify their version compatibility."
  exit 0
fi

project="$repo_root/src/HisabPro.iOS/HisabPro.iOS.csproj"
if [[ "$mode" == simulator ]]; then
  case "$(uname -m)" in
    arm64) runtime_identifier=iossimulator-arm64 ;;
    x86_64) runtime_identifier=iossimulator-x64 ;;
    *) echo "Unsupported Mac architecture." >&2; exit 1 ;;
  esac
else
  runtime_identifier=ios-arm64
  if [[ -z "${HISABPRO_IOS_CODESIGN_KEY:-}" || -z "${HISABPRO_IOS_PROVISION:-}" ]]; then
    echo "Set HISABPRO_IOS_CODESIGN_KEY and HISABPRO_IOS_PROVISION to your installed Apple development certificate and profile names." >&2
    exit 1
  fi
fi

output="$repo_root/artifacts/ios/$runtime_identifier"
mkdir -p "$output"
build_options=(--configuration Debug --runtime "$runtime_identifier" --disable-build-servers -m:1 -p:UseSharedCompilation=false)
if [[ "$mode" == device ]]; then
  build_options+=(-p:BuildIpa=true "-p:IpaPackageDir=$output" -p:IpaPackageName=HisabPro-test.ipa
    "-p:CodesignKey=$HISABPRO_IOS_CODESIGN_KEY" "-p:CodesignProvision=$HISABPRO_IOS_PROVISION")
else
  build_options+=(-p:EnableCodeSigning=false)
fi
"$dotnet_command" build "$project" "${build_options[@]}"

app_bundle="$repo_root/src/HisabPro.iOS/bin/Debug/net10.0-ios/$runtime_identifier/HisabPro.iOS.app"
if [[ ! -d "$app_bundle" ]]; then
  echo "Build did not produce the expected app bundle: $app_bundle" >&2
  exit 1
fi
ditto "$app_bundle" "$output/HisabERP.app"
if [[ "$mode" == device ]]; then
  [[ -f "$output/HisabPro-test.ipa" ]] || { echo "Build did not produce the signed IPA." >&2; exit 1; }
  echo "Signed development IPA: $output/HisabPro-test.ipa"
  echo "Install on an iPhone included in the provisioning profile using Xcode > Window > Devices and Simulators."
else
  echo "Simulator app: $output/HisabERP.app"
  echo "With an iOS simulator booted, install using:"
  echo "xcrun simctl install booted \"$output/HisabERP.app\""
  echo "xcrun simctl launch booted com.engineersquare.hisabpro"
  echo "Use the manual desktop pairing key in the simulator; test camera QR scanning on a physical iPhone."
fi
