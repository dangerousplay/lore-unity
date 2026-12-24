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
        public bool IsMergeEdge { get; set; }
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
    /// Computes multi-branch topological ordering, deterministic lane assignments,
    /// and parent/merge connector edges for an IntelliJ-style commit graph.
    /// Engine-independent so it can be unit-tested directly outside Unity.
    /// </summary>
    public static class LoreCommitGraphLayout
    {
        public static List<LoreRevisionInfo> MergeBranchHistories(
            IReadOnlyList<LoreBranchInfo> branches,
            IReadOnlyDictionary<string, IReadOnlyList<LoreRevisionInfo>> historiesByBranch)
        {
            var bySig = new Dictionary<string, LoreRevisionInfo>(StringComparer.OrdinalIgnoreCase);

            // 1. Deduplicate revisions across all branch histories, preserving richest metadata.
            foreach (var kvp in historiesByBranch)
            {
                var branchName = kvp.Key;
                var list = kvp.Value;
                if (list == null) continue;

                for (var i = 0; i < list.Count; i++)
                {
                    var rev = list[i];
                    if (string.IsNullOrEmpty(rev.Signature)) continue;

                    if (!bySig.TryGetValue(rev.Signature, out var existing))
                    {
                        var clone = new LoreRevisionInfo
                        {
                            Signature = rev.Signature,
                            RevisionNumber = rev.RevisionNumber,
                            ParentSignature = rev.ParentSignature,
                            SecondParentSignature = rev.SecondParentSignature,
                            Branch = string.IsNullOrEmpty(rev.Branch) ? branchName : rev.Branch,
                            Author = rev.Author,
                            Timestamp = rev.Timestamp,
                            TimestampUnixMs = rev.TimestampUnixMs,
                            Message = rev.Message,
                            ChangedFiles = new List<LoreStatusEntry>(rev.ChangedFiles)
                        };
                        bySig[rev.Signature] = clone;
                    }
                    else
                    {
                        if (existing.RevisionNumber == 0 && rev.RevisionNumber > 0) existing.RevisionNumber = rev.RevisionNumber;
                        if (string.IsNullOrEmpty(existing.ParentSignature) && !string.IsNullOrEmpty(rev.ParentSignature)) existing.ParentSignature = rev.ParentSignature;
                        if (string.IsNullOrEmpty(existing.SecondParentSignature) && !string.IsNullOrEmpty(rev.SecondParentSignature)) existing.SecondParentSignature = rev.SecondParentSignature;
                        if (string.IsNullOrEmpty(existing.Branch) && !string.IsNullOrEmpty(rev.Branch)) existing.Branch = rev.Branch;
                        if (string.IsNullOrEmpty(existing.Author) && !string.IsNullOrEmpty(rev.Author)) existing.Author = rev.Author;
                        if (string.IsNullOrEmpty(existing.Timestamp) && !string.IsNullOrEmpty(rev.Timestamp)) existing.Timestamp = rev.Timestamp;
                        if (!existing.TimestampUnixMs.HasValue && rev.TimestampUnixMs.HasValue) existing.TimestampUnixMs = rev.TimestampUnixMs;
                        if (string.IsNullOrEmpty(existing.Message) && !string.IsNullOrEmpty(rev.Message)) existing.Message = rev.Message;
                    }
                }
            }

            // 2. Attach branch tip badges (current branch first).
            foreach (var branch in branches)
            {
                if (string.IsNullOrEmpty(branch.Name)) continue;

                string? tipSig = !string.IsNullOrEmpty(branch.LatestRevision) ? branch.LatestRevision : null;
                if (tipSig == null &&
                    historiesByBranch.TryGetValue(branch.Name, out var branchHist) &&
                    branchHist != null &&
                    branchHist.Count > 0)
                {
                    tipSig = branchHist[0].Signature;
                }

                if (string.IsNullOrEmpty(tipSig)) continue;
                if (!bySig.TryGetValue(tipSig!, out var tipRev)) continue;

                var exists = false;
                for (var r = 0; r < tipRev.BranchRefs.Count; r++)
                {
                    if (string.Equals(tipRev.BranchRefs[r].Name, branch.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        tipRev.BranchRefs[r].IsCurrent |= branch.IsCurrent;
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    tipRev.BranchRefs.Add(new LoreBranchRef
                    {
                        Name = branch.Name,
                        IsCurrent = branch.IsCurrent
                    });
                }
            }

            foreach (var rev in bySig.Values)
            {
                if (rev.BranchRefs.Count > 1)
                {
                    rev.BranchRefs.Sort((a, b) =>
                    {
                        var curCmp = b.IsCurrent.CompareTo(a.IsCurrent);
                        return curCmp != 0 ? curCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    });
                }
            }

            // 3. Topological sort (children before parents) using Kahn's algorithm with priority selection.
            var childCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var parentsOf = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var rev in bySig.Values)
            {
                if (!childCount.ContainsKey(rev.Signature)) childCount[rev.Signature] = 0;
                var pList = new List<string>(2);
                if (!string.IsNullOrEmpty(rev.ParentSignature) && bySig.ContainsKey(rev.ParentSignature!))
                {
                    pList.Add(rev.ParentSignature!);
                }
                if (!string.IsNullOrEmpty(rev.SecondParentSignature) &&
                    !string.Equals(rev.SecondParentSignature, rev.ParentSignature, StringComparison.OrdinalIgnoreCase) &&
                    bySig.ContainsKey(rev.SecondParentSignature!))
                {
                    pList.Add(rev.SecondParentSignature!);
                }
                parentsOf[rev.Signature] = pList;
                for (var i = 0; i < pList.Count; i++)
                {
                    var p = pList[i];
                    childCount[p] = childCount.TryGetValue(p, out var c) ? c + 1 : 1;
                }
            }

            var ready = new List<LoreRevisionInfo>();
            foreach (var rev in bySig.Values)
            {
                if (childCount[rev.Signature] == 0) ready.Add(rev);
            }

            var ordered = new List<LoreRevisionInfo>(bySig.Count);
            while (ready.Count > 0)
            {
                var bestIdx = 0;
                for (var i = 1; i < ready.Count; i++)
                {
                    if (ComparePriority(ready[i], ready[bestIdx]) < 0)
                    {
                        bestIdx = i;
                    }
                }

                var picked = ready[bestIdx];
                ready.RemoveAt(bestIdx);
                ordered.Add(picked);

                var parents = parentsOf[picked.Signature];
                for (var i = 0; i < parents.Count; i++)
                {
                    var p = parents[i];
                    childCount[p]--;
                    if (childCount[p] == 0)
                    {
                        ready.Add(bySig[p]);
                    }
                }
            }

            // Safety fallback in case of unexpected cyclic metadata.
            if (ordered.Count < bySig.Count)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < ordered.Count; i++) seen.Add(ordered[i].Signature);
                foreach (var rev in bySig.Values)
                {
                    if (seen.Add(rev.Signature)) ordered.Add(rev);
                }
            }

            return ordered;
        }

        private static int ComparePriority(LoreRevisionInfo a, LoreRevisionInfo b)
        {
            var aHasTs = a.TimestampUnixMs.HasValue;
            var bHasTs = b.TimestampUnixMs.HasValue;
            if (aHasTs && bHasTs)
            {
                var tsCmp = b.TimestampUnixMs!.Value.CompareTo(a.TimestampUnixMs!.Value);
                if (tsCmp != 0) return tsCmp;
            }
            var numCmp = b.RevisionNumber.CompareTo(a.RevisionNumber);
            if (numCmp != 0) return numCmp;
            return string.Compare(a.Signature, b.Signature, StringComparison.OrdinalIgnoreCase);
        }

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

                // Deduplicate any other lanes waiting on the same commit (convergence).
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

                // Reserve primary parent in the current lane.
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

                // Reserve secondary (merge) parent in an existing lane or open a fresh lane.
                if (!string.IsNullOrEmpty(rev.SecondParentSignature) &&
                    !string.Equals(rev.SecondParentSignature, rev.ParentSignature, StringComparison.OrdinalIgnoreCase))
                {
                    var existingMergeLane = -1;
                    for (var l = 0; l < activeLanes.Count; l++)
                    {
                        if (string.Equals(activeLanes[l], rev.SecondParentSignature, StringComparison.OrdinalIgnoreCase))
                        {
                            existingMergeLane = l;
                            break;
                        }
                    }

                    if (existingMergeLane < 0)
                    {
                        var mergeLane = activeLanes.FindIndex(s => s == null);
                        if (mergeLane < 0)
                        {
                            mergeLane = activeLanes.Count;
                            activeLanes.Add(rev.SecondParentSignature);
                        }
                        else
                        {
                            activeLanes[mergeLane] = rev.SecondParentSignature;
                        }

                        if (!laneColorMap.ContainsKey(rev.SecondParentSignature!))
                        {
                            laneColorMap[rev.SecondParentSignature!] = nextColor++;
                        }
                    }
                }

                if (activeLanes.Count > maxLanes)
                {
                    maxLanes = activeLanes.Count;
                }
            }

            // Build primary and merge connector edges between child nodes and visible parents.
            foreach (var node in graph.Nodes)
            {
                var parentSig = node.Revision.ParentSignature;
                if (!string.IsNullOrEmpty(parentSig) && indexBySig.TryGetValue(parentSig!, out var parentRow))
                {
                    var parentNode = graph.Nodes[parentRow];
                    graph.Edges.Add(new LoreGraphEdge
                    {
                        FromRow = node.RowIndex,
                        FromLane = node.Lane,
                        ToRow = parentNode.RowIndex,
                        ToLane = parentNode.Lane,
                        ColorIndex = node.ColorIndex,
                        IsMergeEdge = false
                    });
                }

                var secondParentSig = node.Revision.SecondParentSignature;
                if (!string.IsNullOrEmpty(secondParentSig) &&
                    !string.Equals(secondParentSig, parentSig, StringComparison.OrdinalIgnoreCase) &&
                    indexBySig.TryGetValue(secondParentSig!, out var mergeParentRow))
                {
                    var mergeParentNode = graph.Nodes[mergeParentRow];
                    var mergeColor = laneColorMap.TryGetValue(secondParentSig!, out var mc) ? mc : mergeParentNode.ColorIndex;
                    graph.Edges.Add(new LoreGraphEdge
                    {
                        FromRow = node.RowIndex,
                        FromLane = node.Lane,
                        ToRow = mergeParentNode.RowIndex,
                        ToLane = mergeParentNode.Lane,
                        ColorIndex = mergeColor,
                        IsMergeEdge = true
                    });
                }
            }

            graph.MaxLaneCount = maxLanes;
            return graph;
        }
    }
}
