#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lore.Unity
{
    /// <summary>
    /// High-level safe asynchronous abstraction over Lore VCS operations.
    /// Editor UI, orchestrators, and MCP command handlers depend on this interface.
    /// </summary>
    public interface ILoreClient : IDisposable
    {
        bool IsNativeAvailable { get; }
        string? AvailabilityDiagnostic { get; }

        Task<LoreStatusResult> GetStatusAsync(
            string repositoryPath,
            bool scan = false,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> StageAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> UnstageAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> MarkDirtyAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> ResetAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> CommitAsync(
            string repositoryPath,
            string message,
            CancellationToken cancellationToken = default);

        Task<LoreDiffResult> GetFileDiffAsync(
            string repositoryPath,
            string relativePath,
            string? sourceRevision = null,
            string? targetRevision = null,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<LoreRevisionInfo>> GetHistoryAsync(
            string repositoryPath,
            string? branch = null,
            int limit = 50,
            CancellationToken cancellationToken = default);

        Task<LoreRevisionInfo?> GetRevisionInfoAsync(
            string repositoryPath,
            string revision,
            bool includeDelta = true,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<LoreBranchInfo>> ListBranchesAsync(
            string repositoryPath,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> SwitchBranchAsync(
            string repositoryPath,
            LoreBranchSwitchOptions options,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> ResetBranchAsync(
            string repositoryPath,
            string revision,
            string? branch = null,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<LoreAssetHistoryEntry>> GetFileHistoryAsync(
            string repositoryPath,
            string relativePath,
            string? branch = null,
            string? revision = null,
            int limit = 50,
            CancellationToken cancellationToken = default);

        Task<LorePushResult> PushBranchAsync(
            string repositoryPath,
            string? branch = null,
            bool fastForwardMerge = false,
            CancellationToken cancellationToken = default);

        Task<LoreOperationResult> ExportFileAtRevisionAsync(
            string repositoryPath,
            string relativePath,
            string? revision,
            string outputFilePath,
            CancellationToken cancellationToken = default);
    }
}
