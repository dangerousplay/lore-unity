# MVP & Milestones Roadmap (`com.lore.unity`)

> Phased delivery plan for **Lore VCS for Unity 2022.3.22f1 (VRChat)** on **Windows (`win-x64`)** and **Linux (`linux-x64`)**.

## MVP 0 — Native P/Invoke Foundation (✅ Complete)
- VCC-compatible UPM package scaffold (`package.json`, `.asmdef`s, Editor-only plugin `.meta`).
- Automated runtime fetcher for `LoreVcs.runtime.win-x64` & `LoreVcs.runtime.linux-x64` (`0.15.0`).
- Auto-generated C# 9.0 / `.NET Standard 2.1` P/Invoke bindings from `lore.h` (`tools/generate-interop.py`).
- Safe managed client (`LoreNativeClient` / `ILoreClient`), path normalization, diff parser with binary & truncation guards.
- Branch-switch + VRChat avatar reload orchestrator (`SessionState` + reflection-based `VRCAvatarDescriptor` detection).
- Standalone test harness (22/22 unit, integration, and real-`lorelib.dll` E2E tests passing).

## MVP 1 — Artist Daily Workflows (✅ Implementing Now)
- **M1.1 Uncommitted Changes & WIP Shelves:**
  - `LoreShelfService` stores WIP snapshots outside `Assets/` (`UserSettings/LoreShelves/`).
  - Switch branch policies: **Keep in Place**, **Shelve & Switch**, **Commit First**, and guarded **Discard & Reset**.
  - One-click **Apply Shelf** onto any branch so artists can carry changes freely.
- **M1.2 Easy Branch Switch & Commit/Push from Unity Editor:**
  - Top-bar **Quick-Switch Branch Dropdown** in `LoreVcsWindow`.
  - Menu shortcut `Window/Lore VCS/Quick Switch Branch...`.
  - Generated bindings & `LoreNativeClient` support for `lore_branch_push`.
  - **Save Checkpoint (Commit)**, **Save & Upload (Commit + Push)**, and **Upload (Push)** buttons.
- **M1.3 Asset Modification History:**
  - Generated bindings & `LoreNativeClient` support for `lore_file_history`.
  - In-window **Asset History** viewer with size, action badge, revision hash, and one-click diff preview.
  - Project window right-click menus (`Assets/Lore VCS/Show Asset History`, `Assets/Lore VCS/Preview Uncommitted Changes`).
- **M1.4 Expanded AI-Agent / MCP Command Surface:**
  - `lore_push`, `lore_file_history`, `lore_shelf_save`, `lore_shelf_list`, `lore_shelf_apply` wired into `LoreAgentCommandRouter` and `tools/mcp-tools.json`.

## MVP 2 — Live Loopback MCP Server & Unity 2022.3 Polish (✅ Complete)
- **M2.1** Opt-in `HttpListener` MCP server (`Editor/Agent/LoreMcpBridge.cs`) on `127.0.0.1:<port>/mcp/` with optional bearer token and `LoreMcpJsonRpcHandler` (`initialize`, `tools/list`, `tools/call`).
- **M2.2** Verified JSON-RPC 2.0 protocol unit tests & documented Unity 2022.3 JSON serializer requirement.
- **M2.3** Quick-switch popup window (`Editor/UI/LoreQuickSwitchPopup.cs`) wired to `Window/Lore VCS/Quick Switch Branch...`.
- **M2.4** Multi-avatar pin dropdown inside `LoreVcsWindow` header card.

## MVP 3 — Cross-Platform Release Hardening (✅ Complete)
- **M3.1** GitHub Actions CI matrix (`.github/workflows/ci.yml`) running `fetch-native-runtimes.{ps1,sh}` and `dotnet test` on **Windows (`windows-latest`)** and **Linux (`ubuntu-latest`)**.
- **M3.2** VCC listing manifest (`vpm.json`) for `com.lore.unity` `0.2.0`.
- **M3.3** `externalMergeToolPath` setting added for external 3-way merge tooling.
