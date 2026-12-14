# HisabERP on desktop, Android and iPhone

The shared UI and existing view models are in `HisabPro.UI`. The desktop, Android and iOS projects use the same billing, GST, customer balance, supplier note and stock logic. Phone layouts stack form fields and use Details / Payment panes; switching panes keeps the draft. Desktop retains the side-by-side layout.

**Gallery update (23 November 2026):** Gallery is part of this shared UI, including product photos, customer presentation mode, filters and price visibility. Paired clients read the host's saved catalog; refresh Gallery after changes. Photos are fetched individually so a page of images stays within sync response limits. Features require an updated application on every device; database pairing does not update the installed app. The macOS bundle under `artifacts/macos/HisabPro.app` has been rebuilt with Gallery. The existing Android APK predates Gallery and must be rebuilt and installed; this Mac currently lacks the Android .NET workload and JDK 21. The iPhone build prerequisites below are also still missing.

## Current verification

Verified on 18 November 2026: the desktop/shared UI and relay build successfully, and all **214 tests pass**. Tests include purchases, sales, stock, history and license verification over certificate-pinned local Wi-Fi, plus encrypted-relay customer-credit adjustments, certificate/key rejection and persisted local certificate reuse.

An **Android development APK** is available at [`artifacts/android/android-arm64/HisabPro-debug.apk`](../artifacts/android/android-arm64/HisabPro-debug.apk). It targets ARM64 phones running Android 8.0/API 26 or newer, targeting API 36. It installs and cold-starts on an isolated Android 16 emulator; activation rendering and opening/cancelling the Android license document picker were checked. Version 1.0.2 supports local Wi-Fi pairing and connecting to a licensed desktop directly from the activation screen. A separate phone license is not required when using that shared business. No customer license/signing key was used or bypassed during testing.

The APK's v2/v3 signatures, ZIP integrity, ZIP alignment and 16 KB alignment of all 330 packaged native ELF libraries pass verification. The emulator uses 4 KB memory pages; this is not a physical 16 KB device test. SkiaSharp 3 overrides are scoped to Android, following [Avalonia's supported approach](https://avaloniaui.net/blog/preparing-your-avalonia-apps-for-android-s-16-kb-page-size-requirement). The shared SQLite bundle uses its 2.1.12 maintenance release.

**This is a debug build for testing, not a store release.** Licensed business workflows, camera QR scanning, pairing, Keystore persistence and phone-specific keyboard behavior still need testing on physical Android devices. The shared business calculations are covered by the regression suite. iOS has not been built: full Xcode and Apple signing are not installed. There is no signed IPA yet.

NuGet audit also reports existing advisories in desktop/EF design-time dependencies (Tmds.DBus.Protocol and System.Security.Cryptography.Xml/Pkcs). Those packages are absent from the Android application's resolved dependency graph. The shipped SQLite dependency was updated; desktop/tooling advisory cleanup remains separate work.

**Local Wi-Fi needs no hosting, domain or internet connection.** The desktop runs its own encrypted endpoint while HisabERP is open. Both devices must be on the same local network. Syncing between different networks remains an optional hosted-relay feature; no public relay has been deployed. `wss://sync.yourdomain.com/relay` was an example address and cannot be used to connect. Example addresses are now rejected before networking.

## Step 1. Choose the device that keeps the business

For local Wi-Fi, use the **desktop** that already has your business records as the **host**. The phone uses its database through an encrypted connection; the apps do not merge a second database or post offline transactions. Phone hosting is available only through the optional hosted relay, and requires the phone app to remain in the foreground.

The host needs its own valid issuer-signed license. A paired device uses that verified host license only for the shared business; it does not need a separately issued phone license. The original signature, host installation ID, paired-business identity and expiry are checked on the phone. A protected copy of the proof is cached with the pairing credentials and refreshed on reconnect and periodically while online. Standalone businesses still require their own installation license. Owner sign-in, installation ID, backup preferences and WhatsApp credentials remain device-specific. Avoid scheduling duplicate WhatsApp reminders on multiple devices.

## Step 2. Generate a pairing QR and manual key

1. Open the host, activate its license and sign in.
2. Open **System settings → Sync devices**.
3. Connect the desktop and phone to the same Wi-Fi. The desktop may also use Ethernet on the same router.
4. Select **Start Local Wi-Fi pairing**, then **Show pairing QR and key**. The address is generated automatically and checked before a key is shown.
5. Allow local-network access if macOS or the firewall asks. Keep HisabERP signed in and open on the desktop.

The QR contains the same invitation as the manual key. For local Wi-Fi it includes the desktop's private network address, a public certificate fingerprint, an unguessable room capability and a separate end-to-end encryption key. The private certificate stays in the desktop's protected credential store. TLS accepts only the certificate identified by that invitation; encryption is not disabled for local connections. The encryption key is never sent to an optional relay. Treat the QR/key like a password: anyone with it can pair a trusted device to this business.

## Step 3. Pair another device

1. Install the updated phone build. On the **Use your desktop license** screen, select **Scan desktop QR**, or paste the desktop's pairing key.
2. Select **Connect to my desktop**. The app contacts the host and verifies its original signed license before saving the pairing or accessing business data.
3. Set up this device's sign-in if it is the first use, or use its existing sign-in. No license-file transfer or app restart is needed for this activation-screen flow.
4. If the second device is already signed in to a separate business, use **System settings → Sync devices → Pair with this business** instead, then close and reopen HisabERP to switch businesses safely.

Both devices need the updated app. The updated macOS build is available at `artifacts/macos/HisabPro.app`; it uses the existing desktop data and license directory. Generate a new Local Wi-Fi QR on this build; an old key containing the example internet address will not work. A desktop license file cannot simply be selected on the phone because standalone license files are bound to their installation IDs.

An invalid, expired, missing or altered host license cannot activate a new phone. Renew an expired license on the desktop first. Already paired devices retain the expiry restriction and use read-only behavior after expiry; renewing on the desktop and reconnecting refreshes their proof. Disconnecting does not turn the host license into a standalone phone license.

Existing local records on the joining device are preserved separately and are **not merged, overwritten or uploaded**. Do not enter new business transactions on both devices before pairing and expect an automatic merge.

The local mode currently supports a desktop host and phone/desktop clients. It does not turn an iPhone or Android phone into a local server. For phone-first hosting through an optional internet relay, keep the phone app open in the foreground; it cannot reliably serve clients while its OS suspends it.

## Step 4. Work across devices

Create purchases, invoices, payments, expenses and returns using the usual screens. A paired device sends the same EF/SQLite queries and transactions to the host; writes update the host database immediately. Refresh/reopen a screen to load records saved by another device. Unsaved drafts are local to their screen and do not sync.

Only business tables can be read/written through this connection. Remote filesystem access, database attachments, schema changes and extension loading are denied. App versions must have matching migration fingerprints. Upgrade both sides together.

## Step 5. Handle a disconnected device

Local Wi-Fi continues to work without internet. The desktop must remain signed in and open, and the devices must remain on the same local network. The app shows a connection status and tries to reconnect automatically; **Reconnect** is also available in Sync devices. A disconnected client cannot save and does not silently switch to its old local database. The desktop can continue its own local work.

If the desktop changes Wi-Fi or its address changes, reconnect on the desktop and scan its current QR on the phone. Allow HisabERP through the desktop firewall and grant local-network permission. Guest Wi-Fi can block communication between devices; use the main network. Local mode uses private IPv4 addresses. Internet access is required only when using the optional public relay.

If a connection drops during saving, the app cannot always know whether the host committed before the reply was lost. Check invoice/payment history after reconnecting before pressing Save again. There is no automatic retry of financial writes. Abandoned server sessions expire and roll back uncommitted transactions.

## Step 6. Backup, restore and CSV

Back up, restore and import CSV on the host. A client cannot back up its old local database and label it as the shared business. Disconnect syncing and reopen HisabERP before restoring, so no other device is writing during replacement.

On a phone host, backups are kept in private app storage. **Save backup to phone / Files** exports a copy using the document picker. Keep exported backups elsewhere because uninstalling the app removes its private files. **Save CSV templates** exports a ZIP; fill the CSV files and select the files for one module using **Select CSV files**. The existing import validation and transaction rules apply. Scheduled phone backups run while the app is open.

## Step 7. Disconnect or replace a key

Select **Disconnect this device** and restart to return to that installation's own local business. This does not erase either business database.

To revoke a leaked key or remove all previously paired devices, generate a new key on the host and pair the trusted devices again. This version supports rotating the shared business key, not an individual-device revoke list. Do not remove the host app until you have exported and verified a backup.

## Development builds

The desktop solution excludes mobile targets so desktop builds do not require mobile workloads:

```sh
dotnet restore HisabPro.slnx
dotnet build HisabPro.slnx
dotnet test tests/HisabPro.Core.Tests/HisabPro.Core.Tests.csproj
```

Android requires the .NET 10 Android workload, Android SDK/API 36, and JDK 21 (Android Studio's bundled JDK can be used). The repeatable debug build script detects the standard macOS SDK/JDK locations, or accepts `ANDROID_SDK_ROOT` and `JAVA_HOME`:

```sh
dotnet workload install android
./scripts/build-android.sh
```

The script creates its development-only signing key under ignored `artifacts/android/signing/`, builds and signs the APK, and verifies native 16 KB alignment when Python 3 is available. The output is `artifacts/android/android-arm64/HisabPro-debug.apk`. It does not install on any connected device automatically. For another supported ABI, set `HISABPRO_ANDROID_RUNTIME` (for example, `android-x64`). `HISABPRO_DOTNET` can point to an SDK with the Android workload installed.

The APK was built with an isolated .NET 10.0.403 SDK and Android workload 36.1.2. Temporary SDK files were removed after building to recover disk space. Install the Android workload before rebuilding with the script.

For direct CLI builds instead of the script:

```sh
dotnet workload install android
dotnet restore src/HisabPro.Android/HisabPro.Android.csproj
dotnet build src/HisabPro.Android/HisabPro.Android.csproj -c Debug -p:RuntimeIdentifier=android-arm64
```

Use `android-x64` or `android-arm64` for the matching emulator. Debug builds use a development signing key. Release distribution requires a protected signing key, release build/device tests and app-store preparation. Do not commit keystores or passwords.

For iPhone, install the .NET 10 iOS workload and its matching full Xcode version, accept Xcode's license and configure Apple signing:

```sh
dotnet workload install ios
dotnet restore src/HisabPro.iOS/HisabPro.iOS.csproj
dotnet build src/HisabPro.iOS/HisabPro.iOS.csproj -c Debug -p:RuntimeIdentifier=iossimulator-arm64
```

Physical-device builds use `ios-arm64` and Apple provisioning/signing. The project enables the interpreter for existing EF runtime behavior. It does not use NativeAOT. `TrimMode=copy` preserves assemblies; the iOS project must not set `PublishTrimmed=false`, because the platform still requires the trimmer to run (see [Microsoft's iOS build properties](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-properties#trimmode)). Do not ship an unverified simulator build as an iPhone installer.

### Repeatable iPhone test build

The helper [`scripts/build-ios.sh`](../scripts/build-ios.sh) checks the prerequisites and supports separate simulator and signed physical-device builds:

```sh
./scripts/build-ios.sh check
./scripts/build-ios.sh simulator
```

The simulator output is `artifacts/ios/iossimulator-arm64/HisabPro.app` on Apple Silicon (or `iossimulator-x64` on Intel). The script prints commands to install and launch it on a booted simulator. Paste the desktop's manual pairing key there; camera QR scanning needs a physical iPhone.

For an iPhone, first install full Xcode and the matching .NET 10 iOS workload. Open Xcode to complete its setup and select its command-line tools in **Xcode → Settings → Locations**. Each iOS workload requires a specific Xcode version; consult [Microsoft's Xcode requirements](https://learn.microsoft.com/en-us/dotnet/ios/troubleshooting/xcode-requirement) before installing. Command Line Tools alone are insufficient.

Sign in to your Apple Account in Xcode, connect and trust the test iPhone, and enable Developer Mode when prompted. Configure an Apple development certificate and an installed provisioning profile for `com.engineersquare.hisabpro` that includes that iPhone. A regular Apple Account can be used for personal device testing; TestFlight requires Apple Developer Program membership. See [Apple's account overview](https://developer.apple.com/help/account/basics/about-your-developer-account) for the available testing and distribution options. Then run, replacing the example certificate and profile names with your own:

```sh
HISABPRO_IOS_CODESIGN_KEY='Apple Development: Your Name (TEAMID)' \
HISABPRO_IOS_PROVISION='Your installed development profile' \
./scripts/build-ios.sh device
```

This requests a signed Debug IPA at `artifacts/ios/ios-arm64/HisabPro-test.ipa`. Install it through **Xcode → Window → Devices and Simulators → select your iPhone → Installed Apps → +**. It is restricted to the devices permitted by the profile. It is not a TestFlight upload. `HISABPRO_DOTNET` can select another .NET executable, and `DEVELOPER_DIR` can select another full Xcode installation.

#### Personal iPhone with a regular Apple Account

The selected testing route uses a **Personal Team** in Xcode. No paid developer membership is required for testing on your own iPhone. Apple's free provisioning profiles expire after **7 days**, so the app needs to be reprovisioned, rebuilt and reinstalled periodically; this expiry is separate from the desktop's HisabERP business license. See [Apple's Personal Team rules](https://developer.apple.com/help/account/basics/about-your-developer-account/).

1. Install [Xcode from the Mac App Store](https://apps.apple.com/app/xcode/id497799835), open it and complete setup. Check available storage first; this Mac had approximately 14 GiB available at the last check, and Xcode, its SDK and build tools need additional space.
2. Sign in yourself under **Xcode → Settings → Apple Accounts**. Password and two-factor authentication entry happen in Apple's interface.
3. Connect the iPhone by USB, unlock it and select **Trust**. Enable **Settings → Privacy & Security → Developer Mode** on the iPhone when prompted.
4. To let Xcode create the signing assets for this .NET app, create a temporary **iOS → App** project in Xcode with bundle identifier **`com.engineersquare.hisabpro`**. In its target's **Signing & Capabilities**, enable **Automatically manage signing** and choose your **Personal Team**. Select the connected iPhone as the run destination and run this temporary app once. It is only used to establish the development certificate and device provisioning; the actual HisabERP app is built from the .NET project above. See [Apple's signing workflow](https://help.apple.com/xcode/mac/current/en.lproj/dev60b6fbbc7.html).
5. Install the .NET 10 iOS workload matching Xcode, then run `./scripts/build-ios.sh check`. Use the installed Apple development certificate and provisioning profile with `./scripts/build-ios.sh device` as shown above, and install the resulting HisabERP test app on the provisioned phone.

If Xcode reports that this bundle identifier is unavailable to your Personal Team, choose a unique testing bundle identifier and use the same identifier for both the temporary Xcode project and the HisabERP iOS build. The provisioning profile must match the app's bundle identifier.

On **19 November 2026**, a build attempt stopped with `NETSDK1147` (missing `ios` workload). This Mac also has only Command Line Tools selected, no full Xcode in `/Applications`, and no valid code-signing identities. The build helper's shell syntax and prerequisite checks were exercised, and all **214 shared/desktop regression tests passed** again. Native compilation, installation, QR scanning and shared-license activation on iPhone remain unverified. No iPhone IPA has been produced.

## Optional internet relay operation

This section is unnecessary for Local Wi-Fi. For different networks, expand **Optional: internet relay for different networks** on the desktop, enter a real deployed relay address, then select **Verify relay & generate key**. A key is shown only after a successful connection. Both devices then require internet and the host app must remain open.

Run the relay locally for integration/development:

```sh
dotnet run --project src/HisabPro.Relay/HisabPro.Relay.csproj --urls http://127.0.0.1:5188
```

Desktop test URL: `ws://127.0.0.1:5188/relay`. Public endpoints must use `wss://`; non-loopback cleartext endpoints are rejected. Android additionally disables cleartext traffic. Use a proper trusted TLS endpoint when testing physical phones.

Publish the relay with `dotnet publish src/HisabPro.Relay -c Release`. Host it behind a TLS reverse proxy supporting WebSocket upgrades. `/health` is available for health checks. Use a single relay process for a room; replicas require routing the room consistently to the same process. No business database, object-storage bucket, offline delivery queue or request-body logger is used. Disable proxy body logging/capture and payload persistence too. Do not enable memory dumps that would retain active encrypted frames if the deployment requires no persisted traffic.

The relay sees routing IDs, connection timing, message sizes, IP addresses and the separate room capability. It cannot decrypt invoice/customer/stock payloads. TLS protects the relay capability in transit; AES-256-GCM authenticates and encrypts payloads between devices with sender/recipient/room binding. New socket identities and nonce tracking reject replayed frames. Credentials are stored in iOS Keychain, Windows DPAPI or Android Keystore-backed storage. On macOS, HisabERP uses an AES-256-GCM encrypted profile and an app-managed installation key in its application-data directory, both with owner-only file permissions. The key is stored beside the encrypted profile, so protection depends on that OS user's file access; it does not provide a separate Keychain access boundary. HisabERP does not access the macOS login Keychain or show a sync-unlock step. Existing macOS Keychain pairings need to be set up again once in **Sync devices**; old Keychain items are left untouched and business records and owner sign-in are preserved. The relay holds only online room metadata and bounded transient encrypted buffers in memory.

Limits are deliberately conservative: 32 total active peers, 8 peers per room, 32 rooms, 4 queued frames per peer, 2 MiB frame limit, and per-peer traffic limits. Large query results are rejected rather than partially returned. Deployments should add connection-rate limits at the reverse proxy. This is an initial shared-host implementation and needs operational/security review and load testing before a public multi-business rollout.

References: [Avalonia cross-platform hosts](https://docs.avaloniaui.net/docs/app-development/cross-platform-solution-setup), [Apple background execution limits](https://developer.apple.com/documentation/uikit/extending-your-app-s-background-execution-time).
