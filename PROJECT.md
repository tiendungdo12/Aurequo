# Aurequo - MCP Servers & Agent Skills Hub

Updated 2026-11-30. Aurequo is a local-first Windows utility for managing MCP server configurations and installed Agent Skills across AI coding agents and workspaces.

## Product scope

- **MCP Servers:** discover configured servers for supported agents/workspaces; search and filter; add, edit, test, enable/disable, sync and remove. JSON/TOML adapters preserve each host's configuration format. Built-in and plugin-managed entries remain read-only.
- **Agent Skills:** list only skills installed on local/global/workspace targets. Rows are compact and virtualized; selection opens a detail pane with local `SKILL.md`, files, source/plugin metadata and actions.
- **Add from link:** paste a GitHub or GitLab URL (including a tree path), scan repository `SKILL.md` files, review plugin groups, select skills, choose an install target and install only the selected items.
- **Updates and removed sources:** only skills carrying `.aurequo-skill.json` provenance are checked. Successful upstream scans can report `UpdateAvailable` or `MissingSource`; network, authorization and rate-limit failures are surfaced as warnings, not interpreted as deletion. Users can keep a missing-source copy as local or uninstall it.
- **Settings and tray:** configure appearance, workspace folders and default skill install target; optional GitHub/GitLab tokens are stored in Windows Credential Manager. Tray controls expose quick MCP actions and update/missing-source status.
- Discover tabs, the source-repository catalog, quota monitoring and provider scraping are not part of the current product.

## Architecture

- `Aurequo.App` is native WinUI 3 with C# `Microsoft.UI.Reactor` components; app-authored XAML, WebView and Electron are not used.
- `Components/Common` provides the shared `PageHeader`, `FilterBar`, `ItemRow`, `ListDetailLayout`, `DetailPane` and `OverflowMenu` primitives. MCP and Skills use the same list/detail and badge conventions.
- `AppStore` supplies immutable shared state to pages, tray and notifications. Long scans run asynchronously so large skill inventories do not block the UI thread.
- `Aurequo.Core` contains MCP config discovery/sync/safety, skill scanning/import/sync, settings persistence and host providers. MCP writes retain the safety guard, backup and atomic-update behavior; skill installs use staging and atomic swaps.
- `ISkillSourceProvider` separates GitHub from GitLab, including self-hosted GitLab. Plugin labels are inferred from `.claude-plugin/plugin.json` paths already in the fetched tree; no extra plugin lookup request is required.
- Source tracking is attached to each selected installation, not to a global list of repositories. Legacy unknown settings fields such as `SkillSourceRepos` are ignored when loading older settings files.

## Runtime and data

- App target: `net11.0-windows10.0.22621.0`, x64, unpackaged development/runtime configuration.
- Settings are stored under `%LOCALAPPDATA%\Aurequo\settings.json`. GitHub and GitLab credentials use separate Windows Credential Manager entries.
- Network access is associated with link scans and refresh of recorded skill sources; local/custom skills without Aurequo metadata are not queried.
- The app is designed to work in Light, Dark and High Contrast themes using semantic system resources and native WinUI controls.

## Build, test and benchmark

Run from the repository root in PowerShell:

```powershell
dotnet build Aurequo.sln -c Debug -p:Platform=x64 --no-restore
dotnet test Aurequo.sln -c Debug -p:Platform=x64 --no-restore
& (Join-Path $PWD 'scripts\Test-AurequoUi.ps1')
& (Join-Path $PWD 'scripts\Measure-AurequoPerf.ps1')
```

`global.json` selects Microsoft.Testing.Platform. `dotnet test Aurequo.sln` runs both the Core tests and the WinUI/MSTest UI runner. The UI script scopes temp files to a unique run directory and does not stop pre-existing Aurequo processes.

The 600-skill benchmark compares startup-to-window, working set after 30 seconds idle, scan time and first-list rendering. Latest recorded result: **2.19 s startup; 24.95 MB idle working set; 451 ms scan; 663 ms render**. Compared with the pre-change baseline, startup improved about 15%, idle working set about 80%, rendering about 17%; scan time increased about 10% but remains below 0.5 s and is background work. Raw measurements are retained in `artifacts/perf/`.

Latest automated verification: **141 Core tests + 86 UI tests, all passing (227 total)**. A Release x64 build and the filtered 600-skill benchmark test also pass. Interactive visual review across Light/Dark/High Contrast remains a separate manual check.

## Historical quota material

`docs/QUOTA_UI_REPORT.md` is retained as a historical report for the removed quota-monitoring iteration. It is not a description of current features or current verification. The current product and build/test instructions are documented here.
