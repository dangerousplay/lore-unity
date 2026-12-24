#nullable enable
using System;
using System.IO;
using Lore.Unity;
using Lore.Unity.Editor;
using Lore.Unity.Interop;
using NUnit.Framework;
using UnityEditor;

namespace Lore.Unity.Tests.EditMode
{
    public sealed class LoreUnityEditModeTests
    {
        [Test]
        public void NativeLibrary_LoadsAndReturnsVersion_InsideUnityEditor()
        {
            var ok = LoreLibraryLoader.TryGetVersion(out var version, out var diagnostic);
            Assert.IsTrue(ok, diagnostic ?? "Failed to load lorelib inside Unity Editor.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(version));
        }

        [Test]
        public void PathUtils_NormalizesWindowsAndLinuxPaths_InUnityRuntime()
        {
            Assert.AreEqual("Assets/Avatars/Neko.prefab", LorePathUtils.NormalizeRepoRelativePath(@"./Assets\Avatars\Neko.prefab"));
            Assert.IsTrue(LorePathUtils.IsLikelyBinaryExtension("Assets/Textures/Face.png"));
            Assert.IsFalse(LorePathUtils.IsLikelyBinaryExtension("Assets/Materials/Hair.mat"));
        }

        [Test]
        public void ProgressTracker_TracksStartEndElapsedAndHistory_InUnityRuntime()
        {
            var tracker = new LoreProgressTracker(5);
            tracker.Begin("Unity Switch Test", "Preparing...");
            tracker.Report("Reloading avatar...", 0.7f);
            var completed = tracker.Complete(true, "Done");

            Assert.IsTrue(completed.IsCompleted);
            Assert.IsTrue(completed.Succeeded);
            Assert.IsNotNull(completed.EndTimeUtc);
            Assert.AreEqual(1, tracker.History.Count);
        }

        [Test]
        public void ShelfService_SavesAndAppliesOutsideAssets_InUnityRuntime()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "lore_unity_editmode_shelf_" + Guid.NewGuid().ToString("N"));
            var repoDir = Path.Combine(tempRoot, "repo");
            var shelfDir = Path.Combine(tempRoot, "shelves");
            var matFile = Path.Combine(repoDir, "Assets", "Hair.mat");
            Directory.CreateDirectory(Path.GetDirectoryName(matFile)!);
            File.WriteAllText(matFile, "wip-shader-color: gold");

            try
            {
                var svc = new LoreShelfService(shelfDir);
                var manifest = svc.SaveShelf(repoDir, "Gold Hair", "main", "rev1", new[]
                {
                    new LoreStatusEntry { Path = "Assets/Hair.mat", ChangeKind = LoreFileChangeKind.Modified, IsDirty = true }
                });

                File.WriteAllText(matFile, "branch-shader-color: silver");
                var applied = svc.ApplyShelf(repoDir, manifest.Id);
                Assert.IsTrue(applied.Success, applied.ErrorMessage);
                Assert.AreEqual("wip-shader-color: gold", File.ReadAllText(matFile));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        [Test]
        public void LoreVcsWindow_OpensAndClosesWithoutExceptions()
        {
            if (UnityEngine.SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                var headlessWin = UnityEngine.ScriptableObject.CreateInstance<LoreVcsWindow>();
                Assert.IsNotNull(headlessWin);
                UnityEngine.Object.DestroyImmediate(headlessWin);
                return;
            }

            LoreVcsWindow.OpenWindow();
            var win = EditorWindow.GetWindow<LoreVcsWindow>();
            Assert.IsNotNull(win);
            win.Close();
        }

        [Test]
        public void NativeClient_CreateScanStageCommitDiffAndFileHistory_InsideUnityEditor()
        {
            using var client = new LoreNativeClient(offline: true);
            Assert.IsTrue(client.IsNativeAvailable, client.AvailabilityDiagnostic);

            var tempRepo = Path.Combine(Path.GetTempPath(), "lore_unity_em_e2e_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRepo);
            try
            {
                var created = client.CreateRepositoryAsync(tempRepo, "Unity EditMode Repo").GetAwaiter().GetResult();
                Assert.IsTrue(created.Success, created.ErrorMessage);

                var matPath = Path.Combine(tempRepo, "Assets", "Hair.mat");
                Directory.CreateDirectory(Path.GetDirectoryName(matPath)!);
                File.WriteAllText(matPath, "color: red\n");

                var status = client.GetStatusAsync(tempRepo, scan: true).GetAwaiter().GetResult();
                Assert.IsTrue(status.Success, status.ErrorMessage);
                Assert.GreaterOrEqual(status.Entries.Count, 1);

                var staged = client.StageAsync(tempRepo, new[] { "Assets/Hair.mat" }).GetAwaiter().GetResult();
                Assert.IsTrue(staged.Success, staged.ErrorMessage);

                var committed = client.CommitAsync(tempRepo, "Unity EditMode commit").GetAwaiter().GetResult();
                Assert.IsTrue(committed.Success, committed.ErrorMessage);

                File.WriteAllText(matPath, "color: blue\n");
                var diff = client.GetFileDiffAsync(tempRepo, "Assets/Hair.mat").GetAwaiter().GetResult();
                Assert.IsTrue(diff.Success, diff.ErrorMessage);
                StringAssert.Contains("blue", diff.RawUnifiedDiff);

                var history = client.GetFileHistoryAsync(tempRepo, "Assets/Hair.mat", status.Branch, null, 10).GetAwaiter().GetResult();
                Assert.IsNotEmpty(history);
            }
            finally
            {
                try { if (Directory.Exists(tempRepo)) Directory.Delete(tempRepo, true); } catch { }
            }
        }

        [Test]
        public void NativeRuntimeManager_LoadsManifestGeneratesMetaAndResolvesPackageRoot_InUnityEditor()
        {
            var manifest = LoreNativeRuntimeManager.LoadManifest(LoreNativeBootstrap.ActivePackageRoot);
            Assert.IsFalse(string.IsNullOrWhiteSpace(manifest.LoreVcsVersion));
            Assert.IsNotNull(LoreNativePlatformSpec.MacOsArm64);

            var meta = LoreNativeRuntimeManager.GenerateEditorOnlyPluginMeta("liblorelib.dylib", LoreNativePlatformSpec.MacOsArm64);
            StringAssert.Contains("CPU: ARM64", meta);
            StringAssert.Contains("OS: OSX", meta);
            StringAssert.Contains("Standalone: OSXUniversal\n    second:\n      enabled: 0", meta);
        }
    }
}
