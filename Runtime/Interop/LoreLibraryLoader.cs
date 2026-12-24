#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Lore.Unity.Interop
{
    /// <summary>
    /// Cross-platform native library resolver, dynamic preloader, and availability probe for
    /// Windows (lorelib.dll), Linux (liblorelib.so), and macOS ARM64 (liblorelib.dylib).
    /// </summary>
    public static class LoreLibraryLoader
    {
        public const string LibraryName = "lorelib";

        private const uint LoadWithAlteredSearchPath = 0x00000008;
        private const int RtldNowLinux = 0x0002;
        private const int RtldGlobalLinux = 0x0100;
        private const int RtldNowMac = 0x0002;
        private const int RtldGlobalMac = 0x0008;

        private static readonly object SyncLock = new object();
        private static IntPtr _preloadedHandle = IntPtr.Zero;
#if NET5_0_OR_GREATER
        private static bool _resolverRegistered;
#endif

        public static string? LoadedBinaryPath { get; private set; }

        public static string ExpectedBinaryFileName =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? LoreNativeRuntimeConstants.BinaryWin
                : RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    ? LoreNativeRuntimeConstants.BinaryLinux
                    : LoreNativeRuntimeConstants.BinaryMac;

        public static string ExpectedPluginRelativePath =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? LoreNativeRuntimeConstants.PluginRelPathWin
                : RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    ? LoreNativeRuntimeConstants.PluginRelPathLinux
                    : LoreNativeRuntimeConstants.PluginRelPathMac;

        public static string? ResolveCurrentRid()
        {
            return LoreNativePlatformSpec.TryResolveCurrent(out var spec, out _) && spec != null
                ? spec.Rid
                : null;
        }

        public static bool TryPreload(string fullPath, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            {
                error = $"Native library file not found: '{fullPath}'.";
                return false;
            }

            lock (SyncLock)
            {
                if (_preloadedHandle != IntPtr.Zero &&
                    string.Equals(LoadedBinaryPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                try
                {
#if NET5_0_OR_GREATER
                    if (!_resolverRegistered)
                    {
                        NativeLibrary.SetDllImportResolver(typeof(LoreLibraryLoader).Assembly, (name, _, _) =>
                            string.Equals(name, LibraryName, StringComparison.Ordinal) ? _preloadedHandle : IntPtr.Zero);
                        _resolverRegistered = true;
                    }

                    if (!NativeLibrary.TryLoad(fullPath, out var handle) || handle == IntPtr.Zero)
                    {
                        error = $"NativeLibrary.TryLoad failed for '{fullPath}'.";
                        return false;
                    }

                    _preloadedHandle = handle;
                    LoadedBinaryPath = fullPath;
                    return true;
#else
                    IntPtr handle;
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        handle = LoadLibraryExW(fullPath, IntPtr.Zero, LoadWithAlteredSearchPath);
                        if (handle == IntPtr.Zero)
                        {
                            var win32Err = Marshal.GetLastWin32Error();
                            error = $"LoadLibraryExW failed for '{fullPath}' (Win32 error {win32Err}).";
                            return false;
                        }
                    }
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    {
                        try
                        {
                            handle = DlOpenLibdl(fullPath, RtldNowLinux | RtldGlobalLinux);
                        }
                        catch (DllNotFoundException)
                        {
                            handle = DlOpenLibc(fullPath, RtldNowLinux | RtldGlobalLinux);
                        }

                        if (handle == IntPtr.Zero)
                        {
                            error = $"dlopen failed for '{fullPath}'.";
                            return false;
                        }
                    }
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                    {
                        handle = DlOpenMac(fullPath, RtldNowMac | RtldGlobalMac);
                        if (handle == IntPtr.Zero)
                        {
                            error = $"dlopen failed for '{fullPath}'.";
                            return false;
                        }
                    }
                    else
                    {
                        error = $"Unsupported platform for native preload: '{RuntimeInformation.OSDescription}'.";
                        return false;
                    }

                    _preloadedHandle = handle;
                    LoadedBinaryPath = fullPath;
                    return true;
#endif
                }
                catch (Exception ex)
                {
                    error = $"Failed to preload '{fullPath}': {ex.Message}";
                    return false;
                }
            }
        }

        public static bool TryPreloadFromKnownLocations(
            string? packageRoot = null,
            string? projectRoot = null,
            string? cacheRoot = null)
        {
            if (!LoreNativePlatformSpec.TryResolveCurrent(out var spec, out _) || spec == null)
            {
                return false;
            }

            var manifest = LoreNativeRuntimeManager.LoadManifest(packageRoot);
            var existing = LoreNativeRuntimeManager.FindExistingBinary(
                spec,
                manifest.LoreVcsVersion,
                packageRoot,
                projectRoot,
                cacheRoot);

            return !string.IsNullOrEmpty(existing) && TryPreload(existing!, out _);
        }

        public static bool TryGetVersion(out string? version, out string? diagnostic)
        {
            return TryGetVersion(out version, out diagnostic, null, null);
        }

        public static bool TryGetVersion(
            out string? version,
            out string? diagnostic,
            string? packageRoot,
            string? projectRoot)
        {
            version = null;
            diagnostic = null;

            if (string.IsNullOrEmpty(LoadedBinaryPath))
            {
                TryPreloadFromKnownLocations(packageRoot, projectRoot);
            }

            try
            {
                var ptr = LoreNative.lore_version();
                version = LoreUtf8.PtrToStringUtf8(ptr);
                if (string.IsNullOrEmpty(version))
                {
                    diagnostic = "lore_version() returned an empty string.";
                    return false;
                }
                return true;
            }
            catch (DllNotFoundException ex)
            {
                diagnostic =
                    $"Native library '{ExpectedBinaryFileName}' not found. " +
                    $"Open 'Window → Lore VCS (VRChat)' or run 'Window → Lore VCS → Install or Update Native Runtime' " +
                    $"to download it automatically (or run 'tools/fetch-native-runtimes.ps1' / '.sh' manually). " +
                    $"Details: {ex.Message}";
                return false;
            }
            catch (BadImageFormatException ex)
            {
                diagnostic =
                    $"Native library '{ExpectedBinaryFileName}' has an incompatible architecture/format: {ex.Message}";
                return false;
            }
            catch (EntryPointNotFoundException ex)
            {
                diagnostic =
                    $"ABI mismatch loading '{ExpectedBinaryFileName}': {ex.Message}. " +
                    $"Ensure native runtime and generated bindings match 'tools/lore-version.json'.";
                return false;
            }
            catch (Exception ex)
            {
                diagnostic = $"Unexpected error loading '{ExpectedBinaryFileName}': {ex.Message}";
                return false;
            }
        }

#if !NET5_0_OR_GREATER
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string lpFileName, IntPtr hFile, uint dwFlags);

        [DllImport("libdl.so.2", EntryPoint = "dlopen")]
        private static extern IntPtr DlOpenLibdl(string filename, int flags);

        [DllImport("libc.so.6", EntryPoint = "dlopen")]
        private static extern IntPtr DlOpenLibc(string filename, int flags);

        [DllImport("libSystem.B.dylib", EntryPoint = "dlopen")]
        private static extern IntPtr DlOpenMac(string filename, int flags);
#endif
    }
}
