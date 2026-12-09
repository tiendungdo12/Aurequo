# SignPath Foundation Setup Guide (`v3`)

The release workflow in [`.github/workflows/release.yml`](../../.github/workflows/release.yml) uses **`signpath/github-action-submit-signing-request@v3`** to sign both the portable binaries (`*-win-x64-portable.zip`) and the standalone Inno Setup installer (`*-win-x64-setup.exe`) on GitHub-hosted runners.

## 1. Prerequisites on SignPath.io & GitHub
1. Apply for a free open-source organization on **SignPath Foundation** (`https://about.signpath.io/product/open-source`) and link [`tiendungdo12/Aurequo`](https://github.com/tiendungdo12/Aurequo).
2. Install the official **SignPath GitHub App** on `tiendungdo12/Aurequo` (required by `submit-signing-request@v3`).
3. Keep branch protection / rulesets enabled on `main` as required by SignPath policy validation.
4. Make sure your SignPath project defines:
   - Signing policy slug: `release-signing` (or customize via `SIGNPATH_SIGNING_POLICY_SLUG`).
   - Two artifact configurations:
     - `portable-zip`: Zip archive configuration signing Aurequo's own PE binaries inside the archive (`Aurequo.App.exe`, `Aurequo.App.dll`, `Aurequo.Core.dll` — avoid resigning third-party already-signed runtime DLLs if restricted by policy).
     - `setup-exe`: Single-file PE Authenticode configuration signing `Aurequo-v*-win-x64-setup.exe`.

## 2. Repository Secrets & Variables
In GitHub → **Settings → Secrets and variables → Actions**:

| Kind | Name | Value |
| --- | --- | --- |
| **Secret** | `SIGNPATH_API_TOKEN` | API token from your SignPath CI user |
| **Variable** | `SIGNPATH_ENABLED` | `true` *(when unset/false, release builds still run cleanly without signing)* |
| **Variable** | `SIGNPATH_ORGANIZATION_ID` | Your SignPath Organization GUID |
| **Variable** | `SIGNPATH_PROJECT_SLUG` | `aurequo` *(optional override)* |
| **Variable** | `SIGNPATH_SIGNING_POLICY_SLUG` | `release-signing` *(optional override)* |
| **Variable** | `SIGNPATH_PORTABLE_ARTIFACT_CONFIG_SLUG` | `portable-zip` *(optional override)* |
| **Variable** | `SIGNPATH_INSTALLER_ARTIFACT_CONFIG_SLUG` | `setup-exe` *(optional override)* |

## 3. Triggering a Signed GitHub Release
1. Bump `<Version>` in `Directory.Build.props` (e.g. `1.0.1`) and push to `main`.
2. Tag and push `git tag v1.0.1 && git push origin v1.0.1` (or run **Actions → Release (SignPath + GitHub Releases) → Run workflow**).
3. The workflow validates `Aurequo.Core.Tests`, builds the portable ZIP, submits it to SignPath (`v3`), compiles Inno Setup with the signed binaries, submits the `.exe` installer to SignPath (`v3`), generates `SHA256SUMS.txt`, and publishes the GitHub Release.
