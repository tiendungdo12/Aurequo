# Aurequo - MCP Servers & Agent Skills Hub

Updated 2026-12-24 (`v1.0.2`). Aurequo is a local-first Windows 11 desktop utility for managing MCP server configurations and installed Agent Skills (`SKILL.md`) across AI coding agents and project workspaces.

## Product scope

- **MCP Servers:** Discover configured servers across supported agents and workspaces; search and filter; add, edit, test, enable/disable, sync, and remove. JSON and TOML adapters preserve each host's native format (including comments and inline `mcp_servers` tables). Built-in and plugin-managed entries remain read-only. Known package versions are displayed at startup without requiring an online check.
- **Agent Skills:** List installed skills across local, global, and workspace targets using virtualized rows. Selection opens a detail pane with rendered or raw `SKILL.md`, folder files, source/plugin metadata, and per-tool actions.
- **Add from link:** Paste a GitHub or GitLab URL (including tree subpaths), scan repository `SKILL.md` files, review plugin groups, select skills, choose an install target, and install only the selected items.
- **Updates and removed sources:** Only skills carrying `.aurequo-skill.json` provenance are checked upstream. Startup scans surface per-skill update notifications before opening Skills. Successful checks report `UpdateAvailable` or `MissingSource`; network, authorization, and rate-limit failures are surfaced as warnings rather than deletion. Users can keep a missing-source copy locally or uninstall it.
- **Settings and system tray:** Configure language (`en`/`vi`), theme, accent color, Mica/Acrylic backdrops, seasonal themes, workspace folders (with scan status and path copy), and default skill install target. Optional GitHub and GitLab tokens are stored in Windows Credential Manager. The system tray provides a native Windows 11 right-click menu with icons and a virtualized Quick Switcher popup.
- **App updates:** Microsoft Store builds receive updates through the Store and do not poll GitHub for app releases. Debug builds include an in-app developer dependencies panel backed by `scripts/Update-Dependencies.ps1`.

## Architecture

- `Aurequo.App` is native WinUI 3 (`Microsoft.WindowsAppSDK.WinUI` `2.7.2`, self-contained, WebView2 excluded) built with pure C# `Microsoft.UI.Reactor` (`0.1.0-preview.18`) components - no app-authored XAML, WebView, or Electron.
- `Components/Common` provides shared `PageHeader`, `FilterBar`, `ItemRow`, `ListDetailLayout`, `DetailPane`, and `OverflowMenu` primitives. MCP Servers, Agent Skills, and the tray Quick Switcher use virtualized `ScrollView` + `ItemsRepeater` lists with row reuse and on-demand context menus.
- Settings expanders, the color picker, and the notification panel load lazily when opened, and list/settings layouts align to pixel boundaries across display scale factors.
- `AppStore` supplies immutable shared state to pages, tray, and notifications. Scans run asynchronously so large inventories do not block the UI thread.
- `Aurequo.Core` contains MCP config discovery/sync/safety, skill scanning/import/sync, settings persistence, localization, and host providers. JSON settings use AOT-compatible source generation and Codex TOML handling uses `Tomlyn` (`2.11.6`). MCP writes create `.aurequo.bak` backups and use atomic swaps; skill installs stage before swapping.
- `ISkillSourceProvider` separates GitHub from GitLab (including self-hosted GitLab). Plugin labels are inferred from `.claude-plugin/plugin.json` paths in the fetched tree without extra API calls.

## Runtime and data

- Target framework: `net11.0-windows10.0.22621.0`, minimum supported OS `10.0.22000.0` (Windows 11 x64), `.NET 11 SDK` (`11.0.101`).
- Distribution: `PublishAot=true` (`CsWinRTAotWarningLevel=2`) Native AOT `win-x64` executable packaged as Microsoft Store MSIX (`Junn.Aurequo`, `34.04 MB` in `v1.0.2`), with unpackaged builds supported for local development.
- Settings are stored under `%LOCALAPPDATA%\Aurequo\settings.json`. GitHub and GitLab credentials are stored in separate Windows Credential Manager entries.
- Network traffic is strictly user-initiated or tied to recorded skill/package update checks; local skills without Aurequo metadata are never queried.
- Supports Light, Dark, and High Contrast themes using semantic WinUI resources, plus instant English and Vietnamese (`en;vi`) switching.

## Build, test, and benchmark

Run from the repository root in PowerShell:

```powershell
# Build Release x64
powershell -ExecutionPolicy Bypass -File scripts\Build-Release.ps1

# Run Core unit & localization tests
dotnet test tests\Aurequo.Core.Tests\Aurequo.Core.Tests.csproj -c Release -p:Platform=x64

# Run in-process WinUI 3 UI test suite
powershell -ExecutionPolicy Bypass -File scripts\Test-AurequoUi.ps1

# Measure 600-skill startup, memory, scan, and render performance
powershell -ExecutionPolicy Bypass -File scripts\Measure-AurequoPerf.ps1

# Build Native AOT x64 Store MSIX
powershell -ExecutionPolicy Bypass -File scripts\Build-StoreMsix.ps1
```

`global.json` selects `Microsoft.Testing.Platform`. The UI test script isolates temporary data in a per-run directory without stopping pre-existing Aurequo instances.

Latest recorded `v1.0.2` Native AOT 600-skill benchmark (`artifacts/perf/baseline-v1.0.2-aot.json`): **1.35 s cold start; 334 ms scan across 600 skills; 745 ms first-list render**.

Latest automated verification (`v1.0.2`): **348 tests passing (211 Core tests + 137 UI tests)**, plus WACK `PASSED` on `Aurequo_1.0.2.0_x64_Store.msix`.
