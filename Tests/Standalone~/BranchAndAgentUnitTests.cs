#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity;
using Lore.Unity.Agent;
using Xunit;

namespace Lore.Unity.Tests
{
    internal sealed class FakeLoreClient : ILoreClient
    {
        public bool IsNativeAvailable => true;
        public string? AvailabilityDiagnostic => null;
        public LoreOperationResult SwitchResult { get; set; } = LoreOperationResult.Ok("switched");
        public LoreStatusResult StatusResult { get; set; } = new LoreStatusResult { Success = true, Branch = "main", Revision = "abcdef123456" };

        public void Dispose() { }
        public Task<LoreStatusResult> GetStatusAsync(string repo, bool scan = false, CancellationToken ct = default) => Task.FromResult(StatusResult);
        public Task<LoreOperationResult> StageAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok("staged"));
        public Task<LoreOperationResult> UnstageAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok("unstaged"));
        public Task<LoreOperationResult> MarkDirtyAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok("dirty"));
        public Task<LoreOperationResult> ResetAsync(string repo, IReadOnlyList<string> paths, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok("reset"));
        public Task<LoreOperationResult> CommitAsync(string repo, string message, CancellationToken ct = default) => Task.FromResult(LoreOperationResult.Ok($"committed:{message}"));
        public Task<LoreDiffResult> GetFileDiffAsync(string repo, string path, string? src = null, string? dst = null, CancellationToken ct = default) =>
            Task.FromResult(LoreDiffParser.ParseUnifiedDiff(path, "@@ -1,1 +1,1 @@\n-old\n+new\n", src, dst));
        public Task<IReadOnlyList<LoreRevisionInfo>> GetHistoryAsync(string repo, string? branch = null, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LoreRevisionInfo>>(new[] { new LoreRevisionInfo { Signature = "abcdef123456", Message = "Initial look" } });
        public Task<LoreRevisionInfo?> GetRevisionInfoAsync(string repo, string revision, bool includeDelta = true, CancellationToken ct = default) =>
            Task.FromResult<LoreRevisionInfo?>(new LoreRevisionInfo { Signature = revision, Message = "Detail" });
        public Task<IReadOnlyList<LoreBranchInfo>> ListBranchesAsync(string repo, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LoreBranchInfo>>(new[] { new LoreBranchInfo { Name = "main", IsCurrent = true } });
        public Task<LoreOperationResult> SwitchBranchAsync(string repo, LoreBranchSwitchOptions options, CancellationToken ct = default) =>
            Task.FromResult(SwitchResult);
        public Task<LoreOperationResult> ResetBranchAsync(string repo, string revision, string? branch = null, CancellationToken ct = default) =>
            Task.FromResult(LoreOperationResult.Ok($"reset:{revision}"));
        public Task<IReadOnlyList<LoreAssetHistoryEntry>> GetFileHistoryAsync(string repo, string path, string? branch = null, string? revision = null, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LoreAssetHistoryEntry>>(new[] { new LoreAssetHistoryEntry { Path = path, Revision = "abcdef123456", RevisionNumber = 1, SizeBytes = 128, ChangeKind = LoreFileChangeKind.Added } });
        public Task<LorePushResult> PushBranchAsync(string repo, string? branch = null, bool fastForwardMerge = false, CancellationToken ct = default) =>
            Task.FromResult(new LorePushResult { Success = true, Branch = branch ?? "main", Remote = "origin", Message = "Uploaded." });
        public Task<LoreOperationResult> ExportFileAtRevisionAsync(string repo, string path, string? revision, string outputFilePath, CancellationToken ct = default) =>
            Task.FromResult(LoreOperationResult.Ok(outputFilePath));
    }

    internal sealed class FakeAvatarHost : ILoreAvatarReloadHost
    {
        public int LockCount;
        public int UnlockCount;
        public int RefreshCount;
        public int ReloadCount;
        public bool UnsavedScenes;
        public bool SaveResult = true;
        public LoreAvatarSnapshot? ActiveAvatar = new LoreAvatarSnapshot { Name = "NekoAvatar", HierarchyPath = "NekoAvatar", PrefabAssetPath = "Assets/Neko.prefab", IsPrefabInstance = true, HasAvatarDescriptor = true };

        public LoreAvatarSnapshot? CaptureActiveAvatar() => ActiveAvatar;
        public bool HasUnsavedScenes() => UnsavedScenes;
        public bool SaveOpenScenes() => SaveResult;
        public void LockReloadAssemblies() => LockCount++;
        public void UnlockReloadAssemblies() => UnlockCount++;
        public void RefreshAssetDatabase() => RefreshCount++;
        public LoreAvatarReloadReport ReloadAvatar(LoreAvatarSnapshot? snapshot, string branch, string revision)
        {
            ReloadCount++;
            return new LoreAvatarReloadReport
            {
                Success = true,
                Reloaded = snapshot != null,
                AvatarName = snapshot?.Name ?? string.Empty,
                Branch = branch,
                Revision = revision,
                Summary = $"Reloaded {snapshot?.Name}"
            };
        }
    }

    public sealed class BranchAndAgentUnitTests
    {
        [Fact]
        public async Task SwitchAndReload_LocksUnlocksRefreshesAndReloadsAvatar()
        {
            var client = new FakeLoreClient();
            var host = new FakeAvatarHost();
            var persisted = false;
            var cleared = false;
            var orch = new BranchSwitchOrchestrator(
                client,
                host,
                (_, _, _) => persisted = true,
                () => cleared = true);

            var report = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "winter-outfit" }, reloadAvatar: true);
            Assert.True(report.Success);
            Assert.True(persisted);
            Assert.True(cleared);
            Assert.Equal(1, host.LockCount);
            Assert.Equal(1, host.UnlockCount);
            Assert.Equal(1, host.RefreshCount);
            Assert.Equal(1, host.ReloadCount);
            Assert.Equal("NekoAvatar", report.AvatarReload?.AvatarName);
        }

        [Fact]
        public async Task SwitchAndReload_UnlocksEvenWhenSwitchFails()
        {
            var client = new FakeLoreClient { SwitchResult = LoreOperationResult.Fail("Conflict detected", "CONFLICT") };
            var host = new FakeAvatarHost();
            var cleared = false;
            var orch = new BranchSwitchOrchestrator(client, host, null, () => cleared = true);

            var report = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "broken" });
            Assert.False(report.Success);
            Assert.Equal("CONFLICT", report.ErrorCode);
            Assert.True(cleared);
            Assert.Equal(1, host.LockCount);
            Assert.Equal(1, host.UnlockCount);
            Assert.Equal(0, host.RefreshCount);
            Assert.Equal(0, host.ReloadCount);
        }

        [Fact]
        public async Task SwitchAndReload_BlocksWhenUnsavedScenesNotConfirmed()
        {
            var client = new FakeLoreClient();
            var host = new FakeAvatarHost { UnsavedScenes = true };
            var orch = new BranchSwitchOrchestrator(client, host);

            var report = await orch.SwitchAndReloadAsync("/repo", new LoreBranchSwitchOptions { Branch = "alt" }, saveUnsavedScenes: false);
            Assert.False(report.Success);
            Assert.Equal("UNSAVED_SCENES", report.ErrorCode);
            Assert.Equal(0, host.LockCount);
        }

        [Fact]
        public async Task AgentRouter_RejectsDestructiveResetWithoutConfirmation()
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo", new FakeAvatarHost());
            var resp = await router.DispatchAsync("lore_branch_switch_and_reload", "{\"branch\":\"main\",\"reset\":true}");
            Assert.False(resp.Ok);
            Assert.Equal("RESET_CONFIRMATION_REQUIRED", resp.ErrorCode);
        }

        [Fact]
        public async Task AgentRouter_AllowsStatusDiffAndConfirmedSwitch()
        {
            var host = new FakeAvatarHost();
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo", host);

            var status = await router.DispatchAsync("lore_status", "{\"scan\":true}");
            Assert.True(status.Ok);

            var diff = await router.DispatchAsync("lore_diff", "{\"path\":\"Assets/Hair.mat\"}");
            Assert.True(diff.Ok);

            var sw = await router.DispatchAsync("lore_branch_switch_and_reload", "{\"branch\":\"outfit-b\",\"reset\":true,\"confirmReset\":true}");
            Assert.True(sw.Ok);
            Assert.Equal(1, host.ReloadCount);
        }

        [Fact]
        public async Task AgentRouter_ValidatesMissingArgumentsAndUnknownTools()
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo");
            Assert.Equal("MISSING_ARGUMENT", (await router.DispatchAsync("lore_diff", "{}")).ErrorCode);
            Assert.Equal("MISSING_ARGUMENT", (await router.DispatchAsync("lore_file_history", "{}")).ErrorCode);
            Assert.Equal("UNKNOWN_TOOL", (await router.DispatchAsync("lore_nonexistent", "{}")).ErrorCode);
        }

        [Fact]
        public async Task ShelfService_SavesListsAppliesAndDeletesUncommittedChanges()
        {
            var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lore_shelf_" + Guid.NewGuid().ToString("N"));
            var repoDir = System.IO.Path.Combine(tempRoot, "repo");
            var shelfDir = System.IO.Path.Combine(tempRoot, "shelves");
            var filePath = System.IO.Path.Combine(repoDir, "Assets", "Hair.mat");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filePath)!);
            await System.IO.File.WriteAllTextAsync(filePath, "wip-color: violet");

            try
            {
                var shelf = new LoreShelfService(shelfDir);
                var client = new FakeLoreClient
                {
                    StatusResult = new LoreStatusResult
                    {
                        Success = true,
                        Branch = "main",
                        Revision = "abc123",
                        Entries = new List<LoreStatusEntry>
                        {
                            new LoreStatusEntry { Path = "Assets/Hair.mat", ChangeKind = LoreFileChangeKind.Modified, IsDirty = true }
                        }
                    }
                };
                var router = new LoreAgentCommandRouter(client, () => repoDir, new FakeAvatarHost(), shelf);

                var savedResp = await router.DispatchAsync("lore_shelf_save", "{\"label\":\"Violet Hair WIP\"}");
                Assert.True(savedResp.Ok);
                var savedManifest = Assert.IsType<LoreShelfManifest>(savedResp.Data);

                var listedResp = await router.DispatchAsync("lore_shelf_list", "{}");
                Assert.True(listedResp.Ok);
                Assert.Single(shelf.ListShelves());

                // Overwrite working file, then re-apply shelf
                await System.IO.File.WriteAllTextAsync(filePath, "other-branch-color: blue");
                var applyResp = await router.DispatchAsync("lore_shelf_apply", $"{{\"shelfId\":\"{savedManifest.Id}\"}}");
                Assert.True(applyResp.Ok);
                Assert.Equal("wip-color: violet", await System.IO.File.ReadAllTextAsync(filePath));

                var pushResp = await router.DispatchAsync("lore_push", "{\"branch\":\"main\"}");
                Assert.True(pushResp.Ok);

                var histResp = await router.DispatchAsync("lore_file_history", "{\"path\":\"Assets/Hair.mat\"}");
                Assert.True(histResp.Ok);

                Assert.True(shelf.DeleteShelf(savedManifest.Id));
                Assert.Empty(shelf.ListShelves());
            }
            finally
            {
                if (System.IO.Directory.Exists(tempRoot)) System.IO.Directory.Delete(tempRoot, true);
            }
        }

        [Fact]
        public async Task McpJsonRpcHandler_HandlesInitializeToolsListToolsCallAndErrors()
        {
            var router = new LoreAgentCommandRouter(new FakeLoreClient(), () => "/repo", new FakeAvatarHost());
            const string manifest = "{\"tools\":[{\"name\":\"lore_status\",\"description\":\"Status\"}]}";
            var handler = new LoreMcpJsonRpcHandler(router, manifest);

            var initResp = await handler.HandleRequestAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\"}");
            Assert.Contains(LoreJsonRpc.ServerName, initResp);
            Assert.Contains(LoreJsonRpc.ProtocolVersion, initResp);

            var listResp = await handler.HandleRequestAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
            Assert.Contains("lore_status", listResp);

            var callResp = await handler.HandleRequestAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"lore_status\",\"arguments\":{\"scan\":true}}}");
            Assert.Contains("\"isError\":false", callResp);
            Assert.Contains("main", callResp);

            var unknownMethod = await handler.HandleRequestAsync("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"nope\"}");
            Assert.Contains("-32601", unknownMethod);

            var badJson = await handler.HandleRequestAsync("{not-valid-json");
            Assert.Contains("-32700", badJson);
        }

        [Fact]
        public async Task ProgressTracker_RecordsStartTimeProgressEndTimeElapsedAndHistory()
        {
            var tracker = new LoreProgressTracker(maxHistory: 3);
            var events = new List<LoreProgressSnapshot>();
            tracker.OnProgressChanged += snap => events.Add(snap);

            var start = tracker.Begin("Switch Branch", "Locking reload...");
            Assert.False(start.IsCompleted);
            Assert.Null(start.EndTimeUtc);
            Assert.Equal("Running...", start.EndTimeLocalFormatted);

            tracker.Report("Switching via lorelib...", 0.5f);
            await Task.Delay(15);
            var done = tracker.Complete(true, "Avatar reloaded");

            Assert.True(done.IsCompleted);
            Assert.True(done.Succeeded);
            Assert.NotNull(done.EndTimeUtc);
            Assert.True(done.EndTimeUtc >= done.StartTimeUtc);
            Assert.True(done.ElapsedMs >= 10);
            Assert.Equal(1f, done.Progress01);
            Assert.Equal(3, events.Count);
            Assert.Single(tracker.History);
        }
    }
}
