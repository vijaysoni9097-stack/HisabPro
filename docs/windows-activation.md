# Windows installation with a one-time five-digit code

Windows setup now asks for a five-digit activation code before installing application files. The activation server atomically assigns the code to the first Windows computer to redeem it. A second computer receives an “already used on another computer” error. Setup retries and reinstalling the app on the original Windows installation are allowed, including after a lost response. Normal launches use the saved signed license without an internet check or another code prompt.

The service and installer source are implemented. **A production activation host/domain, the existing private license-signing key, and a Windows installer build are still required before distributing a customer installer.** No production endpoint or working customer code is bundled with this repository. The macOS app and Android/iOS licensing flows keep their existing behavior.

## How codes are issued

### Engineer Square website administration

The `ES-website` repository now includes a real admin login at `https://www.engineersquare.in/admin/login` and a code-management page at `/admin/activations`. After backend and Vercel configuration, an admin can generate a code, copy it once, download its matching installer configuration, review status, and revoke further activation. Customers activate through `https://www.engineersquare.in/api/hisabpro/activate`. The `www` address is required because the apex domain redirects and Windows setup does not follow redirects.

Website-issued manifests include `activationPath: "/api/hisabpro/activate"`; legacy/direct-backend manifests default to `/v1/activate`. The updated Windows app/helper and packaging script support both. Build the matching customer installer with the downloaded manifest; an unrelated older installer cannot use the new reference.

The website remains on Vercel. Run this C# service and its durable ledger on a persistent backend, such as `activation.engineersquare.in`, and connect it through the website's server-only API routes. Enable admin management with `HISABPRO_ACTIVATION_GATEWAY_TOKEN` (the same random secret on both servers) and `HISABPRO_ACTIVATION_PUBLIC_ORIGIN=https://www.engineersquare.in`. On the backend, run `dotnet HisabPro.Activation.dll create-admin YOUR-ADMIN-EMAIL` and privately enter a password of at least 14 characters. There are no default credentials. Password reset uses the same command and invalidates existing sessions.

The website variables are `HISABPRO_SITE_ORIGIN=https://www.engineersquare.in`, `HISABPRO_ACTIVATION_SERVICE_URL=https://activation.engineersquare.in`, and `HISABPRO_ACTIVATION_GATEWAY_TOKEN`. Full step-by-step instructions are in `ES-website/docs/hisabpro-activation.md` in the sibling website repository. The source changes do not deploy either service automatically.

### Operator CLI

Each customer gets a separate public installer manifest containing an unpredictable activation reference and the HTTPS server origin. The five-digit code is sent separately and is never embedded in the installer. The reference keeps guessing scoped to one customer's entitlement. The ledger never allocates an existing number again, including expired, revoked or redeemed numbers. Five-digit numbers from 10000 through 99999 allow 90,000 lifetime issuances per ledger; do not delete or reset the ledger to recycle codes.

Codes expire after seven days by default (operator-configurable from 1 to 30 days). License expiry is set separately when issuing the code. Five failed guesses block that reference for 15 minutes; 20 failed guesses disable it until support issues a new reference/code. The API also limits total redemption traffic to 30 requests per minute. Both the redeemed-device record and guessing counters survive service restarts. Admin HTTP endpoints require a server gateway secret; management additionally requires a valid admin session. Unauthenticated visitors cannot issue codes.

## Prepare the activation host

Use a persistent Linux/Windows server with a real HTTPS domain. Keep one durable activation database on local storage; all instances must share that same SQLite file. Do not deploy independent replicas with separate ledgers. The provided Compose configuration runs one service and Caddy for HTTPS. Ports 80 and 443 must reach the host and the domain's DNS must point to it. The activation API is not exposed directly outside the container network.

1. Locate the **existing HisabPro license private key** whose public key is embedded in `LicenseService`. Never ship it to a customer, commit it, or replace it with a new key without updating the verifier and planning license compatibility. The server checks the key at startup and refuses to consume codes if it cannot issue licenses trusted by this app.
2. Build a portable service package:

   ```sh
   dotnet publish src/HisabPro.Activation -c Release --self-contained false -o artifacts/activation/latest
   ```

3. On the host, create private directories for persistent data and secrets. Generate a separate 32-byte code-hashing key once:

   ```sh
   dotnet HisabPro.Activation.dll create-code-key /secure/hisabpro/code-key.bin
   ```

4. Supply these environment variables to the service and to operator commands:

   ```sh
   export HISABPRO_ACTIVATION_DATABASE=/persistent/hisabpro/activation.db
   export HISABPRO_ACTIVATION_CODE_KEY_FILE=/secure/hisabpro/code-key.bin
   export HISABPRO_ACTIVATION_SIGNING_KEY_FILE=/secure/hisabpro/license-private.pem
   ```

5. Run `dotnet HisabPro.Activation.dll --urls http://127.0.0.1:5189` behind your HTTPS reverse proxy, or use the supplied container deployment:

   ```sh
   export HISABPRO_ACTIVATION_DATA_DIR=/persistent/hisabpro
   export HISABPRO_ACTIVATION_SECRETS_DIR=/secure/hisabpro
   export HISABPRO_ACTIVATION_DOMAIN=your-actual-activation-domain
   docker compose -f deploy/activation/compose.yaml up --build -d
   ```

   For the container, the mounted secrets directory must contain `code-key.bin` and `license-private.pem`. Its data directory and secret files must be accessible to the .NET container's non-root user (UID 1654). Grant that service account access without making the private key world-readable. Generate the code key using the published service before starting Compose, or run its `create-code-key` command in a container with a writable secret mount. The host needs .NET 10 only when running the published service directly.

6. Verify `https://YOUR-ACTUAL-DOMAIN/health` returns `{"status":"ready"}`. Keep backups of the database **including live SQLite WAL consistency**, the code key, and the signing key. Stop the service for a filesystem database backup or use SQLite's online backup API. Restoring a stale database can resurrect previously unused codes, so reconcile all later issuances/redemptions before returning a restored ledger to service. Do not log request bodies, activation codes, signed licenses or keys at the reverse proxy.

The SQLite ledger holds keyed HMAC hashes of codes, customer names, license expiry, a one-way device identifier, and signed license receipts. Operators may need access to customer/activation records, so restrict access and backups accordingly. Keep the code-hashing key unchanged for the lifetime of this ledger; it also enforces that a number is never reissued.

## Issue an installer and code for a customer

On the activation host, with the three environment variables above configured:

```sh
dotnet HisabPro.Activation.dll issue "Sample Shop" 2027-11-28 https://YOUR-ACTUAL-DOMAIN /operator-output/sample-shop.activation.json
```

This creates the public manifest and prints the five-digit code once to the operator's terminal. Do not capture that output in shared job logs. The license is valid through the end of the supplied UTC date. Transfer only the manifest to the Windows build computer; keep the code separate from the manifest and installer.

On Windows, install the .NET 10 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php), then run from this repository:

```powershell
.\scripts\package-windows.ps1 -ActivationManifest C:\operator\sample-shop.activation.json
```

The script publishes self-contained Windows x64 application/helper binaries and builds:

```text
artifacts/windows/ACTIVATION-REFERENCE/HisabPro-Setup-ACTIVATION-REFERENCE.exe
```

Send that customer-specific setup executable to the customer and supply its five-digit code separately. The installer runs without administrator privileges and installs per Windows user. It saves activation in the same HisabPro application-data directory used by the app, so launching after setup does not ask again. The helper receives the code through a short-lived temporary file, not process arguments or setup logs. Uninstalling does not delete business data, account settings or activation. If app files are copied without using setup, first launch also requires activation before syncing or opening business data.

The installer source uses Inno Setup's [temporary extraction](https://jrsoftware.org/ishelp/topic_isxfunc_extracttemporaryfiles.htm) and [setup event](https://jrsoftware.org/ishelp/topic_scriptevents.htm) mechanisms. The server's request limiter uses [ASP.NET Core rate limiting](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0). Windows setup itself must be compiled and exercised on Windows; a macOS .NET build does not verify wizard behavior or native Windows installation.

## Support and limits

- Reusing the code on another device is rejected, even if both requests arrive at the same time. Correct-code retries on the original Windows installation can recover a saved license after an interrupted response or a new OS user profile.
- Device binding uses a SHA-256 digest of Windows `MachineGuid`; the raw identifier is not sent to the server. Reinstalling Windows can change that identity and require a new code. Cloned Windows installations, deliberately modified machine identifiers, or patched binaries cannot be fully controlled by offline desktop licensing. This is activation enforcement for ordinary installations, not tamper-proof DRM.
- Copying the license and user settings to a normally configured second Windows computer fails local device verification. The signature also prevents replacing the bound identifier or expiry in the license file.
- Existing offline signed licenses remain compatible. A separately licensed desktop can still supply its license to paired Android/iOS devices; packaged Windows clients must complete Windows activation before reaching pairing.
- To disable further redemption/recovery for a reference: `dotnet HisabPro.Activation.dll revoke ACTIVATION-REFERENCE`. An already saved offline license continues to work until its signed expiry. Renewals, transfers and support recovery require support-issued signed files or a new installer/code as appropriate.
- A canceled install or a disconnected client may already have claimed its code. Retry on that same computer; never erase its claim to let a second computer reuse the number.

Before customer release, verify on two Windows computers or VMs: activate A, reopen A while offline, retry setup on A, copy A's app/settings to B and confirm rejection, and attempt to use A's installer/code on B. Also test bad codes, no internet, a dropped response, expired codes, and a reinstall that preserves application data. Code signing the setup executable should be added using your Windows signing certificate when preparing a public release.
