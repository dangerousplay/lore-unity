#nullable enable
using System;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// IMGUI commit graph renderer displaying colored branch lanes, connector edges,
    /// commit nodes, branch badges, and short revision hashes.
    /// </summary>
    public static class LoreCommitGraphView
    {
        private const float RowHeight = 28f;
        private const float LaneSpacing = 16f;
        private const float LeftPadding = 12f;
        private const float NodeRadius = 4.5f;

        private static readonly Color[] Palette =
        {
            new Color(0.32f, 0.67f, 0.98f, 1f), // Blue
            new Color(0.40f, 0.84f, 0.56f, 1f), // Green
            new Color(0.96f, 0.66f, 0.30f, 1f), // Amber
            new Color(0.76f, 0.49f, 0.96f, 1f), // Purple
            new Color(0.95f, 0.43f, 0.48f, 1f), // Coral
            new Color(0.30f, 0.82f, 0.85f, 1f)  // Cyan
        };

        private static readonly Color SelectedRowBg = new Color(0.24f, 0.38f, 0.58f, 0.75f);
        private static readonly Color HoverRowBg = new Color(1f, 1f, 1f, 0.05f);

        public static void Draw(
            LoreCommitGraph graph,
            string? selectedSignature,
            ref Vector2 scrollPos,
            Action<LoreRevisionInfo> onSelectRevision)
        {
            if (graph.Nodes.Count == 0)
            {
                EditorGUILayout.HelpBox("No commits found on this branch yet.", MessageType.Info);
                return;
            }

            var graphWidth = LeftPadding * 2f + Math.Max(1, graph.MaxLaneCount) * LaneSpacing;
            var totalHeight = graph.Nodes.Count * RowHeight + 8f;

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            var area = GUILayoutUtility.GetRect(0, totalHeight, GUILayout.ExpandWidth(true));

            // 1. Row backgrounds + click hit-testing
            for (var i = 0; i < graph.Nodes.Count; i++)
            {
                var node = graph.Nodes[i];
                var rowRect = new Rect(area.x, area.y + i * RowHeight, area.width, RowHeight);
                var isSelected = !string.IsNullOrEmpty(selectedSignature) &&
                                 string.Equals(node.Revision.Signature, selectedSignature, StringComparison.OrdinalIgnoreCase);

                if (Event.current.type == EventType.Repaint)
                {
                    if (isSelected)
                    {
                        EditorGUI.DrawRect(rowRect, SelectedRowBg);
                    }
                    else if (rowRect.Contains(Event.current.mousePosition))
                    {
                        EditorGUI.DrawRect(rowRect, HoverRowBg);
                    }
                }

                if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
                {
                    onSelectRevision(node.Revision);
                    Event.current.Use();
                }
            }

            // 2. Draw edges behind nodes
            if (Event.current.type == EventType.Repaint)
            {
                Handles.BeginGUI();
                var prevColor = Handles.color;

                foreach (var edge in graph.Edges)
                {
                    var from = new Vector3(
                        area.x + LeftPadding + edge.FromLane * LaneSpacing,
                        area.y + (edge.FromRow + 0.5f) * RowHeight,
                        0f);
                    var to = new Vector3(
                        area.x + LeftPadding + edge.ToLane * LaneSpacing,
                        area.y + (edge.ToRow + 0.5f) * RowHeight,
                        0f);

                    Handles.color = GetLaneColor(edge.ColorIndex);
                    if (edge.FromLane == edge.ToLane)
                    {
                        Handles.DrawLine(from, to);
                    }
                    else
                    {
                        var mid = new Vector3(to.x, from.y + RowHeight * 0.5f, 0f);
                        Handles.DrawAAPolyLine(2.0f, from, mid, to);
                    }
                }

                // 3. Draw commit nodes + labels
                for (var i = 0; i < graph.Nodes.Count; i++)
                {
                    var node = graph.Nodes[i];
                    var center = new Vector3(
                        area.x + LeftPadding + node.Lane * LaneSpacing,
                        area.y + (node.RowIndex + 0.5f) * RowHeight,
                        0f);
                    Handles.color = GetLaneColor(node.ColorIndex);
                    Handles.DrawSolidDisc(center, Vector3.forward, NodeRadius);
                }

                Handles.color = prevColor;
                Handles.EndGUI();
            }

            // 4. Draw commit text labels
            for (var i = 0; i < graph.Nodes.Count; i++)
            {
                var node = graph.Nodes[i];
                var textX = area.x + graphWidth + 4f;
                var textWidth = Mathf.Max(60f, area.width - graphWidth - 8f);
                var labelRect = new Rect(textX, area.y + i * RowHeight + 4f, textWidth, RowHeight - 8f);

                var msg = string.IsNullOrWhiteSpace(node.Revision.Message) ? "(no message)" : node.Revision.Message;
                var branchPrefix = string.IsNullOrEmpty(node.Revision.Branch) ? string.Empty : $"[{node.Revision.Branch}] ";
                GUI.Label(labelRect, $"{node.Revision.ShortSignature}  {branchPrefix}{msg}", EditorStyles.miniLabel);
            }

            EditorGUILayout.EndScrollView();
        }

        private static Color GetLaneColor(int colorIndex) => Palette[Math.Abs(colorIndex) % Palette.Length];
    }
}
