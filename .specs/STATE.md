# Project State (`tlc-spec-driven`)

> Persistent memory, verified environment facts, architectural decisions (`AD-NNN`), and active handoff state.

## Status
- **Phase:** Complete (v0.1.0 MVP implemented and verified: 22/22 unit, integration, and E2E tests passing against real `lorelib.dll` `0.15.0`).
- **Active Feature:** `lore-unity-vcs` (Unity Editor VCS integration for Lore targeting VRChat).
- **Target Platforms:** Windows (`win-x64`), Linux (`linux-x64`).
- **Target Unity Version:** `2022.3.22f1` (VRChat's recommended/supported Unity Editor version; C# 9.0, `.NET Standard 2.1` or `.NET Framework 4.x`).

## Verified Local Environment
- `git`: `2.47.1.windows.2`
- `dotnet`: `8.0.309`
- `lore`: `0.15.0+2910` (`C:\Users\GMDAV\AppData\Local\Programs\...`)
- Workspace `H:\projects\lore-unity`: empty (greenfield).

## Verified Lore Ecosystem & Reuse Research
- **Core Repo:** https://github.com/EpicGames/lore (MIT license, content-addressed Merkle-tree VCS, optimized for code + large binary assets).
- **Docs:** https://epicgames.github.io/lore/ | **Site:** https://lore.org/
- **Official Integrations:**
  - `EpicGames/lore-vs-code-plugin` (VS Code / Cursor extension)
  - `EpicGames/lore-desktop` (Electron / React / TypeScript GUI)
  - `EpicGames/lore-dotnet` (`LoreVcs` NuGet package + `LoreVcs.runtime.<rid>` native binaries)
  - No official Unity Editor plugin exists yet.
- **Compatibility Finding (`LoreVcs` vs Unity 2022.3.22f1):**
  - `LoreVcs` targets modern .NET (`net9.0`/`net10.0`), so the NuGet DLL cannot be loaded directly inside Unity 2022.3.22f1 (`.NET Standard 2.1` / `.NET Framework 4.x`).
  - **Viable paths:**
    1. **CLI wrapper** invoking `lore` (`lore.exe` / `lore`), installed via official scripts (`install.ps1` / `install.sh`) or bundled.
    2. **Direct native FFI (P/Invoke)** against `lorelib` (`lorelib.dll` / `liblorelib.so`) mirroring `LoreVcs.Interop`.
    3. **Hybrid:** CLI wrapper for Phase 1 MVP (lowest native-crash/ABI risk across Windows & Linux), behind an `ILoreClient` interface so FFI can swap in later.
- **Key Verified `lore 0.15.0+2910` CLI Commands:**
  - `lore status [--scan] [--check-dirty] [--reset] [--revision-only] [PATH]...`
  - `lore stage` / `lore unstage` / `lore reset` / `lore dirty` / `lore commit` / `lore push` / `lore sync`
  - `lore diff [--source <rev>] [--target <rev>] [--diff3] [-U <n>] [paths]...`
  - `lore revision diff <revision_source> [--target <revision_target>] [--path <PATH>]`
  - `lore revision info [--delta] [--metadata] [revision]`
  - `lore history [--revision <rev>] [--branch <branch>] [--only-branch] [--oneline] [LENGTH]`
  - `lore branch switch [--dry-run] [--local] [--reset] [--bare] <branch> [revision]`
  - `lore branch diff [--source <source>] [--auto-resolve] <target>`
  - `lore service {run|start|stop|status|...}` (background service daemon)
  - `lore lock` (file locking)

## Architectural Decisions
- **AD-001 (Backend):** Use **generated P/Invoke FFI bindings** directly against the native `lorelib` shared library (`lore.dll`/`lorelib.dll` on Windows, `liblore.so`/`liblorelib.so` on Linux), modeled on `EpicGames/lore`'s `cbindgen` C header and `EpicGames/lore-dotnet`'s `LoreVcs.Interop` layer, targeting Unity 2022.3.22f1's `.NET Standard 2.1` / `.NET Framework 4.x` compatibility.
  - Native binaries source options: `LoreVcs.runtime.win-x64` / `LoreVcs.runtime.linux-x64` NuGet packages, `EpicGames/lore` releases, or building from source. (Local `lore` install contains `lore.exe` only.)
  - Use `DllImport` (NOT .NET 7+ `LibraryImport`) for Unity 2022.3.22f1 compatibility.
  - Wrap P/Invoke in a thin `ILoreClient` interface / safe managed layer so Editor code never touches raw pointers directly.

## Open Questions
1. Packaging target: UPM package (VCC-compatible) vs in-project `Assets/` folder.
2. Exact "avatar reload" / live-reload behavior expected on branch switch and file changes.
3. Native `lorelib` binary sourcing: fetch from `LoreVcs.runtime.*` NuGet packages vs build from `EpicGames/lore` source.
