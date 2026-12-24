#nullable enable
using System;
using System.Collections.Generic;

namespace Lore.Unity
{
    public enum LoreFileChangeKind
    {
        Unknown = 0,
        Added,
        Modified,
        Deleted,
        Renamed,
        Copied,
        Conflicted,
        Untracked
    }

    public sealed class LoreStatusEntry
    {
        public string Path { get; set; } = string.Empty;
        public LoreFileChangeKind ChangeKind { get; set; }
        public bool IsStaged { get; set; }
        public bool IsDirty { get; set; }
        public bool IsConflicted { get; set; }
        public string? PreviousPath { get; set; }
    }

    public sealed class LoreStatusResult
    {
        public bool Success { get; set; }
        public string RepositoryRoot { get; set; } = string.Empty;
        public string Branch { get; set; } = string.Empty;
        public string Revision { get; set; } = string.Empty;
        public string? StagedRevision { get; set; }
        public List<LoreStatusEntry> Entries { get; set; } = new List<LoreStatusEntry>();
        public string? ErrorMessage { get; set; }
    }

    public sealed class LoreBranchRef
    {
        public string Name { get; set; } = string.Empty;
        public bool IsCurrent { get; set; }
    }

    public sealed class LoreRevisionInfo
    {
        public string Signature { get; set; } = string.Empty;
        public string ShortSignature =>
            Signature.Length > 8 ? Signature.Substring(0, 8) : Signature;
        public ulong RevisionNumber { get; set; }
        public string? ParentSignature { get; set; }
        public string? SecondParentSignature { get; set; }
        public string Branch { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Timestamp { get; set; } = string.Empty;
        public long? TimestampUnixMs { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<LoreBranchRef> BranchRefs { get; set; } = new List<LoreBranchRef>();
        public List<LoreStatusEntry> ChangedFiles { get; set; } = new List<LoreStatusEntry>();
    }

    public sealed class LoreBranchInfo
    {
        public string Name { get; set; } = string.Empty;
        public string? LatestRevision { get; set; }
        public bool IsCurrent { get; set; }
    }

    public enum LoreDiffLineKind
    {
        Context = 0,
        Added,
        Removed,
        Header
    }

    public sealed class LoreDiffLine
    {
        public LoreDiffLineKind Kind { get; set; }
        public int? OldLineNumber { get; set; }
        public int? NewLineNumber { get; set; }
        public string Text { get; set; } = string.Empty;
    }

    public sealed class LoreDiffHunk
    {
        public string Header { get; set; } = string.Empty;
        public int OldStart { get; set; }
        public int OldCount { get; set; }
        public int NewStart { get; set; }
        public int NewCount { get; set; }
        public List<LoreDiffLine> Lines { get; set; } = new List<LoreDiffLine>();
    }

    public sealed class LoreDiffResult
    {
        public bool Success { get; set; }
        public string Path { get; set; } = string.Empty;
        public string? SourceRevision { get; set; }
        public string? TargetRevision { get; set; }
        public bool IsBinary { get; set; }
        public long? SourceSizeBytes { get; set; }
        public long? TargetSizeBytes { get; set; }
        public byte[]? SourcePreviewBytes { get; set; }
        public byte[]? TargetPreviewBytes { get; set; }
        public bool IsTruncated { get; set; }
        public int TotalLines { get; set; }
        public int AddedLineCount { get; set; }
        public int RemovedLineCount { get; set; }
        public string RawUnifiedDiff { get; set; } = string.Empty;
        public List<LoreDiffHunk> Hunks { get; set; } = new List<LoreDiffHunk>();
        public string? ErrorMessage { get; set; }
    }

    public sealed class LoreOperationResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }

        public static LoreOperationResult Ok(string message = "") =>
            new LoreOperationResult { Success = true, Message = message };

        public static LoreOperationResult Fail(string errorMessage, string? errorCode = null) =>
            new LoreOperationResult
            {
                Success = false,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage
            };
    }

    public sealed class LoreBranchSwitchOptions
    {
        public string Branch { get; set; } = string.Empty;
        public string? Revision { get; set; }
        public bool LocalOnly { get; set; }
        public bool ResetLocalChanges { get; set; }
        public bool DryRun { get; set; }
    }

    public enum LoreUncommittedPolicy
    {
        KeepInPlace = 0,
        ShelveAndSwitch = 1,
        CommitFirst = 2,
        DiscardAndReset = 3
    }

    public sealed class LoreAssetHistoryEntry
    {
        public string Path { get; set; } = string.Empty;
        public string Revision { get; set; } = string.Empty;
        public string ShortRevision =>
            Revision.Length > 8 ? Revision.Substring(0, 8) : Revision;
        public ulong RevisionNumber { get; set; }
        public string? ParentRevision { get; set; }
        public ulong SizeBytes { get; set; }
        public LoreFileChangeKind ChangeKind { get; set; }
        public string? PreviousPath { get; set; }
    }

    public sealed class LorePushResult
    {
        public bool Success { get; set; }
        public string Branch { get; set; } = string.Empty;
        public string Remote { get; set; } = string.Empty;
        public bool AlreadyUpToDate { get; set; }
        public string LocalRevision { get; set; } = string.Empty;
        public string RemoteRevision { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
    }
}
