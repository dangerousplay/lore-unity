# Specification: `lore-unity-vcs`

> Lore Version Control integration for Unity Editor (`2022.3.22f1`, VRChat supported) packaged as a VCC-compatible UPM package (`com.lore.unity`) with Windows (`win-x64`) and Linux (`linux-x64`) native P/Invoke FFI support.

## 1. Vision & Goals
Provide VRChat creators using Unity `2022.3.22f1` on Windows and Linux with a native, fast, Editor-integrated Lore VCS workflow that:
1. Uses generated P/Invoke FFI bindings (`DllImport`) against the official native `lorelib` shared library (`LoreVcs.runtime.win-x64` / `LoreVcs.runtime.linux-x64`).
2. Lets creators inspect diffs before committing and inspect diffs for any specific historical revision.
3. Switches branches safely inside Unity and automatically reloads the active VRChat avatar prefab / scene instance afterward.
4. Assists with live reloading workflows by keeping Unity's asset database and Lore repository state synchronized cleanly.

## 2. Target Environment
- **Unity Editor:** `2022.3.22f1` (C# 9.0, `.NET Standard 2.1` / `.NET Framework 4.x`).
- **Platforms:** Windows x64 (`win-x64`), Linux x64 (`linux-x64`).
- **Distribution:** UPM package (`com.lore.unity`), compatible with Unity Package Manager and VRChat Creator Companion (VCC).
- **Native Runtime:** Prebuilt `lorelib` native libraries pulled from `LoreVcs.runtime.win-x64` and `LoreVcs.runtime.linux-x64` NuGet packages.

## 3. Requirements (EARS Notation)

### 3.1 Native FFI & Packaging
- **REQ-001 (Ubiquitous):** The package SHALL be structured as a valid UPM / VCC package (`com.lore.unity`) with `package.json`, Editor `.asmdef`, and Runtime/Native `.asmdef` definitions.
- **REQ-002 (Ubiquitous):** The package SHALL generate Unity-compatible C# 9.0 P/Invoke bindings (`DllImport`, no `.NET 7+` `LibraryImport`) from Lore's C FFI header / `LoreVcs.Interop` definitions.
- **REQ-003 (Event-Driven):** WHEN the build/fetch script is executed, THEN the system SHALL download and extract the pinned version of `LoreVcs.runtime.win-x64` and `LoreVcs.runtime.linux-x64` from NuGet into `Plugins/x86_64/` (Windows) and `Plugins/Linux/x86_64/` (Linux) with matching `.meta` platform importer settings.
- **REQ-004 (Ubiquitous):** All native pointers, handles, buffers, and callback delegates SHALL be encapsulated behind a safe managed layer (`ILoreClient` + `SafeHandle` / `IDisposable`) so Editor UI code never touches raw pointers directly.
- **REQ-005 (Unwanted Behavior):** IF the native library fails to load (missing binary, wrong OS/arch, ABI mismatch), THEN the Editor window SHALL display an actionable diagnostic message with the expected path and fetch command instead of crashing Unity.
- **REQ-006 (Ubiquitous):** The managed P/Invoke layer SHALL run blocking native repository operations off the Unity main thread and marshal event callbacks back to the main thread before invoking Unity APIs.

### 3.2 Repository Discovery & Status
- **REQ-007 (Event-Driven):** WHEN a Unity project containing a `.lore` repository is opened, THEN the integration SHALL automatically locate the repository root and report the current branch, current revision, and dirty/staged file counts.
- **REQ-008 (Event-Driven):** WHEN the user triggers Refresh/Scan (or after an editor save/reimport event), THEN the integration SHALL invoke Lore repository status (with optional scan) and update the status view without freezing the Editor UI.
- **REQ-009 (Event-Driven):** WHEN the user stages, unstages, resets, or commits selected files, THEN the integration SHALL execute the operation through `ILoreClient` and refresh the status and history views.

### 3.3 Diff Viewing (Pre-Commit & Specific Revision)
- **REQ-010 (Event-Driven):** WHEN the user selects a modified/staged/untracked file in the Status view (pre-commit), THEN the Editor SHALL display a structured diff comparing the current revision against the working file (unified or side-by-side text diff; metadata/hash summary for binary assets).
- **REQ-011 (Event-Driven):** WHEN the user opens the History view and selects a specific revision, THEN the Editor SHALL display revision metadata (hash/signature, author, timestamp, message, parent/branch) and the list of changed files (delta) in that revision.
- **REQ-012 (Event-Driven):** WHEN the user selects a file within a specific revision in History, THEN the Editor SHALL display the diff introduced by that revision (revision vs its parent, or user-selected source revision).
- **REQ-013 (Unwanted Behavior):** IF a diffed file is binary (e.g., `.png`, `.fbx`, `.asset` binary, `.unitypackage`, `.anim` binary), THEN the Diff view SHALL NOT attempt to render raw binary bytes as text; it SHALL display file size, content hash/status, and binary-changed notice.
- **REQ-014 (Event-Driven):** WHEN a diff is very large (exceeding a configurable line/byte cap), THEN the Diff view SHALL truncate safely with an indicator and option to open in an external diff tool.

### 3.4 Branch Switching with VRChat Avatar Reload
- **REQ-015 (Event-Driven):** WHEN the user requests a branch switch (optionally to a specific revision), THEN the integration SHALL first check for dirty working files and unsaved Unity scenes, and prompt the user with clear options (Abort, Save & Continue, or Force/Reset if explicitly chosen).
- **REQ-016 (Event-Driven):** WHEN a branch switch proceeds, THEN the integration SHALL:
  1. Snapshot the active VRChat avatar target(s) in the current scene (identifying avatar root `GameObject` by `VRCAvatarDescriptor` when present, or user-pinned avatar prefab/instance path, plus transform & prefab asset path).
  2. Call `EditorApplication.LockReloadAssemblies()` (and prevent overlapping switches).
  3. Execute the Lore branch switch via `ILoreClient`.
  4. Unlock assembly reload and trigger `AssetDatabase.Refresh()`.
  5. Reload the active VRChat avatar prefab / scene instance after domain/asset reload completes (using persisted `SessionState` so the reload survives Unity C# domain reloads).
- **REQ-017 (Unwanted Behavior):** IF the Lore branch switch fails or encounters a conflict, THEN the integration SHALL unlock assembly reload, leave the avatar snapshot intact, and surface the exact error without destroying scene state.

### 3.5 Live Reloading Assist
- **REQ-018 (State-Driven):** WHILE live reload assist is enabled in Editor settings, THEN the integration SHALL observe Unity asset import/save changes (via `AssetPostprocessor` / `AssetModificationProcessor`) and mark/refresh dirty Lore state debounced off the main thread.
- **REQ-019 (Event-Driven):** WHEN a Lore sync or branch switch finishes and assets are refreshed, THEN the integration SHALL restore the selected/pinned VRChat avatar instance in the active scene and log a concise reload summary (branch, revision, elapsed time, avatar reloaded/skipped).

### 3.6 Cross-Platform & Safety
- **REQ-020 (Ubiquitous):** All path normalization between Unity (`Assets/...`, forward slashes) and Lore repository-relative paths SHALL work identically on Windows (`\`/`/` drive letters) and Linux (`/` case-sensitive paths).

## 4. Edge Cases
| Edge Case | Expected Behavior |
|---|---|
| Domain reload fires mid-branch-switch | Pending avatar-reload intent is stored in `SessionState` and resumed via `[InitializeOnLoad]` after reload finishes. |
| Multiple `VRCAvatarDescriptor` objects in scene | User can pin a specific avatar instance in the Lore window; otherwise reload targets the currently selected avatar or prompts. |
| Scene has unsaved changes before switch | Modal prompt (Save & Switch / Discard & Switch / Cancel); never silently overwrite. |
| Unpacked (non-prefab) avatar in scene | If the avatar is a prefab instance, revert/re-instantiate from prefab asset; if unpacked, refresh/re-import its referenced mesh/material/animation assets and notify the user. |
| Project opened without VRCSDK installed | Package compiles cleanly without hard-referencing VRCSDK assembly; detects `VRC.SDK3.Avatars.Components.VRCAvatarDescriptor` via reflection/optional assembly define (`LORE_VRCSDK`). |
| Native callback fires on Rust worker thread | Event data is copied into managed DTOs inside the callback before returning; UI updates enqueue onto `EditorApplication.update` / `SynchronizationContext`. |

## 5. Out of Scope (v1)
- Replacing Unity's built-in `UnityEditor.VersionControl.Provider` API (can be evaluated in v2).
- Visual 3-way merge conflict editor inside Unity (v1 reports conflicts and can launch an external merge tool).
- macOS native binaries (`osx-arm64` / `osx-x64`) — target is Windows & Linux.
- Bundling the `loreserver` backend or managing server hosting/auth provisioning UI beyond reading existing Lore CLI auth/config.
- Automatic NDMF / Modular Avatar build triggering (kept out per scope decision; clean hook event `OnAvatarReloaded` allows extensions later).
