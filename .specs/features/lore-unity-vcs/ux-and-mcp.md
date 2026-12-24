# Artist UI/UX & AI-Agent / MCP Architecture Addendum (`lore-unity-vcs`)

## 1. Artist-First UI/UX Principles
VRChat avatar creators are primarily 3D artists, riggers, and shader/texture artists — not Git CLI power users.

### Core UX Goals
1. **Plain-language labels** on primary controls:
   - "Changes" (not "Working Tree / Index")
   - "Save Point / Checkpoint" alongside "(Commit)"
   - "Switch Look / Branch" (not "Checkout HEAD")
   - "Preview Changes" (not "Unified Patch")
2. **Pinned Avatar Card at the top of the window:**
   - Shows the active VRChat avatar name, prefab path, current branch pill, and a single **"Switch & Reload Avatar"** action button.
   - Auto-detects `VRCAvatarDescriptor` objects in the active scene with a one-click dropdown to pin when multiple avatars exist.
3. **Visual-first file status & diff:**
   - Color-coded status badges (`New`, `Edited`, `Deleted`, `Conflict`) with asset-type icons (Prefab, Material, Texture, Animation, Script, Scene).
   - Binary assets (`.png`, `.fbx`, `.unitypackage`, binary `.asset`) show clean human-readable cards (Before/After file size, delta %, hash short ID, "Open File / Show in Project") instead of raw gibberish.
   - Text assets (`.mat`, `.anim`, `.controller`, `.cs`, `.shader`, `.json`) render a clean colorized diff with +/- line numbers and a safe line cap.
4. **Guardrails, never surprises:**
   - Before switching branches: plain-language warning banner if there are unsaved scene changes or un-saved file edits, with clear buttons (**Save & Switch**, **Cancel**, and **Advanced: Discard & Reset** tucked inside a foldout).
   - Clear non-blocking progress pill during background Lore operations so Unity never feels frozen.
   - Live-reload assist indicator dot ("Watching Assets") with one-click pause/resume.
5. **Progressive disclosure:**
   - Default view stays calm and focused: **Changes** | **History** | **Branches** tabs.
   - Technical flags (full revision hashes, raw FFI diagnostics, MCP server port, `--reset`/`--local`, external diff tool path) live in a collapsible **Settings / Agent** tab.

## 2. AI-Agent & MCP Integration Architecture

To let AI coding/avatar agents (Claude, Cursor, Orca, etc.) inspect state, diff changes, switch branches, and trigger avatar reloads reliably without scraping Editor UI:

- **REQ-021 (Ubiquitous):** The package SHALL expose a deterministic, typed JSON command router (`LoreAgentCommandRouter`) decoupled from `EditorWindow`, supporting:
  - `lore_status` — repo root, branch, revision, dirty/staged file list
  - `lore_diff` — pre-commit or revision-vs-parent diff (with binary flag & truncation metadata)
  - `lore_history` — recent revisions with short/full hash, author, message, timestamp
  - `lore_revision_info` — metadata and changed file delta for a specific revision
  - `lore_branch_list` — available branches + current branch marker
  - `lore_stage` / `lore_unstage` / `lore_commit` — structured mutations returning updated status
  - `lore_branch_switch_and_reload` — executes safe branch switch + avatar reload pipeline and returns structured result
  - `lore_avatar_reload` — triggers reload of the pinned/active VRChat avatar and returns `AvatarReloadReport`
- **REQ-022 (Event-Driven):** WHEN the user enables the **Local MCP Bridge** in Settings (disabled by default for security), THEN Unity SHALL listen on `http://127.0.0.1:<port>/mcp` (loopback only, optional bearer token) speaking **MCP JSON-RPC 2.0** (`initialize`, `tools/list`, `tools/call`) dispatching onto the Unity main thread / `LoreAgentCommandRouter`.
- **REQ-023 (Ubiquitous):** The package SHALL include a static MCP tool manifest (`Tools/mcp-tools.json`) and a zero-dependency Node/Python/CLI bridge helper guide so external MCP hosts can register the server easily.
- **REQ-024 (Unwanted Behavior):** IF a destructive agent request (e.g. `lore_branch_switch_and_reload` with `reset: true`) is called without explicit `confirmReset: true`, THEN the router SHALL reject it with a structured error (`error.code: "RESET_CONFIRMATION_REQUIRED"`).
