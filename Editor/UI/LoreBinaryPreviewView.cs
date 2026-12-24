#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Side-by-side Before / After preview renderer for images and previewable Unity binary assets
    /// (PNG/JPG/TGA/PSD/FBX/Prefab/Material). Falls back gracefully to size & delta summary cards.
    /// </summary>
    public static class LoreBinaryPreviewView
    {
        private static Texture2D? _cachedAfterTex;
        private static string _cachedAfterPath = string.Empty;
        private static long _cachedAfterTimestamp;

        public static void Draw(LoreDiffResult diff, string repositoryRoot)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Binary Asset Preview (Before / After)", EditorStyles.boldLabel);

            var normPath = LorePathUtils.NormalizeRepoRelativePath(diff.Path);
            var fullPath = Path.Combine(repositoryRoot, normPath.Replace('/', Path.DirectorySeparatorChar));
            var afterTex = TryLoadAfterPreview(normPath, fullPath);

            EditorGUILayout.BeginHorizontal();
            // BEFORE card
            DrawPreviewCard(
                "Before (Source Revision)",
                null,
                diff.SourceSizeBytes,
                string.IsNullOrEmpty(diff.SourceRevision) ? "Committed revision" : Short(diff.SourceRevision!),
                "Historical binary bytes unavailable offline (switch or dump to compare pixels).");

            GUILayout.Space(8);

            // AFTER card
            DrawPreviewCard(
                "After (Working / Target)",
                afterTex,
                diff.TargetSizeBytes ?? (File.Exists(fullPath) ? new FileInfo(fullPath).Length : (long?)null),
                string.IsNullOrEmpty(diff.TargetRevision) ? "Working tree" : Short(diff.TargetRevision!),
                afterTex == null ? "No Unity preview available for this binary format." : $"{afterTex.width} × {afterTex.height} px");
            EditorGUILayout.EndHorizontal();

            // Size delta bar
            if (diff.SourceSizeBytes.HasValue && diff.TargetSizeBytes.HasValue)
            {
                var delta = diff.TargetSizeBytes.Value - diff.SourceSizeBytes.Value;
                var sign = delta >= 0 ? "+" : string.Empty;
                var pct = diff.SourceSizeBytes.Value > 0
                    ? $" ({sign}{(delta * 100.0 / diff.SourceSizeBytes.Value):F1}%)"
                    : string.Empty;
                EditorGUILayout.LabelField("Size Delta", $"{sign}{FormatBytes(Math.Abs(delta))}{pct}", EditorStyles.miniBoldLabel);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawPreviewCard(
            string heading,
            Texture? texture,
            long? sizeBytes,
            string revisionLabel,
            string fallbackText)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandWidth(true));
            EditorGUILayout.LabelField(heading, EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField($"Rev: {revisionLabel}  •  Size: {(sizeBytes.HasValue ? FormatBytes(sizeBytes.Value) : "—")}", EditorStyles.miniLabel);

            var previewRect = GUILayoutUtility.GetRect(180, 180, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(previewRect, new Color(0.14f, 0.14f, 0.14f, 1f));

            if (texture != null)
            {
                GUI.DrawTexture(previewRect, texture, ScaleMode.ScaleToFit, true);
            }
            else
            {
                var centered = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true };
                GUI.Label(previewRect, fallbackText, centered);
            }

            EditorGUILayout.EndVertical();
        }

        private static Texture? TryLoadAfterPreview(string repoRelativePath, string fullPath)
        {
            // 1. Direct PNG/JPG decoding from disk for fast, accurate pixel preview
            if (File.Exists(fullPath) && LorePathUtils.IsImageExtension(repoRelativePath))
            {
                var ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                {
                    try
                    {
                        var stamp = File.GetLastWriteTimeUtc(fullPath).Ticks;
                        if (_cachedAfterTex != null &&
                            _cachedAfterPath == fullPath &&
                            _cachedAfterTimestamp == stamp)
                        {
                            return _cachedAfterTex;
                        }

                        var bytes = File.ReadAllBytes(fullPath);
                        if (_cachedAfterTex != null)
                        {
                            UnityEngine.Object.DestroyImmediate(_cachedAfterTex);
                        }

                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (tex.LoadImage(bytes))
                        {
                            _cachedAfterTex = tex;
                            _cachedAfterPath = fullPath;
                            _cachedAfterTimestamp = stamp;
                            return tex;
                        }
                        UnityEngine.Object.DestroyImmediate(tex);
                    }
                    catch
                    {
                        // Fall through to Unity AssetPreview.
                    }
                }
            }

            // 2. Unity AssetPreview fallback for .fbx, .prefab, .mat, .psd, .tga, etc.
            var assetsIdx = repoRelativePath.IndexOf("Assets/", StringComparison.OrdinalIgnoreCase);
            if (assetsIdx >= 0)
            {
                var unityPath = repoRelativePath.Substring(assetsIdx);
                var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(unityPath);
                if (obj != null)
                {
                    return AssetPreview.GetAssetPreview(obj) ?? AssetPreview.GetMiniThumbnail(obj);
                }
            }

            return null;
        }

        private static string Short(string rev) => rev.Length > 8 ? rev.Substring(0, 8) : rev;

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / (1024.0 * 1024.0):F2} MB";
        }
    }
}
