#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lore.Unity
{
    /// <summary>
    /// Parses unified diffs into structured hunks/lines with binary detection and truncation guards.
    /// </summary>
    public static class LoreDiffParser
    {
        public const int DefaultMaxLines = 5000;
        public const int DefaultMaxBytes = 1024 * 1024; // 1 MB

        private static readonly Regex HunkHeaderRegex = new Regex(
            @"^@@\s+-(\d+)(?:,(\d+))?\s+\+(\d+)(?:,(\d+))?\s+@@(.*)$",
            RegexOptions.Compiled);

        public static LoreDiffResult ParseUnifiedDiff(
            string path,
            string rawDiff,
            string? sourceRevision = null,
            string? targetRevision = null,
            int maxLines = DefaultMaxLines,
            int maxBytes = DefaultMaxBytes)
        {
            var result = new LoreDiffResult
            {
                Success = true,
                Path = LorePathUtils.NormalizeRepoRelativePath(path),
                SourceRevision = sourceRevision,
                TargetRevision = targetRevision,
                RawUnifiedDiff = rawDiff ?? string.Empty
            };

            if (LorePathUtils.IsLikelyBinaryExtension(path))
            {
                result.IsBinary = true;
                return result;
            }

            if (string.IsNullOrEmpty(rawDiff))
            {
                return result;
            }

            if (rawDiff.IndexOf('\0') >= 0 ||
                rawDiff.IndexOf("Binary files ", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result.IsBinary = true;
                return result;
            }

            var truncatedByBytes = false;
            var contentToParse = rawDiff;
            if (maxBytes > 0 && contentToParse.Length > maxBytes)
            {
                contentToParse = contentToParse.Substring(0, maxBytes);
                truncatedByBytes = true;
            }

            var lines = contentToParse.Replace("\r\n", "\n").Split('\n');
            result.TotalLines = lines.Length;

            LoreDiffHunk? currentHunk = null;
            var oldLine = 0;
            var newLine = 0;
            var emittedLines = 0;

            foreach (var line in lines)
            {
                if (maxLines > 0 && emittedLines >= maxLines)
                {
                    result.IsTruncated = true;
                    break;
                }

                var match = HunkHeaderRegex.Match(line);
                if (match.Success)
                {
                    var oldStart = int.Parse(match.Groups[1].Value);
                    var oldCount = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 1;
                    var newStart = int.Parse(match.Groups[3].Value);
                    var newCount = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 1;

                    currentHunk = new LoreDiffHunk
                    {
                        Header = line,
                        OldStart = oldStart,
                        OldCount = oldCount,
                        NewStart = newStart,
                        NewCount = newCount
                    };
                    result.Hunks.Add(currentHunk);
                    oldLine = oldStart;
                    newLine = newStart;
                    emittedLines++;
                    continue;
                }

                if (currentHunk == null)
                {
                    if (line.StartsWith("diff ", StringComparison.Ordinal) ||
                        line.StartsWith("--- ", StringComparison.Ordinal) ||
                        line.StartsWith("+++ ", StringComparison.Ordinal) ||
                        line.StartsWith("index ", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    continue;
                }

                if (line.StartsWith("+", StringComparison.Ordinal) &&
                    !line.StartsWith("+++", StringComparison.Ordinal))
                {
                    currentHunk.Lines.Add(new LoreDiffLine
                    {
                        Kind = LoreDiffLineKind.Added,
                        OldLineNumber = null,
                        NewLineNumber = newLine++,
                        Text = line.Substring(1)
                    });
                    result.AddedLineCount++;
                    emittedLines++;
                }
                else if (line.StartsWith("-", StringComparison.Ordinal) &&
                         !line.StartsWith("---", StringComparison.Ordinal))
                {
                    currentHunk.Lines.Add(new LoreDiffLine
                    {
                        Kind = LoreDiffLineKind.Removed,
                        OldLineNumber = oldLine++,
                        NewLineNumber = null,
                        Text = line.Substring(1)
                    });
                    result.RemovedLineCount++;
                    emittedLines++;
                }
                else if (line.StartsWith(" ", StringComparison.Ordinal))
                {
                    currentHunk.Lines.Add(new LoreDiffLine
                    {
                        Kind = LoreDiffLineKind.Context,
                        OldLineNumber = oldLine++,
                        NewLineNumber = newLine++,
                        Text = line.Substring(1)
                    });
                    emittedLines++;
                }
                else if (line.StartsWith("\\", StringComparison.Ordinal))
                {
                    currentHunk.Lines.Add(new LoreDiffLine
                    {
                        Kind = LoreDiffLineKind.Header,
                        Text = line
                    });
                    emittedLines++;
                }
            }

            if (truncatedByBytes)
            {
                result.IsTruncated = true;
            }

            return result;
        }
    }
}
