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

        [Fact]
        public async Task E2E_ExportFileAndBinaryTextureDiff_ReturnsRealBeforeAndAfterBytes()
        {
            using var client = new LoreNativeClient(offline: true);
            Assert.True(client.IsNativeAvailable, client.AvailabilityDiagnostic);

            var tempRepo = Path.Combine(Path.GetTempPath(), "lore_texdiff_" + Guid.NewGuid().ToString("N"));
            var customExport = Path.Combine(Path.GetTempPath(), "lore_export_" + Guid.NewGuid().ToString("N") + ".png");
            Directory.CreateDirectory(tempRepo);
            try
            {
                var createRes = await client.CreateRepositoryAsync(tempRepo, "Texture Diff Repo");
                Assert.True(createRes.Success, createRes.ErrorMessage);

                var texRel = "Assets/Textures/Eye.png";
                var texFull = Path.Combine(tempRepo, "Assets", "Textures", "Eye.png");
                Directory.CreateDirectory(Path.GetDirectoryName(texFull)!);

                var pngV1 = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03, 0x04 };
                var pngV2 = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF };

                await File.WriteAllBytesAsync(texFull, pngV1);
                Assert.True((await client.StageAsync(tempRepo, new[] { texRel })).Success);
                Assert.True((await client.CommitAsync(tempRepo, "Add eye v1")).Success);
                var rev1 = (await client.GetStatusAsync(tempRepo, scan: false)).Revision;
                Assert.False(string.IsNullOrEmpty(rev1));

                // Direct export via lore_file_write
                var exportRes = await client.ExportFileAtRevisionAsync(tempRepo, texRel, rev1, customExport);
                Assert.True(exportRes.Success, exportRes.ErrorMessage);
                Assert.Equal(pngV1, await File.ReadAllBytesAsync(customExport));

                // Working tree modification -> pre-commit binary diff fetches real Before from HEAD + After from disk
                await File.WriteAllBytesAsync(texFull, pngV2);
                var workingDiff = await client.GetFileDiffAsync(tempRepo, texRel, null, null);
                Assert.True(workingDiff.Success, workingDiff.ErrorMessage);
                Assert.True(workingDiff.IsBinary);
                Assert.Equal(rev1, workingDiff.SourceRevision);
                Assert.Equal(pngV1, workingDiff.SourcePreviewBytes);
                Assert.Equal(pngV2, workingDiff.TargetPreviewBytes);
                Assert.Equal(pngV1.Length, workingDiff.SourceSizeBytes);
                Assert.Equal(pngV2.Length, workingDiff.TargetSizeBytes);

                // Commit v2 -> revision-to-revision binary diff fetches both Before and After from Lore history
                Assert.True((await client.StageAsync(tempRepo, new[] { texRel })).Success);
                Assert.True((await client.CommitAsync(tempRepo, "Update eye v2")).Success);
                var rev2 = (await client.GetStatusAsync(tempRepo, scan: false)).Revision;

                var histDiff = await client.GetFileDiffAsync(tempRepo, texRel, rev1, rev2);
                Assert.True(histDiff.Success, histDiff.ErrorMessage);
                Assert.True(histDiff.IsBinary);
                Assert.Equal(pngV1, histDiff.SourcePreviewBytes);
                Assert.Equal(pngV2, histDiff.TargetPreviewBytes);
            }
            finally
            {
                try { if (File.Exists(customExport)) File.Delete(customExport); } catch { }
                try { if (Directory.Exists(tempRepo)) Directory.Delete(tempRepo, true); } catch { }
            }
        }

        [Fact]
        public async Task Change_Stage_Commit_And_Rollback_RestoresPreviousRevisionAndBytes()
        {
            using var client = new LoreNativeClient(offline: true);
            Assert.True(client.IsNativeAvailable, client.AvailabilityDiagnostic);

            var tempRepo = Path.Combine(Path.GetTempPath(), "lore_rollback_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRepo);
            try
            {
                var createRes = await client.CreateRepositoryAsync(tempRepo, "Rollback Test Repo");
                Assert.True(createRes.Success, createRes.ErrorMessage);

                var matRel = "Assets/Materials/Body.mat";
                var matFull = Path.Combine(tempRepo, "Assets", "Materials", "Body.mat");
                Directory.CreateDirectory(Path.GetDirectoryName(matFull)!);

                const string v1 = "_Glossiness: 0.14\n_Metallic: 0.0\n";
                const string v2 = "_Glossiness: 0.32\n_Metallic: 0.08\n";

                await File.WriteAllTextAsync(matFull, v1);
                Assert.True((await client.StageAsync(tempRepo, new[] { matRel })).Success);
                Assert.True((await client.CommitAsync(tempRepo, "Base look v1")).Success);

                var st1 = await client.GetStatusAsync(tempRepo, scan: true);
                Assert.True(st1.Success, st1.ErrorMessage);
                var branch = st1.Branch;
                var rev1 = st1.Revision;
                Assert.False(string.IsNullOrEmpty(rev1));

                // Change -> Stage -> Commit v2
                await File.WriteAllTextAsync(matFull, v2);
                Assert.True((await client.StageAsync(tempRepo, new[] { matRel })).Success);
                Assert.True((await client.CommitAsync(tempRepo, "Polish look v2")).Success);

                var st2 = await client.GetStatusAsync(tempRepo, scan: true);
                Assert.True(st2.Success, st2.ErrorMessage);
                var rev2 = st2.Revision;
                Assert.NotEqual(rev1, rev2);
                Assert.Equal(v2, await File.ReadAllTextAsync(matFull));

                // Rollback branch pointer to rev1 and sync working tree
                var resetBranch = await client.ResetBranchAsync(tempRepo, rev1, branch);
                Assert.True(resetBranch.Success, resetBranch.ErrorMessage);

                var switchSync = await client.SwitchBranchAsync(tempRepo, new LoreBranchSwitchOptions
                {
                    Branch = branch,
                    LocalOnly = true,
                    ResetLocalChanges = true
                });
                Assert.True(switchSync.Success, switchSync.ErrorMessage);

                Assert.Equal(v1, await File.ReadAllTextAsync(matFull));

                var stAfter = await client.GetStatusAsync(tempRepo, scan: true);
                Assert.True(stAfter.Success, stAfter.ErrorMessage);
                Assert.Equal(rev1, stAfter.Revision);
                Assert.Empty(stAfter.Entries);

                var histAfter = await client.GetHistoryAsync(tempRepo, branch, limit: 10);
                Assert.NotEmpty(histAfter);
                Assert.Equal(rev1, histAfter[0].Signature);
            }
            finally
            {
                try { if (Directory.Exists(tempRepo)) Directory.Delete(tempRepo, true); } catch { }
            }
        }
    }
}
