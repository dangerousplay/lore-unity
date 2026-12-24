#nullable enable
using System;
using System.IO;

namespace Lore.Unity
{
    /// <summary>
    /// Cross-platform path normalization helpers for Windows and Linux.
    /// Ensures Lore repository-relative paths always use forward slashes without leading './'.
    /// </summary>
    public static class LorePathUtils
    {
        public static string NormalizeSeparators(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            return path.Replace('\\', '/');
        }

        public static string NormalizeRepoRelativePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            var normalized = NormalizeSeparators(path.Trim());
            while (normalized.StartsWith("./", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(2);
            }
            normalized = normalized.TrimStart('/');
            return normalized;
        }

        /// <summary>
        /// Converts an absolute filesystem path into a repository-relative forward-slash path.
        /// Case-insensitive comparison is used on Windows paths; case-sensitive on Linux.
        /// </summary>
        public static bool TryMakeRelative(
            string repositoryRoot,
            string fullPath,
            out string relativePath,
            bool? ignoreCase = null)
        {
            relativePath = string.Empty;
            if (string.IsNullOrWhiteSpace(repositoryRoot) || string.IsNullOrWhiteSpace(fullPath))
            {
                return false;
            }

            var normRoot = NormalizeSeparators(repositoryRoot).TrimEnd('/');
            var normFull = NormalizeSeparators(fullPath);

            var caseInsensitive = ignoreCase ?? (Path.DirectorySeparatorChar == '\\');
            var comparison = caseInsensitive
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (string.Equals(normRoot, normFull.TrimEnd('/'), comparison))
            {
                relativePath = string.Empty;
                return true;
            }

            var rootPrefix = normRoot + "/";
            if (!normFull.StartsWith(rootPrefix, comparison))
            {
                return false;
            }

            relativePath = NormalizeRepoRelativePath(normFull.Substring(rootPrefix.Length));
            return true;
        }

        /// <summary>
        /// Walks upward from startPath looking for a '.lore' directory.
        /// Returns null if none is found.
        /// </summary>
        public static string? FindRepositoryRoot(string startPath)
        {
            if (string.IsNullOrWhiteSpace(startPath))
            {
                return null;
            }

            try
            {
                var current = Path.GetFullPath(startPath);
                if (File.Exists(current))
                {
                    current = Path.GetDirectoryName(current) ?? string.Empty;
                }

                while (!string.IsNullOrEmpty(current))
                {
                    var candidate = Path.Combine(current, ".lore");
                    if (Directory.Exists(candidate) || File.Exists(candidate))
                    {
                        return NormalizeSeparators(current).TrimEnd('/');
                    }

                    var parent = Directory.GetParent(current);
                    if (parent == null)
                    {
                        break;
                    }
                    current = parent.FullName;
                }
            }
            catch
            {
                return null;
            }

            return null;
        }

        /// <summary>
        /// Returns true when the file extension is commonly binary in Unity / VRChat projects.
        /// </summary>
        public static bool IsLikelyBinaryExtension(string path)
        {
            var ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
            {
                return false;
            }

            switch (ext.ToLowerInvariant())
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".psd":
                case ".exr":
                case ".hdr":
                case ".tif":
                case ".tiff":
                case ".bmp":
                case ".webp":
                case ".fbx":
                case ".obj":
                case ".blend":
                case ".dae":
                case ".glb":
                case ".gltf":
                case ".wav":
                case ".mp3":
                case ".ogg":
                case ".flac":
                case ".mp4":
                case ".mov":
                case ".webm":
                case ".dll":
                case ".so":
                case ".dylib":
                case ".exe":
                case ".unitypackage":
                case ".zip":
                case ".7z":
                case ".rar":
                case ".ttf":
                case ".otf":
                case ".woff":
                case ".woff2":
                case ".pdf":
                case ".bin":
                case ".bytes":
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsImageExtension(string path)
        {
            var ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext))
            {
                return false;
            }

            switch (ext.ToLowerInvariant())
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".tga":
                case ".bmp":
                case ".webp":
                case ".psd":
                case ".exr":
                case ".hdr":
                    return true;
                default:
                    return false;
            }
        }

        public static bool ContainsNullBytes(byte[]? sample, int maxBytesToCheck = 8192)
        {
            if (sample == null || sample.Length == 0)
            {
                return false;
            }

            var limit = Math.Min(sample.Length, maxBytesToCheck);
            for (var i = 0; i < limit; i++)
            {
                if (sample[i] == 0)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
