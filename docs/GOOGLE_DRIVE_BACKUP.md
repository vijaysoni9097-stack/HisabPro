# Google Drive daily backups — HisabERP, Karivo and Preclinic

## What the owner gets

Connect a personal or business Google account once in the application's backup settings. Each application writes to a separate folder in **that account's Google Drive**:

| Application | Owner screen | Drive folder | Recovery file |
| --- | --- | --- | --- |
| HisabERP | Backup settings → Your Google Drive | HisabERP Backups | `.db`, compatible with Restore & import |
| Karivo | Backups & recovery → Google Drive | Karivo Backups | encrypted `.karivo`, compatible with Restore a backup |
| Preclinic (`opd-1`) | Settings → Your Google Drive backups | Preclinic Backups | encrypted `.preclinic`, restore utility below |

The daily schedule uses the computer's calendar day for HisabERP/Karivo, and the clinic's configured time zone for Preclinic. The first connected backup is due immediately. Failed uploads retry automatically, at most once every 15 minutes. Manual backup can retry sooner.

Before uploading, the worker creates and checks a consistent database snapshot, then removes older backup days while preserving the newest available previous-day copy. After a verified upload, cleanup keeps one copy per day for the latest **two successfully backed-up days**. For normal daily use this means today and yesterday. After missed days, it means today and the most recent available earlier day; missing historical snapshots cannot be recreated. Same-day retries replace duplicate copies only after a successful upload. Cleanup only targets this app's backup set; other Drive files, other computers, other clinics and other products are not touched.

If a new upload fails, the newest existing earlier backup remains. If cleanup fails after a verified upload, the worker reports attention needed; extra files may remain until a subsequent successful cleanup. Disconnecting stops uploads and keeps existing Drive files. Reconnecting retains the installation/clinic backup set and reuses its existing folder when available. Queries include only files owned by the currently connected Google account, so reconnecting a different account does not delete the previous account's history.

After **seven full days without a verified upload**, an in-app reminder asks the owner to connect to the internet and check/reconnect Drive. Work remains available offline. Successful backup resets the reminder. First-time setup uses the connection date until the first verified upload.

HisabERP/Karivo must be running on an awake, internet-connected computer. They catch up when reopened. HisabERP backs up only on the business host, not paired client devices. Preclinic runs its schedule in the API server, even when the browser is closed; the server and its internet connection must be running. Its admin browser also retains the last known backup timestamp for an offline reminder. Existing local backups remain separate.

## One-time developer setup in Google Cloud

Customers do **not** create Cloud projects, enter API keys, or share Google passwords. The application's developer performs these steps once; customers only choose their own Google account on Google's sign-in page.

1. Open [Google Cloud Console](https://console.cloud.google.com/), create/select an Engineer Square project, and enable **Google Drive API** under APIs & Services → Library.
2. Open **Google Auth Platform** and configure branding, support email and audience. Use an External audience for customers outside your organisation. Add the developer's account under Test users for the first test.
3. Under Data Access, add only `https://www.googleapis.com/auth/drive.file`. This limits access to files created/opened by the app; full Drive access is unnecessary. [Google's scope reference](https://developers.google.com/workspace/drive/api/guides/api-specific-auth).
4. Under Clients, create two **Desktop app** OAuth clients, one named HisabERP and one named Karivo. Download each JSON configuration. Native desktop sign-in uses the system browser, loopback redirect and PKCE; do not create Web clients for these two apps. [Desktop flow](https://developers.google.com/identity/protocols/oauth2/native-app).
5. Create a separate **Web application** OAuth client for Preclinic. Register its exact API callback URI as explained below. Keep that client's secret on the backend.
6. Test with the listed test account. Before distributing to customers, switch the consent app's publishing status to **In production**, complete any Google-required verification/branding/domain steps, and reconnect the apps to obtain new production grants. External apps left in Testing get Drive refresh tokens that expire after seven days; that is independent of this feature's seven-day backup reminder. [Google's token expiration rules](https://developers.google.com/identity/protocols/oauth2#expiration).

No service account or developer-owned shared Drive is used. Storage and access belong to each connecting owner. Live OAuth acceptance/upload must be checked with an actual Google test account after credentials are configured; synthetic tests do not replace that step.

## Configure HisabERP

For a local developer test, put the downloaded **HisabERP Desktop app** JSON at:

```
<HisabERP application data directory>/google-drive-backup/google-drive-client.json
```

On this Mac the application data directory remains `~/Library/Application Support/HisabPro` for existing installs; HisabERP keeps using this folder so existing businesses and settings remain available. The JSON must contain Google's `installed.client_id` and `installed.client_secret` properties.

For an installer build, place the downloaded file at `config/hisabpro-google-drive-client.json` before publishing. The desktop project copies it into the app as `google-drive-client.json`. The real file is ignored by Git; `config/hisabpro-google-drive-client.json.example` documents its shape. In GitHub Actions, configure repository secret **HISABPRO_GOOGLE_DRIVE_CLIENT_JSON** with the downloaded JSON. The workflow materialises it during the native build. Do not put a Web OAuth secret or refresh token into a desktop build.

Rebuild both Windows and Mac from the same source using `node scripts/build-release.mjs`. Open Backup settings → Connect Google Drive, choose your own account, grant access and wait for the first verified backup. HisabERP uses the existing `.db` backup format; account credentials, licence files and machine secrets are not included in that database snapshot. Download a file from HisabERP Backups and restore it using Restore & import.

## Configure Karivo

For a local developer test, put the downloaded **Karivo Desktop app** JSON at:

```
<Karivo application data directory>/google-drive/google-drive-client.json
```

For native installer builds, configure repository secrets **KARIVO_GOOGLE_CLIENT_ID** and **KARIVO_GOOGLE_CLIENT_SECRET** from the downloaded JSON's `installed` object. The native build embeds these desktop client identifiers; native OAuth clients are public clients. No customer's refresh token is embedded. The verified desktop workflow supplies these values when present.

Open Backups & recovery → Google Drive, enter a new recovery passphrase of at least 12 characters, then connect your Google account. Keep this passphrase: a backup downloaded from Drive can be restored through the existing `.karivo` restore screen on another computer. The passphrase and refresh token are protected in the source computer's private app data, separately from the business database. Windows also protects the local encryption key with DPAPI; macOS uses private files without opening the login Keychain.

## Configure Preclinic (`opd-1`)

1. Install backend dependencies with `backend/.venv/bin/python -m pip install -r backend/requirements.lock.txt`.
2. Set these backend environment variables using your hosting provider's secret settings or ignored `backend/.env`:

```dotenv
GOOGLE_DRIVE_CLIENT_ID=YOUR_PRECLINIC_WEB_CLIENT_ID
GOOGLE_DRIVE_CLIENT_SECRET=YOUR_PRECLINIC_WEB_CLIENT_SECRET
GOOGLE_DRIVE_REDIRECT_URI=https://YOUR_API_HOST/api/v1/backups/drive/callback
GOOGLE_DRIVE_TOKEN_KEY=YOUR_GENERATED_FERNET_KEY
```

Generate the token key once in your own terminal:

```sh
backend/.venv/bin/python -c 'from cryptography.fernet import Fernet; print(Fernet.generate_key().decode())'
```

Keep this key in backend secrets and preserve it across deployments. It encrypts OAuth refresh tokens and the backup recovery passphrase at rest; replacing it prevents existing grants from being read. The environment variables are never sent to the frontend.

3. Register `GOOGLE_DRIVE_REDIRECT_URI` exactly in the Preclinic Web OAuth client's authorised redirect URIs. For local development use `http://localhost:8001/api/v1/backups/drive/callback`. For hosting use HTTPS on the actual FastAPI API host, not a static frontend URL or the Engineer Square marketing website unless it proxies this API.
4. Run `python -m app.init_db` from `backend` to create the new `drive_backups` table in the existing dedicated OPD schema. It adds the new table; it does not replace clinic records. Normal API startup also creates missing tables. Restart/redeploy the API and frontend. Use a persistent, running server for scheduling; a static website or sleeping server cannot run a daily worker while asleep.
5. Sign in as that clinic's admin/superadmin → Settings → Your Google Drive backups. Enter and safely retain a recovery passphrase, select Connect Google Drive, then follow Continue to Google. Each clinic has its own grant; receptionists and other clinics cannot access these controls.
6. Return to Settings → Back up now. Status shows the last verified upload. Patient records and document contents are included; sessions, OAuth credentials, other clinics and backend secrets are excluded.

### Restore a Preclinic Drive backup

Download the desired `.preclinic` file from the owner's Drive. Configure `DATABASE_URL`/`DATABASE_SCHEMA` for a **new empty OPD database/schema** and install this application version. From `backend` run:

```sh
python -m app.drive_restore /path/to/Preclinic-YYYY-MM-DD.preclinic --confirm-empty-database
```

The recovery passphrase is prompted privately. The utility verifies/decrypts the archive and restores the clinic, users, patient documents and relationships in one transaction. It refuses to overwrite any existing records. Start Preclinic and sign in using the restored clinic's administrator account. Old sessions and Drive credentials are not restored; connect Drive again separately. Keep the original database and its backups until recovery has been checked.

## Live test and publishing status — 9 December 2026

All three actual implementations passed real OAuth, token refresh, synthetic backup upload/download and recovery checks. HisabERP's downloaded SQLite database passed integrity checks; Karivo restored its encrypted backup into an empty workspace; Preclinic restored its encrypted backup and synthetic document into an empty database. No customer records were used.

The Engineer Square consent app is **External / In production**. The approved backup privacy disclosures are live at [engineersquare.in/privacy](https://engineersquare.in/privacy). Google confirms that scope verification is not required for the configured non-sensitive `drive.file` scope. Separate branding verification remains pending; production publishing does not mean Google has verified the branding.

See [GOOGLE_DRIVE_LIVE_TESTS.md](GOOGLE_DRIVE_LIVE_TESTS.md) for evidence and rollout limits. Existing pre-configuration installer pairs and hosted Preclinic have not been replaced by the live tests; configure the build/backend credentials as documented before customer rollout.

## Verify before customer rollout

1. Connect each app with a Google test account; check the folder belongs to that account, not the developer.
2. Create a manual backup; verify the shown timestamp and download/restore it into a separate test workspace/database.
3. Test with existing backups from two earlier dates: only the older eligible copy is removed before upload; the newest earlier copy survives an interrupted upload.
4. Retry twice on the same day; after success keep one current-day copy and the newest earlier day.
5. Test with internet disconnected; work continues and no false successful-backup timestamp is saved. After seven elapsed days since success/connection, the reminder appears. Reconnect and verify it clears after a checked upload.
6. Disconnect: existing Drive files remain. Check another clinic, product and computer's backups are unaffected.

Uploads use Google's [resumable upload protocol](https://developers.google.com/workspace/drive/api/guides/manage-uploads) and verify the returned byte count and checksum before recording success. Automated tests use synthetic data and fake Google responses. They do not authorise or upload a customer's records.
