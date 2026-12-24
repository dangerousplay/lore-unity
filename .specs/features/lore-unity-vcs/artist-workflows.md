# Artist Workflows Addendum (`lore-unity-vcs`)

> Extends `spec.md` with artist-focused daily workflows requested for Unity `2022.3.22f1` (VRChat) on Windows & Linux.

## New Requirements (EARS)
- **REQ-025 (Event-Driven):** WHEN an artist has uncommitted changes and wants to try another branch or revert temporarily, THEN the integration SHALL allow:
  - keeping uncommitted changes in place when switching (`KeepInPlace`),
  - shelving (backing up) uncommitted files into a local non-asset shelf (`ShelveAndSwitch`) that can be re-applied onto any branch later, or
  - creating a checkpoint before switching (`CommitFirst`).
- **REQ-026 (Event-Driven):** WHEN an artist clicks **Switch** from the Unity Editor quick-switch dropdown or popup (`Window → Lore VCS → Quick Switch Branch...`), THEN the integration SHALL list all branches, honor the selected uncommitted-changes policy, switch branches, refresh assets, and reload the active VRChat avatar.
- **REQ-027 (Event-Driven):** WHEN an artist clicks **Save Checkpoint (Commit)** or **Save & Upload (Commit + Push)** or **Upload (Push)**, THEN the integration SHALL stage selected/dirty changes (when requested), commit via `lore_revision_commit`, and push the current branch via `lore_branch_push`, surfacing clear plain-language status (including "Already up to date" or offline/remote-not-configured messages).
- **REQ-028 (Event-Driven):** WHEN an artist selects **Asset History** (either inside `LoreVcsWindow` or by right-clicking an asset in Unity's Project window → `Lore VCS → Show Asset History`), THEN the integration SHALL invoke `lore_file_history` and display that asset's chronological modification entries (revision hash, size, action, previous path if moved/renamed) with one-click diff preview for any revision.
- **REQ-029 (Ubiquitous):** Local uncommitted shelves SHALL be stored outside `Assets/` (under `UserSettings/LoreShelves/` inside Unity, or configurable path in `LoreShelfService`) so Unity never imports shelved backups as assets and VRChat uploads are never polluted.
- **REQ-030 (Ubiquitous):** The AI-agent command router (`LoreAgentCommandRouter`) SHALL also expose `lore_push`, `lore_file_history`, `lore_shelf_save`, `lore_shelf_list`, and `lore_shelf_apply`.
