#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Lore.Unity
{
    public sealed class LoreShelfEntry
    {
        public string RelativePath { get; set; } = string.Empty;
        public LoreFileChangeKind ChangeKind { get; set; }
        public long SizeBytes { get; set; }
        public bool ExistedOnDisk { get; set; }
    }

    public sealed class LoreShelfManifest
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string SourceBranch { get; set; } = string.Empty;
        public string SourceRevision { get; set; } = string.Empty;
        public string CreatedUtc { get; set; } = string.Empty;
        public List<LoreShelfEntry> Files { get; set; } = new List<LoreShelfEntry>();
    }

    /// <summary>
    /// Stores and re-applies uncommitted working-tree edits outside Unity's Assets/ folder
    /// so artists can safely experiment across branches without losing work-in-progress.
    /// </summary>
    public sealed class LoreShelfService
    {
        private readonly string _shelfRootDirectory;

        public string ShelfRootDirectory => _shelfRootDirectory;

        public LoreShelfService(string shelfRootDirectory)
        {
            if (string.IsNullOrWhiteSpace(shelfRootDirectory))
            {
                throw new ArgumentException("Shelf root directory is required.", nameof(shelfRootDirectory));
            }
            _shelfRootDirectory = shelfRootDirectory;
        }

        public LoreShelfManifest SaveShelf(
            string repositoryRoot,
            string label,
            string sourceBranch,
            string sourceRevision,
            IReadOnlyList<LoreStatusEntry> entries)
        {
            var id = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var shelfDir = Path.Combine(_shelfRootDirectory, id);
            var filesDir = Path.Combine(shelfDir, LoreVcsConstants.ShelfFilesFolderName);
            Directory.CreateDirectory(filesDir);

            var manifest = new LoreShelfManifest
            {
                Id = id,
                Label = string.IsNullOrWhiteSpace(label) ? LoreVcsConstants.DefaultShelfLabel : label.Trim(),
                SourceBranch = sourceBranch,
                SourceRevision = sourceRevision,
                CreatedUtc = DateTime.UtcNow.ToString("O")
            };

            foreach (var entry in entries)
            {
                var rel = LorePathUtils.NormalizeRepoRelativePath(entry.Path);
                if (string.IsNullOrEmpty(rel)) continue;

                var srcPath = Path.Combine(repositoryRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                var exists = File.Exists(srcPath);
                long size = 0;

                if (exists)
                {
                    var dstPath = Path.Combine(filesDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    var dstParent = Path.GetDirectoryName(dstPath);
                    if (!string.IsNullOrEmpty(dstParent))
                    {
                        Directory.CreateDirectory(dstParent);
                    }
                    File.Copy(srcPath, dstPath, overwrite: true);
                    size = new FileInfo(srcPath).Length;
                }

                manifest.Files.Add(new LoreShelfEntry
                {
                    RelativePath = rel,
                    ChangeKind = entry.ChangeKind,
                    SizeBytes = size,
                    ExistedOnDisk = exists
                });
            }

            var json = JsonConvert.SerializeObject(manifest, Formatting.Indented);
            File.WriteAllText(Path.Combine(shelfDir, LoreVcsConstants.ShelfManifestFileName), json);
            return manifest;
        }

        public IReadOnlyList<LoreShelfManifest> ListShelves()
        {
            var result = new List<LoreShelfManifest>();
            if (!Directory.Exists(_shelfRootDirectory))
            {
                return result;
            }

            foreach (var dir in Directory.GetDirectories(_shelfRootDirectory))
            {
                var manifestPath = Path.Combine(dir, LoreVcsConstants.ShelfManifestFileName);
                if (!File.Exists(manifestPath)) continue;

                try
                {
                    var json = File.ReadAllText(manifestPath);
                    var manifest = JsonConvert.DeserializeObject<LoreShelfManifest>(json);
                    if (manifest != null)
                    {
                        result.Add(manifest);
                    }
                }
                catch
                {
                    // Skip unreadable shelf entry without breaking UI.
                }
            }

            result.Sort((a, b) => string.Compare(b.CreatedUtc, a.CreatedUtc, StringComparison.Ordinal));
            return result;
        }

        public LoreOperationResult ApplyShelf(string repositoryRoot, string shelfId)
        {
            var shelfDir = Path.Combine(_shelfRootDirectory, shelfId);
            var manifestPath = Path.Combine(shelfDir, LoreVcsConstants.ShelfManifestFileName);
            if (!File.Exists(manifestPath))
            {
                return LoreOperationResult.Fail($"Shelf '{shelfId}' was not found.", LoreErrorCodes.ShelfNotFound);
            }

            var manifest = JsonConvert.DeserializeObject<LoreShelfManifest>(File.ReadAllText(manifestPath));
            if (manifest == null)
            {
                return LoreOperationResult.Fail($"Shelf '{shelfId}' manifest is invalid.", LoreErrorCodes.ShelfInvalid);
            }

            var filesDir = Path.Combine(shelfDir, LoreVcsConstants.ShelfFilesFolderName);
            var restored = 0;
            var deleted = 0;

            foreach (var file in manifest.Files)
            {
                var rel = LorePathUtils.NormalizeRepoRelativePath(file.RelativePath);
                var targetPath = Path.Combine(repositoryRoot, rel.Replace('/', Path.DirectorySeparatorChar));

                if (file.ExistedOnDisk)
                {
                    var srcPath = Path.Combine(filesDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(srcPath)) continue;

                    var parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }
                    File.Copy(srcPath, targetPath, overwrite: true);
                    restored++;
                }
                else if (file.ChangeKind == LoreFileChangeKind.Deleted && File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                    deleted++;
                }
            }

            return LoreOperationResult.Ok($"Applied shelf '{manifest.Label}' ({restored} restored, {deleted} deleted).");
        }

        public bool DeleteShelf(string shelfId)
        {
            var shelfDir = Path.Combine(_shelfRootDirectory, shelfId);
            if (!Directory.Exists(shelfDir))
            {
                return false;
            }
            Directory.Delete(shelfDir, recursive: true);
            return true;
        }
    }
}
