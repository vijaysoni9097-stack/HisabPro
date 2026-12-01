# HisabPro build and cleanup rules

- Every desktop release must include **Windows x64 and macOS arm64**, built and tested on their native runners from the same committed source. Do not treat a Mac-only build or Windows portable publish as a completed release.
- Use `node scripts/build-release.mjs` after committing and pushing the build inputs. The `Desktop packages` workflow also runs on main pushes and version tags, and supports manual dispatch. Never substitute an older commit to make a build appear successful.
- Keep the latest verified pair in `artifacts/releases/latest/`. Replace it only after both native jobs, installer/bundle checks and package checksums pass. Preserve the previous working pair on any failure.
- After collecting a successful pair, run the included generated-file cleanup (the build command does this automatically). It removes older local desktop packages, previews, archives and .NET `bin`/`obj` outputs. Preserve running apps and anything containing protected data.
- Never delete business databases, backups, activation ledgers, signing keys, credentials, the installed free-AI model cache, or the current Android APK/signing key while cleaning builds. Do not use a broad `git clean` or delete user application-data folders.
- The current app repository uses GitHub account `vijaysoni9097-stack`. Keep its credentials separate from the website repository's `Vijaysoni9097` account.
- Building installers does not authorize publishing customer download URLs or deleting already-published immutable installer files. Website download automation is a separate workflow.
- Report native-build access or runner failures explicitly; do not claim both platform packages are ready until they are verified.
