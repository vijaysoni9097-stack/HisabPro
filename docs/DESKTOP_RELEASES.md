# Build Windows and Mac together

Every HisabERP desktop release now builds **Windows x64** and **macOS arm64 (Apple silicon)** from the same Git commit. Each runs the desktop, licensing, sync and room-visualizer tests on its native runner. Windows also installs, starts and uninstalls the actual setup executable. Mac packaging checks the app signature and architecture. The Mac signature is ad hoc; these builds are not notarized or signed by a verified Windows publisher.

## Normal command

Commit and push the intended build inputs to this repository, then run:

```sh
node scripts/build-release.mjs
```

Use Node 20 or later and the existing authenticated Git access for `vijaysoni9097-stack/HisabPro`. The command reuses a running/successful build for the current source commit, or starts one when needed. It waits for both native builds, downloads the verified complete pair, checks hashes and sizes, installs it locally, and removes older generated output. No new account, production signing key, customer database, website token or paid AI key is needed by this workflow. Runner availability and GitHub Actions quota still depend on the repository's existing GitHub plan; the script does not buy minutes or change billing.

Options:

```sh
node scripts/build-release.mjs --rebuild
node scripts/build-release.mjs --ref main
node scripts/build-release.mjs --run-id RUN_NUMBER
node scripts/build-release.mjs --no-clean
```

`--run-id` is the numeric GitHub Actions run ID from its URL, not a release version. The run must be for the current commit and the trusted desktop workflow. Uncommitted build inputs and an unpushed source commit are rejected, so an older build cannot silently replace the requested one.

## Where to find the files

The only retained local desktop release is:

```text
artifacts/releases/latest/
  HisabERP-Setup-x64.exe
  HisabERP-<version>-mac-arm64.zip
  HisabERP.app/                 # extracted and verified when collected on Mac
  release-manifest.json
  SHA256SUMS
```

Send the `.exe` to Windows users and the Mac ZIP to Apple-silicon Mac users. The manifest records the exact version, source commit, runtime, size and SHA-256 for each package. The free AI model remains a separate first-use download/cache and is not duplicated into each installer.

If one platform fails, the complete pair is not promoted and the previous working local release is preserved. Check the workflow URL printed by the command, fix the source, push, then run the command again.

## Automatic triggers

`.github/workflows/desktop-builds.yml` runs on pushes to `main`, pull requests, version tags such as `v1.0.4`, and manual dispatch. A version tag must match `src/HisabPro.Desktop/HisabPro.Desktop.csproj`. The packaging scripts derive the Mac display version and Windows installer version from that project. Edit the project version deliberately for each new released version.

The workflow uses native `windows-2025` and `macos-15` arm64 runners. Both jobs must pass before the complete artifact `HisabERP-desktop-release` is uploaded. After that verified pair exists, a successful main-branch build deletes older complete and intermediate HisabERP artifacts from this workflow across branches. It retains the new complete pair and leaves published customer download files untouched. The complete artifact has seven-day retention; native intermediate artifacts expire sooner. Collect the release locally while it is available, or use `--rebuild` later.

## Cleanup

The normal command cleans automatically after verifying the new pair. To preview or repeat cleanup:

```sh
python3 scripts/desktop_release.py clean
python3 scripts/desktop_release.py clean --apply
```

On Windows use `python` in place of `python3`. Cleanup requires a valid complete release first. It removes superseded local Windows/Mac packaging directories, old release directories, UI preview/smoke/archive folders and generated project `bin`/`obj` directories. Running apps, symlinks and directories containing protected database/key files are skipped and reported. Activation service data, Android APK/signing files, source files, user backups and the installed room-AI model cache are preserved. Do not use a broad `git clean` as a substitute.

The platform scripts (`package-macos.sh`, `package-windows.ps1`) still support native debugging and stage fresh output before replacing their previous platform output. Those individual outputs are not a completed paired release. The older optional customer-specific Windows activation manifest remains a legacy path; normal releases use the universal installer.

## Verification

```sh
python3 -m unittest discover -s tests/release -v
dotnet test tests/HisabPro.Core.Tests/HisabPro.Core.Tests.csproj
```

The Python tests cover incomplete or mixed-source pairs, changed checksums, version mismatch, rollback on promotion failure, archive path validation and cleanup protection for activation/signing/customer data.
