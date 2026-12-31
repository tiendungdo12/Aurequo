# Aurequo - MCP Servers & Agent Skills Hub

Updated 2026-12-31 (`v1.0.3`). Aurequo is a local-first Windows 11 desktop utility for managing MCP server configurations and installed Agent Skills (`SKILL.md`) across AI coding agents and project workspaces.

## Product scope

- **MCP Servers:** Auto-detect installed IDEs and coding agents (Antigravity, OpenAI Codex, GitHub Copilot, Claude Code, Claude Desktop, VS Code, VS Code Insiders, JetBrains IDEs, OpenCode, Zed, Visual Studio, Grok Build) plus workspaces; search and filter with brand-icon dropdowns; add, edit, test, enable/disable, sync, and remove. JSON, JSONC (`JsoncSpanPatcher` for Zed & OpenCode), and TOML adapters preserve each host's native format, comments, and inline `mcp_servers` tables. Built-in and plugin-managed entries remain read-only. Known package versions are displayed at startup, and **Check updates** checks only version-managed `npm` and `PyPI` packages (skipping remote Web MCPs and local binaries, which use **Test connection**).
- **Agent Skills:** List installed skills across local, global, and workspace targets using virtualized rows. Reopening Aurequo hydrates immediately (`< 10 ms`) from a Native AOT disk snapshot cache (`cache/inventory-snapshot.json`) while validating silently in the background; first-time scans show live `%` progress, stage pills, and a 6-row GPU shimmer skeleton, with local disk scanning split from upstream GitHub/GitLab checks. Selection opens a detail pane with a single continuous selectable `RichTextBlock` preview (full-document `Ctrl+A` Select All + native Windows 11 `MenuFlyout`), raw `SKILL.md`, folder files, source/plugin metadata, and per-tool actions.
- **Add from link:** Paste a GitHub or GitLab URL (including tree subpaths), scan repository `SKILL.md` files, review plugin groups, select skills, choose an install target (with brand SVG icons), and install only the selected items.
- **Updates and removed sources:** Only skills carrying `.aurequo-skill.json` provenance are checked upstream. Startup scans surface per-skill update notifications before opening Skills. Successful checks report `UpdateAvailable` or `MissingSource`; network, authorization, and rate-limit failures are surfaced as warnings rather than deletion. Users can keep a missing-source copy locally or uninstall it.
- **Settings, setup, notifications, and system tray:** First-time installs greet users with a compact 1-step **Quick Setup Dialog** (reopenable anytime in Settings); **Detected IDEs & Agents** controls per-tool visibility (`Auto`, `Always show`, `Hidden`). Configure language (`en`/`vi`), theme, accent color, Mica/Acrylic backdrops, full-window atmospheric seasonal themes (**New Year Jan 1** and **Lunar New Year Tết Đinh Mùi**, with Christmas removed), workspace folders (with scan status and path copy), and default skill install target. Optional GitHub and GitLab tokens (only needed for private repos or exceeding GitHub's 60 req/hr limit) live in Windows Credential Manager. Routine confirmations appear in a bottom-right stacked Toast overlay (up to 3 toasts, hover-to-pause) while `InfoBar` banners are reserved for errors/warnings. Adaptive Dark & Light Aurequo icons sync seasonal charms live across TitleBar, Taskbar, Alt-Tab, and System Tray (`.ico` variants cached in `%LOCALAPPDATA%\Aurequo\cache\icons` for read-only MSIX installs).
- **App updates:** Microsoft Store builds receive updates through the Store and do not poll GitHub for app releases. Debug builds include an in-app developer dependencies panel (`DevDependenciesCard`) backed by `scripts/Update-Dependencies.ps1`.

## Architecture

- `Aurequo.App` is native WinUI 3 (`Microsoft.WindowsAppSDK.WinUI` `2.7.2`, self-contained, WebView2 excluded) built with pure C# `Microsoft.UI.Reactor` (`0.1.0-preview.19`, deprecated `Microsoft.UI.Reactor.Devtools` removed, `vi-VN` built-in Reactor localization enabled) - no app-authored XAML, WebView, or Electron.
- `Components/Common` provides shared `PageHeader`, `FilterBar`, `ItemRow`, `ListDetailLayout`, `DetailPane`, `OverflowMenu`, `FluentExpander` (single full-width subtle button header), `TextContextMenuHelper` (native WinUI 11 `MenuFlyout`), `ToastOverlay`, and `SeasonalAmbientOverlay` (4-layer full-window aurora + 3-depth bokeh + neutral frosted cards). MCP Servers, Agent Skills, and the tray Quick Switcher use virtualized `ScrollView` + `ItemsRepeater` lists with row reuse, on-demand context menus, and brand-icon `ComboBox(Element[])` dropdowns.
- PowerToys-style unclipped scrolling: `Shell_ContentSurface` and `ListDetailLayout` rounded borders live on sibling layers behind `ScrollViewer` to eliminate full-viewport DWM `CompositionGeometricClip` passes, `SettingsPage` pins its header in `Grid.Row="0"` above a dedicated `ScrollViewer` with pixel-snapped margins at 125% scaling, and seasonal aurora washes render as static GPU layers.
- `AppStore` supplies immutable shared state to pages, tray, and notifications, plus snapshot cache hydration (`cache/inventory-snapshot.json`). Scans run asynchronously so large inventories do not block the UI thread.
- `Aurequo.Core` contains MCP config discovery/sync/safety, JSONC span patching (`JsoncSpanPatcher`), skill scanning/import/sync, settings persistence, localization, and host providers. JSON settings and snapshot caches use AOT-compatible source generation and Codex TOML handling uses `Tomlyn` (`2.11.6`). MCP writes create `.aurequo.bak` backups and use atomic swaps; skill installs stage before swapping.
- `ISkillSourceProvider` separates GitHub from GitLab (including self-hosted GitLab). Plugin labels are inferred from `.claude-plugin/plugin.json` paths in the fetched tree without extra API calls.

## Runtime and data

- Target framework: `net11.0-windows10.0.22621.0`, minimum supported OS `10.0.22000.0` (Windows 11 x64), `.NET 11 SDK` (`11.0.101`).
- Distribution: `PublishAot=true` (`CsWinRTAotWarningLevel=2`) Native AOT `win-x64` executable packaged as Microsoft Store MSIX (`Junn.Aurequo`, `34.49 MB` in `v1.0.3`), with unpackaged builds supported for local development.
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

Latest recorded `v1.0.3` ETW scroll profile (`winapp perf` on `SettingsPage`): **0 hotspots > 16.67 ms; 0 response delays; 0.77 ms mean frame time (2.56 ms p95); < 10 ms disk snapshot cache reopen**.

Latest automated verification (`v1.0.3`): **363 tests passing (219 Core tests + 142 Release UI tests + 2 Debug UI tests)**, plus `inspect-msix.ps1` `passed: true` (`0` errors) on `Aurequo_1.0.3.0_x64_Store.msix`.
