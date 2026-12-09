# Security & Code Signing Policy

## Supported Versions

Only the latest release on the `main` branch (`v1.0.x`+) receives security updates and fixes.

## Reporting a Vulnerability

If you discover a security vulnerability in Aurequo (such as unsafe credential handling, path traversal, or malicious command execution in MCP/Skill config adapters), please open a private security advisory on GitHub or report it via [GitHub Issues](https://github.com/tiendungdo12/Aurequo/issues) (without posting sensitive tokens or private keys).

## Code Signing Policy (SignPath Foundation)

Free code signing provided by SignPath.io, certificate by SignPath Foundation.

### Scope & Provenance
- Standalone GitHub Releases (`*-setup.exe` and binaries inside `*-portable.zip`) are built exclusively on GitHub-hosted runners via `.github/workflows/release.yml` from verified tags/commits on [`tiendungdo12/Aurequo`](https://github.com/tiendungdo12/Aurequo).
- Locally built developer binaries are never submitted to SignPath for signing.
- **Microsoft Store separation:** Packaged `.msix` submissions (`Junn.Aurequo`) are built separately via `scripts/Build-StoreMsix.ps1` and signed directly by Microsoft Store certification infrastructure. GitHub Releases ship strictly unpackaged standalone builds (`WindowsPackageType=None`) to avoid package identity collisions.

### Project Roles
- **Authors:** Repository committers contributing via GitHub (`tiendungdo12`).
- **Reviewers & Approvers:** Repository maintainer (`tiendungdo12`) reviewing pull requests and authorizing release tags / SignPath signing policies.

### Privacy
Aurequo collects zero telemetry or user analytics. Details on local configuration storage, optional Windows Credential Manager tokens, and outbound update checks are documented in [PRIVACY.md](PRIVACY.md).
