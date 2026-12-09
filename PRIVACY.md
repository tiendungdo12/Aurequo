# Privacy Policy for Aurequo

Last updated: December 9, 2026

Aurequo is a local-first Windows desktop utility developed by Junn (`tiendungdo12`) for managing Model Context Protocol (MCP) server configurations and `SKILL.md` Agent Skills on your device.

## 1. Data Processed Locally on Your Device
- **Application Settings & Cache:** Preferences (theme, backdrop, language, seasonal theme, workspace folder list) and MCP stash backups (`.aurequo.bak`, `mcp-stash.json`) are stored locally under `%LOCALAPPDATA%\Aurequo`.
- **AI Agent Configurations:** When you view, toggle, edit, import, or sync MCP servers or Agent Skills, Aurequo reads and writes configuration files only in the local directories and project workspace folders you select.
- **Credentials & Tokens:** Optional GitHub Personal Access Tokens and GitLab tokens are stored exclusively in the Windows Credential Manager on your device. Aurequo never writes tokens to plaintext configuration files or transmits them to any third party other than the configured GitHub or GitLab API endpoint you request.

## 2. Network Requests (User-Initiated Only)
Aurequo collects **no telemetry, analytics, crash reporting, or advertising identifiers**. Network connections occur only for local management features you invoke:
- Checking npm (`registry.npmjs.org`) and PyPI (`pypi.org`) or remote skill repositories (`github.com` / configured GitLab hosts) for package updates or skill imports.
- Probing configured local or remote MCP HTTP/SSE endpoints when you click **Test** or run health diagnostics.

## 3. Data Sharing
Aurequo does not sell, rent, share, or transmit your personal data, workspace paths, secrets, or usage activity to the developer or any third parties.

## 4. Contact
For privacy questions or support, please open an issue at:
https://github.com/tiendungdo12/Aurequo/issues
