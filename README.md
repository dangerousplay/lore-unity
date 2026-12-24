# Lore VCS for Unity & VRChat (`com.lore.unity`)

[![CI (Windows & Linux)](https://github.com/dangerousplay/lore-unity/actions/workflows/ci.yml/badge.svg)](https://github.com/dangerousplay/lore-unity/actions/workflows/ci.yml)
[![Deploy Docs](https://github.com/dangerousplay/lore-unity/actions/workflows/docs.yml/badge.svg)](https://github.com/dangerousplay/lore-unity/actions/workflows/docs.yml)

Artist-friendly and AI-agent/MCP-ready **[Lore](https://github.com/EpicGames/lore)** version control integration for **Unity 2022.3.22f1** (VRChat's supported Editor), using auto-generated C# 9.0 P/Invoke FFI bindings directly against `lorelib` `0.15.0` on **Windows (`lorelib.dll`)**, **Linux (`liblorelib.so`)**, and **macOS Apple Silicon (`liblorelib.dylib` cdylib)**.

**[Read the Documentation →](https://dangerousplay.github.io/lore-unity/)**

*The docs site includes an interactive **click-to-zoom lightbox** on every screenshot (scroll, double-click, drag to pan) plus a **zoomed 1440p 60-second Unity 2022.3.22f1 showcase video** edited in FilmCraft demonstrating Felix Feline live edits, commits, texture diffs, rollback, and branch switching.*

![Lore VCS Commit Graph and Side-by-Side Diff for Felix Feline inside Unity 2022.3.22f1](docs~/public/screenshots/history-commit-inspector.png)

![Felix Feline VRChat avatar in Unity Scene View beside Lore VCS Before/After texture diff](docs~/public/screenshots/felix-texture-diff-editor.png)

## Features

- **Zero-Setup Native Runtimes (`.dll`, `.so`, `.dylib`):** Pre-bundled in GitHub Release / VCC zips and automatically downloaded + cached inside Unity on first launch for UPM installs (with air-gapped local binary / `.nupkg` import).
- **Native P/Invoke FFI:** Generated `[DllImport(..., CallingConvention.Cdecl)]` bindings straight from `EpicGames/lore`'s `lore-capi/lore.h` (**22 event tags / 21 C API functions**, including `lore_file_write` and `lore_branch_reset`).
- **Artist-First UI (`Window → Lore VCS (VRChat)`):** Plain-language tabs (**Changes**, **History**, **Asset History**, **Branches**, **Settings / Agent**).
- **Multi-Branch Commit Graph & 3-Pane History:** Smooth 8-color cubic Bézier branch/merge rails, emerald `HEAD → branch` & slate-blue ref pills, `Author | Date | Hash` columns, live search & branch filter, draggable splitter, asset-type badges (`[TEX]`, `[MESH]`, `[MAT]`, `[ANIM]`, `[PREFAB]`), and **Show in Project (`◎`)**.
- **Side-by-Side Diff & Visual Texture Comparison (`Before / After`, `Swipe`, `Pixel Diff`):** Side-by-side text/material diff with intraline token highlights, `↑ / ↓` change navigation, `Ignore WS` toggle, clickable overview minimap, plus real historical image previews exported via native `lore_file_write` with transparency checkerboard, drag/slider swipe divider, and `512×512` pixel-diff heatmap (`% pixels changed`).
- **Uncommitted WIP Shelves:** Safely store in-progress edits outside `Assets/` (`UserSettings/LoreShelves/`), switch branches freely (**KeepInPlace**, **ShelveAndSwitch**, **CommitFirst**), and re-apply later.
- **One-Click Revert, Rollback & Avatar Preview:** Discard individual edits with **`Stage All` / `Revert`**, rewind branches cleanly via **`Rollback to Commit`** (`lore_branch_reset`), or click **`Preview Avatar at Commit`** to shelve WIP, switch to `branch @ revision`, and reload the active/pinned `VRCAvatarDescriptor` prefab instance (detected via reflection — no hard VRCSDK dependency).
- **Live Progress Bar:** Displays current step, percentage, **`Start`**, **`End`**, **`Elapsed`**, and a collapsible recent activity log.
- **AI-Agent & MCP Ready:** Opt-in loopback HTTP MCP bridge inside Unity (`http://127.0.0.1:<port>/mcp/`) plus an official **`ModelContextProtocol` `2.5.0`** companion stdio server (`tools/Lore.Unity.McpServer~/`).

## Quick Start

1. **Install in Unity 2022.3.22f1 / VCC (no terminal commands needed):**
   - **Pre-bundled release / VCC:** Download `com.lore.unity-0.2.0.zip` from [GitHub Releases](https://github.com/dangerousplay/lore-unity/releases) or add [`vpm.json`](vpm.json) in VRChat Creator Companion — includes Editor-only `lorelib.dll`, `liblorelib.so`, and `liblorelib.dylib` ready out of the box.
   - **UPM Git URL / disk install:** Add `package.json` via Unity Package Manager — **`LoreNativeBootstrap`** automatically downloads, caches, and preloads the matching native library on first launch (with one-click **Import Local Binary / .nupkg…** for offline machines).
   - *(Optional CLI fallback for CI/dev: `.\tools\fetch-native-runtimes.ps1` or `./tools/fetch-native-runtimes.sh`.)*
2. **Initialize or connect a Lore repository** (Lore uses `lore repository create`, not `git init`):
   ```bash
   # Offline / local-only repo
   lore --offline repository create

   # Or connect to a remote Lore server
   lore repository create lore://127.0.0.1:41337/my-vrchat-avatar

   # View the configured remote URL (or inspect .lore/config.toml)
   lore repository config get remote_url
   ```
   See [Repository Setup & Remotes](https://dangerousplay.github.io/lore-unity/docs/repository-setup) for cloning, `.lore/config.toml`, `lore repository info`, and programmatic C# creation.
3. **Add a `.loreignore`** at your Unity project root ignoring `Library/`, `Temp/`, `Logs/`, `Obj/`, `Build/`, `Builds/`, and `UserSettings/`.
4. Open **`Window → Lore VCS (VRChat)`**.

*(Troubleshooting: If Unity 2022.3 on Windows hits `Couldn't open include file 'HLSLSupport.cginc'` under Direct3D 11, launch Unity with `-force-glcore`.)*

## Verification

| Suite | Command | Status |
| --- | --- | --- |
| Standalone (.NET 8 + JSON DDT + live MCP HTTP + E2E) | `dotnet test Tests/Standalone~/Lore.Unity.Tests.csproj` | **79 / 79 passed** |
| Real Unity `2022.3.22f1` EditMode | `Unity.exe -batchmode -nographics -runTests -testPlatform EditMode` | **7 / 7 passed** |
| Pre-Bundled Package Builder | `python3 tools/build-unity-bundle.py` | **96 files, 69.02 MB** (`.dll`, `.so`, `.dylib` + `.meta`) |
| Companion MCP Server (`ModelContextProtocol` `2.5.0`) | `dotnet build tools/Lore.Unity.McpServer~/Lore.Unity.McpServer.csproj` | **0 errors** |
| Fumadocs Static Site | `cd docs~ && npm run build` | **11 / 11 pages exported** |

## License

MIT
