# Aurequo

A Windows 11 desktop app for managing MCP servers and Agent Skills (`SKILL.md`) across your AI coding tools in one place.

[![Homepage](https://img.shields.io/badge/Homepage-tiendungdo12.github.io%2FAurequo-2563EB?style=flat-square)](https://tiendungdo12.github.io/Aurequo/)
[![Microsoft Store](https://img.shields.io/badge/Microsoft%20Store-Install-0078D4?style=flat-square&logo=microsoft)](https://apps.microsoft.com/detail/9P7GJMTMDXZ3)
[![.NET 11](https://img.shields.io/badge/.NET-11.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat-square)](LICENSE)

If you use multiple AI coding tools on Windows (Antigravity, OpenAI Codex, Claude Code, Copilot, VS Code, Grok Build), each one keeps its own MCP config (`mcp_config.json`, `config.toml`, `mcp.json`, `.claude.json`) and its own `skills` folder. Aurequo reads and writes those files directly so you do not have to edit JSON and TOML by hand or copy skill folders around.

It is built in C# on WinUI 3 using `Microsoft.UI.Reactor` (no XAML files, no WebView) and compiled with Native AOT for `x64` releases. Everything runs locally on your machine with no telemetry or background tracking.

---

## Demo & Screenshots

<a href="https://tiendungdo12.github.io/Aurequo/#demo">
  <img src="assets/demo-poster.png" alt="Watch the Aurequo 1080p demo on the homepage" />
</a>

*Click the preview above to watch the 1080p 60fps walkthrough on the [Aurequo homepage](https://tiendungdo12.github.io/Aurequo/#demo).*

| MCP Servers | Agent Skills |
| --- | --- |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/mcp-dark.png" /><source media="(prefers-color-scheme: light)" srcset="assets/screenshots/mcp-light.png" /><img src="assets/screenshots/mcp-dark.png" alt="MCP Servers" /></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/skills-dark.png" /><source media="(prefers-color-scheme: light)" srcset="assets/screenshots/skills-light.png" /><img src="assets/screenshots/skills-dark.png" alt="Agent Skills" /></picture> |

| System Tray Quick Switcher | Appearance & Settings |
| --- | --- |
| <picture><source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/tray-dark.png" /><source media="(prefers-color-scheme: light)" srcset="assets/screenshots/tray-light.png" /><img src="assets/screenshots/tray-dark.png" alt="System Tray Quick Switcher" /></picture> | <picture><source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/settings-dark.png" /><source media="(prefers-color-scheme: light)" srcset="assets/screenshots/settings-light.png" /><img src="assets/screenshots/settings-dark.png" alt="Appearance & Settings" /></picture> |

---

## What it does

### MCP Servers
- **Finds existing configs automatically:** Scans global user configs, added workspace folders, and read-only built-in/plugin entries.
- **Preserves your config files:** Edits JSON and TOML without stripping comments or unrelated settings, and writes a `.aurequo.bak` backup first.
- **Syncs across tools:** Copy a server definition to another agent (translating JSON fields to Codex `config.toml` and back) or open the underlying config file directly.
- **Safe toggle & stash:** Disables servers cleanly using native `enabled = false` in TOML or a local `mcp-stash.json` for JSON hosts that do not have an enable flag.
- **Endpoint probes & package checks:** Test Stdio/HTTP/SSE servers, check npm or PyPI for newer package versions, and reveal/hide sensitive env vars or headers per server.

### Agent Skills (`SKILL.md`)
- **Cross-tool overview:** Lists installed skills with their source repo, status, and which agents currently have them.
- **Built-in viewer:** Read formatted Markdown, switch to raw `SKILL.md` text, or inspect the files inside a skill folder.
- **Install from GitHub or GitLab:** Paste a repo URL or tree subpath to browse available skills and install them to global or project folders. Optional tokens can be saved in Windows Credential Manager.
- **Update tracking:** Checks upstream commits/hashes for tracked skills and lets you update per tool or keep a local copy if the upstream repo goes away.

### System Tray & Customization
- **Tray widget:** Quick-toggle MCP servers, apply pending skill updates, or rescan configs from the Windows notification area.
- **Windows 11 UI:** Light/Dark/System themes, system or custom accent color, Mica/Mica Alt/Acrylic/Glass backdrops, and instant English / Vietnamese switching without restarting.
- **Optional holiday themes:** Christmas, New Year (1/1), and Lunar New Year (Tet) accents that can be turned off or left on Auto.

---

## Supported Tools & Config Paths

| Tool | MCP Config | Skills Folder |
| --- | --- | --- |
| **Antigravity** | `%USERPROFILE%\.gemini\antigravity\mcp_config.json` | `%USERPROFILE%\.gemini\config\skills` |
| **OpenAI Codex** | `%USERPROFILE%\.codex\config.toml` | `%USERPROFILE%\.codex\skills` |
| **GitHub Copilot** | `%USERPROFILE%\.copilot\mcp-config.json` | `%USERPROFILE%\.copilot\skills` |
| **Claude Code** | `%USERPROFILE%\.claude.json` | `%USERPROFILE%\.claude\skills` |
| **VS Code** | `%APPDATA%\Code\User\mcp.json` | `.github/skills` *(workspace)* |
| **Grok Build** *(incl. Cursor paths)* | `%USERPROFILE%\.cursor\mcp.json` | `%USERPROFILE%\.cursor\skills` |
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` | - |
| **Universal (`.agents`)** | - | `%USERPROFILE%\.agents\skills` |
| **Workspace folders** | `.mcp.json`, `.vscode/mcp.json`, `.cursor/mcp.json` | `.agents/skills`, `.github/skills`, `.grok/skills`, `.cursor/skills`, `.codex/skills`, `.claude/skills` |

---

## Install

You can get the signed Windows 11 (x64) build directly from the Microsoft Store:

<a href="https://apps.microsoft.com/detail/9P7GJMTMDXZ3">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="180" alt="Get it from Microsoft" />
</a>

- [Download on Microsoft Store](https://apps.microsoft.com/detail/9P7GJMTMDXZ3)
- [Homepage & Overview](https://tiendungdo12.github.io/Aurequo/)
- [Documentation](https://tiendungdo12.github.io/Aurequo/docs.html)
- [Release Notes](https://tiendungdo12.github.io/Aurequo/releases.html)

---

## Building from Source

Runs on **Windows 11 x64** (`10.0.22000.0`+) and builds with the Windows SDK `10.0.22621.0` and **.NET 11 SDK** (`global.json` targets `11.0.101`).

```powershell
git clone https://github.com/tiendungdo12/Aurequo.git
cd Aurequo

dotnet build Aurequo.sln -c Release -p:Platform=x64
.\run.cmd
```

For Debug builds:

```powershell
dotnet build src\Aurequo.App\Aurequo.App.csproj -c Debug -p:Platform=x64 -m:1
```

### CLI Flags

`Aurequo.App.exe` (or `aurequo.cmd`) supports single-instance commands:

- `--route <mcp|skills|settings>` - Open or switch directly to a page
- `--rescan` - Trigger a rescan on the running instance
- `--minimized` - Start minimized in the System Tray
- `--status` - Print active PID and working set memory
- `--kill` - Stop any running `Aurequo.App` instance
- `--help` - Show available flags

### Helper Scripts (`scripts/`)

- `scripts\Build-Release.ps1` - Builds `Aurequo.sln` (`Release|x64`) cleanly.
- `scripts\Build-StoreMsix.ps1` - Publishes the Native AOT x64 build and packages the Store MSIX.
- `scripts\Test-AurequoUi.ps1` - Builds and runs the WinUI 3 UI test suite.
- `scripts\Measure-AurequoPerf.ps1` - Measures startup, memory, and scan latency.
- `scripts\Update-Dependencies.ps1` - Checks and updates project NuGet packages and shared .NET templates.

---

## Tests

```powershell
# Unit & localization tests
dotnet test tests\Aurequo.Core.Tests\Aurequo.Core.Tests.csproj -c Release -p:Platform=x64

# WinUI 3 UI test suite
powershell -ExecutionPolicy Bypass -File scripts\Test-AurequoUi.ps1
```

---

## Project Layout

- `src/Aurequo.Core` - Config discovery, JSON/TOML adapters, update/health checks, safety guards, Credential Manager wrapper, EN/VI localization.
- `src/Aurequo.App` - Pure C# `Microsoft.UI.Reactor` UI, backdrop/theme handling, System Tray controller, toast notifications.
- `tests/Aurequo.Core.Tests` - Unit, adapter, security, and localization tests.
- `tests/Aurequo.App.Tests` - In-process WinUI UI & layout tests.

---

## Privacy & Feedback

Aurequo runs offline except when you test remote endpoints, check GitHub/npm/PyPI for updates, or import a skill from GitHub/GitLab. See [SECURITY.md](SECURITY.md) and [PRIVACY.md](PRIVACY.md) for details.

Bug reports and suggestions are welcome on [GitHub Issues](https://github.com/tiendungdo12/Aurequo/issues). Licensed under [MIT](LICENSE).
