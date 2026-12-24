#nullable enable
using System;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// IntelliJ IDEA Darcula-style diff viewer featuring:
    /// - Side-by-Side (default) and Unified view toggle
    /// - Prev/Next change navigation with Change k/N counter
    /// - Ignore Whitespace toggle &amp; colored +N -M ~K stats
    /// - Exact intraline word/token highlights computed via LoreSideBySideDiffBuilder
    /// - Synchronized dual panes with center connector gutter &amp; right-edge overview minimap
    /// - Automatic delegation to LoreBinaryPreviewView for binary assets
    /// </summary>
    public sealed class LoreDiffView
    {
        private enum ViewMode { SideBySide, Unified }

        private const float LineHeight = 19f;
        private const float GutterWidth = 38f;
        private const float CenterStripWidth = 22f;
        private const float MinimapWidth = 10f;
        private const float PaneHeaderHeight = 20f;

        // JetBrains Darcula palette
        private static readonly Color EditorBg = new Color32(0x1E, 0x1F, 0x22, 0xFF);
        private static readonly Color GutterBg = new Color32(0x26, 0x28, 0x2E, 0xFF);
        private static readonly Color CenterBg = new Color32(0x23, 0x25, 0x2A, 0xFF);
        private static readonly Color PaneHeaderBg = new Color32(0x2B, 0x2D, 0x30, 0xFF);
        private static readonly Color FillerBg = new Color32(0x22, 0x24, 0x28, 0xFF);
        private static readonly Color HunkBg = new Color32(0x26, 0x32, 0x44, 0xFF);

        private static readonly Color AddedBg = new Color32(0x24, 0x3B, 0x2E, 0xFF);
        private static readonly Color AddedInline = new Color32(0x33, 0x69, 0x47, 0xFF);
        private static readonly Color AddedAccent = new Color32(0x49, 0x9C, 0x54, 0xFF);

        private static readonly Color RemovedBg = new Color32(0x42, 0x26, 0x29, 0xFF);
        private static readonly Color RemovedInline = new Color32(0x6E, 0x34, 0x39, 0xFF);
        private static readonly Color RemovedAccent = new Color32(0xC7, 0x54, 0x50, 0xFF);

        private static readonly Color ModifiedCenter = new Color32(0x35, 0x53, 0x7A, 0xFF);
        private static readonly Color ModifiedAccent = new Color32(0x4C, 0x9E, 0xFF, 0xFF);

        private static readonly Color TextPrimary = new Color32(0xE0, 0xE2, 0xE6, 0xFF);
        private static readonly Color TextMuted = new Color32(0x78, 0x7E, 0x8C, 0xFF);
        private static readonly Color HunkText = new Color32(0x9E, 0xC1, 0xF7, 0xFF);

        private ViewMode _mode = ViewMode.SideBySide;
        private bool _ignoreWhitespace;
        private int _currentChangeIndex;
        private Vector2 _scrollPos;
        private float _lastViewportHeight = 320f;

        private LoreDiffResult? _cachedDiff;
        private bool _cachedIgnoreWs;
        private LoreSideBySideDocument _cachedDoc = new LoreSideBySideDocument();

        private Font? _monoFont;
        private GUIStyle? _codeStyle;
        private GUIStyle? _gutterStyle;
        private GUIStyle? _hunkStyle;
        private GUIStyle? _centerGlyphStyle;
        private GUIStyle? _statAddedStyle;
        private GUIStyle? _statRemovedStyle;
        private GUIStyle? _statModifiedStyle;

        public void Draw(LoreDiffResult? diff, string externalDiffToolPath)
        {
            EnsureStyles();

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

            EnsureDocumentCached(diff);

            // 1. IntelliJ Diff Toolbar
            DrawToolbar(diff, externalDiffToolPath);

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

            if (_mode == ViewMode.SideBySide)
            {
                DrawSideBySide(diff);
            }
            else
            {
                DrawUnified(diff);
            }
        }

        private void EnsureDocumentCached(LoreDiffResult diff)
        {
            if (ReferenceEquals(_cachedDiff, diff) && _cachedIgnoreWs == _ignoreWhitespace)
            {
                return;
            }

            _cachedDiff = diff;
            _cachedIgnoreWs = _ignoreWhitespace;
            _cachedDoc = LoreSideBySideDiffBuilder.Build(diff, _ignoreWhitespace);
            _currentChangeIndex = _cachedDoc.ChangeBlockStartRows.Count > 0 ? 0 : -1;
            _scrollPos = Vector2.zero;
        }

        private void DrawToolbar(LoreDiffResult diff, string externalDiffToolPath)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            // File name
            GUILayout.Label(diff.Path, EditorStyles.boldLabel);
            GUILayout.Space(8);

            if (!diff.IsBinary)
            {
                // Side-by-Side / Unified segmented toggle
                if (GUILayout.Toggle(_mode == ViewMode.SideBySide, "Side-by-Side", EditorStyles.toolbarButton)) _mode = ViewMode.SideBySide;
                if (GUILayout.Toggle(_mode == ViewMode.Unified, "Unified", EditorStyles.toolbarButton)) _mode = ViewMode.Unified;

                GUILayout.Space(6);

                // Prev / Next change buttons
                var blockCount = _cachedDoc.ChangeBlockStartRows.Count;
                GUI.enabled = blockCount > 0;
                if (GUILayout.Button("↑", EditorStyles.toolbarButton, GUILayout.Width(22)))
                {
                    NavigateChange(-1);
                }
                if (GUILayout.Button("↓", EditorStyles.toolbarButton, GUILayout.Width(22)))
                {
                    NavigateChange(+1);
                }
                GUI.enabled = true;

                var counterText = blockCount > 0 ? $"Change {_currentChangeIndex + 1}/{blockCount}" : "0 changes";
                GUILayout.Label(counterText, EditorStyles.miniLabel);

                GUILayout.Space(6);
                var nextIgnoreWs = GUILayout.Toggle(_ignoreWhitespace, "Ignore WS", EditorStyles.toolbarButton);
                if (nextIgnoreWs != _ignoreWhitespace)
                {
                    _ignoreWhitespace = nextIgnoreWs;
                    EnsureDocumentCached(diff);
                }

                GUILayout.FlexibleSpace();

                // Colored stats summary
                if (_cachedDoc.AddedCount > 0) GUILayout.Label($"+{_cachedDoc.AddedCount}", _statAddedStyle!);
                if (_cachedDoc.RemovedCount > 0) GUILayout.Label($"−{_cachedDoc.RemovedCount}", _statRemovedStyle!);
                if (_cachedDoc.ModifiedCount > 0) GUILayout.Label($"~{_cachedDoc.ModifiedCount}", _statModifiedStyle!);
                GUILayout.Space(6);
            }
            else
            {
                GUILayout.FlexibleSpace();
            }

            if (!string.IsNullOrEmpty(externalDiffToolPath) && GUILayout.Button("Open External", EditorStyles.toolbarButton))
            {
                TryOpenExternal(externalDiffToolPath, diff.Path);
            }

            EditorGUILayout.EndHorizontal();
        }

        private void NavigateChange(int delta)
        {
            var blocks = _cachedDoc.ChangeBlockStartRows;
            if (blocks.Count == 0) return;

            _currentChangeIndex = (_currentChangeIndex + delta + blocks.Count) % blocks.Count;
            var targetRow = blocks[_currentChangeIndex];
            var targetY = targetRow * LineHeight - _lastViewportHeight * 0.35f;
            _scrollPos.y = Mathf.Max(0f, targetY);
        }

        private void DrawSideBySide(LoreDiffResult diff)
        {
            // Pane Header Strip
            var headerRect = GUILayoutUtility.GetRect(0, PaneHeaderHeight, GUILayout.ExpandWidth(true));
            var usableHeaderW = headerRect.width - MinimapWidth - CenterStripWidth;
            var halfW = Mathf.Max(60f, usableHeaderW * 0.5f);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(headerRect, PaneHeaderBg);
                EditorGUI.DrawRect(new Rect(headerRect.x, headerRect.yMax - 1f, headerRect.width, 1f), new Color32(0x14, 0x15, 0x18, 0xFF));
            }

            var leftLabel = $"Before: {(string.IsNullOrEmpty(diff.SourceRevision) ? "current" : Short(diff.SourceRevision!))}";
            var rightLabel = $"After: {(string.IsNullOrEmpty(diff.TargetRevision) ? "working" : Short(diff.TargetRevision!))}";
            GUI.Label(new Rect(headerRect.x + 8f, headerRect.y, halfW - 12f, headerRect.height), leftLabel, EditorStyles.miniBoldLabel);
            GUI.Label(new Rect(headerRect.x + halfW + CenterStripWidth + 8f, headerRect.y, halfW - 12f, headerRect.height), rightLabel, EditorStyles.miniBoldLabel);

            // Synchronized ScrollView + far-right overview minimap
            var rows = _cachedDoc.Rows;
            var totalHeight = Math.Max(LineHeight, rows.Count * LineHeight + 8f);

            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            var area = GUILayoutUtility.GetRect(0, totalHeight, GUILayout.ExpandWidth(true));

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, EditorBg);
            }

            var contentW = Mathf.Max(120f, area.width - CenterStripWidth);
            var sideW = contentW * 0.5f;
            var leftPaneX = area.x;
            var centerX = area.x + sideW;
            var rightPaneX = centerX + CenterStripWidth;

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var y = area.y + i * LineHeight;

                if (row.Kind == LoreSideBySideRowKind.HunkHeader || row.Kind == LoreSideBySideRowKind.Info)
                {
                    var fullRect = new Rect(area.x, y, area.width, LineHeight);
                    if (Event.current.type == EventType.Repaint)
                    {
                        EditorGUI.DrawRect(fullRect, HunkBg);
                    }
                    GUI.Label(new Rect(fullRect.x + 8f, y, fullRect.width - 12f, LineHeight), row.LeftText, _hunkStyle!);
                    continue;
                }

                var leftBg = row.Kind switch
                {
                    LoreSideBySideRowKind.Removed => RemovedBg,
                    LoreSideBySideRowKind.Modified => RemovedBg,
                    LoreSideBySideRowKind.Added => FillerBg,
                    _ => EditorBg
                };
                var rightBg = row.Kind switch
                {
                    LoreSideBySideRowKind.Added => AddedBg,
                    LoreSideBySideRowKind.Modified => AddedBg,
                    LoreSideBySideRowKind.Removed => FillerBg,
                    _ => EditorBg
                };

                var leftRect = new Rect(leftPaneX, y, sideW, LineHeight);
                var centerRect = new Rect(centerX, y, CenterStripWidth, LineHeight);
                var rightRect = new Rect(rightPaneX, y, sideW, LineHeight);

                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(new Rect(leftRect.x, y, GutterWidth, LineHeight), GutterBg);
                    EditorGUI.DrawRect(new Rect(leftRect.x + GutterWidth, y, sideW - GutterWidth, LineHeight), leftBg);
                    EditorGUI.DrawRect(centerRect, row.Kind == LoreSideBySideRowKind.Modified ? ModifiedCenter : CenterBg);
                    EditorGUI.DrawRect(new Rect(rightRect.x, y, GutterWidth, LineHeight), GutterBg);
                    EditorGUI.DrawRect(new Rect(rightRect.x + GutterWidth, y, sideW - GutterWidth, LineHeight), rightBg);

                    // Crisp 2px accent bars
                    if (row.Kind == LoreSideBySideRowKind.Removed || row.Kind == LoreSideBySideRowKind.Modified)
                    {
                        EditorGUI.DrawRect(new Rect(leftRect.x, y, 2.5f, LineHeight), RemovedAccent);
                    }
                    if (row.Kind == LoreSideBySideRowKind.Added || row.Kind == LoreSideBySideRowKind.Modified)
                    {
                        EditorGUI.DrawRect(new Rect(rightRect.x, y, 2.5f, LineHeight), AddedAccent);
                    }

                    // Intraline highlights BEFORE drawing text
                    if (row.LeftHighlight.HasSpan)
                    {
                        DrawIntralineHighlight(leftRect.x + GutterWidth + 5f, y, row.LeftText, row.LeftHighlight, RemovedInline);
                    }
                    if (row.RightHighlight.HasSpan)
                    {
                        DrawIntralineHighlight(rightRect.x + GutterWidth + 5f, y, row.RightText, row.RightHighlight, AddedInline);
                    }
                }

                // Gutter line numbers
                if (row.LeftLineNumber.HasValue)
                {
                    GUI.Label(new Rect(leftRect.x + 2f, y, GutterWidth - 6f, LineHeight), row.LeftLineNumber.Value.ToString(), _gutterStyle!);
                }
                if (row.RightLineNumber.HasValue)
                {
                    GUI.Label(new Rect(rightRect.x + 2f, y, GutterWidth - 6f, LineHeight), row.RightLineNumber.Value.ToString(), _gutterStyle!);
                }

                // Center change glyph
                if (row.Kind == LoreSideBySideRowKind.Modified)
                {
                    GUI.Label(centerRect, "→", _centerGlyphStyle!);
                }
                else if (row.Kind == LoreSideBySideRowKind.Added)
                {
                    GUI.Label(centerRect, "+", _centerGlyphStyle!);
                }
                else if (row.Kind == LoreSideBySideRowKind.Removed)
                {
                    GUI.Label(centerRect, "−", _centerGlyphStyle!);
                }

                // Code text cells
                var textW = Mathf.Max(20f, sideW - GutterWidth - 8f);
                if (!string.IsNullOrEmpty(row.LeftText))
                {
                    GUI.Label(new Rect(leftRect.x + GutterWidth + 5f, y, textW, LineHeight), row.LeftText, _codeStyle!);
                }
                if (!string.IsNullOrEmpty(row.RightText))
                {
                    GUI.Label(new Rect(rightRect.x + GutterWidth + 5f, y, textW, LineHeight), row.RightText, _codeStyle!);
                }
            }

            EditorGUILayout.EndScrollView();

            // Overview Minimap (far right, clickable)
            var mapRect = GUILayoutUtility.GetRect(MinimapWidth, 10f, GUILayout.Width(MinimapWidth), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                _lastViewportHeight = mapRect.height;
                EditorGUI.DrawRect(mapRect, GutterBg);
                if (rows.Count > 0)
                {
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var kind = rows[i].Kind;
                        if (kind == LoreSideBySideRowKind.Unchanged ||
                            kind == LoreSideBySideRowKind.HunkHeader ||
                            kind == LoreSideBySideRowKind.Info)
                        {
                            continue;
                        }

                        var tickColor = kind == LoreSideBySideRowKind.Added
                            ? AddedAccent
                            : kind == LoreSideBySideRowKind.Removed
                                ? RemovedAccent
                                : ModifiedAccent;
                        var tickY = mapRect.y + (i / (float)rows.Count) * mapRect.height;
                        EditorGUI.DrawRect(new Rect(mapRect.x + 1f, tickY, mapRect.width - 2f, 2.5f), tickColor);
                    }
                }
            }
            else if (Event.current.type == EventType.MouseDown && mapRect.Contains(Event.current.mousePosition) && rows.Count > 0)
            {
                var rel = Mathf.Clamp01((Event.current.mousePosition.y - mapRect.y) / Mathf.Max(1f, mapRect.height));
                _scrollPos.y = Mathf.Max(0f, rel * totalHeight - _lastViewportHeight * 0.5f);
                Event.current.Use();
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawUnified(LoreDiffResult diff)
        {
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            foreach (var hunk in diff.Hunks)
            {
                var hRect = GUILayoutUtility.GetRect(0, LineHeight, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(hRect, HunkBg);
                }
                GUI.Label(new Rect(hRect.x + 8f, hRect.y, hRect.width - 12f, LineHeight), hunk.Header, _hunkStyle!);

                foreach (var line in hunk.Lines)
                {
                    var r = GUILayoutUtility.GetRect(0, LineHeight, GUILayout.ExpandWidth(true));
                    var bg = line.Kind switch
                    {
                        LoreDiffLineKind.Added => AddedBg,
                        LoreDiffLineKind.Removed => RemovedBg,
                        _ => EditorBg
                    };

                    if (Event.current.type == EventType.Repaint)
                    {
                        EditorGUI.DrawRect(new Rect(r.x, r.y, GutterWidth * 2f, LineHeight), GutterBg);
                        EditorGUI.DrawRect(new Rect(r.x + GutterWidth * 2f, r.y, r.width - GutterWidth * 2f, LineHeight), bg);
                        if (line.Kind == LoreDiffLineKind.Added)
                        {
                            EditorGUI.DrawRect(new Rect(r.x, r.y, 2.5f, LineHeight), AddedAccent);
                        }
                        else if (line.Kind == LoreDiffLineKind.Removed)
                        {
                            EditorGUI.DrawRect(new Rect(r.x, r.y, 2.5f, LineHeight), RemovedAccent);
                        }
                    }

                    if (line.OldLineNumber.HasValue)
                    {
                        GUI.Label(new Rect(r.x + 2f, r.y, GutterWidth - 6f, LineHeight), line.OldLineNumber.Value.ToString(), _gutterStyle!);
                    }
                    if (line.NewLineNumber.HasValue)
                    {
                        GUI.Label(new Rect(r.x + GutterWidth + 2f, r.y, GutterWidth - 6f, LineHeight), line.NewLineNumber.Value.ToString(), _gutterStyle!);
                    }

                    var prefix = line.Kind switch
                    {
                        LoreDiffLineKind.Added => "+ ",
                        LoreDiffLineKind.Removed => "- ",
                        _ => "  "
                    };
                    GUI.Label(
                        new Rect(r.x + GutterWidth * 2f + 6f, r.y, Mathf.Max(20f, r.width - GutterWidth * 2f - 10f), LineHeight),
                        prefix + line.Text,
                        _codeStyle!);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawIntralineHighlight(float textStartX, float y, string fullText, LoreIntralineSpan span, Color color)
        {
            if (span.Start < 0 || span.Length <= 0 || span.Start >= fullText.Length) return;
            var clampedLen = Math.Min(span.Length, fullText.Length - span.Start);
            var prefix = fullText.Substring(0, span.Start);
            var segment = fullText.Substring(span.Start, clampedLen);

            var prefixW = prefix.Length > 0 ? _codeStyle!.CalcSize(new GUIContent(prefix)).x : 0f;
            var segW = _codeStyle!.CalcSize(new GUIContent(segment)).x;
            EditorGUI.DrawRect(new Rect(textStartX + prefixW, y + 1f, Mathf.Max(4f, segW), LineHeight - 2f), color);
        }

        private void EnsureStyles()
        {
            if (_codeStyle != null) return;

            _monoFont = Font.CreateDynamicFontFromOSFont(
                new[] { "JetBrains Mono", "Cascadia Mono", "Consolas", "DejaVu Sans Mono", "Courier New" },
                11);

            _codeStyle = new GUIStyle(EditorStyles.label)
            {
                font = _monoFont,
                fontSize = 11,
                richText = false,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _codeStyle.normal.textColor = TextPrimary;

            _gutterStyle = new GUIStyle(EditorStyles.label)
            {
                font = _monoFont,
                fontSize = 10,
                alignment = TextAnchor.MiddleRight,
                padding = new RectOffset(0, 2, 0, 0)
            };
            _gutterStyle.normal.textColor = TextMuted;

            _hunkStyle = new GUIStyle(EditorStyles.label)
            {
                font = _monoFont,
                fontSize = 10,
                alignment = TextAnchor.MiddleLeft
            };
            _hunkStyle.normal.textColor = HunkText;

            _centerGlyphStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter
            };
            _centerGlyphStyle.normal.textColor = TextPrimary;

            _statAddedStyle = new GUIStyle(EditorStyles.miniBoldLabel);
            _statAddedStyle.normal.textColor = AddedAccent;

            _statRemovedStyle = new GUIStyle(EditorStyles.miniBoldLabel);
            _statRemovedStyle.normal.textColor = RemovedAccent;

            _statModifiedStyle = new GUIStyle(EditorStyles.miniBoldLabel);
            _statModifiedStyle.normal.textColor = ModifiedAccent;
        }

        private static string Short(string rev) => rev.Length > 8 ? rev.Substring(0, 8) : rev;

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
