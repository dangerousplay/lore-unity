#nullable enable
using System;
using System.Collections.Generic;

namespace Lore.Unity
{
    public sealed class LoreGraphEdge
    {
        public int FromRow { get; set; }
        public int FromLane { get; set; }
        public int ToRow { get; set; }
        public int ToLane { get; set; }
        public int ColorIndex { get; set; }
        public bool IsBranchOrMerge => FromLane != ToLane;
    }

    public sealed class LoreGraphNode
    {
        public int RowIndex { get; set; }
        public int Lane { get; set; }
        public int ColorIndex { get; set; }
        public LoreRevisionInfo Revision { get; set; } = new LoreRevisionInfo();
    }

    public sealed class LoreCommitGraph
    {
        public List<LoreGraphNode> Nodes { get; set; } = new List<LoreGraphNode>();
        public List<LoreGraphEdge> Edges { get; set; } = new List<LoreGraphEdge>();
        public int MaxLaneCount { get; set; }
    }

    /// <summary>
    /// Computes deterministic lane assignments and parent connector edges for a commit graph.
    /// Engine-independent so it can be unit-tested directly outside Unity.
    /// </summary>
    public static class LoreCommitGraphLayout
    {
        public static LoreCommitGraph Build(IReadOnlyList<LoreRevisionInfo>? revisions)
        {
            var graph = new LoreCommitGraph();
            if (revisions == null || revisions.Count == 0)
            {
                return graph;
            }

            // Map revision signature -> row index for parent edge wiring.
            var indexBySig = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < revisions.Count; i++)
            {
                var sig = revisions[i].Signature;
                if (!string.IsNullOrEmpty(sig) && !indexBySig.ContainsKey(sig))
                {
                    indexBySig[sig] = i;
                }
            }

            // Track which revision signature each active lane expects next.
            var activeLanes = new List<string?>();
            var laneColorMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var nextColor = 0;
            var maxLanes = 1;

            for (var row = 0; row < revisions.Count; row++)
            {
                var rev = revisions[row];
                var lane = -1;

                for (var l = 0; l < activeLanes.Count; l++)
                {
                    if (string.Equals(activeLanes[l], rev.Signature, StringComparison.OrdinalIgnoreCase))
                    {
                        lane = l;
                        break;
                    }
                }

                if (lane < 0)
                {
                    lane = activeLanes.FindIndex(s => s == null);
                    if (lane < 0)
                    {
                        lane = activeLanes.Count;
                        activeLanes.Add(rev.Signature);
                    }
                    else
                    {
                        activeLanes[lane] = rev.Signature;
                    }
                }

                // Deduplicate any other lanes waiting on the same commit (merge convergence).
                for (var l = 0; l < activeLanes.Count; l++)
                {
                    if (l != lane && string.Equals(activeLanes[l], rev.Signature, StringComparison.OrdinalIgnoreCase))
                    {
                        activeLanes[l] = null;
                    }
                }

                if (!laneColorMap.TryGetValue(rev.Signature, out var colorIdx))
                {
                    colorIdx = nextColor++;
                    laneColorMap[rev.Signature] = colorIdx;
                }

                graph.Nodes.Add(new LoreGraphNode
                {
                    RowIndex = row,
                    Lane = lane,
                    ColorIndex = colorIdx,
                    Revision = rev
                });

                if (!string.IsNullOrEmpty(rev.ParentSignature))
                {
                    activeLanes[lane] = rev.ParentSignature;
                    if (!laneColorMap.ContainsKey(rev.ParentSignature!))
                    {
                        laneColorMap[rev.ParentSignature!] = colorIdx;
                    }
                }
                else
                {
                    activeLanes[lane] = null;
                }

                if (activeLanes.Count > maxLanes)
                {
                    maxLanes = activeLanes.Count;
                }
            }

            // Build connector edges between child nodes and parent nodes present in this slice.
            foreach (var node in graph.Nodes)
            {
                var parentSig = node.Revision.ParentSignature;
                if (string.IsNullOrEmpty(parentSig)) continue;
                if (!indexBySig.TryGetValue(parentSig!, out var parentRow)) continue;

                var parentNode = graph.Nodes[parentRow];
                graph.Edges.Add(new LoreGraphEdge
                {
                    FromRow = node.RowIndex,
                    FromLane = node.Lane,
                    ToRow = parentNode.RowIndex,
                    ToLane = parentNode.Lane,
                    ColorIndex = node.ColorIndex
                });
            }

            graph.MaxLaneCount = maxLanes;
            return graph;
        }
    }
}
