# Tasks: `lore-unity-vcs`

> Vertical slices ordered by dependency. Each task has explicit acceptance/verification criteria.

## Slice 1 — UPM Package Scaffold & Native Runtime Acquisition
- **T1.1** Create `package.json` (`com.lore.unity`, Unity `2022.3`), `Runtime/Lore.Unity.Runtime.asmdef`, `Editor/Lore.Unity.Editor.asmdef`, and `Tests/EditMode/Lore.Unity.Tests.EditMode.asmdef`.
  - Covers: `REQ-001`
  - Gate: Valid JSON manifests, zero circular asmdef references.
- **T1.2** Create `tools/lore-version.json`, `tools/fetch-native-runtimes.ps1`, and `tools/fetch-native-runtimes.sh` to download and extract `LoreVcs.runtime.win-x64` and `LoreVcs.runtime.linux-x64` from NuGet into `Plugins/x86_64/` and `Plugins/Linux/x86_64/`, plus Editor-only `.meta` templates.
  - Covers: `REQ-003`
  - Gate: Running `fetch-native-runtimes.ps1` downloads real native binaries and verifies expected filenames/sizes.

## Slice 2 — Generated P/Invoke FFI Layer (`LoreVcs.Interop` → C# 9.0)
- **T2.1** Inspect the fetched `LoreVcs` / `EpicGames/lore` C header & `LoreVcs.Interop` definitions (exact exported symbols, structs, enums, callback signatures for the pinned version).
  - Covers: `REQ-002`
  - Gate: Record exact ABI signature inventory and library filename in `.specs/STATE.md`.
- **T2.2** Build `tools/generate-interop.py` and generate `Runtime/Interop/LoreNative.Generated.cs`, `LoreLibraryLoader.cs`, and `LoreUtf8.cs` targeting `.NET Standard 2.1` / C# 9.0 (`DllImport`, `CallingConvention.Cdecl`, no `LibraryImport`).
  - Covers: `REQ-002`, `REQ-005`
  - Gate: Compiles cleanly with `dotnet build` targeting `netstandard2.1`.

## Slice 3 — Safe Managed Client & Standalone Tests
- **T3.1** Implement `LoreModels.cs`, `LorePathUtils.cs`, `ILoreClient.cs`, and `LoreClient.cs` (async wrappers, `GCHandle` callback pinning, main-thread event queue, binary detection, graceful load error handling).
  - Covers: `REQ-004`, `REQ-005`, `REQ-006`, `REQ-007`, `REQ-008`, `REQ-009`, `REQ-013`, `REQ-020`
  - Gate: Standalone `dotnet test` compiles and passes unit tests for `LorePathUtils`, diff parsing, binary detection, and fake `ILoreClient` flows; smoke test loads real `win-x64` native library cleanly.

## Slice 4 — Editor Diff, Status & History Window
- **T4.1** Implement `LoreEditorSettings.cs`, `LoreDiffView.cs` (unified text diff, binary summary, truncation guard, external diff tool launcher), and `LoreVcsWindow.cs` (Status / Pre-Commit Diff / History & Revision Diff / Branches tabs).
  - Covers: `REQ-007`–`REQ-014`
  - Gate: Compiles cleanly against Unity `2022.3` APIs (or full Unity EditMode batch compile if Unity is installed locally).

## Slice 5 — Branch Switch, Live Reload Assist & VRChat Avatar Reload
- **T5.1** Implement `AvatarReloadService.cs` (reflection-based `VRCAvatarDescriptor` detection, pinned target support, `SessionState` persistence across domain reload, prefab revert/re-instantiate, `OnAvatarReloaded` event).
  - Covers: `REQ-016`, `REQ-019`
  - Gate: Unit tests for snapshot/restore state machine and `SessionState` serialization.
- **T5.2** Implement `BranchSwitchOrchestrator.cs` (unsaved scene & dirty check prompt, `LockReloadAssemblies` / `UnlockReloadAssemblies` safety, switch → refresh → avatar reload, failure recovery).
  - Covers: `REQ-015`, `REQ-016`, `REQ-017`
  - Gate: Unit tests verifying lock/unlock symmetry on both success and failure paths.
- **T5.3** Implement `LiveReloadWatcher.cs` (`AssetPostprocessor` debounced dirty notification, configurable toggle in `LoreEditorSettings`).
  - Covers: `REQ-018`
  - Gate: Compiles cleanly; debounce unit tests pass.

## Slice 6 — End-to-End Verification & Documentation
- **T6.1** Write `README.md` with Windows/Linux installation, VCC/UPM setup, native runtime fetch instructions, and usage guide.
- **T6.2** Run full standalone test suite + ABI smoke test against a temporary local Lore repo (status, stage, commit, pre-commit diff, revision diff, branch switch). Verify clean Linux packaging layout (`.so` path + `.meta` importer settings).
