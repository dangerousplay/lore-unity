#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Lore.Unity.Interop
{
    /// <summary>
    /// Cross-platform native library resolver and availability probe for Windows (lorelib.dll)
    /// and Linux (liblorelib.so).
    /// </summary>
    public static class LoreLibraryLoader
    {
        public const string LibraryName = "lorelib";

        public static string ExpectedBinaryFileName =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "lorelib.dll"
                : RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    ? "liblorelib.so"
                    : "liblorelib.dylib";

        public static string ExpectedPluginRelativePath =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "Plugins/x86_64/lorelib.dll"
                : RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    ? "Plugins/Linux/x86_64/liblorelib.so"
                    : "Plugins/macOS/liblorelib.dylib";

        public static bool TryGetVersion(out string? version, out string? diagnostic)
        {
            version = null;
            diagnostic = null;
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
                    $"Run 'tools/fetch-native-runtimes.ps1' (Windows) or 'tools/fetch-native-runtimes.sh' (Linux) " +
                    $"to install it into '{ExpectedPluginRelativePath}'. Details: {ex.Message}";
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
    }
}
