# Security & Code Signing Policy

## Supported Versions

Only the latest release on the `main` branch (`v1.0.x`+) receives security updates and fixes.

## Reporting a Vulnerability

If you discover a security vulnerability in Aurequo (such as unsafe credential handling, path traversal, or malicious command execution in MCP/Skill config adapters), please open a private security advisory on GitHub or report it via [GitHub Issues](https://github.com/tiendungdo12/Aurequo/issues) (without posting sensitive tokens or private keys).

## Distribution & Package Integrity

Official binary releases of Aurequo (`Junn.Aurequo`) are packaged as MSIX via `scripts/Build-StoreMsix.ps1` and distributed and signed through the **Microsoft Store**. You can also build Aurequo directly from verified source code on `main`.

### Privacy
Aurequo collects zero telemetry or user analytics. Details on local configuration storage, optional Windows Credential Manager tokens, and outbound update checks are documented in [PRIVACY.md](PRIVACY.md).
