# Lore VCS for Unity & VRChat (`com.lore.unity`)

[![CI (Windows & Linux)](https://github.com/dangerousplay/lore-unity/actions/workflows/ci.yml/badge.svg)](https://github.com/dangerousplay/lore-unity/actions/workflows/ci.yml)
[![Deploy Docs](https://github.com/dangerousplay/lore-unity/actions/workflows/docs.yml/badge.svg)](https://github.com/dangerousplay/lore-unity/actions/workflows/docs.yml)

Artist-friendly and AI-agent/MCP-ready **[Lore](https://github.com/EpicGames/lore)** version control integration for **Unity 2022.3.22f1** (VRChat's supported Editor), using auto-generated C# 9.0 P/Invoke FFI bindings directly against `lorelib` `0.15.0` on **Windows (`win-x64`)** and **Linux (`linux-x64`)**.

**[Read the Documentation →](https://dangerousplay.github.io/lore-unity/)**

![Lore VCS Commit Graph and Side-by-Side Diff inside Unity 2022.3.22f1](docs~/public/screenshots/history-commit-inspector.png)

## Features

- **Native P/Invoke FFI:** Generated `[DllImport(..., CallingConvention.Cdecl)]` bindings straight from `EpicGames/lore`'s `lore-capi/lore.h` (**20 event tags / 19 C API functions**).
- **Artist-First UI (`Window → Lore VCS (VRChat)`):** Plain-language tabs (**Changes**, **History**, **Asset History**, **Branches**, **Settings / Agent**).
- **Multi-Branch Commit Graph & 3-Pane History:** Smooth 8-color cubic Bézier branch/merge rails, emerald `HEAD → branch` & slate-blue ref pills, `Author | Date | Hash` columns, live search & branch filter, draggable splitter, asset-type badges (`[TEX]`, `[MESH]`, `[MAT]`, `[ANIM]`, `[PREFAB]`), and **Show in Project (`◎`)**.
- **Side-by-Side & Unified Diff Viewer + Binary Previews:** Side-by-side diff with exact intraline token highlights, `↑ / ↓` change navigation (`Change k/N`), `Ignore WS` toggle, clickable overview minimap, plus before/after image/asset previews (`Texture2D.LoadImage` + `AssetPreview` fallback).
- **Uncommitted WIP Shelves:** Safely store in-progress edits outside `Assets/` (`UserSettings/LoreShelves/`), switch branches freely (**KeepInPlace**, **ShelveAndSwitch**, **CommitFirst**), and re-apply later.
- **One-Click Avatar Preview at Any Commit:** Click **`Preview Avatar at Commit`** to shelve WIP, switch to `branch @ revision`, and reload the active/pinned `VRCAvatarDescriptor` prefab instance (detected via reflection — no hard VRCSDK dependency).
- **Live Progress Bar:** Displays current step, percentage, **`Start`**, **`End`**, **`Elapsed`**, and a collapsible recent activity log.
- **AI-Agent & MCP Ready:** Opt-in loopback HTTP MCP bridge inside Unity (`http://127.0.0.1:<port>/mcp/`) plus an official **`ModelContextProtocol` `2.5.0`** companion stdio server (`tools/Lore.Unity.McpServer~/`).

## Quick Start

1. **Fetch native `lorelib` runtimes (Editor-only, excluded from VRChat builds):**
   ```powershell
   # Windows (PowerShell)
   .\tools\fetch-native-runtimes.ps1
   ```
   ```bash
   # Linux
   chmod +x ./tools/fetch-native-runtimes.sh
   ./tools/fetch-native-runtimes.sh
   ```
2. **Add to Unity 2022.3.22f1 / VCC:**
   - Unity Package Manager → **Add package from disk…** → select `package.json`.
   - Or add [`vpm.json`](vpm.json) in VRChat Creator Companion.
3. **Initialize or connect a Lore repository** (Lore uses `lore repository create`, not `git init`):
   ```bash
   # Offline / local-only repo
   lore --offline repository create

   # Or connect to a remote Lore server
   lore repository create lore://127.0.0.1:41337/my-vrchat-avatar

   # View the configured remote URL (or inspect .lore/config.toml)
   lore repository config get remote_url
   ```
   See [Repository Setup & Remotes](https://dangerousplay.github.io/lore-unity/docs/repository-setup) for cloning, `.lore/config.toml`, `lore repository info`, and programmatic C# creation.
4. **Add a `.loreignore`** at your Unity project root ignoring `Library/`, `Temp/`, `Logs/`, `Obj/`, `Build/`, `Builds/`, and `UserSettings/`.
5. Open **`Window → Lore VCS (VRChat)`**.

*(Troubleshooting: If Unity 2022.3 on Windows hits `Couldn't open include file 'HLSLSupport.cginc'` under Direct3D 11, launch Unity with `-force-glcore`.)*

## Verification

| Suite | Command | Status |
| --- | --- | --- |
| Standalone (.NET 8 + JSON DDT + live MCP HTTP + E2E) | `dotnet test Tests/Standalone~/Lore.Unity.Tests.csproj` | **64 / 64 passed** |
| Real Unity `2022.3.22f1` EditMode | `Unity.exe -batchmode -nographics -runTests -testPlatform EditMode` | **6 / 6 passed** |
| Companion MCP Server (`ModelContextProtocol` `2.5.0`) | `dotnet build tools/Lore.Unity.McpServer~/Lore.Unity.McpServer.csproj` | **0 errors** |
| Fumadocs Static Site | `cd docs~ && npm run build` | **10 / 10 pages exported** |

## License

MIT
