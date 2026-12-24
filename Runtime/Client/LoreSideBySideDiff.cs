#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lore.Unity
{
    public enum LoreSideBySideRowKind
    {
        Unchanged = 0,
        Modified,
        Added,
        Removed,
        HunkHeader,
        Info
    }

    public readonly struct LoreIntralineSpan
    {
        public int Start { get; }
        public int Length { get; }
        public bool HasSpan => Length > 0;

        public LoreIntralineSpan(int start, int length)
        {
            Start = start;
            Length = length;
        }
    }

    public sealed class LoreSideBySideRow
    {
        public LoreSideBySideRowKind Kind { get; set; }
        public int? LeftLineNumber { get; set; }
        public string LeftText { get; set; } = string.Empty;
        public LoreIntralineSpan LeftHighlight { get; set; }
        public int? RightLineNumber { get; set; }
        public string RightText { get; set; } = string.Empty;
        public LoreIntralineSpan RightHighlight { get; set; }
        public int ChangeBlockIndex { get; set; } = -1;
    }

    public sealed class LoreSideBySideDocument
    {
        public List<LoreSideBySideRow> Rows { get; set; } = new List<LoreSideBySideRow>();
        public List<int> ChangeBlockStartRows { get; set; } = new List<int>();
        public int AddedCount { get; set; }
        public int RemovedCount { get; set; }
        public int ModifiedCount { get; set; }
        public int HunkCount { get; set; }
    }

    /// <summary>
    /// Converts a unified LoreDiffResult into an IntelliJ-style side-by-side diff document
    /// with paired modified rows, intraline changed spans, and Prev/Next change block indices.
    /// Engine-independent so it can be unit-tested directly outside Unity.
    /// </summary>
    public static class LoreSideBySideDiffBuilder
    {
        private static readonly Regex WhitespaceRunRegex = new Regex(@"\s+", RegexOptions.Compiled);

        public static LoreSideBySideDocument Build(LoreDiffResult? diff, bool ignoreWhitespace = false)
        {
            var doc = new LoreSideBySideDocument();
            if (diff == null || diff.Hunks.Count == 0)
            {
                return doc;
            }

            doc.HunkCount = diff.Hunks.Count;

            for (var h = 0; h < diff.Hunks.Count; h++)
            {
                var hunk = diff.Hunks[h];
                doc.Rows.Add(new LoreSideBySideRow
                {
                    Kind = LoreSideBySideRowKind.HunkHeader,
                    LeftText = hunk.Header,
                    RightText = hunk.Header
                });

                var lines = hunk.Lines;
                var i = 0;
                while (i < lines.Count)
                {
                    var line = lines[i];

                    if (line.Kind == LoreDiffLineKind.Context)
                    {
                        doc.Rows.Add(new LoreSideBySideRow
                        {
                            Kind = LoreSideBySideRowKind.Unchanged,
                            LeftLineNumber = line.OldLineNumber,
                            LeftText = line.Text,
                            RightLineNumber = line.NewLineNumber,
                            RightText = line.Text
                        });
                        i++;
                        continue;
                    }

                    if (line.Kind == LoreDiffLineKind.Header)
                    {
                        doc.Rows.Add(new LoreSideBySideRow
                        {
                            Kind = LoreSideBySideRowKind.Info,
                            LeftText = line.Text,
                            RightText = line.Text
                        });
                        i++;
                        continue;
                    }

                    // Collect contiguous Removed run immediately followed by contiguous Added run.
                    var removed = new List<LoreDiffLine>();
                    while (i < lines.Count && lines[i].Kind == LoreDiffLineKind.Removed)
                    {
                        removed.Add(lines[i]);
                        i++;
                    }

                    var added = new List<LoreDiffLine>();
                    while (i < lines.Count && lines[i].Kind == LoreDiffLineKind.Added)
                    {
                        added.Add(lines[i]);
                        i++;
                    }

                    var pairedCount = Math.Min(removed.Count, added.Count);
                    var blockStartRow = doc.Rows.Count;
                    var blockIndex = -1;
                    var blockHasRealChange = false;

                    for (var p = 0; p < pairedCount; p++)
                    {
                        var l = removed[p];
                        var r = added[p];

                        if (ignoreWhitespace && EqualsIgnoringWhitespace(l.Text, r.Text))
                        {
                            doc.Rows.Add(new LoreSideBySideRow
                            {
                                Kind = LoreSideBySideRowKind.Unchanged,
                                LeftLineNumber = l.OldLineNumber,
                                LeftText = l.Text,
                                RightLineNumber = r.NewLineNumber,
                                RightText = r.Text
                            });
                            continue;
                        }

                        if (!blockHasRealChange)
                        {
                            blockHasRealChange = true;
                            blockIndex = doc.ChangeBlockStartRows.Count;
                            blockStartRow = doc.Rows.Count;
                            doc.ChangeBlockStartRows.Add(blockStartRow);
                        }

                        ComputeIntralineSpans(l.Text, r.Text, out var leftSpan, out var rightSpan);
                        doc.Rows.Add(new LoreSideBySideRow
                        {
                            Kind = LoreSideBySideRowKind.Modified,
                            LeftLineNumber = l.OldLineNumber,
                            LeftText = l.Text,
                            LeftHighlight = leftSpan,
                            RightLineNumber = r.NewLineNumber,
                            RightText = r.Text,
                            RightHighlight = rightSpan,
                            ChangeBlockIndex = blockIndex
                        });
                        doc.ModifiedCount++;
                    }

                    for (var p = pairedCount; p < removed.Count; p++)
                    {
                        if (!blockHasRealChange)
                        {
                            blockHasRealChange = true;
                            blockIndex = doc.ChangeBlockStartRows.Count;
                            blockStartRow = doc.Rows.Count;
                            doc.ChangeBlockStartRows.Add(blockStartRow);
                        }

                        var l = removed[p];
                        doc.Rows.Add(new LoreSideBySideRow
                        {
                            Kind = LoreSideBySideRowKind.Removed,
                            LeftLineNumber = l.OldLineNumber,
                            LeftText = l.Text,
                            ChangeBlockIndex = blockIndex
                        });
                        doc.RemovedCount++;
                    }

                    for (var p = pairedCount; p < added.Count; p++)
                    {
                        if (!blockHasRealChange)
                        {
                            blockHasRealChange = true;
                            blockIndex = doc.ChangeBlockStartRows.Count;
                            blockStartRow = doc.Rows.Count;
                            doc.ChangeBlockStartRows.Add(blockStartRow);
                        }

                        var r = added[p];
                        doc.Rows.Add(new LoreSideBySideRow
                        {
                            Kind = LoreSideBySideRowKind.Added,
                            RightLineNumber = r.NewLineNumber,
                            RightText = r.Text,
                            ChangeBlockIndex = blockIndex
                        });
                        doc.AddedCount++;
                    }
                }
            }

            return doc;
        }

        public static void ComputeIntralineSpans(
            string left,
            string right,
            out LoreIntralineSpan leftSpan,
            out LoreIntralineSpan rightSpan)
        {
            left ??= string.Empty;
            right ??= string.Empty;

            if (left.Length == 0 || right.Length == 0 || string.Equals(left, right, StringComparison.Ordinal))
            {
                leftSpan = default;
                rightSpan = default;
                return;
            }

            var minLen = Math.Min(left.Length, right.Length);
            var prefix = 0;
            while (prefix < minLen && left[prefix] == right[prefix])
            {
                prefix++;
            }

            var leftRem = left.Length - prefix;
            var rightRem = right.Length - prefix;
            var minRem = Math.Min(leftRem, rightRem);
            var suffix = 0;
            while (suffix < minRem &&
                   left[left.Length - 1 - suffix] == right[right.Length - 1 - suffix])
            {
                suffix++;
            }

            var leftDiffLen = left.Length - prefix - suffix;
            var rightDiffLen = right.Length - prefix - suffix;

            leftSpan = leftDiffLen > 0 ? new LoreIntralineSpan(prefix, leftDiffLen) : default;
            rightSpan = rightDiffLen > 0 ? new LoreIntralineSpan(prefix, rightDiffLen) : default;
        }

        private static bool EqualsIgnoringWhitespace(string a, string b)
        {
            var na = WhitespaceRunRegex.Replace((a ?? string.Empty).Trim(), " ");
            var nb = WhitespaceRunRegex.Replace((b ?? string.Empty).Trim(), " ");
            return string.Equals(na, nb, StringComparison.Ordinal);
        }
    }
}
