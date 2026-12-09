# Google Drive live connection checks

Test date: 9 December 2026. Google Cloud project: `engineer-square-517204` (Engineer Square). Consent app: **Engineer Square Backups**. The Drive API is enabled; the only configured scope is `https://www.googleapis.com/auth/drive.file`.

## Results

All three applications passed real Google OAuth, refresh-token exchange and a real upload/download test using the developer's approved test account. Only isolated synthetic fixtures were used. No customer database or patient records were uploaded.

| Application | Actual implementation exercised | Verified recovery |
| --- | --- | --- |
| HisabPro | Infrastructure OAuth, SQLite snapshot and Drive worker | Downloaded bytes match; SQLite integrity and synthetic marker checked |
| Karivo | Rust Drive service and encrypted backup export | Downloaded bytes match; actual restore into an empty test workspace; synthetic shop/login checked |
| Preclinic (`opd-1`) | FastAPI admin connect/callback and backup endpoints | Encrypted download decrypted; actual restore into an empty database; synthetic clinic and document bytes checked |

The test folders are named **Engineer Square QA - HisabPro (synthetic test)**, **Engineer Square QA - Karivo (synthetic test)** and **Engineer Square QA - Preclinic (synthetic test)** in the approved account's Drive. Customer accounts create their own separate folders when connected.

Private test credentials, tokens and recovery passphrases are excluded from Git. Detailed machine-readable QA evidence is stored privately under `/private/tmp/es-drive-live-check/`; it is temporary, not an application configuration or a customer recovery location.

## OAuth configuration and rollout

HisabPro and Karivo use separate Desktop OAuth clients. Preclinic uses a separate Web OAuth client with the registered local callback `http://localhost:8001/api/v1/backups/drive/callback`. A hosted Preclinic API needs its own exact HTTPS callback added before hosted sign-in will work.

Google Cloud Audience was visibly confirmed as **External / In production** on 9 December 2026. The public privacy page at https://engineersquare.in/privacy was also checked live and includes the three Google Drive disclosure sections. Verification Center confirms that data-access verification is not required because no sensitive or restricted scopes are requested. Branding remains unverified; the separate Verify branding submission is awaiting user approval. Do not describe the app as Google-verified unless Google actually confirms that status.

The privacy change passed the website production build, including lint and TypeScript checks. A concurrent website update committed it as `31cf353` and published the live page. This session's additional CLI deploy attempt reported a 100 MB upload limit; it was not retried because the intended policy was already live. No installer download links were changed by this session.

These checks validate the actual source implementations. The existing HisabPro 1.0.6 and Karivo 0.8.2 Windows/Mac package pairs were built before OAuth credentials were supplied. Configure the documented GitHub build secrets and rebuild both native platforms before distributing configured installers. The live Preclinic deployment and public installer download links were not replaced by these tests.

See [GOOGLE_DRIVE_BACKUP.md](GOOGLE_DRIVE_BACKUP.md) for credential configuration, customer connection, retention, offline reminders and restore instructions.
