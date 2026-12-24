#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using Lore.Unity.Interop;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Automatically probes, preloads, and (when enabled) downloads the matching platform's
    /// LoreVcs native binary (lorelib.dll, liblorelib.so, liblorelib.dylib) inside the Unity Editor
    /// without requiring users to run external scripts.
    /// </summary>
    [InitializeOnLoad]
    public static class LoreNativeBootstrap
    {
        private const string SessionAttemptedKey = "LoreUnity.AutoDownloadAttempted";
        private static readonly object StateLock = new object();
        private static Task<LoreNativeInstallResult>? _activeTask;

        public static bool IsDownloading { get; private set; }
        public static LoreNativeDownloadProgress? CurrentProgress { get; private set; }
        public static string? LastError { get; private set; }
        public static string? ActivePackageRoot { get; private set; }

        public static event Action? OnRuntimeStateChanged;

        static LoreNativeBootstrap()
        {
            var packageRoot = ResolvePackageRoot();
            var projectRoot = ResolveProjectRoot();
            ActivePackageRoot = packageRoot;

            LoreLibraryLoader.TryPreloadFromKnownLocations(packageRoot, projectRoot);

            if (Application.isBatchMode)
            {
                return;
            }

            if (LoreLibraryLoader.TryGetVersion(out _, out _, packageRoot, projectRoot))
            {
                return;
            }

            if (!LoreEditorSettings.Current.autoDownloadNativeRuntime)
            {
                return;
            }

            if (SessionState.GetBool(SessionAttemptedKey, false))
            {
                return;
            }

            SessionState.SetBool(SessionAttemptedKey, true);
            EditorApplication.delayCall += () =>
            {
                _ = EnsureRuntimeInstalledAsync(force: false, interactive: false);
            };
        }

        [MenuItem("Window/Lore VCS/Install or Update Native Runtime")]
        public static void MenuInstallOrUpdateRuntime()
        {
            _ = EnsureRuntimeInstalledAsync(force: false, interactive: true);
        }

        public static string? ResolvePackageRoot()
        {
            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(LoreNativeBootstrap).Assembly);
                if (info != null && !string.IsNullOrWhiteSpace(info.resolvedPath))
                {
                    return info.resolvedPath;
                }
            }
            catch
            {
                // Fallback below when PackageInfo is unavailable.
            }

            try
            {
                var projectRoot = ResolveProjectRoot();
                var candidate = Path.Combine(projectRoot, "Packages", "com.lore.unity");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore IO errors during domain initialization.
            }

            return null;
        }

        public static string ResolveProjectRoot()
        {
            return Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
        }

        public static bool IsPackageWritable(string? packageRoot)
        {
            if (string.IsNullOrWhiteSpace(packageRoot) || !Directory.Exists(packageRoot))
            {
                return false;
            }

            var norm = packageRoot!.Replace('\\', '/');
            if (norm.IndexOf("Library/PackageCache", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            try
            {
                var probe = Path.Combine(packageRoot, $".lore_write_probe_{Guid.NewGuid():N}");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string? ResolvePluginInstallDirectory(
            LoreNativePlatformSpec spec,
            string? packageRoot,
            string projectRoot)
        {
            var relDir = spec.PluginRelativeDirectory.Replace('/', Path.DirectorySeparatorChar);
            if (IsPackageWritable(packageRoot))
            {
                return Path.Combine(packageRoot!, relDir);
            }

            // On Windows, LoadLibraryExW loads straight from the user cache without modifying Assets/.
            if (string.Equals(spec.Rid, LoreNativeRuntimeConstants.RidWinX64, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.Combine(
                projectRoot,
                LoreNativeRuntimeConstants.AssetsFallbackRootRel.Replace('/', Path.DirectorySeparatorChar),
                relDir);
        }

        public static Task<LoreNativeInstallResult> EnsureRuntimeInstalledAsync(bool force = false, bool interactive = false)
        {
            lock (StateLock)
            {
                if (_activeTask != null && !_activeTask.IsCompleted)
                {
                    return _activeTask;
                }

                var packageRoot = ResolvePackageRoot();
                var projectRoot = ResolveProjectRoot();
                ActivePackageRoot = packageRoot;

                if (!LoreNativePlatformSpec.TryResolveCurrent(out var spec, out var platError) || spec == null)
                {
                    var message = platError ?? "Unsupported operating system/architecture for Lore native runtime.";
                    LastError = message;
                    Debug.LogWarning($"[Lore] {message}");
                    if (interactive)
                    {
                        EditorUtility.DisplayDialog("Lore VCS Native Runtime", message, "OK");
                    }
                    NotifyStateChangedOnMainThread();
                    return Task.FromResult(LoreNativeInstallResult.Fail(message));
                }

                var manifest = LoreNativeRuntimeManager.LoadManifest(packageRoot);
                var cacheRoot = LoreNativeRuntimeManager.GetDefaultCacheRoot();
                var targetPluginDir = ResolvePluginInstallDirectory(spec, packageRoot, projectRoot);
                var writeUnityMeta = !string.IsNullOrWhiteSpace(targetPluginDir);

                IsDownloading = true;
                LastError = null;
                CurrentProgress = new LoreNativeDownloadProgress
                {
                    Stage = $"Preparing {spec.BinaryFileName} ({manifest.LoreVcsVersion})...",
                    Progress01 = 0.02f
                };
                NotifyStateChangedOnMainThread();

                var progressReporter = new Progress<LoreNativeDownloadProgress>(p =>
                {
                    CurrentProgress = p;
                    NotifyStateChangedOnMainThread();
                });

                _activeTask = RunInstallAsync(spec, manifest, cacheRoot, targetPluginDir, writeUnityMeta, force, interactive, progressReporter);
                return _activeTask;
            }
        }

        public static async Task<LoreNativeInstallResult> ImportLocalRuntimeAsync(string filePath)
        {
            var packageRoot = ResolvePackageRoot();
            var projectRoot = ResolveProjectRoot();
            ActivePackageRoot = packageRoot;

            if (!LoreNativePlatformSpec.TryResolveCurrent(out var spec, out var platError) || spec == null)
            {
                var err = platError ?? "Unsupported platform.";
                LastError = err;
                NotifyStateChangedOnMainThread();
                return LoreNativeInstallResult.Fail(err);
            }

            var manifest = LoreNativeRuntimeManager.LoadManifest(packageRoot);
            var cacheRoot = LoreNativeRuntimeManager.GetDefaultCacheRoot();
            var targetPluginDir = ResolvePluginInstallDirectory(spec, packageRoot, projectRoot);
            var writeUnityMeta = !string.IsNullOrWhiteSpace(targetPluginDir);

            IsDownloading = true;
            LastError = null;
            CurrentProgress = new LoreNativeDownloadProgress
            {
                Stage = $"Importing {Path.GetFileName(filePath)}...",
                Progress01 = 0.4f
            };
            NotifyStateChangedOnMainThread();

            var result = await Task.Run(() => LoreNativeRuntimeManager.InstallFromLocalFile(
                filePath,
                spec,
                manifest.LoreVcsVersion,
                cacheRoot,
                targetPluginDir,
                writeUnityMeta)).ConfigureAwait(false);

            CompleteOnMainThread(result, interactive: true);
            return result;
        }

        private static async Task<LoreNativeInstallResult> RunInstallAsync(
            LoreNativePlatformSpec spec,
            LoreVersionManifest manifest,
            string cacheRoot,
            string? targetPluginDir,
            bool writeUnityMeta,
            bool force,
            bool interactive,
            IProgress<LoreNativeDownloadProgress> progress)
        {
            var result = await LoreNativeRuntimeManager.EnsureInstalledAsync(
                spec,
                manifest.LoreVcsVersion,
                manifest.NuGetBaseUrl,
                cacheRoot,
                targetPluginDir,
                writeUnityMeta,
                force,
                progress).ConfigureAwait(false);

            CompleteOnMainThread(result, interactive);
            return result;
        }

        private static void CompleteOnMainThread(LoreNativeInstallResult result, bool interactive)
        {
            EditorApplication.delayCall += () =>
            {
                IsDownloading = false;
                CurrentProgress = null;

                if (result.Success)
                {
                    LastError = null;
                    if (result.RequiresAssetRefresh)
                    {
                        AssetDatabase.Refresh();
                    }

                    var src = result.UsedCache ? "cache" : "download/import";
                    Debug.Log($"[Lore] Native runtime ready ({src}): {result.BinaryPath}");
                    if (interactive)
                    {
                        EditorUtility.DisplayDialog(
                            "Lore VCS Native Runtime",
                            $"Lore native runtime is ready:\n{result.BinaryPath}",
                            "OK");
                    }
                }
                else
                {
                    LastError = result.ErrorMessage;
                    Debug.LogWarning($"[Lore] Native runtime setup failed: {result.ErrorMessage}");
                    if (interactive)
                    {
                        EditorUtility.DisplayDialog(
                            "Lore VCS Native Runtime",
                            $"Could not install Lore native runtime:\n{result.ErrorMessage}",
                            "OK");
                    }
                }

                OnRuntimeStateChanged?.Invoke();
            };
        }

        private static void NotifyStateChangedOnMainThread()
        {
            EditorApplication.delayCall += () => OnRuntimeStateChanged?.Invoke();
        }
    }
}
