# Aurequo - MCP Servers & Agent Skills Hub

> **A local-first native Windows 11 desktop hub for managing MCP server configurations and `SKILL.md` Agent Skills across every AI coding agent and project workspace.**

[![Homepage](https://img.shields.io/badge/Homepage-tiendungdo12.github.io%2FAurequo-93000B?style=flat-square&logo=googlechrome&logoColor=white)](https://tiendungdo12.github.io/Aurequo/)
[![Microsoft Store](https://img.shields.io/badge/Microsoft%20Store-Available%20Now-0078D4?style=flat-square&logo=microsoft)](https://apps.microsoft.com/detail/9P7GJMTMDXZ3)
[![Repository](https://img.shields.io/badge/GitHub-tiendungdo12%2FAurequo-181717?style=flat-square&logo=github)](https://github.com/tiendungdo12/Aurequo)
[![Platform](https://img.shields.io/badge/Platform-Windows%2011%20(x64)-0078D4?style=flat-square&logo=windows)](https://www.microsoft.com/windows)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![UI](https://img.shields.io/badge/UI-WinUI%203%20%2B%20Microsoft.UI.Reactor-0078D4?style=flat-square)](#architecture)
[![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)](https://github.com/tiendungdo12/Aurequo/blob/main/LICENSE)

Aurequo replaces scattered JSON, TOML, and `.skills` folder edits with one cohesive native Fluent 2 workspace. Inspect active MCP bindings, translate server definitions across JSON and TOML hosts, probe remote endpoints or local commands, check upstream npm/PyPI package updates, import and sync `SKILL.md` skills, and toggle everything effortlessly from the System Tray Quick Switcher.

---

## About

| | |
| --- | --- |
| **Description** | Native Windows 11 hub for managing MCP servers and Agent Skills across AI coding agents |
| **Author** | [tiendungdo12](https://github.com/tiendungdo12) |
| **Version** | `1.0.0` |
| **Platform** | Windows 11 x64, WinUI 3, .NET 11 |
| **UI framework** | 100% C# `Microsoft.UI.Reactor` (no app-authored XAML) |
| **Languages** | English, Tiếng Việt |
| **Topics** | `mcp` `model-context-protocol` `agent-skills` `winui3` `windows` `claude-code` `codex` `cursor` `copilot` |
| **License** | [MIT](LICENSE) |

---

## Screenshots

| MCP Servers (Light / Mica) | Agent Skills & `SKILL.md` Inspector (Dark) |
| --- | --- |
| ![MCP Servers Management](assets/screenshots/mcp-servers.png) | ![Agent Skills Hub](assets/screenshots/agent-skills.png) |

| Seasonal Holiday Theme - Christmas (Dark) | System Tray Quick Switcher (Acrylic) |
| --- | --- |
| ![Seasonal Holiday Theme](assets/screenshots/settings-seasonal.png) | ![Tray Quick Switcher](assets/screenshots/tray-quick-switcher.png) |

---

## Key Features

### Unified MCP Server Management
- **Cross-Agent Discovery:** Automatically discovers configured servers across global agents, workspace configs, and read-only plugin/built-in entries.
- **Native Format Preservation:** JSON and TOML adapters preserve host comments, unrelated settings, and formatting.
- **Seamless Sync & 2-Level Menu:** Install to new agents, update existing bindings, or open editable host configuration files directly with automatic JSON ↔ TOML translation (`serverUrl` ↔ `url`, etc.).
- **Enable / Disable Stashing:** Disabling a server on JSON-based agents safely stashes its definition in local storage (`mcp-stash.json`) and restores it cleanly when re-enabled; TOML hosts toggle native `enabled = false`.
- **Health Checks & Live Update Diagnostics:** Test HTTP/SSE/Stdio endpoints, check npm & PyPI registries for newer package releases or pin floating versions, and batch-update in one click.
- **Secret Protection:** Sensitive environment variables and HTTP headers are masked by default with an explicit per-server **Reveal / Hide** toggle, plus atomic `.aurequo.bak` backups before writes.

### Agent Skills (`SKILL.md`) Hub
- **3-Column Sortable Table:** Browse installed skills with source repository/plugin info, real agent brand icons, and live search/target/status filtering.
- **Rich `SKILL.md` Inspector:** Switch between formatted Markdown Preview, selectable Raw Markdown source, and Package Files & Metadata.
- **GitHub & GitLab Link Import:** Paste any GitHub or GitLab URL (including tree subpaths), preview plugin groups, see which agents already have each skill installed, and install selected items with optional PAT storage via Windows Credential Manager.
- **Update & Missing-Source Recovery:** Provenance metadata (`.aurequo-skill.json`) detects upstream updates or removed upstream repos cleanly, letting users update, keep a local copy, or remove per target.

### System Tray Quick Switcher & Notification Center
- **Tray Widget:** Search and filter MCP servers or skill updates by agent (with brand icons), toggle MCP servers live, apply skill updates, and trigger rescan/update checks without opening the main window.
- **Shell Notification Bell:** Aggregates pending skill updates, missing sources, MCP package updates, and endpoint issues with multi-select **Mark as read / Delete** and right-click context actions.

### Native Fluent 2 Customization
- **Backdrops:** Mica, Mica Alt, Acrylic (Base), Acrylic (Thin), Clear Glass, and Solid, with inactive-lit mode.
- **Live Themes & Bilingual UI:** Instant Light / Dark / System theme and Accent color switching, plus zero-restart **English (`en-US`)** & **Tiếng Việt (`vi-VN`)** localization.
- **Seasonal Holiday Themes:** Optional **Christmas** (falling snowflakes, gliding Santa sleigh & reindeer, decorated tree), **New Year 1/1** (multi-color animated fireworks & confetti), and **Vietnamese Lunar New Year / Tết** (Bánh Chưng, Bánh Tẻ, Hoa Mai & Hoa Đào blossoms, Lì Xì envelopes) harmonized across backdrop, buttons, sidebar, cards, and tray widget.

---

## Supported AI Coding Agents & Config Targets

| Target | MCP Config Path | Skills Directory |
| --- | --- | --- |
| **Antigravity** | `%USERPROFILE%\.gemini\antigravity\mcp_config.json` | `%USERPROFILE%\.gemini\config\skills` |
| **OpenAI Codex** | `%USERPROFILE%\.codex\config.toml` | `%USERPROFILE%\.codex\skills` |
| **GitHub Copilot** | `%USERPROFILE%\.copilot\mcp-config.json` | `%USERPROFILE%\.copilot\skills` |
| **Claude Code** | `%USERPROFILE%\.claude.json` | `%USERPROFILE%\.claude\skills` |
| **VS Code** | `%APPDATA%\Code\User\mcp.json` | `.github/skills` *(workspace)* |
| **Cursor** | `%USERPROFILE%\.cursor\mcp.json` | `%USERPROFILE%\.cursor\skills` |
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` | - |
| **Universal Agents** | - | `%USERPROFILE%\.agents\skills` |
| **Workspaces** | `.mcp.json`, `.vscode/mcp.json`, `.cursor/mcp.json` | `.agents/skills`, `.github/skills`, `.cursor/skills`, `.codex/skills`, `.claude/skills` |

---

## Install (Microsoft Store)

Aurequo is available as an official signed MSIX (`Junn.Aurequo`, Product ID `9P7GJMTMDXZ3`) for **Windows 11 (x64)** with automatic Store updates and native StartupTask integration:

<a href="https://apps.microsoft.com/detail/9P7GJMTMDXZ3">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="180" alt="Get it from Microsoft" />
</a>

- **Web Store page:** [**Get Aurequo from Microsoft Store**](https://apps.microsoft.com/detail/9P7GJMTMDXZ3)
- **Windows Store deep link:** `ms-windows-store://pdp/?productid=9P7GJMTMDXZ3`
- **Homepage & Docs:** [**tiendungdo12.github.io/Aurequo**](https://tiendungdo12.github.io/Aurequo/)

---

## Prerequisites & Quick Start

### Prerequisites
- **OS:** Windows 11 x64 (`10.0.22621.0` or later)
- **SDK:** .NET 11 SDK (`global.json` pins `11.0.100` with `rollForward: latestFeature`)
- **Packages:** NuGet packages (`Microsoft.WindowsAppSDK.WinUI`, `Microsoft.UI.Reactor`, and supporting packages) are restored automatically from `nuget.org`

### Clone, Build & Run from Source

```powershell
# 1. Clone the repository
git clone https://github.com/tiendungdo12/Aurequo.git
cd Aurequo

# 2. Build Release x64 (or run powershell -ExecutionPolicy Bypass -File scripts\Build-Release.ps1)
dotnet build Aurequo.sln -c Release -p:Platform=x64

# 3. Launch Aurequo
.\run.cmd
```

For Debug development builds:

```powershell
dotnet build src\Aurequo.App\Aurequo.App.csproj -c Debug -p:Platform=x64 -m:1
```

---

## CLI Options & Automation Scripts

Aurequo exposes single-instance IPC and diagnostic command-line flags via `Aurequo.App.exe` (or `aurequo.cmd` / `run.cmd`):

| Flag | Description |
| --- | --- |
| `--route <target>` | Navigate the running window directly to `mcp`, `skills`, or `settings` |
| `--rescan` | Trigger an immediate MCP & Skills configuration rescan |
| `--minimized` | Start minimized directly to the Windows System Tray |
| `--status` | Report the running instance PID and working set memory usage |
| `--kill` | Terminate any running `Aurequo.App` instances cleanly |
| `--help` | Print available CLI options |

Included PowerShell automation scripts under `scripts/`:

- `scripts\Build-Release.ps1` - Builds `Aurequo.sln` in `Release|x64` (`-m:1`) and shuts down MSBuild build servers.
- `scripts\Build-StoreMsix.ps1` - Packages the unsigned Microsoft Store MSIX (`Junn.Aurequo`).
- `scripts\Test-AurequoUi.ps1` - Builds `Aurequo.App.Tests` in `Release|x64` and runs the WinUI 3 automated UI test suite (supports `-NoBuild` and `-Filter`).
- `scripts\Measure-AurequoPerf.ps1` - Benchmarks startup time, idle working set memory, 600-skill scan latency, and UI tests.

---

## Running Tests

Run the full Core unit test suite (including EN/VI localization parity checks) and the full WinUI 3 interactive UI test suite from PowerShell:

```powershell
# Core unit & localization tests
dotnet test tests\Aurequo.Core.Tests\Aurequo.Core.Tests.csproj -c Release -p:Platform=x64

# Full WinUI 3 automated UI test suite
powershell -ExecutionPolicy Bypass -File scripts\Test-AurequoUi.ps1
```

---

## Architecture

Aurequo is built in **100% pure C# `Microsoft.UI.Reactor`** (component-based MVU over native WinUI 3, with zero app-authored XAML or WebView containers):

- `src/Aurequo.Core` - Platform-clean MCP/Skills discovery, JSON/TOML adapters, update & health checkers, safety guards, GitHub/GitLab providers, Credential Manager wrapper, and EN/VI localization catalogs.
- `src/Aurequo.App` - Pure Reactor UI shell, themed backdrop/accent engine, GPU Composition seasonal ambient overlays, System Tray controller/quick switcher, and toast notification coordinator.
- `tests/Aurequo.Core.Tests` - Unit, security, adapter, and localization parity tests.
- `tests/Aurequo.App.Tests` - In-process WinUI/MSTest UI & E2E layout/contrast/theme tests.

---

## Privacy & Security

- **100% Local-First:** All configuration scans, edits, and backups execute locally on your machine. No telemetry or usage tracking is collected.
- **Windows Credential Manager:** Optional GitHub Personal Access Tokens and GitLab tokens are stored natively in Windows Credential Manager rather than plaintext config files.
- **Safety Guards:** Read-only built-in and plugin-managed entries cannot be accidentally overwritten or deleted by sync operations, and every host config edit preserves an `.aurequo.bak` backup.
- **Privacy & Distribution Policy:** Official signed packages are distributed via Microsoft Store. See [SECURITY.md](SECURITY.md) and [PRIVACY.md](PRIVACY.md).

---

## Contributing & Feedback

Issues, bug reports, and feature suggestions are welcome at [tiendungdo12/Aurequo Issues](https://github.com/tiendungdo12/Aurequo/issues). Explore the [Homepage](https://tiendungdo12.github.io/Aurequo/) or install via [Microsoft Store](https://apps.microsoft.com/detail/9P7GJMTMDXZ3).

## License

Released under the [MIT License](LICENSE).
