#nullable enable
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// IntelliJ IDEA Darcula-style Commit Graph &amp; Log table renderer featuring:
    /// - Log filter bar (search + branch scope dropdown + refresh + stats)
    /// - Column headers (Graph &amp; Message | Author | Date | Hash)
    /// - 8-color smooth cubic Bezier branch/merge rails &amp; cutout/hollow/HEAD commit nodes
    /// - Inline rounded branch/ref pills (HEAD -> current, slate-blue for others)
    /// - Zebra rows, hover/selection highlighting, and keyboard Up/Down navigation
    /// </summary>
    public sealed class LoreCommitGraphView
    {
        private const float HeaderHeight = 22f;
        private const float RowHeight = 26f;
        private const float LaneSpacing = 16f;
        private const float LeftPadding = 14f;
        private const float NodeRadius = 4.2f;
        private const float AuthorColWidth = 96f;
        private const float DateColWidth = 118f;
        private const float HashColWidth = 76f;

        private static readonly Color[] Palette =
        {
            new Color32(0x4C, 0x9E, 0xFF, 0xFF), // Blue
            new Color32(0x49, 0xB9, 0x70, 0xFF), // Emerald
            new Color32(0xF5, 0x9E, 0x42, 0xFF), // Orange
            new Color32(0xB6, 0x78, 0xFF, 0xFF), // Purple
            new Color32(0xF2, 0x6D, 0x7D, 0xFF), // Rose
            new Color32(0x38, 0xC6, 0xD0, 0xFF), // Cyan
            new Color32(0xE5, 0xC0, 0x4B, 0xFF), // Gold
            new Color32(0x45, 0xC4, 0xA0, 0xFF)  // Teal
        };

        private static readonly Color HeaderBg = new Color32(0x2B, 0x2D, 0x30, 0xFF);
        private static readonly Color HeaderBorder = new Color32(0x1E, 0x1F, 0x22, 0xFF);
        private static readonly Color RowEvenBg = new Color32(0x2B, 0x2D, 0x30, 0xFF);
        private static readonly Color RowOddBg = new Color32(0x2F, 0x31, 0x36, 0xFF);
        private static readonly Color RowHoverBg = new Color32(0x39, 0x3C, 0x43, 0xFF);
        private static readonly Color RowSelectedBg = new Color32(0x2E, 0x43, 0x6E, 0xFF);
        private static readonly Color RowSeparator = new Color32(0x23, 0x25, 0x29, 0xFF);
        private static readonly Color NodeCutout = new Color32(0x2B, 0x2D, 0x30, 0xFF);
        private static readonly Color HeadOuterRing = new Color32(0x9E, 0xF0, 0xB8, 0xFF);

        private static readonly Color HeadPillFill = new Color32(0x2B, 0x5B, 0x3F, 0xFF);
        private static readonly Color HeadPillBorder = new Color32(0x49, 0xB9, 0x70, 0xFF);
        private static readonly Color BranchPillFill = new Color32(0x2C, 0x3E, 0x5A, 0xFF);
        private static readonly Color BranchPillBorder = new Color32(0x4C, 0x9E, 0xFF, 0xFF);

        private static readonly Color PrimaryText = new Color32(0xE6, 0xE8, 0xED, 0xFF);
        private static readonly Color MutedText = new Color32(0x9A, 0xA0, 0xAC, 0xFF);
        private static readonly Color HeaderText = new Color32(0xB4, 0xB8, 0xC2, 0xFF);

        private string _searchQuery = string.Empty;
        private int _selectedBranchScopeIndex; // 0 = All Branches
        private Vector2 _scrollPos;
        private Font? _monoFont;
        private GUIStyle? _msgStyle;
        private GUIStyle? _metaStyle;
        private GUIStyle? _hashStyle;
        private GUIStyle? _pillStyle;
        private GUIStyle? _headerStyle;

        public string SelectedBranchScope(IReadOnlyList<LoreBranchInfo> branches)
        {
            if (_selectedBranchScopeIndex <= 0 || _selectedBranchScopeIndex > branches.Count)
            {
                return string.Empty; // All Branches
            }
            return branches[_selectedBranchScopeIndex - 1].Name;
        }

        public void Draw(
            LoreCommitGraph graph,
            IReadOnlyList<LoreBranchInfo> branches,
            string? headRevisionSignature,
            string? selectedSignature,
            float height,
            Action<LoreRevisionInfo> onSelectRevision,
            Action onRefreshRequested,
            Action<string> onBranchScopeChanged)
        {
            EnsureStyles();

            EditorGUILayout.BeginVertical(GUILayout.Height(Mathf.Max(140f, height)), GUILayout.ExpandWidth(true));

            // 1. Top Log Filter Bar
            DrawFilterToolbar(graph, branches, onRefreshRequested, onBranchScopeChanged);

            // 2. Column Header Strip
            var headerRect = GUILayoutUtility.GetRect(0, HeaderHeight, GUILayout.ExpandWidth(true));
            DrawColumnHeaders(headerRect);

            // 3. Determine visible rows (when filtering by search query, keep matching rows)
            var visibleNodes = FilterNodes(graph.Nodes);
            var isFiltered = !string.IsNullOrWhiteSpace(_searchQuery);

            if (graph.Nodes.Count == 0)
            {
                var emptyRect = GUILayoutUtility.GetRect(0, 60, GUILayout.ExpandWidth(true));
                EditorGUI.DrawRect(emptyRect, RowEvenBg);
                GUI.Label(emptyRect, "No commits found on this branch yet.", EditorStyles.centeredGreyMiniLabel);
                EditorGUILayout.EndVertical();
                return;
            }

            if (visibleNodes.Count == 0)
            {
                var emptyRect = GUILayoutUtility.GetRect(0, 60, GUILayout.ExpandWidth(true));
                EditorGUI.DrawRect(emptyRect, RowEvenBg);
                GUI.Label(emptyRect, $"No commits match '{_searchQuery}'.", EditorStyles.centeredGreyMiniLabel);
                EditorGUILayout.EndVertical();
                return;
            }

            // Handle keyboard Up/Down navigation
            HandleKeyboardNavigation(visibleNodes, selectedSignature, onSelectRevision);

            var laneCount = Math.Max(1, graph.MaxLaneCount);
            var graphColWidth = isFiltered ? 22f : LeftPadding * 2f + Math.Max(1, laneCount - 1) * LaneSpacing + 10f;
            var totalHeight = visibleNodes.Count * RowHeight + 4f;

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            var area = GUILayoutUtility.GetRect(0, totalHeight, GUILayout.ExpandWidth(true));

            // Draw rows background + separators + handle mouse clicks
            for (var i = 0; i < visibleNodes.Count; i++)
            {
                var node = visibleNodes[i];
                var rowRect = new Rect(area.x, area.y + i * RowHeight, area.width, RowHeight);
                var isSelected = !string.IsNullOrEmpty(selectedSignature) &&
                                 string.Equals(node.Revision.Signature, selectedSignature, StringComparison.OrdinalIgnoreCase);

                if (Event.current.type == EventType.Repaint)
                {
                    var bg = isSelected
                        ? RowSelectedBg
                        : rowRect.Contains(Event.current.mousePosition)
                            ? RowHoverBg
                            : (i % 2 == 0 ? RowEvenBg : RowOddBg);
                    EditorGUI.DrawRect(rowRect, bg);
                    EditorGUI.DrawRect(new Rect(rowRect.x, rowRect.yMax - 1f, rowRect.width, 1f), RowSeparator);
                }

                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && rowRect.Contains(Event.current.mousePosition))
                {
                    GUIUtility.keyboardControl = 0;
                    onSelectRevision(node.Revision);
                    Event.current.Use();
                }
            }

            // Draw graph rails, Bezier curves, and commit nodes (only in full topological view)
            if (Event.current.type == EventType.Repaint && !isFiltered)
            {
                DrawGraphGeometry(area, graph, headRevisionSignature);
            }
            else if (Event.current.type == EventType.Repaint && isFiltered)
            {
                Handles.BeginGUI();
                var prev = Handles.color;
                for (var i = 0; i < visibleNodes.Count; i++)
                {
                    var node = visibleNodes[i];
                    var center = new Vector3(area.x + 11f, area.y + (i + 0.5f) * RowHeight, 0f);
                    DrawCommitNode(center, GetLaneColor(node.ColorIndex), node.Revision, headRevisionSignature);
                }
                Handles.color = prev;
                Handles.EndGUI();
            }

            // Draw branch/ref pills + commit message + Author + Date + Hash columns
            var rightColumnsWidth = AuthorColWidth + DateColWidth + HashColWidth + 12f;
            for (var i = 0; i < visibleNodes.Count; i++)
            {
                var node = visibleNodes[i];
                var rowY = area.y + i * RowHeight;
                var rev = node.Revision;

                var textX = area.x + graphColWidth;
                var maxMsgRight = area.xMax - rightColumnsWidth;

                // Inline rounded branch/ref pills
                if (rev.BranchRefs != null && rev.BranchRefs.Count > 0)
                {
                    for (var r = 0; r < rev.BranchRefs.Count; r++)
                    {
                        var bref = rev.BranchRefs[r];
                        var pillText = bref.IsCurrent ? $"HEAD → {bref.Name}" : bref.Name;
                        var textSize = _pillStyle!.CalcSize(new GUIContent(pillText));
                        var pillW = textSize.x + 12f;
                        if (textX + pillW > maxMsgRight - 30f) break;

                        var pillRect = new Rect(textX, rowY + 4f, pillW, RowHeight - 8f);
                        var fill = bref.IsCurrent ? HeadPillFill : BranchPillFill;
                        var border = bref.IsCurrent ? HeadPillBorder : BranchPillBorder;

                        if (Event.current.type == EventType.Repaint)
                        {
                            DrawRoundedPill(pillRect, fill, border);
                        }
                        GUI.Label(pillRect, pillText, _pillStyle);
                        textX += pillW + 5f;
                    }
                }

                // Commit message
                var msgWidth = Mathf.Max(20f, maxMsgRight - textX - 6f);
                var msgText = string.IsNullOrWhiteSpace(rev.Message) ? "(no message)" : rev.Message;
                var msgRect = new Rect(textX, rowY + 3f, msgWidth, RowHeight - 6f);
                GUI.Label(msgRect, new GUIContent(msgText, msgText), _msgStyle!);

                // Author
                var authorX = area.xMax - rightColumnsWidth;
                var authorText = string.IsNullOrWhiteSpace(rev.Author) ? "Local" : rev.Author;
                GUI.Label(new Rect(authorX, rowY + 3f, AuthorColWidth - 6f, RowHeight - 6f), authorText, _metaStyle!);

                // Date
                var dateX = authorX + AuthorColWidth;
                var dateText = string.IsNullOrWhiteSpace(rev.Timestamp) ? "-" : rev.Timestamp;
                GUI.Label(new Rect(dateX, rowY + 3f, DateColWidth - 6f, RowHeight - 6f), dateText, _metaStyle!);

                // Short Hash (monospace)
                var hashX = dateX + DateColWidth;
                GUI.Label(new Rect(hashX, rowY + 3f, HashColWidth - 6f, RowHeight - 6f), rev.ShortSignature, _hashStyle!);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawFilterToolbar(
            LoreCommitGraph graph,
            IReadOnlyList<LoreBranchInfo> branches,
            Action onRefreshRequested,
            Action<string> onBranchScopeChanged)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            _searchQuery = GUILayout.TextField(_searchQuery, EditorStyles.toolbarSearchField, GUILayout.Width(240));
            if (!string.IsNullOrEmpty(_searchQuery) && GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(20)))
            {
                _searchQuery = string.Empty;
                GUIUtility.keyboardControl = 0;
            }

            GUILayout.Space(6);
            var scopeOptions = new string[branches.Count + 1];
            scopeOptions[0] = "All Branches";
            for (var i = 0; i < branches.Count; i++)
            {
                scopeOptions[i + 1] = branches[i].IsCurrent ? $"● {branches[i].Name}" : branches[i].Name;
            }
            if (_selectedBranchScopeIndex >= scopeOptions.Length) _selectedBranchScopeIndex = 0;

            var newScope = EditorGUILayout.Popup(_selectedBranchScopeIndex, scopeOptions, EditorStyles.toolbarPopup, GUILayout.Width(145));
            if (newScope != _selectedBranchScopeIndex)
            {
                _selectedBranchScopeIndex = newScope;
                onBranchScopeChanged(SelectedBranchScope(branches));
            }

            GUILayout.Space(4);
            if (GUILayout.Button("↻ Refresh", EditorStyles.toolbarButton, GUILayout.Width(72)))
            {
                onRefreshRequested();
            }

            GUILayout.FlexibleSpace();
            var branchWord = branches.Count == 1 ? "branch" : "branches";
            GUILayout.Label($"{graph.Nodes.Count} commits · {branches.Count} {branchWord}", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawColumnHeaders(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, HeaderBg);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), HeaderBorder);
            }

            var rightWidth = AuthorColWidth + DateColWidth + HashColWidth + 12f;
            var msgW = Mathf.Max(60f, rect.width - rightWidth);
            GUI.Label(new Rect(rect.x + 10f, rect.y, msgW - 10f, rect.height), "Graph & Message", _headerStyle!);

            var authorX = rect.xMax - rightWidth;
            GUI.Label(new Rect(authorX, rect.y, AuthorColWidth - 6f, rect.height), "Author", _headerStyle!);
            GUI.Label(new Rect(authorX + AuthorColWidth, rect.y, DateColWidth - 6f, rect.height), "Date", _headerStyle!);
            GUI.Label(new Rect(authorX + AuthorColWidth + DateColWidth, rect.y, HashColWidth - 6f, rect.height), "Hash", _headerStyle!);
        }

        private static void DrawGraphGeometry(Rect area, LoreCommitGraph graph, string? headRevisionSignature)
        {
            Handles.BeginGUI();
            var prevColor = Handles.color;

            // Edges behind nodes
            for (var i = 0; i < graph.Edges.Count; i++)
            {
                var edge = graph.Edges[i];
                var fromX = area.x + LeftPadding + edge.FromLane * LaneSpacing;
                var fromY = area.y + (edge.FromRow + 0.5f) * RowHeight;
                var toX = area.x + LeftPadding + edge.ToLane * LaneSpacing;
                var toY = area.y + (edge.ToRow + 0.5f) * RowHeight;
                var color = GetLaneColor(edge.ColorIndex);

                if (edge.FromLane == edge.ToLane)
                {
                    EditorGUI.DrawRect(new Rect(fromX - 1.1f, Math.Min(fromY, toY), 2.2f, Math.Abs(toY - fromY)), color);
                }
                else
                {
                    var dy = toY - fromY;
                    var p0 = new Vector3(fromX, fromY, 0f);
                    var p1 = new Vector3(toX, toY, 0f);
                    var t0 = new Vector3(fromX, fromY + dy * 0.55f, 0f);
                    var t1 = new Vector3(toX, toY - dy * 0.55f, 0f);
                    Handles.DrawBezier(p0, p1, t0, t1, color, null, 2.2f);
                }
            }

            // Nodes on top of edges
            for (var i = 0; i < graph.Nodes.Count; i++)
            {
                var node = graph.Nodes[i];
                var center = new Vector3(
                    area.x + LeftPadding + node.Lane * LaneSpacing,
                    area.y + (node.RowIndex + 0.5f) * RowHeight,
                    0f);
                DrawCommitNode(center, GetLaneColor(node.ColorIndex), node.Revision, headRevisionSignature);
            }

            Handles.color = prevColor;
            Handles.EndGUI();
        }

        private static void DrawCommitNode(Vector3 center, Color color, LoreRevisionInfo rev, string? headSignature)
        {
            var isHead = !string.IsNullOrEmpty(headSignature) &&
                         string.Equals(rev.Signature, headSignature, StringComparison.OrdinalIgnoreCase);
            var isMerge = !string.IsNullOrEmpty(rev.SecondParentSignature);

            // Outer ring for HEAD
            if (isHead)
            {
                Handles.color = HeadOuterRing;
                Handles.DrawSolidDisc(center, Vector3.forward, NodeRadius + 2.6f);
            }

            // Dark cutout ring so node pops cleanly over rails
            Handles.color = NodeCutout;
            Handles.DrawSolidDisc(center, Vector3.forward, NodeRadius + 1.5f);

            // Colored commit node
            Handles.color = color;
            Handles.DrawSolidDisc(center, Vector3.forward, NodeRadius);

            // Hollow center dot for merge commits
            if (isMerge)
            {
                Handles.color = NodeCutout;
                Handles.DrawSolidDisc(center, Vector3.forward, 1.9f);
            }
        }

        private static void DrawRoundedPill(Rect rect, Color fill, Color border)
        {
            var prev = GUI.color;
            GUI.color = border;
            GUI.Box(rect, GUIContent.none, EditorStyles.helpBox);
            GUI.color = prev;
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), fill);
        }

        private List<LoreGraphNode> FilterNodes(IReadOnlyList<LoreGraphNode> nodes)
        {
            if (string.IsNullOrWhiteSpace(_searchQuery))
            {
                return nodes is List<LoreGraphNode> list ? list : new List<LoreGraphNode>(nodes);
            }

            var q = _searchQuery.Trim();
            var filtered = new List<LoreGraphNode>();
            for (var i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                var r = n.Revision;
                var match =
                    (!string.IsNullOrEmpty(r.Message) && r.Message.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(r.Signature) && r.Signature.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(r.Author) && r.Author.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(r.Branch) && r.Branch.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);

                if (!match && r.BranchRefs != null)
                {
                    for (var b = 0; b < r.BranchRefs.Count; b++)
                    {
                        if (r.BranchRefs[b].Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            match = true;
                            break;
                        }
                    }
                }

                if (match) filtered.Add(n);
            }
            return filtered;
        }

        private static void HandleKeyboardNavigation(
            List<LoreGraphNode> visibleNodes,
            string? selectedSignature,
            Action<LoreRevisionInfo> onSelectRevision)
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || visibleNodes.Count == 0) return;
            if (GUIUtility.keyboardControl != 0) return;
            if (e.keyCode != KeyCode.UpArrow && e.keyCode != KeyCode.DownArrow) return;

            var idx = -1;
            for (var i = 0; i < visibleNodes.Count; i++)
            {
                if (string.Equals(visibleNodes[i].Revision.Signature, selectedSignature, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }

            var next = e.keyCode == KeyCode.DownArrow
                ? Math.Min(visibleNodes.Count - 1, idx + 1)
                : Math.Max(0, idx <= 0 ? 0 : idx - 1);

            if (next != idx)
            {
                onSelectRevision(visibleNodes[next].Revision);
                e.Use();
            }
        }

        private void EnsureStyles()
        {
            if (_msgStyle != null) return;

            _monoFont = Font.CreateDynamicFontFromOSFont(
                new[] { "JetBrains Mono", "Cascadia Mono", "Consolas", "DejaVu Sans Mono", "Courier New" },
                11);

            _msgStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _msgStyle.normal.textColor = PrimaryText;

            _metaStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            _metaStyle.normal.textColor = MutedText;

            _hashStyle = new GUIStyle(EditorStyles.label)
            {
                font = _monoFont,
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            _hashStyle.normal.textColor = MutedText;

            _pillStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                fontSize = 10,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(4, 4, 0, 0)
            };
            _pillStyle.normal.textColor = Color.white;

            _headerStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(2, 2, 0, 0)
            };
            _headerStyle.normal.textColor = HeaderText;
        }

        private static Color GetLaneColor(int colorIndex) => Palette[Math.Abs(colorIndex) % Palette.Length];
    }
}
