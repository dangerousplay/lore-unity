#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Lore VCS Commit Details &amp; Changed Files pane shown in the bottom-left of the History tab:
    /// - Compact commit summary card (title, author, date, Preview Avatar at Commit, Rollback to Commit, Copy Hash)
    /// - Searchable/filterable list of changed files with color-coded statuses &amp; asset-type tags
    /// - Ping in Project (◎) and Asset History (H) actions
    /// </summary>
    public sealed class LoreCommitInspectorView
    {
        private enum FileFilter { All, Added, Modified, Deleted, Binary }

        private static readonly Color AddedColor = new Color32(0x57, 0xB8, 0x6D, 0xFF);
        private static readonly Color ModifiedColor = new Color32(0x6C, 0xB2, 0xF7, 0xFF);
        private static readonly Color DeletedColor = new Color32(0x8A, 0x90, 0x9E, 0xFF);
        private static readonly Color ConflictedColor = new Color32(0xE0, 0x6C, 0x75, 0xFF);
        private static readonly Color SelectedRowBg = new Color32(0x2E, 0x43, 0x6E, 0xFF);

        private string _searchQuery = string.Empty;
        private FileFilter _filter = FileFilter.All;
        private string _selectedFilePath = string.Empty;
        private Vector2 _filesScroll;

        public void SetSelectedFile(string path)
        {
            _selectedFilePath = path ?? string.Empty;
        }

        public void DrawFilesPane(
            LoreRevisionInfo? revision,
            Action<string, string?, string?> onSelectFileDiff,
            Action<string> onShowAssetHistory,
            Action<LoreRevisionInfo>? onPreviewAvatarAtCommit = null,
            Action<LoreRevisionInfo>? onRollbackToCommit = null)
        {
            if (revision == null)
            {
                EditorGUILayout.HelpBox("Select a commit in the graph above to inspect its changed files and diff.", MessageType.Info);
                return;
            }

            DrawCommitHeaderCard(revision, onPreviewAvatarAtCommit, onRollbackToCommit);
            DrawFilterToolbar(revision.ChangedFiles);

            _filesScroll = EditorGUILayout.BeginScrollView(_filesScroll, GUILayout.ExpandHeight(true));
            var shownCount = 0;

            for (var i = 0; i < revision.ChangedFiles.Count; i++)
            {
                var file = revision.ChangedFiles[i];
                if (!MatchesFilter(file)) continue;
                shownCount++;

                var isSelected = string.Equals(_selectedFilePath, file.Path, StringComparison.OrdinalIgnoreCase);
                var rowRect = EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                if (isSelected && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(rowRect, SelectedRowBg);
                }

                var typeTag = GetAssetTypeTag(file.Path);
                var changeBadge = GetChangeBadge(file.ChangeKind);
                var fileName = Path.GetFileName(file.Path);
                var label = $"{changeBadge} {typeTag} {fileName}";

                var labelStyle = new GUIStyle(EditorStyles.label)
                {
                    fontSize = 11,
                    clipping = TextClipping.Clip,
                    wordWrap = false
                };
                labelStyle.normal.textColor = GetStatusColor(file.ChangeKind);

                if (GUILayout.Button(new GUIContent(label, file.Path), labelStyle, GUILayout.ExpandWidth(true)))
                {
                    _selectedFilePath = file.Path;
                    onSelectFileDiff(file.Path, revision.ParentSignature, revision.Signature);
                }

                if (GUILayout.Button(new GUIContent("◎", "Show in Project window"), EditorStyles.miniButton, GUILayout.Width(22)))
                {
                    PingProjectAsset(file.Path);
                }

                if (GUILayout.Button(new GUIContent("H", "Show full asset history"), EditorStyles.miniButton, GUILayout.Width(20)))
                {
                    onShowAssetHistory(file.Path);
                }

                EditorGUILayout.EndHorizontal();

                if (!string.IsNullOrEmpty(file.PreviousPath))
                {
                    GUILayout.Label($"   from: {file.PreviousPath}", EditorStyles.miniLabel);
                }
            }

            if (shownCount == 0)
            {
                EditorGUILayout.HelpBox("No files in this commit match the current filter.", MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        private static void DrawCommitHeaderCard(
            LoreRevisionInfo revision,
            Action<LoreRevisionInfo>? onPreviewAvatarAtCommit,
            Action<LoreRevisionInfo>? onRollbackToCommit)
        {
            var added = 0;
            var edited = 0;
            var deleted = 0;
            for (var i = 0; i < revision.ChangedFiles.Count; i++)
            {
                var k = revision.ChangedFiles[i].ChangeKind;
                if (k == LoreFileChangeKind.Added) added++;
                else if (k == LoreFileChangeKind.Deleted) deleted++;
                else edited++;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            var title = string.IsNullOrWhiteSpace(revision.Message) ? "(no checkpoint message)" : revision.Message;
            var titleStyle = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
            GUILayout.Label(title, titleStyle);

            var authorText = string.IsNullOrEmpty(revision.Author) ? "Local" : revision.Author;
            var timeText = string.IsNullOrEmpty(revision.Timestamp) ? "-" : revision.Timestamp;
            GUILayout.Label($"{authorText}  •  {timeText}", EditorStyles.miniLabel);
            GUILayout.Label($"{revision.ChangedFiles.Count} file(s):  +{added} New   ~{edited} Edit   -{deleted} Del", EditorStyles.miniBoldLabel);

            EditorGUILayout.BeginHorizontal();
            if (onPreviewAvatarAtCommit != null)
            {
                var prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.25f, 0.62f, 0.95f, 1f);
                if (GUILayout.Button("Preview Avatar at Commit", EditorStyles.miniButton))
                {
                    onPreviewAvatarAtCommit(revision);
                }
                GUI.backgroundColor = prevBg;
            }
            if (GUILayout.Button($"Copy {revision.ShortSignature}", EditorStyles.miniButton, GUILayout.Width(104)))
            {
                EditorGUIUtility.systemCopyBuffer = revision.Signature;
            }
            EditorGUILayout.EndHorizontal();

            if (onRollbackToCommit != null)
            {
                var prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.92f, 0.56f, 0.24f, 1f);
                if (GUILayout.Button("Rollback to Commit", EditorStyles.miniButton))
                {
                    onRollbackToCommit(revision);
                }
                GUI.backgroundColor = prevBg;
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawFilterToolbar(IReadOnlyList<LoreStatusEntry> files)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            _searchQuery = GUILayout.TextField(_searchQuery, EditorStyles.toolbarSearchField, GUILayout.ExpandWidth(true));
            if (GUILayout.Toggle(_filter == FileFilter.All, $"All ({files.Count})", EditorStyles.toolbarButton, GUILayout.Width(48))) _filter = FileFilter.All;
            if (GUILayout.Toggle(_filter == FileFilter.Added, "+", EditorStyles.toolbarButton, GUILayout.Width(22))) _filter = FileFilter.Added;
            if (GUILayout.Toggle(_filter == FileFilter.Modified, "~", EditorStyles.toolbarButton, GUILayout.Width(22))) _filter = FileFilter.Modified;
            if (GUILayout.Toggle(_filter == FileFilter.Deleted, "−", EditorStyles.toolbarButton, GUILayout.Width(22))) _filter = FileFilter.Deleted;
            if (GUILayout.Toggle(_filter == FileFilter.Binary, "Bin", EditorStyles.toolbarButton, GUILayout.Width(30))) _filter = FileFilter.Binary;
            EditorGUILayout.EndHorizontal();
        }

        private bool MatchesFilter(LoreStatusEntry entry)
        {
            if (!string.IsNullOrWhiteSpace(_searchQuery) &&
                entry.Path.IndexOf(_searchQuery.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            return _filter switch
            {
                FileFilter.Added => entry.ChangeKind == LoreFileChangeKind.Added,
                FileFilter.Deleted => entry.ChangeKind == LoreFileChangeKind.Deleted,
                FileFilter.Modified => entry.ChangeKind != LoreFileChangeKind.Added && entry.ChangeKind != LoreFileChangeKind.Deleted,
                FileFilter.Binary => LorePathUtils.IsLikelyBinaryExtension(entry.Path),
                _ => true
            };
        }

        private static Color GetStatusColor(LoreFileChangeKind kind) => kind switch
        {
            LoreFileChangeKind.Added => AddedColor,
            LoreFileChangeKind.Deleted => DeletedColor,
            LoreFileChangeKind.Conflicted => ConflictedColor,
            _ => ModifiedColor
        };

        private static string GetChangeBadge(LoreFileChangeKind kind) => kind switch
        {
            LoreFileChangeKind.Added => "[+]",
            LoreFileChangeKind.Deleted => "[-]",
            LoreFileChangeKind.Renamed => "[R]",
            LoreFileChangeKind.Copied => "[C]",
            LoreFileChangeKind.Conflicted => "[!]",
            _ => "[~]"
        };

        private static string GetAssetTypeTag(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".png" or ".jpg" or ".jpeg" or ".tga" or ".psd" or ".exr" => "[TEX]",
                ".fbx" or ".obj" or ".blend" or ".glb" => "[MESH]",
                ".mat" => "[MAT]",
                ".anim" or ".controller" => "[ANIM]",
                ".prefab" => "[PREFAB]",
                ".unity" => "[SCENE]",
                ".cs" => "[CS]",
                ".shader" or ".hlsl" => "[SHDR]",
                ".wav" or ".mp3" or ".ogg" => "[SND]",
                _ => "[FILE]"
            };
        }

        private static void PingProjectAsset(string repoRelativePath)
        {
            var normalized = LorePathUtils.NormalizeRepoRelativePath(repoRelativePath);
            var assetsIdx = normalized.IndexOf("Assets/", StringComparison.OrdinalIgnoreCase);
            var unityPath = assetsIdx >= 0 ? normalized.Substring(assetsIdx) : normalized;
            var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(unityPath);
            if (obj != null)
            {
                EditorGUIUtility.PingObject(obj);
                Selection.activeObject = obj;
            }
        }
    }
}
