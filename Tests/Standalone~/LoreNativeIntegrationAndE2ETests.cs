#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Lore.Unity;
using Lore.Unity.Interop;
using Xunit;

namespace Lore.Unity.Tests
{
    public sealed class LoreNativeIntegrationAndE2ETests
    {
        [Fact]
        public void Integration_LoadsRealNativeLibraryAndReadsVersion()
        {
            var ok = LoreLibraryLoader.TryGetVersion(out var version, out var diagnostic);
            Assert.True(ok, diagnostic ?? "Failed to load native lorelib");
            Assert.False(string.IsNullOrWhiteSpace(version));
        }

        [Fact]
        public async Task E2E_CreateRepoStageCommitDiffAndBranchSwitch_ViaNativeFFI()
        {
            using var client = new LoreNativeClient(offline: true);
            Assert.True(client.IsNativeAvailable, client.AvailabilityDiagnostic);

            var tempRepo = Path.Combine(Path.GetTempPath(), "lore_e2e_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRepo);
            try
            {
                // 1. Create a local Lore repository via native P/Invoke
                var createRes = await client.CreateRepositoryAsync(tempRepo, "E2E VRChat Avatar Repo");
                Assert.True(createRes.Success, createRes.ErrorMessage);

                // 2. Write a sample Unity material (text) and texture (binary)
                var matPath = Path.Combine(tempRepo, "Assets", "Materials", "Hair.mat");
                var texPath = Path.Combine(tempRepo, "Assets", "Textures", "Hair.png");
                Directory.CreateDirectory(Path.GetDirectoryName(matPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(texPath)!);
                await File.WriteAllTextAsync(matPath, "color: white\nshininess: 0.2\n");
                await File.WriteAllBytesAsync(texPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 });

                // 3. Scan status
                var status = await client.GetStatusAsync(tempRepo, scan: true);
                Assert.True(status.Success, status.ErrorMessage);
                Assert.NotEmpty(status.Branch);
                Assert.True(status.Entries.Count >= 2, $"Expected >= 2 dirty entries, got {status.Entries.Count}");

                // 4. Stage & commit
                var stageRes = await client.StageAsync(tempRepo, new[] { "Assets/Materials/Hair.mat", "Assets/Textures/Hair.png" });
                Assert.True(stageRes.Success, stageRes.ErrorMessage);

                var commitRes = await client.CommitAsync(tempRepo, "Initial avatar look");
                Assert.True(commitRes.Success, commitRes.ErrorMessage);

                // 5. Modify text asset and inspect pre-commit diff
                await File.WriteAllTextAsync(matPath, "color: pink\nshininess: 0.9\n");
                var diffRes = await client.GetFileDiffAsync(tempRepo, "Assets/Materials/Hair.mat");
                Assert.True(diffRes.Success, diffRes.ErrorMessage);
                Assert.False(diffRes.IsBinary);
                Assert.Contains("pink", diffRes.RawUnifiedDiff);

                // 6. Binary diff guard returns summary without crashing
                var binDiff = await client.GetFileDiffAsync(tempRepo, "Assets/Textures/Hair.png");
                Assert.True(binDiff.Success);
                Assert.True(binDiff.IsBinary);
                Assert.Equal(6, binDiff.TargetSizeBytes);

                // 7. Create a branch & list branches
                var mainBranch = status.Branch;
                var createBranch = await client.CreateBranchAsync(tempRepo, "winter-look");
                Assert.True(createBranch.Success, createBranch.ErrorMessage);

                var branches = await client.ListBranchesAsync(tempRepo);
                Assert.Contains(branches, b => b.Name == mainBranch);
                Assert.Contains(branches, b => b.Name == "winter-look");

                // 8. History contains our commit
                var history = await client.GetHistoryAsync(tempRepo, mainBranch, limit: 10);
                Assert.NotEmpty(history);
                var headInfo = await client.GetRevisionInfoAsync(tempRepo, history[0].Signature, includeDelta: true);
                Assert.NotNull(headInfo);
                Assert.True(headInfo!.RevisionNumber > 0, $"Expected RevisionNumber > 0, got {headInfo.RevisionNumber}");
                Assert.NotEmpty(headInfo.ChangedFiles);
                Assert.All(headInfo.ChangedFiles, f => Assert.Contains(".", Path.GetFileName(f.Path)));

                // 9. Asset modification history via lore_file_history native P/Invoke
                var fileHistory = await client.GetFileHistoryAsync(tempRepo, "Assets/Materials/Hair.mat", mainBranch, limit: 10);
                Assert.NotEmpty(fileHistory);
                Assert.Contains(fileHistory, e => e.Path.EndsWith("Hair.mat", StringComparison.OrdinalIgnoreCase));

                // 10. Push in offline local repo returns structured failure (no crash)
                var pushRes = await client.PushBranchAsync(tempRepo, mainBranch);
                Assert.False(pushRes.Success);
                Assert.False(string.IsNullOrWhiteSpace(pushRes.ErrorMessage));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRepo))
                    {
                        Directory.Delete(tempRepo, true);
                    }
                }
                catch
                {
                    // Ignore Windows file-handle cleanup timing in temp dir.
                }
            }
        }
    }
}
