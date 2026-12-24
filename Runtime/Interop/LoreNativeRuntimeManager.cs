#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Lore.Unity.Interop
{
    public sealed class LoreVersionManifest
    {
        [JsonProperty("loreVcsVersion")]
        public string LoreVcsVersion { get; set; } = LoreNativeRuntimeConstants.DefaultVersion;

        [JsonProperty("nugetBaseUrl")]
        public string NuGetBaseUrl { get; set; } = LoreNativeRuntimeConstants.DefaultNuGetBaseUrl;

        [JsonProperty("rids", ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> Rids { get; set; } = new List<string>
        {
            LoreNativeRuntimeConstants.RidWinX64,
            LoreNativeRuntimeConstants.RidLinuxX64,
            LoreNativeRuntimeConstants.RidOsxArm64
        };
    }

    public sealed class LoreNativePlatformSpec
    {
        public string Rid { get; }
        public string PackageId { get; }
        public string BinaryFileName { get; }
        public string PluginRelativeDirectory { get; }
        public string PluginRelativePath { get; }
        public string UnityEditorOs { get; }
        public string UnityEditorCpu { get; }
        public string NupkgNativePrefix { get; }

        private LoreNativePlatformSpec(
            string rid,
            string binaryFileName,
            string pluginRelativeDirectory,
            string pluginRelativePath,
            string unityEditorOs,
            string unityEditorCpu)
        {
            Rid = rid;
            PackageId = LoreNativeRuntimeConstants.PackageIdPrefix + rid;
            BinaryFileName = binaryFileName;
            PluginRelativeDirectory = pluginRelativeDirectory;
            PluginRelativePath = pluginRelativePath;
            UnityEditorOs = unityEditorOs;
            UnityEditorCpu = unityEditorCpu;
            NupkgNativePrefix = $"runtimes/{rid}/native/";
        }

        public string GetNuGetUrl(string baseUrl, string version)
        {
            var trimmedBase = (string.IsNullOrWhiteSpace(baseUrl) ? LoreNativeRuntimeConstants.DefaultNuGetBaseUrl : baseUrl).TrimEnd('/');
            var lowerId = PackageId.ToLowerInvariant();
            var lowerVer = (string.IsNullOrWhiteSpace(version) ? LoreNativeRuntimeConstants.DefaultVersion : version).Trim().ToLowerInvariant();
            return $"{trimmedBase}/{lowerId}/{lowerVer}/{lowerId}.{lowerVer}.nupkg";
        }

        public static readonly LoreNativePlatformSpec WindowsX64 = new LoreNativePlatformSpec(
            LoreNativeRuntimeConstants.RidWinX64,
            LoreNativeRuntimeConstants.BinaryWin,
            LoreNativeRuntimeConstants.PluginRelDirWin,
            LoreNativeRuntimeConstants.PluginRelPathWin,
            "Windows",
            "x86_64");

        public static readonly LoreNativePlatformSpec LinuxX64 = new LoreNativePlatformSpec(
            LoreNativeRuntimeConstants.RidLinuxX64,
            LoreNativeRuntimeConstants.BinaryLinux,
            LoreNativeRuntimeConstants.PluginRelDirLinux,
            LoreNativeRuntimeConstants.PluginRelPathLinux,
            "Linux",
            "x86_64");

        public static readonly LoreNativePlatformSpec MacOsArm64 = new LoreNativePlatformSpec(
            LoreNativeRuntimeConstants.RidOsxArm64,
            LoreNativeRuntimeConstants.BinaryMac,
            LoreNativeRuntimeConstants.PluginRelDirMac,
            LoreNativeRuntimeConstants.PluginRelPathMac,
            "OSX",
            "ARM64");

        public static readonly IReadOnlyList<LoreNativePlatformSpec> AllSupported = new[]
        {
            WindowsX64,
            LinuxX64,
            MacOsArm64
        };

        public static bool TryResolve(string? rid, out LoreNativePlatformSpec? spec)
        {
            spec = null;
            if (string.IsNullOrWhiteSpace(rid))
            {
                return false;
            }

            for (var i = 0; i < AllSupported.Count; i++)
            {
                if (string.Equals(AllSupported[i].Rid, rid!.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    spec = AllSupported[i];
                    return true;
                }
            }

            return false;
        }

        public static bool TryResolveCurrent(out LoreNativePlatformSpec? spec, out string? error)
        {
            spec = null;
            error = null;
            var arch = RuntimeInformation.ProcessArchitecture;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                if (arch == Architecture.X64)
                {
                    spec = WindowsX64;
                    return true;
                }

                error = $"Unsupported Windows architecture '{arch}'. Supported: x64 (win-x64).";
                return false;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                if (arch == Architecture.X64)
                {
                    spec = LinuxX64;
                    return true;
                }

                error = $"Unsupported Linux architecture '{arch}'. Supported: x64 (linux-x64).";
                return false;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                if (arch == Architecture.Arm64)
                {
                    spec = MacOsArm64;
                    return true;
                }

                error = $"Unsupported macOS architecture '{arch}'. LoreVcs currently publishes osx-arm64 (Apple Silicon) only; Intel macOS (osx-x64) is unavailable.";
                return false;
            }

            error = $"Unsupported operating system '{RuntimeInformation.OSDescription}' ({arch}).";
            return false;
        }
    }

    public sealed class LoreNativeDownloadProgress
    {
        public string Stage { get; set; } = string.Empty;
        public long BytesReceived { get; set; }
        public long? TotalBytes { get; set; }
        public float Progress01 { get; set; }
    }

    public sealed class LoreNativeInstallResult
    {
        public bool Success { get; set; }
        public string? BinaryPath { get; set; }
        public string? InstalledToPluginDir { get; set; }
        public bool RequiresAssetRefresh { get; set; }
        public bool UsedCache { get; set; }
        public string? ErrorMessage { get; set; }

        public static LoreNativeInstallResult Fail(string message) => new LoreNativeInstallResult
        {
            Success = false,
            ErrorMessage = message
        };
    }

    /// <summary>
    /// Downloads, verifies, extracts, caches, and generates Editor-only Unity .meta files for
    /// LoreVcs native libraries (.dll, .so, .dylib). Pure .NET Standard 2.1 with no UnityEngine dependency.
    /// </summary>
    public static class LoreNativeRuntimeManager
    {
        private const int DownloadBufferBytes = 64 * 1024;

        public static LoreVersionManifest LoadManifest(string? packageRoot)
        {
            var fallback = new LoreVersionManifest();
            if (string.IsNullOrWhiteSpace(packageRoot))
            {
                return fallback;
            }

            try
            {
                var manifestPath = Path.Combine(packageRoot!, LoreNativeRuntimeConstants.VersionManifestRelPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(manifestPath))
                {
                    return fallback;
                }

                var json = File.ReadAllText(manifestPath);
                var parsed = JsonConvert.DeserializeObject<LoreVersionManifest>(json);
                if (parsed == null)
                {
                    return fallback;
                }

                if (string.IsNullOrWhiteSpace(parsed.LoreVcsVersion))
                {
                    parsed.LoreVcsVersion = LoreNativeRuntimeConstants.DefaultVersion;
                }
                if (string.IsNullOrWhiteSpace(parsed.NuGetBaseUrl))
                {
                    parsed.NuGetBaseUrl = LoreNativeRuntimeConstants.DefaultNuGetBaseUrl;
                }
                if (parsed.Rids == null || parsed.Rids.Count == 0)
                {
                    parsed.Rids = new List<string>(fallback.Rids);
                }

                return parsed;
            }
            catch
            {
                return fallback;
            }
        }

        public static string GetDefaultCacheRoot()
        {
            var overridePath = Environment.GetEnvironmentVariable(LoreNativeRuntimeConstants.CacheEnvVar);
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                return overridePath!.Trim();
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrWhiteSpace(localAppData))
                {
                    return Path.Combine(localAppData, "LoreUnity", "runtimes");
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(home))
                {
                    return Path.Combine(home, "Library", "Caches", "LoreUnity", "runtimes");
                }
            }
            else
            {
                var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
                if (!string.IsNullOrWhiteSpace(xdg))
                {
                    return Path.Combine(xdg!.Trim(), "lore-unity", "runtimes");
                }

                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(home))
                {
                    return Path.Combine(home, ".cache", "lore-unity", "runtimes");
                }
            }

            return Path.Combine(Path.GetTempPath(), "lore-unity-runtimes");
        }

        public static string GetCachedDirectory(string cacheRoot, string version, LoreNativePlatformSpec spec)
        {
            return Path.Combine(cacheRoot, version.Trim(), spec.Rid);
        }

        public static string GetCachedBinaryPath(string cacheRoot, string version, LoreNativePlatformSpec spec)
        {
            return Path.Combine(GetCachedDirectory(cacheRoot, version, spec), spec.BinaryFileName);
        }

        public static string? FindExistingBinary(
            LoreNativePlatformSpec spec,
            string version,
            string? packageRoot = null,
            string? projectRoot = null,
            string? cacheRoot = null)
        {
            var relOs = spec.PluginRelativePath.Replace('/', Path.DirectorySeparatorChar);

            if (!string.IsNullOrWhiteSpace(packageRoot))
            {
                var pkgCandidate = Path.Combine(packageRoot!, relOs);
                if (IsNonEmptyFile(pkgCandidate)) return pkgCandidate;
            }

            if (!string.IsNullOrWhiteSpace(projectRoot))
            {
                var assetsCandidate = Path.Combine(
                    projectRoot!,
                    LoreNativeRuntimeConstants.AssetsFallbackRootRel.Replace('/', Path.DirectorySeparatorChar),
                    relOs);
                if (IsNonEmptyFile(assetsCandidate)) return assetsCandidate;
            }

            var resolvedCache = string.IsNullOrWhiteSpace(cacheRoot) ? GetDefaultCacheRoot() : cacheRoot!;
            var cacheCandidate = GetCachedBinaryPath(resolvedCache, version, spec);
            if (IsNonEmptyFile(cacheCandidate)) return cacheCandidate;

            return null;
        }

        public static string GenerateEditorOnlyPluginMeta(string fileName, LoreNativePlatformSpec spec)
        {
            var guid = ComputeDeterministicGuid($"com.lore.unity:{spec.Rid}:{fileName}");
            var sb = new StringBuilder(512);
            sb.Append("fileFormatVersion: 2\n");
            sb.Append("guid: ").Append(guid).Append('\n');
            sb.Append("PluginImporter:\n");
            sb.Append("  externalObjects: {}\n");
            sb.Append("  serializedVersion: 2\n");
            sb.Append("  iconMap: {}\n");
            sb.Append("  executionOrder: {}\n");
            sb.Append("  defineConstraints: []\n");
            sb.Append("  isPreloaded: 0\n");
            sb.Append("  isOverridable: 0\n");
            sb.Append("  isExplicitlyReferenced: 0\n");
            sb.Append("  validateReferences: 1\n");
            sb.Append("  platformData:\n");
            sb.Append("  - first:\n");
            sb.Append("      Any: \n");
            sb.Append("    second:\n");
            sb.Append("      enabled: 0\n");
            sb.Append("      settings: {}\n");
            sb.Append("  - first:\n");
            sb.Append("      Editor: Editor\n");
            sb.Append("    second:\n");
            sb.Append("      enabled: 1\n");
            sb.Append("      settings:\n");
            sb.Append("        CPU: ").Append(spec.UnityEditorCpu).Append('\n');
            sb.Append("        DefaultValueInitialized: true\n");
            sb.Append("        OS: ").Append(spec.UnityEditorOs).Append('\n');
            sb.Append("  - first:\n");
            sb.Append("      Standalone: Linux64\n");
            sb.Append("    second:\n");
            sb.Append("      enabled: 0\n");
            sb.Append("      settings:\n");
            sb.Append("        CPU: x86_64\n");
            sb.Append("  - first:\n");
            sb.Append("      Standalone: OSXUniversal\n");
            sb.Append("    second:\n");
            sb.Append("      enabled: 0\n");
            sb.Append("      settings:\n");
            sb.Append("        CPU: AnyCPU\n");
            sb.Append("  - first:\n");
            sb.Append("      Standalone: Win64\n");
            sb.Append("    second:\n");
            sb.Append("      enabled: 0\n");
            sb.Append("      settings:\n");
            sb.Append("        CPU: x86_64\n");
            sb.Append("  userData: \n");
            sb.Append("  assetBundleName: \n");
            sb.Append("  assetBundleVariant: \n");
            return sb.ToString();
        }

        public static IReadOnlyList<string> ExtractNupkgStream(
            Stream nupkgStream,
            LoreNativePlatformSpec spec,
            string destinationDir)
        {
            if (nupkgStream == null) throw new ArgumentNullException(nameof(nupkgStream));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (string.IsNullOrWhiteSpace(destinationDir)) throw new ArgumentException("Destination directory is required.", nameof(destinationDir));

            Directory.CreateDirectory(destinationDir);
            var fullDestRoot = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var extracted = new List<string>();

            using (var archive = new ZipArchive(nupkgStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                foreach (var entry in archive.Entries)
                {
                    var norm = entry.FullName.Replace('\\', '/');
                    if (!norm.StartsWith(spec.NupkgNativePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var relativeUnderNative = norm.Substring(spec.NupkgNativePrefix.Length);
                    if (string.IsNullOrEmpty(relativeUnderNative) ||
                        relativeUnderNative.EndsWith("/", StringComparison.Ordinal) ||
                        relativeUnderNative.Contains("/") ||
                        relativeUnderNative.Contains(".."))
                    {
                        continue;
                    }

                    var fileName = Path.GetFileName(relativeUnderNative);
                    if (string.IsNullOrWhiteSpace(fileName) || fileName == "." || fileName == "..")
                    {
                        continue;
                    }

                    var destPath = Path.GetFullPath(Path.Combine(destinationDir, fileName));
                    if (!destPath.StartsWith(fullDestRoot, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var partPath = destPath + LoreNativeRuntimeConstants.PartExtension;
                    try
                    {
                        using (var entryStream = entry.Open())
                        using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            entryStream.CopyTo(fs);
                        }

                        File.Copy(partPath, destPath, true);
                        extracted.Add(destPath);
                    }
                    finally
                    {
                        TryDeleteFile(partPath);
                    }
                }
            }

            var expectedBinary = Path.Combine(destinationDir, spec.BinaryFileName);
            if (!IsNonEmptyFile(expectedBinary))
            {
                throw new InvalidDataException($"Package did not contain expected native binary '{spec.NupkgNativePrefix}{spec.BinaryFileName}'.");
            }

            return extracted;
        }

        public static async Task<LoreNativeInstallResult> EnsureInstalledAsync(
            LoreNativePlatformSpec spec,
            string version,
            string nugetBaseUrl,
            string cacheRoot,
            string? targetPluginDir = null,
            bool writeUnityMeta = false,
            bool forceRedownload = false,
            IProgress<LoreNativeDownloadProgress>? progress = null,
            HttpMessageHandler? httpHandler = null,
            CancellationToken cancellationToken = default)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));

            try
            {
                var cacheDir = GetCachedDirectory(cacheRoot, version, spec);
                var cachedBinary = Path.Combine(cacheDir, spec.BinaryFileName);
                var usedCache = false;

                if (!forceRedownload && IsNonEmptyFile(cachedBinary))
                {
                    usedCache = true;
                    Report(progress, $"Using cached {spec.BinaryFileName} ({spec.Rid})", 0, null, 0.80f);
                }
                else
                {
                    Directory.CreateDirectory(cacheDir);
                    var url = spec.GetNuGetUrl(nugetBaseUrl, version);
                    var partZipPath = Path.Combine(cacheDir, $"{spec.PackageId.ToLowerInvariant()}.{version.ToLowerInvariant()}.nupkg{LoreNativeRuntimeConstants.PartExtension}");

                    try
                    {
                        Report(progress, $"Downloading {spec.PackageId} {version}...", 0, null, 0.05f);

                        using (var client = httpHandler != null
                            ? new HttpClient(httpHandler, disposeHandler: false)
                            : new HttpClient())
                        {
                            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", LoreNativeRuntimeConstants.UserAgent);

                            using (var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                            {
                                response.EnsureSuccessStatusCode();
                                var totalBytes = response.Content.Headers.ContentLength;

                                using (var netStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                                using (var fs = new FileStream(partZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    var buffer = new byte[DownloadBufferBytes];
                                    long totalRead = 0;
                                    int read;
                                    while ((read = await netStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                                    {
                                        await fs.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                                        totalRead += read;

                                        var ratio = totalBytes.HasValue && totalBytes.Value > 0
                                            ? Math.Min(1f, (float)totalRead / totalBytes.Value)
                                            : 0.5f;
                                        Report(
                                            progress,
                                            $"Downloading {spec.PackageId} {version}...",
                                            totalRead,
                                            totalBytes,
                                            0.05f + ratio * 0.75f);
                                    }
                                }
                            }
                        }

                        cancellationToken.ThrowIfCancellationRequested();
                        Report(progress, $"Extracting {spec.BinaryFileName}...", 0, null, 0.85f);

                        using (var zipStream = new FileStream(partZipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            ExtractNupkgStream(zipStream, spec, cacheDir);
                        }
                    }
                    finally
                    {
                        TryDeleteFile(partZipPath);
                    }
                }

                var finalBinaryPath = cachedBinary;
                var requiresAssetRefresh = false;

                if (!string.IsNullOrWhiteSpace(targetPluginDir))
                {
                    Report(progress, $"Installing {spec.BinaryFileName} into Unity plugin folder...", 0, null, 0.90f);
                    requiresAssetRefresh = CopyDirectoryFiles(cacheDir, targetPluginDir!, spec, writeUnityMeta, forceRedownload);
                    finalBinaryPath = Path.Combine(targetPluginDir!, spec.BinaryFileName);
                }

                Report(progress, $"Loading {spec.BinaryFileName}...", 0, null, 0.95f);
                LoreLibraryLoader.TryPreload(finalBinaryPath, out _);

                Report(progress, "Ready", 0, null, 1.0f);
                return new LoreNativeInstallResult
                {
                    Success = true,
                    BinaryPath = finalBinaryPath,
                    InstalledToPluginDir = string.IsNullOrWhiteSpace(targetPluginDir) ? null : targetPluginDir,
                    RequiresAssetRefresh = requiresAssetRefresh,
                    UsedCache = usedCache
                };
            }
            catch (OperationCanceledException)
            {
                return LoreNativeInstallResult.Fail("Native runtime download was canceled.");
            }
            catch (Exception ex)
            {
                return LoreNativeInstallResult.Fail($"Failed to install {spec.BinaryFileName}: {ex.Message}");
            }
        }

        public static LoreNativeInstallResult InstallFromLocalFile(
            string sourceFilePath,
            LoreNativePlatformSpec spec,
            string version,
            string cacheRoot,
            string? targetPluginDir = null,
            bool writeUnityMeta = false)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            {
                return LoreNativeInstallResult.Fail($"File not found: '{sourceFilePath}'.");
            }

            try
            {
                var cacheDir = GetCachedDirectory(cacheRoot, version, spec);
                Directory.CreateDirectory(cacheDir);
                var ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();

                if (ext == ".nupkg" || ext == ".zip")
                {
                    using (var fs = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        ExtractNupkgStream(fs, spec, cacheDir);
                    }
                }
                else
                {
                    var cachedBinary = Path.Combine(cacheDir, spec.BinaryFileName);
                    var partPath = cachedBinary + LoreNativeRuntimeConstants.PartExtension;
                    try
                    {
                        File.Copy(sourceFilePath, partPath, true);
                        File.Copy(partPath, cachedBinary, true);
                    }
                    finally
                    {
                        TryDeleteFile(partPath);
                    }
                }

                var finalBinaryPath = Path.Combine(cacheDir, spec.BinaryFileName);
                var requiresAssetRefresh = false;

                if (!string.IsNullOrWhiteSpace(targetPluginDir))
                {
                    requiresAssetRefresh = CopyDirectoryFiles(cacheDir, targetPluginDir!, spec, writeUnityMeta, overwrite: true);
                    finalBinaryPath = Path.Combine(targetPluginDir!, spec.BinaryFileName);
                }

                LoreLibraryLoader.TryPreload(finalBinaryPath, out _);
                return new LoreNativeInstallResult
                {
                    Success = true,
                    BinaryPath = finalBinaryPath,
                    InstalledToPluginDir = string.IsNullOrWhiteSpace(targetPluginDir) ? null : targetPluginDir,
                    RequiresAssetRefresh = requiresAssetRefresh,
                    UsedCache = false
                };
            }
            catch (Exception ex)
            {
                return LoreNativeInstallResult.Fail($"Failed to import '{sourceFilePath}': {ex.Message}");
            }
        }

        private static bool CopyDirectoryFiles(
            string sourceDir,
            string targetDir,
            LoreNativePlatformSpec spec,
            bool writeUnityMeta,
            bool overwrite)
        {
            Directory.CreateDirectory(targetDir);
            var copiedAny = false;

            foreach (var srcFile in Directory.GetFiles(sourceDir))
            {
                var fileName = Path.GetFileName(srcFile);
                if (fileName.EndsWith(LoreNativeRuntimeConstants.PartExtension, StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var srcLen = new FileInfo(srcFile).Length;
                var dstFile = Path.Combine(targetDir, fileName);
                var needsCopy = overwrite || !File.Exists(dstFile) || new FileInfo(dstFile).Length != srcLen;

                if (needsCopy)
                {
                    var partPath = dstFile + LoreNativeRuntimeConstants.PartExtension;
                    try
                    {
                        File.Copy(srcFile, partPath, true);
                        File.Copy(partPath, dstFile, true);
                        copiedAny = true;
                    }
                    finally
                    {
                        TryDeleteFile(partPath);
                    }
                }

                if (writeUnityMeta)
                {
                    var metaPath = dstFile + ".meta";
                    var metaContent = GenerateEditorOnlyPluginMeta(fileName, spec);
                    if (overwrite || !File.Exists(metaPath) || !string.Equals(File.ReadAllText(metaPath), metaContent, StringComparison.Ordinal))
                    {
                        File.WriteAllText(metaPath, metaContent, new UTF8Encoding(false));
                        copiedAny = true;
                    }
                }
            }

            return copiedAny;
        }

        private static string ComputeDeterministicGuid(string seed)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(seed));
                return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
            }
        }

        private static bool IsNonEmptyFile(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best-effort cleanup of temp .part file.
            }
        }

        private static void Report(
            IProgress<LoreNativeDownloadProgress>? progress,
            string stage,
            long received,
            long? total,
            float progress01)
        {
            progress?.Report(new LoreNativeDownloadProgress
            {
                Stage = stage,
                BytesReceived = received,
                TotalBytes = total,
                Progress01 = Math.Max(0f, Math.Min(1f, progress01))
            });
        }
    }
}
