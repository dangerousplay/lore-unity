#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Artist-first Lore VCS Editor window with plain-language tabs (Changes, History, Branches, Settings/Agent),
    /// pinned VRChat avatar card, safe branch switching with avatar reload, and diff previews.
    /// </summary>
    public sealed class LoreVcsWindow : EditorWindow
    {
        private enum Tab { Changes, History, AssetHistory, Branches, Settings }

        private Tab _activeTab = Tab.Changes;
        private LoreNativeClient? _client;
        private BranchSwitchOrchestrator? _orchestrator;
        private LoreShelfService? _shelfService;
        private readonly LoreProgressTracker _progress = new LoreProgressTracker(15);
        private readonly LoreCommitInspectorView _commitInspector = new LoreCommitInspectorView();
        private readonly LoreCommitGraphView _commitGraphView = new LoreCommitGraphView();
        private readonly LoreDiffView _changesDiffView = new LoreDiffView();
        private readonly LoreDiffView _historyDiffView = new LoreDiffView();
        private readonly LoreDiffView _assetDiffView = new LoreDiffView();
        private bool _showActivityLog;
        private LoreCommitGraph _commitGraph = new LoreCommitGraph();
        private IReadOnlyList<LoreRevisionInfo> _mergedHistory = Array.Empty<LoreRevisionInfo>();
        private float _historySplitRatio = 0.44f;
        private bool _isDraggingHistorySplitter;
        private string _historyBranchFilter = string.Empty;

        private LoreStatusResult? _status;
        private IReadOnlyList<LoreRevisionInfo> _history = Array.Empty<LoreRevisionInfo>();
        private IReadOnlyList<LoreAssetHistoryEntry> _assetHistory = Array.Empty<LoreAssetHistoryEntry>();
        private IReadOnlyList<LoreBranchInfo> _branches = Array.Empty<LoreBranchInfo>();
        private IReadOnlyList<LoreShelfManifest> _shelves = Array.Empty<LoreShelfManifest>();
        private LoreRevisionInfo? _selectedRevision;
        private LoreDiffResult? _selectedDiff;
        private string _assetHistoryPath = string.Empty;
        private string _shelfLabel = string.Empty;
        private string _commitMessage = string.Empty;
        private string _newBranchName = string.Empty;
        private string _bannerMessage = string.Empty;
        private LoreUncommittedPolicy _switchPolicy = LoreUncommittedPolicy.KeepInPlace;
        private bool _isBusy;
        private bool _showAdvancedSwitch;

        private Vector2 _listScroll;
        private Vector2 _historyScroll;

        [MenuItem("Window/Lore VCS (VRChat)")]
        public static void OpenWindow()
        {
            var win = GetWindow<LoreVcsWindow>("Lore VCS");
            win.minSize = new Vector2(680, 460);
        }

        public static void OpenForAssetHistory(string relativePath)
        {
            var win = GetWindow<LoreVcsWindow>("Lore VCS");
            win.minSize = new Vector2(680, 460);
            win._assetHistoryPath = LorePathUtils.NormalizeRepoRelativePath(relativePath);
            win._activeTab = Tab.AssetHistory;
            win.RefreshAssetHistoryAsync(win._assetHistoryPath);
        }

        public static void OpenForAssetDiff(string relativePath)
        {
            var win = GetWindow<LoreVcsWindow>("Lore VCS");
            win.minSize = new Vector2(680, 460);
            win._activeTab = Tab.Changes;
            win.LoadDiffAsync(LorePathUtils.NormalizeRepoRelativePath(relativePath), null, null);
        }

        public static void OpenToBranchesTab()
        {
            var win = GetWindow<LoreVcsWindow>("Lore VCS");
            win.minSize = new Vector2(680, 460);
            win._activeTab = Tab.Branches;
            win.RefreshBranchesAsync();
        }

        private void OnEnable()
        {
            _client = new LoreNativeClient();
            var projectRoot = System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            _shelfService = new LoreShelfService(System.IO.Path.Combine(projectRoot, "UserSettings", "LoreShelves"));
            _shelves = _shelfService.ListShelves();
            _orchestrator = new BranchSwitchOrchestrator(
                _client,
                AvatarReloadService.Instance,
                AvatarReloadService.Instance.SavePendingReload,
                AvatarReloadService.Instance.ClearPendingReload);

            LiveReloadWatcher.OnDirtyBatchFlushed += OnBackgroundDirtyFlush;
            LoreNativeBootstrap.OnRuntimeStateChanged += OnNativeRuntimeStateChanged;
            RefreshStatusAsync(scan: false);
            RefreshBranchesAsync();
        }

        private void OnDisable()
        {
            LiveReloadWatcher.OnDirtyBatchFlushed -= OnBackgroundDirtyFlush;
            LoreNativeBootstrap.OnRuntimeStateChanged -= OnNativeRuntimeStateChanged;
            _client?.Dispose();
            _client = null;
        }

        private void OnNativeRuntimeStateChanged()
        {
            var wasAvailable = _client != null && _client.IsNativeAvailable;
            if (!wasAvailable && !LoreNativeBootstrap.IsDownloading && string.IsNullOrEmpty(LoreNativeBootstrap.LastError))
            {
                _client?.Dispose();
                _client = new LoreNativeClient();
                _orchestrator = new BranchSwitchOrchestrator(
                    _client,
                    AvatarReloadService.Instance,
                    AvatarReloadService.Instance.SavePendingReload,
                    AvatarReloadService.Instance.ClearPendingReload);

                if (_client.IsNativeAvailable)
                {
                    _bannerMessage = $"Lore native runtime ready (v{_client.NativeVersion}).";
                    RefreshStatusAsync(scan: false);
                    RefreshBranchesAsync();
                }
            }
            Repaint();
        }

        private void OnBackgroundDirtyFlush()
        {
            if (!_isBusy) RefreshStatusAsync(scan: false);
        }

        private void OnGUI()
        {
            DrawAvatarAndBranchHeader();
            DrawProgressBar();

            if (_client != null && !_client.IsNativeAvailable)
            {
                DrawNativeRuntimeSetupPanel();
            }

            if (!string.IsNullOrEmpty(_bannerMessage))
            {
                EditorGUILayout.HelpBox(_bannerMessage, MessageType.Info);
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Toggle(_activeTab == Tab.Changes, "Changes", EditorStyles.toolbarButton)) _activeTab = Tab.Changes;
            if (GUILayout.Toggle(_activeTab == Tab.History, "History", EditorStyles.toolbarButton))
            {
                if (_activeTab != Tab.History) RefreshHistoryAsync();
                _activeTab = Tab.History;
            }
            if (GUILayout.Toggle(_activeTab == Tab.AssetHistory, "Asset History", EditorStyles.toolbarButton))
            {
                _activeTab = Tab.AssetHistory;
            }
            if (GUILayout.Toggle(_activeTab == Tab.Branches, "Branches", EditorStyles.toolbarButton))
            {
                if (_activeTab != Tab.Branches) RefreshBranchesAsync();
                _activeTab = Tab.Branches;
            }
            if (GUILayout.Toggle(_activeTab == Tab.Settings, "Settings / Agent", EditorStyles.toolbarButton)) _activeTab = Tab.Settings;

            GUILayout.FlexibleSpace();
            GUI.enabled = !_isBusy;
            if (GUILayout.Button("Upload (Push)", EditorStyles.toolbarButton, GUILayout.Width(92))) PushAsync();
            if (GUILayout.Button("Scan", EditorStyles.toolbarButton, GUILayout.Width(50))) RefreshStatusAsync(scan: true);
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            switch (_activeTab)
            {
                case Tab.Changes:
                    DrawChangesTab();
                    break;
                case Tab.History:
                    DrawHistoryTab();
                    break;
                case Tab.AssetHistory:
                    DrawAssetHistoryTab();
                    break;
                case Tab.Branches:
                    DrawBranchesTab();
                    break;
                case Tab.Settings:
                    DrawSettingsTab();
                    break;
            }
        }

        private void DrawProgressBar()
        {
            var current = _progress.Current;
            if (current == null) return;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            var barRect = GUILayoutUtility.GetRect(18, 20, GUILayout.ExpandWidth(true));
            var barLabel = $"{current.OperationName}: {current.StatusText} ({(current.Progress01 * 100f):F0}%)";
            EditorGUI.ProgressBar(barRect, current.Progress01, barLabel);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label($"Start: {current.StartTimeLocalFormatted}", EditorStyles.miniLabel, GUILayout.Width(110));
            GUILayout.Label($"End: {current.EndTimeLocalFormatted}", EditorStyles.miniLabel, GUILayout.Width(120));
            GUILayout.Label($"Elapsed: {current.ElapsedFormatted}", EditorStyles.miniLabel, GUILayout.Width(120));
            GUILayout.FlexibleSpace();
            _showActivityLog = EditorGUILayout.Foldout(_showActivityLog, $"Activity ({_progress.History.Count})", true);
            EditorGUILayout.EndHorizontal();

            if (_showActivityLog)
            {
                foreach (var entry in _progress.History)
                {
                    var badge = entry.Succeeded ? "OK" : "ERR";
                    GUILayout.Label(
                        $"[{badge}] {entry.StartTimeLocalFormatted}→{entry.EndTimeLocalFormatted} ({entry.ElapsedFormatted})  {entry.OperationName} — {entry.StatusText}",
                        EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawAvatarAndBranchHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            var branchLabel = string.IsNullOrEmpty(_status?.Branch) ? "(no branch)" : _status!.Branch;
            var revLabel = string.IsNullOrEmpty(_status?.Revision) ? "-" : _status!.Revision.Substring(0, Math.Min(8, _status!.Revision.Length));
            GUILayout.Label($"Look / Branch: {branchLabel}  •  Rev: {revLabel}", EditorStyles.boldLabel);
            if (_branches.Count > 1)
            {
                var names = _branches.Select(b => b.Name).ToArray();
                var currentIdx = Math.Max(0, Array.FindIndex(names, n => n == branchLabel));
                var picked = EditorGUILayout.Popup(currentIdx, names, GUILayout.Width(150));
                if (picked != currentIdx && !_isBusy)
                {
                    SwitchBranchAsync(names[picked], reset: false);
                }
            }
            GUILayout.FlexibleSpace();
            var watchingLabel = LiveReloadWatcher.IsWatching ? "● Watching Assets" : "○ Live Assist Paused";
            GUILayout.Label(watchingLabel, EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            var avatars = AvatarReloadService.FindSceneAvatars();
            var activeAvatar = AvatarReloadService.Instance.CaptureActiveAvatar();
            EditorGUILayout.BeginHorizontal();
            if (avatars.Count > 1)
            {
                var avatarNames = avatars.Select(a => $"{a.Name} ({(a.IsPrefabInstance ? "Prefab" : "Unpacked")})").ToArray();
                var currentAvatarIdx = Math.Max(0, avatars.FindIndex(a => a.HierarchyPath == LoreEditorSettings.Current.pinnedAvatarHierarchyPath));
                var pickedAvatarIdx = EditorGUILayout.Popup("Active VRChat Avatar", currentAvatarIdx, avatarNames);
                if (pickedAvatarIdx != currentAvatarIdx)
                {
                    LoreEditorSettings.Current.pinnedAvatarHierarchyPath = avatars[pickedAvatarIdx].HierarchyPath;
                    LoreEditorSettings.Save();
                    activeAvatar = avatars[pickedAvatarIdx];
                }
            }
            else
            {
                var avatarName = activeAvatar != null ? $"{activeAvatar.Name} ({(activeAvatar.IsPrefabInstance ? "Prefab" : "Unpacked")})" : "None detected";
                GUILayout.Label($"Active VRChat Avatar: {avatarName}", EditorStyles.label);
            }
            if (GUILayout.Button("Reload Avatar Now", GUILayout.Width(140)))
            {
                var report = AvatarReloadService.Instance.ReloadAvatar(activeAvatar, branchLabel, _status?.Revision ?? string.Empty);
                _bannerMessage = report.Summary;
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void DrawChangesTab()
        {
            EditorGUILayout.BeginHorizontal();
            // Left: changed files list + checkpoint box
            EditorGUILayout.BeginVertical(GUILayout.Width(310));
            _listScroll = EditorGUILayout.BeginScrollView(_listScroll);
            var entries = _status?.Entries;
            if (entries == null || entries.Count == 0)
            {
                EditorGUILayout.HelpBox("No unsaved changes. Everything matches your latest checkpoint.", MessageType.Info);
            }
            else
            {
                var hasUnstaged = entries.Any(e => !e.IsStaged);
                EditorGUILayout.BeginHorizontal();
                GUI.enabled = !_isBusy && hasUnstaged;
                if (GUILayout.Button("Stage All", EditorStyles.miniButton, GUILayout.Width(72)))
                {
                    StageAllAsync();
                }
                GUI.enabled = !_isBusy;
                if (GUILayout.Button("Revert All", EditorStyles.miniButton, GUILayout.Width(72)))
                {
                    RevertAllAsync(skipConfirm: false);
                }
                GUI.enabled = true;
                GUILayout.FlexibleSpace();
                GUILayout.Label($"{entries.Count} file(s)", EditorStyles.miniLabel);
                EditorGUILayout.EndHorizontal();

                const int maxVisible = 200;
                var visibleCount = Math.Min(entries.Count, maxVisible);
                for (var i = 0; i < visibleCount; i++)
                {
                    var entry = entries[i];
                    EditorGUILayout.BeginHorizontal();
                    var badge = entry.ChangeKind switch
                    {
                        LoreFileChangeKind.Added => "[New]",
                        LoreFileChangeKind.Deleted => "[Del]",
                        LoreFileChangeKind.Conflicted => "[!]",
                        _ => "[Edit]"
                    };
                    var fileName = System.IO.Path.GetFileName(entry.Path);
                    var content = new GUIContent($"{badge} {fileName}", entry.Path);
                    if (GUILayout.Button(content, EditorStyles.miniButton, GUILayout.ExpandWidth(true), GUILayout.MinWidth(60)))
                    {
                        LoadDiffAsync(entry.Path, null, null);
                    }
                    if (GUILayout.Button(entry.IsStaged ? "Unstage" : "Stage", EditorStyles.miniButton, GUILayout.Width(54)))
                    {
                        ToggleStageAsync(entry);
                    }
                    if (GUILayout.Button("Revert", EditorStyles.miniButton, GUILayout.Width(48)))
                    {
                        RevertFileAsync(entry, skipConfirm: false);
                    }
                    EditorGUILayout.EndHorizontal();
                }

                if (entries.Count > maxVisible)
                {
                    EditorGUILayout.HelpBox(
                        $"Showing first {maxVisible} of {entries.Count} changes. Add Library/, Temp/, Logs/, and Obj/ to .loreignore.",
                        MessageType.Warning);
                }
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(4);
            GUILayout.Label("Save Point / Checkpoint Message:", EditorStyles.miniBoldLabel);
            _commitMessage = EditorGUILayout.TextArea(_commitMessage, GUILayout.Height(48));
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !_isBusy && !string.IsNullOrWhiteSpace(_commitMessage);
            if (GUILayout.Button("Save Checkpoint"))
            {
                CommitAsync(pushAfter: false);
            }
            if (GUILayout.Button("Save & Upload"))
            {
                CommitAsync(pushAfter: true);
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            GUILayout.Label("Uncommitted WIP Shelves:", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            _shelfLabel = EditorGUILayout.TextField(_shelfLabel);
            if (GUILayout.Button("Shelve WIP", GUILayout.Width(80))) SaveShelf();
            EditorGUILayout.EndHorizontal();
            foreach (var shelf in _shelves)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label($"{shelf.Label} ({shelf.Files.Count})", EditorStyles.miniLabel);
                if (GUILayout.Button("Apply", EditorStyles.miniButton, GUILayout.Width(48))) ApplyShelf(shelf.Id);
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22))) DeleteShelf(shelf.Id);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();

            // Right: Lore VCS diff preview
            EditorGUILayout.BeginVertical(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            _changesDiffView.Draw(_selectedDiff, LoreEditorSettings.Current.externalDiffToolPath);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawHistoryTab()
        {
            var availableHeight = Mathf.Max(300f, position.height - 170f);
            var topHeight = Mathf.Clamp(availableHeight * _historySplitRatio, 150f, availableHeight - 150f);

            // Top pane: full-width Lore VCS Commit Graph & Log table
            _commitGraphView.Draw(
                _commitGraph,
                _branches,
                _status?.Revision,
                _selectedRevision?.Signature,
                topHeight,
                rev => LoadRevisionInfoAsync(rev.Signature),
                RefreshHistoryAsync,
                branchScope =>
                {
                    _historyBranchFilter = branchScope;
                    RefreshHistoryAsync();
                });

            // Horizontal draggable splitter
            var splitterRect = GUILayoutUtility.GetRect(0, 5f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(splitterRect, new Color32(0x18, 0x19, 0x1C, 0xFF));
                EditorGUI.DrawRect(new Rect(splitterRect.x + splitterRect.width * 0.5f - 18f, splitterRect.y + 2f, 36f, 1f), new Color32(0x60, 0x64, 0x70, 0xFF));
            }
            EditorGUIUtility.AddCursorRect(splitterRect, MouseCursor.ResizeVertical);

            var e = Event.current;
            if (e.type == EventType.MouseDown && splitterRect.Contains(e.mousePosition))
            {
                _isDraggingHistorySplitter = true;
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _isDraggingHistorySplitter)
            {
                _historySplitRatio = Mathf.Clamp(_historySplitRatio + e.delta.y / Mathf.Max(1f, availableHeight), 0.22f, 0.72f);
                Repaint();
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _isDraggingHistorySplitter)
            {
                _isDraggingHistorySplitter = false;
                e.Use();
            }

            // Bottom pane: Commit Files (left) | Side-by-Side Diff Viewer (right)
            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));

            EditorGUILayout.BeginVertical(GUILayout.Width(330), GUILayout.ExpandHeight(true));
            _commitInspector.DrawFilesPane(
                _selectedRevision,
                LoadDiffAsync,
                path =>
                {
                    _assetHistoryPath = path;
                    _activeTab = Tab.AssetHistory;
                    RefreshAssetHistoryAsync(path);
                },
                PreviewAvatarAtCommitAsync,
                rev => RollbackToCommitAsync(rev, skipConfirmation: false));
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            _historyDiffView.Draw(_selectedDiff, LoreEditorSettings.Current.externalDiffToolPath);
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawAssetHistoryTab()
        {
            EditorGUILayout.BeginHorizontal();
            _assetHistoryPath = EditorGUILayout.TextField("Asset Path", _assetHistoryPath);
            if (GUILayout.Button("Load History", GUILayout.Width(100)))
            {
                RefreshAssetHistoryAsync(_assetHistoryPath);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(300));
            _historyScroll = EditorGUILayout.BeginScrollView(_historyScroll);
            if (_assetHistory.Count == 0)
            {
                EditorGUILayout.HelpBox("Right-click any asset in Project → Lore VCS → Show Asset History, or enter a path above.", MessageType.Info);
            }
            else
            {
                foreach (var entry in _assetHistory)
                {
                    var label = $"{entry.ShortRevision}  [{entry.ChangeKind}]  {entry.SizeBytes} B";
                    if (GUILayout.Button(label, EditorStyles.miniButton))
                    {
                        LoadDiffAsync(entry.Path, entry.ParentRevision, entry.Revision);
                    }
                }
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            _assetDiffView.Draw(_selectedDiff, LoreEditorSettings.Current.externalDiffToolPath);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawBranchesTab()
        {
            _switchPolicy = (LoreUncommittedPolicy)EditorGUILayout.EnumPopup("Uncommitted Changes", _switchPolicy);
            EditorGUILayout.BeginHorizontal();
            _newBranchName = EditorGUILayout.TextField("New Look / Branch", _newBranchName);
            GUI.enabled = !_isBusy && !string.IsNullOrWhiteSpace(_newBranchName);
            if (GUILayout.Button("Create", GUILayout.Width(80)))
            {
                CreateBranchAsync(_newBranchName.Trim());
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            foreach (var branch in _branches)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUILayout.Label(branch.IsCurrent ? $"● {branch.Name} (Active)" : branch.Name, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUI.enabled = !_isBusy && !branch.IsCurrent;
                if (GUILayout.Button("Switch & Reload Avatar", GUILayout.Width(170)))
                {
                    SwitchBranchAsync(branch.Name, reset: false);
                }
                GUI.enabled = true;
                EditorGUILayout.EndHorizontal();
            }

            _showAdvancedSwitch = EditorGUILayout.Foldout(_showAdvancedSwitch, "Advanced Switch Options");
            if (_showAdvancedSwitch)
            {
                EditorGUILayout.HelpBox("Reset discards local edits on switch. Only use when you intend to lose unsaved asset changes.", MessageType.Warning);
            }
        }

        private void DrawSettingsTab()
        {
            var s = LoreEditorSettings.Current;
            EditorGUI.BeginChangeCheck();
            s.repositoryPathOverride = EditorGUILayout.TextField("Repo Path Override", s.repositoryPathOverride);
            s.pinnedAvatarHierarchyPath = EditorGUILayout.TextField("Pinned Avatar Path", s.pinnedAvatarHierarchyPath);
            s.autoLiveReloadAssist = EditorGUILayout.Toggle("Live Reload Assist", s.autoLiveReloadAssist);
            s.reloadAvatarOnBranchSwitch = EditorGUILayout.Toggle("Reload Avatar on Switch", s.reloadAvatarOnBranchSwitch);
            s.externalDiffToolPath = EditorGUILayout.TextField("External Diff Tool", s.externalDiffToolPath);
            s.externalMergeToolPath = EditorGUILayout.TextField("External Merge Tool", s.externalMergeToolPath);
            EditorGUILayout.Space(8);
            GUILayout.Label("AI Agent / Local MCP Bridge", EditorStyles.boldLabel);
            s.enableMcpBridge = EditorGUILayout.Toggle("Enable Loopback MCP", s.enableMcpBridge);
            s.mcpPort = EditorGUILayout.IntField("MCP Port (127.0.0.1)", s.mcpPort);
            s.mcpBearerToken = EditorGUILayout.PasswordField("Optional Bearer Token", s.mcpBearerToken);
            if (EditorGUI.EndChangeCheck())
            {
                LoreEditorSettings.Save();
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(LoreMcpBridge.IsRunning ? $"● Running: {LoreMcpBridge.EndpointUrl}" : "○ Stopped", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(LoreMcpBridge.IsRunning ? "Stop MCP" : "Start MCP", GUILayout.Width(100)))
            {
                if (LoreMcpBridge.IsRunning) LoreMcpBridge.Stop();
                else LoreMcpBridge.Start();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox($"MCP endpoint: {LoreMcpBridge.EndpointUrl}  (manifest: tools/mcp-tools.json)", MessageType.Info);

            EditorGUILayout.Space(8);
            GUILayout.Label("Native Runtime (lorelib)", EditorStyles.boldLabel);
            var rid = Lore.Unity.Interop.LoreLibraryLoader.ResolveCurrentRid() ?? "unsupported";
            var isLoaded = _client != null && _client.IsNativeAvailable;
            GUILayout.Label(
                isLoaded
                    ? $"● Ready: lorelib {_client!.NativeVersion} ({rid})"
                    : $"○ Missing ({rid})",
                EditorStyles.miniLabel);
            var loadedPath = Lore.Unity.Interop.LoreLibraryLoader.LoadedBinaryPath;
            var cacheRoot = Lore.Unity.Interop.LoreNativeRuntimeManager.GetDefaultCacheRoot();
            GUILayout.Label(
                !string.IsNullOrEmpty(loadedPath) ? $"Loaded: {loadedPath}" : $"Cache: {cacheRoot}",
                EditorStyles.wordWrappedMiniLabel);

            var prevLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 205f;
            try
            {
                EditorGUI.BeginChangeCheck();
                s.autoDownloadNativeRuntime = EditorGUILayout.Toggle("Auto-Download Native Runtime", s.autoDownloadNativeRuntime);
                if (EditorGUI.EndChangeCheck())
                {
                    LoreEditorSettings.Save();
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = prevLabelWidth;
            }

            if (LoreNativeBootstrap.IsDownloading)
            {
                DrawRuntimeDownloadProgressBar();
            }
            else
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Download / Verify Runtime"))
                {
                    _ = LoreNativeBootstrap.EnsureRuntimeInstalledAsync(force: false, interactive: true);
                }
                if (GUILayout.Button("Import Local File…"))
                {
                    PromptImportLocalRuntime();
                }
                if (GUILayout.Button("Open Cache Folder"))
                {
                    if (!System.IO.Directory.Exists(cacheRoot))
                    {
                        System.IO.Directory.CreateDirectory(cacheRoot);
                    }
                    EditorUtility.RevealInFinder(cacheRoot);
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawNativeRuntimeSetupPanel()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            if (LoreNativeBootstrap.IsDownloading)
            {
                DrawRuntimeDownloadProgressBar();
            }
            else
            {
                var msg = !string.IsNullOrEmpty(LoreNativeBootstrap.LastError)
                    ? LoreNativeBootstrap.LastError!
                    : (_client?.AvailabilityDiagnostic ?? "Lore native runtime is not installed yet.");
                EditorGUILayout.HelpBox(msg, MessageType.Warning);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Download Native Runtime Automatically", GUILayout.Height(24)))
                {
                    _ = LoreNativeBootstrap.EnsureRuntimeInstalledAsync(force: false, interactive: false);
                }
                if (GUILayout.Button("Import Local Binary / .nupkg…", GUILayout.Height(24), GUILayout.Width(210)))
                {
                    PromptImportLocalRuntime();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawRuntimeDownloadProgressBar()
        {
            var p = LoreNativeBootstrap.CurrentProgress;
            var pct = p != null ? p.Progress01 : 0.05f;
            var label = p != null ? p.Stage : "Downloading Lore native runtime...";
            if (p != null && p.BytesReceived > 0)
            {
                var rxMb = p.BytesReceived / (1024f * 1024f);
                label = p.TotalBytes.HasValue && p.TotalBytes.Value > 0
                    ? $"{p.Stage} ({rxMb:F1} / {p.TotalBytes.Value / (1024f * 1024f):F1} MB — {pct * 100f:F0}%)"
                    : $"{p.Stage} ({rxMb:F1} MB)";
            }
            var barRect = GUILayoutUtility.GetRect(18, 20, GUILayout.ExpandWidth(true));
            EditorGUI.ProgressBar(barRect, pct, label);
        }

        private void PromptImportLocalRuntime()
        {
            var picked = EditorUtility.OpenFilePanel("Select Lore native binary (.dll, .so, .dylib) or .nupkg", string.Empty, string.Empty);
            if (!string.IsNullOrEmpty(picked))
            {
                _ = LoreNativeBootstrap.ImportLocalRuntimeAsync(picked);
            }
        }

        private async void RefreshStatusAsync(bool scan)
        {
            if (_client == null) return;
            _isBusy = true;
            _progress.Begin(scan ? "Scan Status" : "Refresh Status", scan ? "Scanning workspace..." : "Reading tracked status...");
            try
            {
                var repo = LoreEditorSettings.ResolveRepositoryRoot();
                _status = await _client.GetStatusAsync(repo, scan);
                if (!_status.Success)
                {
                    _bannerMessage = _status.ErrorMessage ?? "Status failed.";
                    _progress.Complete(false, _bannerMessage, _status.ErrorMessage);
                }
                else
                {
                    _progress.Complete(true, $"{_status.Entries.Count} changed file(s)");
                }
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private async void RefreshHistoryAsync()
        {
            if (_client == null) return;
            _isBusy = true;
            try
            {
                var repo = LoreEditorSettings.ResolveRepositoryRoot();
                if (_branches.Count == 0)
                {
                    _branches = await _client.ListBranchesAsync(repo);
                }

                if (string.IsNullOrEmpty(_historyBranchFilter) && _branches.Count > 0)
                {
                    var historiesByBranch = new Dictionary<string, IReadOnlyList<LoreRevisionInfo>>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < _branches.Count; i++)
                    {
                        var b = _branches[i];
                        var list = await _client.GetHistoryAsync(repo, b.Name, 50);
                        historiesByBranch[b.Name] = list;
                    }

                    _mergedHistory = LoreCommitGraphLayout.MergeBranchHistories(_branches, historiesByBranch);
                    _history = _mergedHistory;
                }
                else
                {
                    var branch = string.IsNullOrEmpty(_historyBranchFilter) ? _status?.Branch : _historyBranchFilter;
                    var single = await _client.GetHistoryAsync(repo, branch, 50);
                    var dict = new Dictionary<string, IReadOnlyList<LoreRevisionInfo>>(StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrEmpty(branch))
                    {
                        dict[branch!] = single;
                    }
                    var matchingBranches = _branches.Where(b => string.Equals(b.Name, branch, StringComparison.OrdinalIgnoreCase)).ToList();
                    _mergedHistory = matchingBranches.Count > 0
                        ? LoreCommitGraphLayout.MergeBranchHistories(matchingBranches, dict)
                        : single;
                    _history = _mergedHistory;
                }

                _commitGraph = LoreCommitGraphLayout.Build(_mergedHistory);

                if (_selectedRevision == null && _mergedHistory.Count > 0)
                {
                    LoadRevisionInfoAsync(_mergedHistory[0].Signature);
                }
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private async void PreviewAvatarAtCommitAsync(LoreRevisionInfo revision)
        {
            if (_orchestrator == null || _status == null) return;
            var branchName = string.IsNullOrEmpty(revision.Branch) ? _status.Branch : revision.Branch;
            if (string.IsNullOrEmpty(branchName)) return;

            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin($"Preview Avatar @ {revision.ShortSignature}", "Preparing workspace...");
            try
            {
                if (_shelfService != null && _status.Entries.Count > 0)
                {
                    _progress.Report("Shelving uncommitted changes before preview...", 0.25f);
                    _shelfService.SaveShelf(repo, $"Before previewing {revision.ShortSignature}", _status.Branch, _status.Revision, _status.Entries);
                    _shelves = _shelfService.ListShelves();
                }

                _progress.Report($"Switching to {branchName} @ {revision.ShortSignature} and reloading avatar...", 0.6f);
                var report = await _orchestrator.SwitchAndReloadAsync(
                    repo,
                    new LoreBranchSwitchOptions
                    {
                        Branch = branchName,
                        Revision = revision.Signature,
                        LocalOnly = true
                    },
                    reloadAvatar: true,
                    saveUnsavedScenes: false);

                _bannerMessage = report.Success
                    ? $"Previewing avatar at {revision.ShortSignature}: {report.AvatarReload?.Summary}"
                    : (report.ErrorMessage ?? "Could not preview avatar at commit.");
                _progress.Complete(report.Success, _bannerMessage, report.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: false);
            }
        }

        private async void RefreshBranchesAsync()
        {
            if (_client == null) return;
            _isBusy = true;
            try
            {
                var repo = LoreEditorSettings.ResolveRepositoryRoot();
                _branches = await _client.ListBranchesAsync(repo);
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private async void LoadDiffAsync(string path, string? srcRev, string? dstRev)
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _selectedDiff = await _client.GetFileDiffAsync(repo, path, srcRev, dstRev);
            Repaint();
        }

        private async void LoadRevisionInfoAsync(string revision)
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var info = await _client.GetRevisionInfoAsync(repo, revision, includeDelta: true);
            if (info != null)
            {
                // Preserve branch refs and branch name from merged history row.
                for (var i = 0; i < _mergedHistory.Count; i++)
                {
                    var m = _mergedHistory[i];
                    if (string.Equals(m.Signature, info.Signature, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(info.Branch)) info.Branch = m.Branch;
                        if (info.BranchRefs.Count == 0 && m.BranchRefs.Count > 0) info.BranchRefs = new List<LoreBranchRef>(m.BranchRefs);
                        if (string.IsNullOrEmpty(info.Message)) info.Message = m.Message;
                        if (string.IsNullOrEmpty(info.Author)) info.Author = m.Author;
                        if (string.IsNullOrEmpty(info.Timestamp)) info.Timestamp = m.Timestamp;
                        break;
                    }
                }
            }

            _selectedRevision = info;

            if (_selectedRevision != null && _selectedRevision.ChangedFiles.Count > 0)
            {
                var firstFile = _selectedRevision.ChangedFiles[0].Path;
                _commitInspector.SetSelectedFile(firstFile);
                LoadDiffAsync(firstFile, _selectedRevision.ParentSignature, _selectedRevision.Signature);
            }

            Repaint();
        }

        private async void ToggleStageAsync(LoreStatusEntry entry)
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var res = entry.IsStaged
                ? await _client.UnstageAsync(repo, new[] { entry.Path })
                : await _client.StageAsync(repo, new[] { entry.Path });
            _bannerMessage = res.Success ? res.Message : (res.ErrorMessage ?? "Operation failed.");
            RefreshStatusAsync(scan: false);
        }

        private async void StageAllAsync()
        {
            if (_client == null || _status == null) return;
            var unstaged = _status.Entries.Where(e => !e.IsStaged).Select(e => e.Path).ToList();
            if (unstaged.Count == 0) return;

            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin("Stage All", $"Staging {unstaged.Count} file(s)...");
            try
            {
                var res = await _client.StageAsync(repo, unstaged);
                _bannerMessage = res.Success ? $"Staged {unstaged.Count} file(s)." : (res.ErrorMessage ?? "Stage all failed.");
                _progress.Complete(res.Success, _bannerMessage, res.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: false);
            }
        }

        private async void RevertFileAsync(LoreStatusEntry entry, bool skipConfirm)
        {
            if (_client == null) return;
            if (!skipConfirm && !EditorUtility.DisplayDialog(
                "Revert Uncommitted Change",
                $"Discard local changes to '{entry.Path}' and restore the latest checkpoint version?",
                "Revert",
                "Cancel"))
            {
                return;
            }

            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin("Revert File", $"Restoring '{System.IO.Path.GetFileName(entry.Path)}'...");
            try
            {
                var res = await _client.ResetAsync(repo, new[] { entry.Path });
                _bannerMessage = res.Success ? $"Reverted {System.IO.Path.GetFileName(entry.Path)}." : (res.ErrorMessage ?? "Revert failed.");
                if (res.Success)
                {
                    AssetDatabase.Refresh();
                }
                _progress.Complete(res.Success, _bannerMessage, res.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: true);
            }
        }

        private async void RevertAllAsync(bool skipConfirm)
        {
            if (_client == null || _status == null || _status.Entries.Count == 0) return;
            var paths = _status.Entries.Select(e => e.Path).ToList();
            if (!skipConfirm && !EditorUtility.DisplayDialog(
                "Revert All Uncommitted Changes",
                $"Discard all {paths.Count} uncommitted change(s) and restore the latest checkpoint?",
                "Revert All",
                "Cancel"))
            {
                return;
            }

            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin("Revert All", $"Restoring {paths.Count} file(s)...");
            try
            {
                var res = await _client.ResetAsync(repo, paths);
                _bannerMessage = res.Success ? $"Reverted {paths.Count} file(s)." : (res.ErrorMessage ?? "Revert all failed.");
                if (res.Success)
                {
                    AssetDatabase.Refresh();
                }
                _progress.Complete(res.Success, _bannerMessage, res.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: true);
            }
        }

        private async void RollbackToCommitAsync(LoreRevisionInfo revision, bool skipConfirmation)
        {
            if (_client == null || _orchestrator == null) return;
            var branchName = !string.IsNullOrEmpty(_status?.Branch) ? _status!.Branch : revision.Branch;
            if (string.IsNullOrEmpty(branchName)) return;

            var msgPreview = string.IsNullOrWhiteSpace(revision.Message) ? revision.ShortSignature : revision.Message;
            if (!skipConfirmation && !EditorUtility.DisplayDialog(
                "Rollback Branch to Commit",
                $"Reset branch '{branchName}' to {revision.ShortSignature} (\"{msgPreview}\") and reload working files?",
                "Rollback",
                "Cancel"))
            {
                return;
            }

            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin($"Rollback → {revision.ShortSignature}", $"Resetting '{branchName}'...");
            try
            {
                var resetRes = await _client.ResetBranchAsync(repo, revision.Signature, branchName);
                if (!resetRes.Success)
                {
                    _bannerMessage = resetRes.ErrorMessage ?? "Branch rollback failed.";
                    _progress.Complete(false, _bannerMessage, resetRes.ErrorMessage);
                    return;
                }

                _progress.Report($"Syncing files and reloading avatar on '{branchName}'...", 0.6f);
                var report = await _orchestrator.SwitchAndReloadAsync(
                    repo,
                    new LoreBranchSwitchOptions
                    {
                        Branch = branchName,
                        LocalOnly = true,
                        ResetLocalChanges = true
                    },
                    reloadAvatar: LoreEditorSettings.Current.reloadAvatarOnBranchSwitch,
                    saveUnsavedScenes: true);

                _selectedRevision = null;
                _bannerMessage = report.Success
                    ? $"Rolled back '{branchName}' to {revision.ShortSignature}: {report.AvatarReload?.Summary ?? "Working tree synced."}"
                    : (report.ErrorMessage ?? "Rollback synced with errors.");
                _progress.Complete(report.Success, _bannerMessage, report.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: false);
                RefreshBranchesAsync();
                RefreshHistoryAsync();
            }
        }

        private async void CommitAsync(bool pushAfter)
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin(pushAfter ? "Save & Upload Checkpoint" : "Save Checkpoint", "Committing staged changes...");
            try
            {
                var res = await _client.CommitAsync(repo, _commitMessage);
                if (res.Success)
                {
                    _commitMessage = string.Empty;
                    if (pushAfter)
                    {
                        _progress.Report("Uploading checkpoint to remote...", 0.65f);
                        var pushRes = await _client.PushBranchAsync(repo, _status?.Branch);
                        _bannerMessage = pushRes.Success ? $"Checkpoint saved & uploaded: {pushRes.Message}" : $"Checkpoint saved, push failed: {pushRes.ErrorMessage}";
                        _progress.Complete(pushRes.Success, _bannerMessage, pushRes.ErrorMessage);
                    }
                    else
                    {
                        _bannerMessage = "Checkpoint saved!";
                        _progress.Complete(true, _bannerMessage);
                    }
                }
                else
                {
                    _bannerMessage = res.ErrorMessage ?? "Commit failed.";
                    _progress.Complete(false, _bannerMessage, res.ErrorMessage);
                }
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: false);
                RefreshHistoryAsync();
            }
        }

        private async void PushAsync()
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            _progress.Begin("Upload Branch (Push)", $"Pushing '{_status?.Branch ?? "current"}'...");
            try
            {
                var pushRes = await _client.PushBranchAsync(repo, _status?.Branch);
                _bannerMessage = pushRes.Success ? pushRes.Message : (pushRes.ErrorMessage ?? "Push failed.");
                _progress.Complete(pushRes.Success, _bannerMessage, pushRes.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private async void RefreshAssetHistoryAsync(string path)
        {
            if (_client == null || string.IsNullOrWhiteSpace(path)) return;
            _isBusy = true;
            try
            {
                var repo = LoreEditorSettings.ResolveRepositoryRoot();
                _assetHistory = await _client.GetFileHistoryAsync(repo, path, _status?.Branch, null, 50);
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private void SaveShelf()
        {
            if (_shelfService == null || _status == null || _status.Entries.Count == 0)
            {
                _bannerMessage = "No uncommitted changes to shelve.";
                return;
            }
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var manifest = _shelfService.SaveShelf(repo, _shelfLabel, _status.Branch, _status.Revision, _status.Entries);
            _shelfLabel = string.Empty;
            _shelves = _shelfService.ListShelves();
            _bannerMessage = $"Shelved {manifest.Files.Count} file(s) as '{manifest.Label}'.";
            Repaint();
        }

        private void ApplyShelf(string shelfId)
        {
            if (_shelfService == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var res = _shelfService.ApplyShelf(repo, shelfId);
            _bannerMessage = res.Success ? res.Message : (res.ErrorMessage ?? "Failed to apply shelf.");
            AssetDatabase.Refresh();
            RefreshStatusAsync(scan: true);
        }

        private void DeleteShelf(string shelfId)
        {
            if (_shelfService == null) return;
            _shelfService.DeleteShelf(shelfId);
            _shelves = _shelfService.ListShelves();
            Repaint();
        }

        private async void CreateBranchAsync(string branchName)
        {
            if (_client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var res = await _client.CreateBranchAsync(repo, branchName);
            _bannerMessage = res.Success ? res.Message : (res.ErrorMessage ?? "Branch create failed.");
            if (res.Success) _newBranchName = string.Empty;
            RefreshBranchesAsync();
        }

        private async void SwitchBranchAsync(string branchName, bool reset)
        {
            if (_orchestrator == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            var saveScenes = false;
            if (AvatarReloadService.Instance.HasUnsavedScenes())
            {
                var choice = EditorUtility.DisplayDialogComplex(
                    "Unsaved Scene Changes",
                    $"Save open scenes before switching to '{branchName}'?",
                    "Save & Switch",
                    "Cancel",
                    "Discard & Switch");
                if (choice == 1) return;
                saveScenes = (choice == 0);
            }

            _isBusy = true;
            _progress.Begin($"Switch Branch → {branchName}", "Preparing workspace...");
            try
            {
                if (_switchPolicy == LoreUncommittedPolicy.ShelveAndSwitch && _shelfService != null && _status != null && _status.Entries.Count > 0)
                {
                    _progress.Report("Shelving uncommitted changes...", 0.25f);
                    _shelfService.SaveShelf(repo, $"Before switching to {branchName}", _status.Branch, _status.Revision, _status.Entries);
                    _shelves = _shelfService.ListShelves();
                }

                _progress.Report($"Switching to '{branchName}' and reloading avatar...", 0.55f);
                var shouldReset = reset || _switchPolicy == LoreUncommittedPolicy.DiscardAndReset;
                var report = await _orchestrator.SwitchAndReloadAsync(
                    repo,
                    new LoreBranchSwitchOptions { Branch = branchName, ResetLocalChanges = shouldReset },
                    reloadAvatar: LoreEditorSettings.Current.reloadAvatarOnBranchSwitch,
                    saveUnsavedScenes: saveScenes);
                _bannerMessage = report.Success
                    ? (report.AvatarReload?.Summary ?? $"Switched to '{branchName}'.")
                    : (report.ErrorMessage ?? "Branch switch failed.");
                _progress.Complete(report.Success, _bannerMessage, report.ErrorMessage);
            }
            finally
            {
                _isBusy = false;
                RefreshStatusAsync(scan: false);
                RefreshBranchesAsync();
            }
        }
    }
}
