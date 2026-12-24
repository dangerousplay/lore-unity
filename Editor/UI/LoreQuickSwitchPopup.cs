#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Compact artist-friendly popup window for one-click branch switching with avatar reload.
    /// Open via Window → Lore VCS → Quick Switch Branch...
    /// </summary>
    public sealed class LoreQuickSwitchPopup : EditorWindow
    {
        private LoreNativeClient? _client;
        private BranchSwitchOrchestrator? _orchestrator;
        private IReadOnlyList<LoreBranchInfo> _branches = Array.Empty<LoreBranchInfo>();
        private LoreUncommittedPolicy _policy = LoreUncommittedPolicy.KeepInPlace;
        private string _statusMessage = "Loading branches...";
        private bool _isBusy;

        public static void ShowPopupWindow()
        {
            var win = GetWindow<LoreQuickSwitchPopup>(true, "Quick Switch Look / Branch", true);
            win.minSize = new Vector2(360, 260);
            win.maxSize = new Vector2(520, 480);
            win.ShowUtility();
        }

        private void OnEnable()
        {
            _client = new LoreNativeClient();
            _orchestrator = new BranchSwitchOrchestrator(
                _client,
                AvatarReloadService.Instance,
                AvatarReloadService.Instance.SavePendingReload,
                AvatarReloadService.Instance.ClearPendingReload);
            LoadBranchesAsync();
        }

        private void OnDisable()
        {
            _client?.Dispose();
            _client = null;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Switch Look / Branch", EditorStyles.boldLabel);
            _policy = (LoreUncommittedPolicy)EditorGUILayout.EnumPopup("Uncommitted Changes", _policy);
            EditorGUILayout.Space(4);

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                EditorGUILayout.HelpBox(_statusMessage, MessageType.Info);
            }

            foreach (var branch in _branches)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUILayout.Label(branch.IsCurrent ? $"● {branch.Name}" : branch.Name, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                GUI.enabled = !_isBusy && !branch.IsCurrent;
                if (GUILayout.Button("Switch & Reload", GUILayout.Width(130)))
                {
                    SwitchAsync(branch.Name);
                }
                GUI.enabled = true;
                EditorGUILayout.EndHorizontal();
            }
        }

        private async void LoadBranchesAsync()
        {
            if (_client == null) return;
            _isBusy = true;
            try
            {
                var repo = LoreEditorSettings.ResolveRepositoryRoot();
                _branches = await _client.ListBranchesAsync(repo);
                _statusMessage = _branches.Count == 0 ? "No branches found." : "Select a branch to switch and reload the active VRChat avatar.";
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }

        private async void SwitchAsync(string branchName)
        {
            if (_orchestrator == null || _client == null) return;
            var repo = LoreEditorSettings.ResolveRepositoryRoot();
            _isBusy = true;
            try
            {
                if (_policy == LoreUncommittedPolicy.ShelveAndSwitch)
                {
                    var st = await _client.GetStatusAsync(repo, scan: true);
                    if (st.Success && st.Entries.Count > 0)
                    {
                        var projectRoot = System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                        var shelf = new LoreShelfService(System.IO.Path.Combine(projectRoot, "UserSettings", "LoreShelves"));
                        shelf.SaveShelf(repo, $"Before switching to {branchName}", st.Branch, st.Revision, st.Entries);
                    }
                }

                var report = await _orchestrator.SwitchAndReloadAsync(
                    repo,
                    new LoreBranchSwitchOptions
                    {
                        Branch = branchName,
                        ResetLocalChanges = (_policy == LoreUncommittedPolicy.DiscardAndReset)
                    },
                    reloadAvatar: LoreEditorSettings.Current.reloadAvatarOnBranchSwitch);

                _statusMessage = report.Success
                    ? (report.AvatarReload?.Summary ?? $"Switched to '{branchName}'.")
                    : (report.ErrorMessage ?? "Branch switch failed.");

                if (report.Success)
                {
                    Close();
                }
            }
            finally
            {
                _isBusy = false;
                Repaint();
            }
        }
    }
}
