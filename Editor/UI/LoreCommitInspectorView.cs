#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Artist-friendly commit visualizer showing commit metadata, summary badges,
    /// searchable/filterable list of changed files with asset-type tags, Ping in Project,
    /// and side-by-side inline diff preview.
    /// </summary>
    public sealed class LoreCommitInspectorView
    {
        private enum FileFilter { All, Added, Modified, Deleted, Binary }

        private string _searchQuery = string.Empty;
        private FileFilter _filter = FileFilter.All;
        private string _selectedFilePath = string.Empty;
        private Vector2 _filesScroll;

        public void Draw(
            LoreRevisionInfo? revision,
            LoreDiffResult? activeDiff,
            ref Vector2 diffScroll,
            string externalDiffToolPath,
            Action<string, string?, string?> onSelectFileDiff,
            Action<string> onShowAssetHistory,
            Action<LoreRevisionInfo>? onPreviewAvatarAtCommit = null)
        {
            if (revision == null)
            {
                EditorGUILayout.HelpBox("Select a commit / checkpoint on the left to inspect its changed files and diff.", MessageType.Info);
                return;
            }

            DrawCommitHeaderCard(revision, onPreviewAvatarAtCommit);
            DrawFilterToolbar(revision.ChangedFiles);

            EditorGUILayout.BeginHorizontal();
            // Left pane: filtered commit file list
            EditorGUILayout.BeginVertical(GUILayout.Width(310));
            _filesScroll = EditorGUILayout.BeginScrollView(_filesScroll);
            var shownCount = 0;

            foreach (var file in revision.ChangedFiles)
            {
                if (!MatchesFilter(file)) continue;
                shownCount++;

                var isSelected = string.Equals(_selectedFilePath, file.Path, StringComparison.Ordinal);
                var prevBg = GUI.backgroundColor;
                if (isSelected)
                {
                    GUI.backgroundColor = new Color(0.35f, 0.55f, 0.85f, 1f);
                }

                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUI.backgroundColor = prevBg;

                var typeTag = GetAssetTypeTag(file.Path);
                var changeBadge = GetChangeBadge(file.ChangeKind);
                var fileName = Path.GetFileName(file.Path);
                var label = $"{changeBadge} {typeTag} {fileName}";

                if (GUILayout.Button(new GUIContent(label, file.Path), EditorStyles.label, GUILayout.ExpandWidth(true)))
                {
                    _selectedFilePath = file.Path;
                    onSelectFileDiff(file.Path, revision.ParentSignature, revision.Signature);
                }

                if (GUILayout.Button(new GUIContent("◎", "Show in Project window"), EditorStyles.miniButton, GUILayout.Width(24)))
                {
                    PingProjectAsset(file.Path);
                }

                if (GUILayout.Button(new GUIContent("H", "Show full asset history"), EditorStyles.miniButton, GUILayout.Width(22)))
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
            EditorGUILayout.EndVertical();

            // Right pane: diff preview
            EditorGUILayout.BeginVertical();
            LoreDiffView.Draw(activeDiff, ref diffScroll, externalDiffToolPath);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawCommitHeaderCard(LoreRevisionInfo revision, Action<LoreRevisionInfo>? onPreviewAvatarAtCommit)
        {
            var added = 0;
            var edited = 0;
            var deleted = 0;
            foreach (var f in revision.ChangedFiles)
            {
                if (f.ChangeKind == LoreFileChangeKind.Added) added++;
                else if (f.ChangeKind == LoreFileChangeKind.Deleted) deleted++;
                else edited++;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            var title = string.IsNullOrWhiteSpace(revision.Message) ? "(no checkpoint message)" : revision.Message;
            GUILayout.Label(title, EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (onPreviewAvatarAtCommit != null)
            {
                var prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.25f, 0.62f, 0.95f, 1f);
                if (GUILayout.Button("Preview Avatar at Commit", EditorStyles.miniButton, GUILayout.Width(165)))
                {
                    onPreviewAvatarAtCommit(revision);
                }
                GUI.backgroundColor = prevBg;
            }
            if (GUILayout.Button($"Copy {revision.ShortSignature}", EditorStyles.miniButton, GUILayout.Width(115)))
            {
                EditorGUIUtility.systemCopyBuffer = revision.Signature;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            var authorText = string.IsNullOrEmpty(revision.Author) ? "Unknown author" : revision.Author;
            var timeText = string.IsNullOrEmpty(revision.Timestamp) ? "-" : revision.Timestamp;
            GUILayout.Label($"By {authorText}  •  {timeText}", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{revision.ChangedFiles.Count} file(s):  +{added} New   ~{edited} Edit   -{deleted} Del", EditorStyles.miniBoldLabel);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void DrawFilterToolbar(IReadOnlyList<LoreStatusEntry> files)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            _searchQuery = GUILayout.TextField(_searchQuery, EditorStyles.toolbarSearchField, GUILayout.Width(180));
            if (GUILayout.Toggle(_filter == FileFilter.All, $"All ({files.Count})", EditorStyles.toolbarButton)) _filter = FileFilter.All;
            if (GUILayout.Toggle(_filter == FileFilter.Added, "New", EditorStyles.toolbarButton)) _filter = FileFilter.Added;
            if (GUILayout.Toggle(_filter == FileFilter.Modified, "Edit", EditorStyles.toolbarButton)) _filter = FileFilter.Modified;
            if (GUILayout.Toggle(_filter == FileFilter.Deleted, "Del", EditorStyles.toolbarButton)) _filter = FileFilter.Deleted;
            if (GUILayout.Toggle(_filter == FileFilter.Binary, "Binary", EditorStyles.toolbarButton)) _filter = FileFilter.Binary;
            GUILayout.FlexibleSpace();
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
