#nullable enable
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Adds right-click Project window context menus and top-level shortcuts for artists.
    /// </summary>
    public static class LoreAssetContextMenus
    {
        [MenuItem("Assets/Lore VCS/Show Asset History", false, 2000)]
        private static void ShowAssetHistory()
        {
            var relPath = GetSelectedRepoRelativePath();
            if (string.IsNullOrEmpty(relPath)) return;
            LoreVcsWindow.OpenForAssetHistory(relPath!);
        }

        [MenuItem("Assets/Lore VCS/Preview Uncommitted Changes", false, 2001)]
        private static void PreviewAssetDiff()
        {
            var relPath = GetSelectedRepoRelativePath();
            if (string.IsNullOrEmpty(relPath)) return;
            LoreVcsWindow.OpenForAssetDiff(relPath!);
        }

        [MenuItem("Assets/Lore VCS/Show Asset History", true)]
        [MenuItem("Assets/Lore VCS/Preview Uncommitted Changes", true)]
        private static bool HasValidSelectedAsset()
        {
            return !string.IsNullOrEmpty(GetSelectedRepoRelativePath());
        }

        [MenuItem("Window/Lore VCS/Quick Switch Branch...", false, 100)]
        private static void OpenQuickSwitchBranch()
        {
            LoreQuickSwitchPopup.ShowPopupWindow();
        }

        private static string? GetSelectedRepoRelativePath()
        {
            var obj = Selection.activeObject;
            if (obj == null) return null;

            var assetPath = AssetDatabase.GetAssetPath(obj);
            if (string.IsNullOrEmpty(assetPath)) return null;

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            var fullPath = Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
            var repoRoot = LoreEditorSettings.ResolveRepositoryRoot();

            return LorePathUtils.TryMakeRelative(repoRoot, fullPath, out var rel) ? rel : null;
        }
    }
}
