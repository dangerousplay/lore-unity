#nullable enable
using System.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Artist-friendly diff renderer: shows colorized text hunks with line numbers,
    /// clean binary asset cards (no raw byte gibberish), and truncation guards.
    /// </summary>
    public static class LoreDiffView
    {
        private static readonly Color AddedBg = new Color(0.16f, 0.35f, 0.20f, 0.55f);
        private static readonly Color RemovedBg = new Color(0.42f, 0.16f, 0.18f, 0.55f);
        private static readonly Color HunkBg = new Color(0.20f, 0.26f, 0.36f, 0.70f);

        public static void Draw(LoreDiffResult? diff, ref Vector2 scrollPos, string externalDiffToolPath)
        {
            if (diff == null)
            {
                EditorGUILayout.HelpBox("Select a file to preview its changes.", MessageType.Info);
                return;
            }

            if (!diff.Success)
            {
                EditorGUILayout.HelpBox(diff.ErrorMessage ?? "Could not load diff.", MessageType.Error);
                return;
            }

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(diff.Path, EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            if (!diff.IsBinary && (diff.AddedLineCount > 0 || diff.RemovedLineCount > 0))
            {
                GUILayout.Label($"+{diff.AddedLineCount}  -{diff.RemovedLineCount}  ({diff.Hunks.Count} hunk)", EditorStyles.miniBoldLabel);
                GUILayout.Space(8);
            }
            if (!string.IsNullOrEmpty(diff.SourceRevision) || !string.IsNullOrEmpty(diff.TargetRevision))
            {
                var src = string.IsNullOrEmpty(diff.SourceRevision) ? "current" : Short(diff.SourceRevision!);
                var dst = string.IsNullOrEmpty(diff.TargetRevision) ? "working" : Short(diff.TargetRevision!);
                GUILayout.Label($"{src} → {dst}", EditorStyles.miniLabel);
            }
            if (!string.IsNullOrEmpty(externalDiffToolPath) && GUILayout.Button("Open External", EditorStyles.toolbarButton))
            {
                TryOpenExternal(externalDiffToolPath, diff.Path);
            }
            EditorGUILayout.EndHorizontal();

            if (diff.IsBinary)
            {
                LoreBinaryPreviewView.Draw(diff, LoreEditorSettings.ResolveRepositoryRoot());
                return;
            }

            if (diff.IsTruncated)
            {
                EditorGUILayout.HelpBox(
                    $"Large diff truncated safely ({diff.TotalLines} lines total). Open in an external diff tool for the full patch.",
                    MessageType.Warning);
            }

            if (diff.Hunks.Count == 0)
            {
                EditorGUILayout.HelpBox("No text differences found.", MessageType.Info);
                return;
            }

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            var monoStyle = new GUIStyle(EditorStyles.label)
            {
                richText = false,
                wordWrap = false,
                fontSize = 11
            };

            foreach (var hunk in diff.Hunks)
            {
                DrawLineRect(hunk.Header, HunkBg, monoStyle);
                foreach (var line in hunk.Lines)
                {
                    var oldNum = line.OldLineNumber.HasValue ? line.OldLineNumber.Value.ToString().PadLeft(4) : "    ";
                    var newNum = line.NewLineNumber.HasValue ? line.NewLineNumber.Value.ToString().PadLeft(4) : "    ";
                    var prefix = line.Kind switch
                    {
                        LoreDiffLineKind.Added => "+",
                        LoreDiffLineKind.Removed => "-",
                        LoreDiffLineKind.Header => "\\",
                        _ => " "
                    };

                    var formatted = $"{oldNum} {newNum} {prefix} {line.Text}";
                    if (line.Kind == LoreDiffLineKind.Added) DrawLineRect(formatted, AddedBg, monoStyle);
                    else if (line.Kind == LoreDiffLineKind.Removed) DrawLineRect(formatted, RemovedBg, monoStyle);
                    else GUILayout.Label(formatted, monoStyle);
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private static void DrawLineRect(string text, Color bg, GUIStyle style)
        {
            var rect = GUILayoutUtility.GetRect(new GUIContent(text), style, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, bg);
            }
            GUI.Label(rect, text, style);
        }

        private static string Short(string rev) => rev.Length > 8 ? rev.Substring(0, 8) : rev;

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / (1024.0 * 1024.0):F2} MB";
        }

        private static void TryOpenExternal(string toolPath, string filePath)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = toolPath,
                    Arguments = $"\"{filePath}\"",
                    UseShellExecute = true
                });
            }
            catch
            {
                UnityEngine.Debug.LogWarning($"[Lore] Could not launch external diff tool: {toolPath}");
            }
        }
    }
}
