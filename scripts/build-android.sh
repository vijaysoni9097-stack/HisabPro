#!/bin/bash
set -euo pipefail

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
dotnet_command="${HISABPRO_DOTNET:-$(command -v dotnet || true)}"
if [[ -z "$dotnet_command" && -x /usr/local/share/dotnet/dotnet ]]; then
  dotnet_command="/usr/local/share/dotnet/dotnet"
fi
if [[ -z "$dotnet_command" ]]; then
  echo "Install the .NET 10 SDK and Android workload first." >&2
  exit 1
fi

android_sdk="${ANDROID_SDK_ROOT:-${ANDROID_HOME:-}}"
if [[ -z "$android_sdk" && -d "$HOME/Library/Android/sdk" ]]; then
  android_sdk="$HOME/Library/Android/sdk"
elif [[ -z "$android_sdk" && -d "$HOME/Android/Sdk" ]]; then
  android_sdk="$HOME/Android/Sdk"
fi
java_sdk="${JAVA_HOME:-}"
if [[ -z "$java_sdk" && -d "/Applications/Android Studio.app/Contents/jbr/Contents/Home" ]]; then
  java_sdk="/Applications/Android Studio.app/Contents/jbr/Contents/Home"
fi
if [[ ! -d "$android_sdk" || ! -x "$java_sdk/bin/keytool" ]]; then
  echo "Set ANDROID_SDK_ROOT to the Android SDK and JAVA_HOME to a compatible JDK 21." >&2
  exit 1
fi

runtime_identifier="${HISABPRO_ANDROID_RUNTIME:-android-arm64}"
case "$runtime_identifier" in
  android-arm64|android-arm|android-x64|android-x86) ;;
  *) echo "Unsupported Android runtime: $runtime_identifier" >&2; exit 1 ;;
esac

project="$repo_root/src/HisabPro.Android/HisabPro.Android.csproj"
output="$repo_root/artifacts/android/$runtime_identifier"
keystore="$repo_root/artifacts/android/signing/debug.keystore"
mkdir -p "$output" "$(dirname "$keystore")"
if [[ ! -f "$keystore" ]]; then
  # Standard development-only credentials. Never use this key for a store release.
  "$java_sdk/bin/keytool" -genkeypair -noprompt -keystore "$keystore" \
    -storepass android -keypass android -alias androiddebugkey \
    -dname "CN=Android Debug,O=Android,C=US" -keyalg RSA -keysize 2048 -validity 10000
fi

"$dotnet_command" restore "$project" --runtime "$runtime_identifier" --disable-build-servers
"$dotnet_command" build "$project" --no-restore --configuration Debug \
  --runtime "$runtime_identifier" --target SignAndroidPackage --disable-build-servers -m:1 \
  -p:UseSharedCompilation=false -p:AndroidSdkDirectory="$android_sdk" -p:JavaSdkDirectory="$java_sdk" \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$keystore" \
  -p:AndroidSigningKeyAlias=androiddebugkey -p:AndroidSigningStorePass=android -p:AndroidSigningKeyPass=android

signed_apk="$repo_root/src/HisabPro.Android/bin/Debug/net10.0-android/$runtime_identifier/com.engineersquare.hisabpro-Signed.apk"
if [[ ! -f "$signed_apk" ]]; then
  echo "The build did not produce the expected signed APK: $signed_apk" >&2
  exit 1
fi
cp "$signed_apk" "$output/HisabPro-debug.apk"
if command -v python3 >/dev/null 2>&1; then
  python3 "$repo_root/scripts/verify-android-apk.py" "$output/HisabPro-debug.apk" \
    --report "$output/native-library-check.json"
fi
echo "Debug APK: $output/HisabPro-debug.apk"
