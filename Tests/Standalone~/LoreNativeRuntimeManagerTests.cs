#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity.Interop;
using Xunit;

namespace Lore.Unity.Tests
{
    public sealed class LoreNativeRuntimeManagerTests
    {
        [Theory]
        [InlineData("win-x64", "lorelib.dll", "Plugins/x86_64/lorelib.dll", "Windows", "x86_64")]
        [InlineData("linux-x64", "liblorelib.so", "Plugins/Linux/x86_64/liblorelib.so", "Linux", "x86_64")]
        [InlineData("osx-arm64", "liblorelib.dylib", "Plugins/macOS/arm64/liblorelib.dylib", "OSX", "ARM64")]
        public void TryResolve_ReturnsExpectedSpecForSupportedRids(
            string rid,
            string expectedBinary,
            string expectedRelPath,
            string expectedOs,
            string expectedCpu)
        {
            Assert.True(LoreNativePlatformSpec.TryResolve(rid, out var spec));
            Assert.NotNull(spec);
            Assert.Equal(expectedBinary, spec!.BinaryFileName);
            Assert.Equal(expectedRelPath, spec.PluginRelativePath);
            Assert.Equal(expectedOs, spec.UnityEditorOs);
            Assert.Equal(expectedCpu, spec.UnityEditorCpu);
            Assert.Equal(
                $"https://api.nuget.org/v3-flatcontainer/lorevcs.runtime.{rid}/0.15.0/lorevcs.runtime.{rid}.0.15.0.nupkg",
                spec.GetNuGetUrl(LoreNativeRuntimeConstants.DefaultNuGetBaseUrl, "0.15.0"));
        }

        [Fact]
        public void TryResolve_ReturnsFalseForUnknownRid()
        {
            Assert.False(LoreNativePlatformSpec.TryResolve("osx-x64", out var spec));
            Assert.Null(spec);
        }

        [Fact]
        public void LoadManifest_ReadsValidFileAndFallsBackWhenMissing()
        {
            var temp = CreateTempDir();
            try
            {
                var fallback = LoreNativeRuntimeManager.LoadManifest(temp);
                Assert.Equal(LoreNativeRuntimeConstants.DefaultVersion, fallback.LoreVcsVersion);
                Assert.Equal(LoreNativeRuntimeConstants.DefaultNuGetBaseUrl, fallback.NuGetBaseUrl);

                var toolsDir = Path.Combine(temp, "tools");
                Directory.CreateDirectory(toolsDir);
                File.WriteAllText(
                    Path.Combine(toolsDir, "lore-version.json"),
                    "{\"loreVcsVersion\":\"0.16.0\",\"nugetBaseUrl\":\"https://example.test/v3\",\"rids\":[\"win-x64\"]}");

                var loaded = LoreNativeRuntimeManager.LoadManifest(temp);
                Assert.Equal("0.16.0", loaded.LoreVcsVersion);
                Assert.Equal("https://example.test/v3", loaded.NuGetBaseUrl);
                Assert.Single(loaded.Rids);
            }
            finally
            {
                SafeDelete(temp);
            }
        }

        [Theory]
        [InlineData("win-x64", "lorelib.dll", "Windows", "x86_64")]
        [InlineData("linux-x64", "liblorelib.so", "Linux", "x86_64")]
        [InlineData("osx-arm64", "liblorelib.dylib", "OSX", "ARM64")]
        public void GenerateEditorOnlyPluginMeta_IsDeterministicAndEditorOnly(
            string rid,
            string fileName,
            string expectedOs,
            string expectedCpu)
        {
            Assert.True(LoreNativePlatformSpec.TryResolve(rid, out var spec));
            var meta1 = LoreNativeRuntimeManager.GenerateEditorOnlyPluginMeta(fileName, spec!);
            var meta2 = LoreNativeRuntimeManager.GenerateEditorOnlyPluginMeta(fileName, spec!);

            Assert.Equal(meta1, meta2);
            Assert.Contains($"CPU: {expectedCpu}", meta1);
            Assert.Contains($"OS: {expectedOs}", meta1);
            Assert.Contains("Any: \n    second:\n      enabled: 0", meta1);
            Assert.Contains("Editor: Editor\n    second:\n      enabled: 1", meta1);
            Assert.Contains("Standalone: Linux64\n    second:\n      enabled: 0", meta1);
            Assert.Contains("Standalone: OSXUniversal\n    second:\n      enabled: 0", meta1);
            Assert.Contains("Standalone: Win64\n    second:\n      enabled: 0", meta1);
        }

        [Fact]
        public void ExtractNupkgStream_ExtractsNativeFilesAndSkipsTraversalEntries()
        {
            var temp = CreateTempDir();
            try
            {
                var spec = LoreNativePlatformSpec.MacOsArm64;
                using var ms = BuildSyntheticNupkg(spec, new byte[] { 1, 2, 3, 4, 5, 6 }, includeTraversal: true);
                var extracted = LoreNativeRuntimeManager.ExtractNupkgStream(ms, spec, temp);

                Assert.Contains(Path.Combine(temp, "liblorelib.dylib"), extracted);
                Assert.Contains(Path.Combine(temp, "LICENSE.txt"), extracted);
                Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(temp)!, "evil.txt")));
                Assert.False(File.Exists(Path.Combine(temp, "evil.txt")));
            }
            finally
            {
                SafeDelete(temp);
            }
        }

        [Fact]
        public async Task EnsureInstalledAsync_DownloadsStreamsReportsProgressAndUsesCache()
        {
            var temp = CreateTempDir();
            try
            {
                var spec = LoreNativePlatformSpec.LinuxX64;
                var cacheRoot = Path.Combine(temp, "cache");
                var pluginDir = Path.Combine(temp, "Plugins", "Linux", "x86_64");
                var payload = BuildSyntheticNupkg(spec, new byte[4096], includeTraversal: false).ToArray();
                var handler = new FakeNupkgHandler(payload);
                var progressEvents = new List<LoreNativeDownloadProgress>();
                var progress = new SyncProgress(p => progressEvents.Add(p));

                var first = await LoreNativeRuntimeManager.EnsureInstalledAsync(
                    spec,
                    "0.15.0",
                    "https://fake.nuget.test/v3-flatcontainer",
                    cacheRoot,
                    pluginDir,
                    writeUnityMeta: true,
                    forceRedownload: false,
                    progress: progress,
                    httpHandler: handler);

                Assert.True(first.Success, first.ErrorMessage);
                Assert.False(first.UsedCache);
                Assert.True(first.RequiresAssetRefresh);
                Assert.Equal(1, handler.CallCount);
                Assert.True(File.Exists(Path.Combine(pluginDir, "liblorelib.so")));
                Assert.True(File.Exists(Path.Combine(pluginDir, "liblorelib.so.meta")));
                Assert.Contains(progressEvents, e => e.Progress01 >= 1f);

                var second = await LoreNativeRuntimeManager.EnsureInstalledAsync(
                    spec,
                    "0.15.0",
                    "https://fake.nuget.test/v3-flatcontainer",
                    cacheRoot,
                    pluginDir,
                    writeUnityMeta: true,
                    forceRedownload: false,
                    progress: progress,
                    httpHandler: handler);

                Assert.True(second.Success, second.ErrorMessage);
                Assert.True(second.UsedCache);
                Assert.False(second.RequiresAssetRefresh);
                Assert.Equal(1, handler.CallCount);
            }
            finally
            {
                SafeDelete(temp);
            }
        }

        [Fact]
        public void InstallFromLocalFile_SupportsBothRawBinaryAndNupkg()
        {
            var temp = CreateTempDir();
            try
            {
                var spec = LoreNativePlatformSpec.WindowsX64;
                var cacheRoot = Path.Combine(temp, "cache");
                var pluginDir = Path.Combine(temp, "plugin");
                var rawSource = Path.Combine(temp, "lorelib.dll");
                File.WriteAllBytes(rawSource, new byte[] { 0x4D, 0x5A, 0x01, 0x02 });

                var rawResult = LoreNativeRuntimeManager.InstallFromLocalFile(
                    rawSource, spec, "0.15.0", cacheRoot, pluginDir, writeUnityMeta: true);
                Assert.True(rawResult.Success, rawResult.ErrorMessage);
                Assert.Equal(4, new FileInfo(Path.Combine(pluginDir, "lorelib.dll")).Length);
                Assert.True(File.Exists(Path.Combine(pluginDir, "lorelib.dll.meta")));

                var nupkgPath = Path.Combine(temp, "runtime.nupkg");
                File.WriteAllBytes(nupkgPath, BuildSyntheticNupkg(spec, new byte[128], includeTraversal: false).ToArray());
                var zipResult = LoreNativeRuntimeManager.InstallFromLocalFile(
                    nupkgPath, spec, "0.15.0", cacheRoot, pluginDir, writeUnityMeta: true);
                Assert.True(zipResult.Success, zipResult.ErrorMessage);
                Assert.Equal(128, new FileInfo(Path.Combine(pluginDir, "lorelib.dll")).Length);
            }
            finally
            {
                SafeDelete(temp);
            }
        }

        [Fact]
        public void FindExistingBinary_RespectsPriorityOrder()
        {
            var temp = CreateTempDir();
            try
            {
                var spec = LoreNativePlatformSpec.WindowsX64;
                var pkgRoot = Path.Combine(temp, "pkg");
                var projRoot = Path.Combine(temp, "proj");
                var cacheRoot = Path.Combine(temp, "cache");

                var cacheBin = LoreNativeRuntimeManager.GetCachedBinaryPath(cacheRoot, "0.15.0", spec);
                Directory.CreateDirectory(Path.GetDirectoryName(cacheBin)!);
                File.WriteAllBytes(cacheBin, new byte[] { 1 });

                Assert.Equal(cacheBin, LoreNativeRuntimeManager.FindExistingBinary(spec, "0.15.0", pkgRoot, projRoot, cacheRoot));

                var assetsBin = Path.Combine(projRoot, "Assets", "Plugins", "LoreVcs", spec.PluginRelativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(assetsBin)!);
                File.WriteAllBytes(assetsBin, new byte[] { 2 });

                Assert.Equal(assetsBin, LoreNativeRuntimeManager.FindExistingBinary(spec, "0.15.0", pkgRoot, projRoot, cacheRoot));

                var pkgBin = Path.Combine(pkgRoot, spec.PluginRelativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(pkgBin)!);
                File.WriteAllBytes(pkgBin, new byte[] { 3 });

                Assert.Equal(pkgBin, LoreNativeRuntimeManager.FindExistingBinary(spec, "0.15.0", pkgRoot, projRoot, cacheRoot));
            }
            finally
            {
                SafeDelete(temp);
            }
        }

        [Fact]
        public void TryPreload_LoadsRealNativeLibraryOnCurrentPlatform()
        {
            var localBin = Path.Combine(AppContext.BaseDirectory, LoreLibraryLoader.ExpectedBinaryFileName);
            Assert.True(File.Exists(localBin), $"Expected native test binary at '{localBin}'.");

            var ok = LoreLibraryLoader.TryPreload(localBin, out var err);
            Assert.True(ok, err);
            Assert.Equal(localBin, LoreLibraryLoader.LoadedBinaryPath);

            var versionOk = LoreLibraryLoader.TryGetVersion(out var version, out var diag);
            Assert.True(versionOk, diag);
            Assert.False(string.IsNullOrWhiteSpace(version));
        }

        private static MemoryStream BuildSyntheticNupkg(LoreNativePlatformSpec spec, byte[] binaryBytes, bool includeTraversal)
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var binEntry = zip.CreateEntry($"{spec.NupkgNativePrefix}{spec.BinaryFileName}");
                using (var s = binEntry.Open()) s.Write(binaryBytes, 0, binaryBytes.Length);

                var licEntry = zip.CreateEntry($"{spec.NupkgNativePrefix}LICENSE.txt");
                using (var s = licEntry.Open())
                {
                    var bytes = Encoding.UTF8.GetBytes("MIT");
                    s.Write(bytes, 0, bytes.Length);
                }

                if (includeTraversal)
                {
                    var evilEntry = zip.CreateEntry($"{spec.NupkgNativePrefix}../evil.txt");
                    using (var s = evilEntry.Open())
                    {
                        var bytes = Encoding.UTF8.GetBytes("nope");
                        s.Write(bytes, 0, bytes.Length);
                    }
                }
            }
            ms.Position = 0;
            return ms;
        }

        private sealed class FakeNupkgHandler : HttpMessageHandler
        {
            private readonly byte[] _payload;
            public int CallCount { get; private set; }

            public FakeNupkgHandler(byte[] payload) => _payload = payload;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                var content = new ByteArrayContent(_payload);
                content.Headers.ContentLength = _payload.Length;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }

        private sealed class SyncProgress : IProgress<LoreNativeDownloadProgress>
        {
            private readonly Action<LoreNativeDownloadProgress> _callback;
            public SyncProgress(Action<LoreNativeDownloadProgress> callback) => _callback = callback;
            public void Report(LoreNativeDownloadProgress value) => _callback(value);
        }

        private static string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "lore_runtime_mgr_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void SafeDelete(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }
    }
}
