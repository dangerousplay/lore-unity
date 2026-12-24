#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Assists live reloading by watching Unity asset imports/moves/deletes and notifying Lore
    /// with a configurable debounce so rapid texture/material/animation edits batch cleanly.
    /// </summary>
    public sealed class LiveReloadWatcher : AssetPostprocessor
    {
        private static readonly HashSet<string> PendingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object LockObj = new object();
        private static double _nextFlushTime;
        private static bool _hooked;

        public static bool IsWatching => LoreEditorSettings.Current.autoLiveReloadAssist;
        public static event Action? OnDirtyBatchFlushed;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (!LoreEditorSettings.Current.autoLiveReloadAssist)
            {
                return;
            }

            var repoRoot = LoreEditorSettings.ResolveRepositoryRoot();
            var projectRoot = System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;

            lock (LockObj)
            {
                AddRange(importedAssets, projectRoot, repoRoot);
                AddRange(deletedAssets, projectRoot, repoRoot);
                AddRange(movedAssets, projectRoot, repoRoot);
                AddRange(movedFromAssetPaths, projectRoot, repoRoot);

                if (PendingPaths.Count == 0)
                {
                    return;
                }

                _nextFlushTime = EditorApplication.timeSinceStartup +
                                 Math.Max(0.25, LoreEditorSettings.Current.liveReloadDebounceSeconds);

                if (!_hooked)
                {
                    _hooked = true;
                    EditorApplication.update += Tick;
                }
            }
        }

        private static void AddRange(string[]? assetPaths, string projectRoot, string repoRoot)
        {
            if (assetPaths == null) return;
            foreach (var assetPath in assetPaths)
            {
                if (string.IsNullOrEmpty(assetPath)) continue;
                var fullPath = System.IO.Path.Combine(projectRoot, assetPath.Replace('/', System.IO.Path.DirectorySeparatorChar));
                if (LorePathUtils.TryMakeRelative(repoRoot, fullPath, out var rel) && !string.IsNullOrEmpty(rel))
                {
                    PendingPaths.Add(rel);
                }
            }
        }

        private static void Tick()
        {
            List<string>? batch = null;
            lock (LockObj)
            {
                if (EditorApplication.timeSinceStartup < _nextFlushTime)
                {
                    return;
                }

                if (PendingPaths.Count > 0)
                {
                    batch = new List<string>(PendingPaths);
                    PendingPaths.Clear();
                }

                _hooked = false;
                EditorApplication.update -= Tick;
            }

            if (batch == null || batch.Count == 0)
            {
                return;
            }

            var repoRoot = LoreEditorSettings.ResolveRepositoryRoot();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = new LoreNativeClient();
                    if (!client.IsNativeAvailable) return;
                    await client.MarkDirtyAsync(repoRoot, batch).ConfigureAwait(false);
                    EditorApplication.delayCall += () => OnDirtyBatchFlushed?.Invoke();
                }
                catch
                {
                    // Never disrupt artist workflow on background dirty-mark failure.
                }
            });
        }
    }
}
