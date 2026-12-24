#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity;
using Lore.Unity.Agent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Lore.Unity.Tests
{
    public sealed class DiffEdgeCase
    {
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string RawDiff { get; set; } = string.Empty;
        public bool ExpectBinary { get; set; }
        public bool ExpectTruncated { get; set; }
        public int ExpectedHunks { get; set; }
    }

    internal sealed class SlowSwitchFakeClient : ILoreClient
    {
        public TaskCompletionSource<LoreOperationResult> SwitchTcs { get; } = new TaskCompletionSource<LoreOperationResult>();
        public bool ThrowOnSwitch { get; set; }
        public bool IsNativeAvailable => true;
        public string? AvailabilityDiagnostic => null;

        public void Dispose() { }
        public Task<LoreStatusResult> GetStatusAsync(string repo, bool scan = false, CancellationToken ct = default) => Task.FromResult(new LoreStatusResult { Success = true });
        public Task<LoreOperationResult> StageAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok());
        public Task<LoreOperationResult> UnstageAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok());
        public Task<LoreOperationResult> MarkDirtyAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok());
        public Task<LoreOperationResult> ResetAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok());
        public Task<LoreOperationResult> CommitAsync(string repo, string message, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok());
        public Task<LoreDiffResult> GetFileDiffAsync(string repo, string path, string? src = null, string? dst = null, CancellationToken ct = default) => Task.FromResult(new LoreDiffResult { Success = true });
        public Task<IReadOnlyList<LoreRevisionInfo>> GetHistoryAsync(string repo, string? branch = null, int limit = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LoreRevisionInfo>>(Array.Empty<LoreRevisionInfo>());
        public Task<LoreRevisionInfo?> GetRevisionInfoAsync(string repo, string revision, bool includeDelta = true, CancellationToken ct = default) => Task.FromResult<LoreRevisionInfo?>(null);
        public Task<IReadOnlyList<LoreBranchInfo>> ListBranchesAsync(string repo, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LoreBranchInfo>>(Array.Empty<LoreBranchInfo>());
        public Task<IReadOnlyList<LoreAssetHistoryEntry>> GetFileHistoryAsync(string repo, string path, string? branch = null, string? revision = null, int limit = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LoreAssetHistoryEntry>>(Array.Empty<LoreAssetHistoryEntry>());
        public Task<LorePushResult> PushBranchAsync(string repo, string? branch = null, bool fastForwardMerge = false, CancellationToken ct = default) => Task.FromResult(new LorePushResult { Success = true });
        public Task<LoreOperationResult> ExportFileAtRevisionAsync(string repo, string path, string? revision, string outputFilePath, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok(outputFilePath));
        public Task<LoreOperationResult> ResetBranchAsync(string repo, string revision, string? branch = null, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok($"reset:{revision}"));

        public Task<LoreOperationResult> SwitchBranchAsync(string repo, LoreBranchSwitchOptions options, CancellationToken ct = default)
        {
            if (ThrowOnSwitch)
            {
                return Task.FromException<LoreOperationResult>(new InvalidOperationException("Simulated native failure"));
            }
            return SwitchTcs.Task;
        }
    }

    public sealed class LoreExpandedScenarioTests
    {
        public static IEnumerable<object[]> DiffEdgeCases()
        {
            var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "diff-edge-cases.json"));
            var items = JsonConvert.DeserializeObject<List<DiffEdgeCase>>(json) ?? new List<DiffEdgeCase>();
            foreach (var item in items)
            {
                yield return new object[] { item.Name, item.Path, item.RawDiff, item.ExpectBinary, item.ExpectTruncated, item.ExpectedHunks };
            }
        }

        [Theory]
        [MemberData(nameof(DiffEdgeCases))]
        public void DDT_DiffParser_HandlesEdgeCases(
            string name,
            string path,
            string rawDiff,
            bool expectBinary,
            bool expectTruncated,
            int expectedHunks)
        {
            Assert.False(string.IsNullOrEmpty(name));
            var res = LoreDiffParser.ParseUnifiedDiff(path, rawDiff);
            Assert.True(res.Success);
            Assert.Equal(expectBinary, res.IsBinary);
            Assert.Equal(expectTruncated, res.IsTruncated);
            Assert.Equal(expectedHunks, res.Hunks.Count);
        }

        [Fact]
        public void DiffParser_TruncatesByByteLimit()
        {
            var huge = "@@ -1,1 +1,1 @@\n+" + new string('x', 5000);
            var res = LoreDiffParser.ParseUnifiedDiff("Assets/Huge.mat", huge, maxBytes: 256);
            Assert.True(res.IsTruncated);
        }

        [Fact]
        public void ShelfService_HandlesDeletedFilesMissingIdAndCorruptManifest()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "lore_shelf_edge_" + Guid.NewGuid().ToString("N"));
            var repoDir = Path.Combine(tempRoot, "repo");
            var shelfDir = Path.Combine(tempRoot, "shelves");
            var toDelete = Path.Combine(repoDir, "Assets", "Old.mat");
            Directory.CreateDirectory(Path.GetDirectoryName(toDelete)!);
            File.WriteAllText(toDelete, "will-be-deleted");

            try
            {
                var svc = new LoreShelfService(shelfDir);
                // Missing shelf ID returns typed error
                var missing = svc.ApplyShelf(repoDir, "nonexistent-id");
                Assert.False(missing.Success);
                Assert.Equal(LoreErrorCodes.ShelfNotFound, missing.ErrorCode);

                // Save shelf with a deleted file (does not exist on disk)
                var deletedEntry = new LoreStatusEntry
                {
                    Path = "Assets/Deleted.mat",
                    ChangeKind = LoreFileChangeKind.Deleted
                };
                var manifest = svc.SaveShelf(repoDir, "Delete Test", "main", "rev1", new[] { deletedEntry });

                // Recreate file on disk, then apply shelf -> should delete it
                var recreated = Path.Combine(repoDir, "Assets", "Deleted.mat");
                File.WriteAllText(recreated, "came-back");
                var applied = svc.ApplyShelf(repoDir, manifest.Id);
                Assert.True(applied.Success);
                Assert.False(File.Exists(recreated));

                // Inject a corrupt shelf manifest -> ListShelves skips it gracefully
                var corruptDir = Path.Combine(shelfDir, "corrupt_entry");
                Directory.CreateDirectory(corruptDir);
                File.WriteAllText(Path.Combine(corruptDir, LoreVcsConstants.ShelfManifestFileName), "{bad json");

                var list = svc.ListShelves();
                Assert.Single(list);
                Assert.Equal(manifest.Id, list[0].Id);
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        [Fact]
        public async Task BranchSwitch_PreventsConcurrentSwitch()
        {
            var slow = new SlowSwitchFakeClient();
            var host = new FakeAvatarHost();
            var orch = new BranchSwitchOrchestrator(slow, host);

            var firstTask = orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "a" });
            Assert.True(orch.IsSwitching);

            var second = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "b" });
            Assert.False(second.Success);
            Assert.Equal(LoreErrorCodes.SwitchInProgress, second.ErrorCode);

            slow.SwitchTcs.SetResult(LoreOperationResult.Ok("done"));
            var first = await firstTask;
            Assert.True(first.Success);
            Assert.False(orch.IsSwitching);
            Assert.Equal(1, host.LockCount);
            Assert.Equal(1, host.UnlockCount);
        }

        [Fact]
        public async Task BranchSwitch_UnlocksAndClearsOnException()
        {
            var failing = new SlowSwitchFakeClient { ThrowOnSwitch = true };
            var host = new FakeAvatarHost();
            var cleared = false;
            var orch = new BranchSwitchOrchestrator(failing, host, null, () => cleared = true);

            var report = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "boom" });
            Assert.False(report.Success);
            Assert.Equal(LoreErrorCodes.SwitchException, report.ErrorCode);
            Assert.True(cleared);
            Assert.Equal(1, host.LockCount);
            Assert.Equal(1, host.UnlockCount);
        }

        [Fact]
        public async Task BranchSwitch_FailsSafelyWhenSaveOpenScenesReturnsFalse()
        {
            var client = new FakeLoreClient();
            var host = new FakeAvatarHost { UnsavedScenes = true, SaveResult = false };
            var orch = new BranchSwitchOrchestrator(client, host);

            var report = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "alt" }, saveUnsavedScenes: true);
            Assert.False(report.Success);
            Assert.Equal(LoreErrorCodes.SaveScenesFailed, report.ErrorCode);
            Assert.Equal(0, host.LockCount);
        }

        [Fact]
        public void ProgressTracker_ClampsBoundsAndLimitsHistory()
        {
            var tracker = new LoreProgressTracker(maxHistory: 2);
            tracker.Begin("Op1");
            tracker.Report("Too low", -5f);
            Assert.Equal(0f, tracker.Current!.Progress01);
            tracker.Report("Too high", 99f);
            Assert.Equal(1f, tracker.Current!.Progress01);
            tracker.Complete(false, "Failed op", "err detail");

            tracker.Begin("Op2");
            tracker.Complete(true, "OK 2");
            tracker.Begin("Op3");
            tracker.Complete(true, "OK 3");

            Assert.Equal(2, tracker.History.Count);
            Assert.Equal("Op3", tracker.History[0].OperationName);
            Assert.Equal("Op2", tracker.History[1].OperationName);
        }

        [Theory]
        [InlineData("[1,2,3]", LoreJsonRpc.InvalidRequest)]
        [InlineData("", LoreJsonRpc.ParseError)]
        [InlineData("{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{}}", LoreJsonRpc.InvalidParams)]
        public async Task McpJsonRpcHandler_RejectsMalformedEnvelopes(string rawReq, int expectedCode)
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo");
            var handler = new LoreMcpJsonRpcHandler(router);
            var rawResp = await handler.HandleRequestAsync(rawReq);
            var parsed = JsonConvert.DeserializeObject<JsonRpcResponse<JToken>>(rawResp)!;
            Assert.NotNull(parsed.Error);
            Assert.Equal(expectedCode, parsed.Error!.Code);
        }

        [Fact]
        public async Task McpJsonRpcHandler_SupportsNotificationsInitialized()
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo");
            var handler = new LoreMcpJsonRpcHandler(router);
            var rawResp = await handler.HandleRequestAsync("{\"jsonrpc\":\"2.0\",\"id\":42,\"method\":\"notifications/initialized\"}");
            var parsed = JsonConvert.DeserializeObject<JsonRpcResponse<McpEmptyResult>>(rawResp)!;
            Assert.Null(parsed.Error);
        }

        [Fact]
        public async Task AgentRouter_ValidatesCommitAndShelfArguments()
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo", null, new LoreShelfService(Path.Combine(Path.GetTempPath(), "lore_unused_" + Guid.NewGuid().ToString("N"))));
            Assert.Equal(LoreErrorCodes.MissingArgument, (await router.DispatchAsync(LoreToolNames.Commit, "{}")).ErrorCode);
            Assert.Equal(LoreErrorCodes.MissingArgument, (await router.DispatchAsync(LoreToolNames.ShelfApply, "{}")).ErrorCode);
            Assert.Equal(LoreErrorCodes.MissingArgument, (await router.DispatchAsync(LoreToolNames.Stage, "{\"paths\":[]}")).ErrorCode);
        }
    }
}
