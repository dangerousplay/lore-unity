#nullable enable
using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Visual Before / After / Swipe / Pixel Diff preview renderer for image textures and previewable
    /// Unity binary assets (PNG/JPG/TGA/PSD/FBX/Prefab/Material). Supports real historical comparison
    /// bytes exported via native lore_file_write, checkerboard alpha backdrop, drag/slider swipe divider,
    /// and a capped 512x512 pixel-difference heatmap with % pixels changed.
    /// </summary>
    public static class LoreBinaryPreviewView
    {
        public enum PreviewMode
        {
            SideBySide = 0,
            Swipe = 1,
            PixelDiff = 2
        }

        private const int MaxPixelDiffDim = 512;
        private const float SwipeHandleHitHalfWidth = 10f;

        private static readonly Color StudioBackdrop = new Color32(0x16, 0x17, 0x1A, 0xFF);
        private static readonly Color CheckerLight = new Color32(0x28, 0x2A, 0x30, 0xFF);
        private static readonly Color CheckerDark = new Color32(0x1D, 0x1F, 0x24, 0xFF);
        private static readonly Color DividerCyan = new Color32(0x38, 0xBD, 0xF8, 0xFF);
        private static readonly Color PillBg = new Color(0.08f, 0.09f, 0.11f, 0.84f);
        private static readonly Color DeltaPositiveColor = new Color32(0x6E, 0xE7, 0xB7, 0xFF);
        private static readonly Color DeltaNegativeColor = new Color32(0xFD, 0xBA, 0x74, 0xFF);
        private static readonly Color DiffHighlightMagenta = new Color32(0xF4, 0x3F, 0x9E, 0xFF);
        private static readonly Color DiffHighlightCyan = new Color32(0x22, 0xD3, 0xEE, 0xFF);

        private static PreviewMode _mode = PreviewMode.SideBySide;
        private static float _swipeRatio = 0.5f;
        private static bool _isDraggingSwipe;

        private static string _cacheKey = string.Empty;
        private static Texture2D? _beforeTex;
        private static bool _ownsBeforeTex;
        private static Texture2D? _afterTex;
        private static bool _ownsAfterTex;
        private static Texture2D? _diffTex;
        private static float _changedPercent;
        private static Texture2D? _checkerTex;

        public static void SetPreviewModeForAutomation(int modeIndex, float swipe = 0.5f)
        {
            _mode = (PreviewMode)Mathf.Clamp(modeIndex, 0, 2);
            _swipeRatio = Mathf.Clamp01(swipe);
        }

        public static void Draw(LoreDiffResult diff, string repositoryRoot)
        {
            var normPath = LorePathUtils.NormalizeRepoRelativePath(diff.Path);
            var fullPath = Path.Combine(repositoryRoot, normPath.Replace('/', Path.DirectorySeparatorChar));
            EnsureTexturesCached(diff, normPath, fullPath);
            EnsureCheckerTexture();

            var isImage = LorePathUtils.IsImageExtension(normPath);
            var hasBothVisuals = _beforeTex != null && _afterTex != null;

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));

            // 1. Mode toolbar + dimension / size-delta badges
            DrawHeaderToolbar(diff, hasBothVisuals);

            if (!hasBothVisuals && _mode != PreviewMode.SideBySide)
            {
                _mode = PreviewMode.SideBySide;
            }

            // 2. Active visualization mode
            switch (_mode)
            {
                case PreviewMode.Swipe:
                    DrawSwipeView(diff);
                    break;
                case PreviewMode.PixelDiff:
                    EnsurePixelDiffComputed();
                    DrawPixelDiffView(diff);
                    break;
                default:
                    DrawSideBySideView(diff, isImage, fullPath);
                    break;
            }

            // 3. Footer hint for artists
            var footerText = _mode switch
            {
                PreviewMode.Swipe => "Drag across the texture (or use the slider) to compare Before vs After.",
                PreviewMode.PixelDiff => string.Format(CultureInfo.InvariantCulture, "Changed pixels highlighted in magenta/cyan  •  {0:F1}% of pixels differ (matching pixels dimmed).", _changedPercent),
                _ => "Before is exported directly from your Lore checkpoint so you can visually verify repaints inside Unity."
            };
            EditorGUILayout.LabelField(footerText, EditorStyles.miniLabel);

            EditorGUILayout.EndVertical();
        }

        private static void DrawHeaderToolbar(LoreDiffResult diff, bool hasBothVisuals)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Toggle(_mode == PreviewMode.SideBySide, "Side-by-Side", EditorStyles.toolbarButton, GUILayout.Width(88)))
            {
                _mode = PreviewMode.SideBySide;
            }

            GUI.enabled = hasBothVisuals;
            if (GUILayout.Toggle(_mode == PreviewMode.Swipe, "Swipe", EditorStyles.toolbarButton, GUILayout.Width(60)))
            {
                _mode = PreviewMode.Swipe;
            }
            if (GUILayout.Toggle(_mode == PreviewMode.PixelDiff, "Pixel Diff", EditorStyles.toolbarButton, GUILayout.Width(76)))
            {
                _mode = PreviewMode.PixelDiff;
            }
            GUI.enabled = true;

            GUILayout.FlexibleSpace();

            if (_beforeTex != null || _afterTex != null)
            {
                var beforeDim = _beforeTex != null ? $"{_beforeTex.width}×{_beforeTex.height}" : "—";
                var afterDim = _afterTex != null ? $"{_afterTex.width}×{_afterTex.height}" : "—";
                GUILayout.Label($"Before: {beforeDim}  ·  After: {afterDim}", EditorStyles.miniLabel);
                GUILayout.Space(8);
            }

            if (diff.SourceSizeBytes.HasValue && diff.TargetSizeBytes.HasValue)
            {
                var delta = diff.TargetSizeBytes.Value - diff.SourceSizeBytes.Value;
                var sign = delta >= 0 ? "+" : "-";
                var pct = diff.SourceSizeBytes.Value > 0
                    ? string.Format(CultureInfo.InvariantCulture, " ({0}{1:F1}%)", sign, Math.Abs(delta * 100.0 / diff.SourceSizeBytes.Value))
                    : string.Empty;
                var style = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    normal = { textColor = delta <= 0 ? DeltaPositiveColor : DeltaNegativeColor }
                };
                GUILayout.Label($"{sign}{FormatBytes(Math.Abs(delta))}{pct}", style);
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(4);
        }

        private static void DrawSideBySideView(LoreDiffResult diff, bool isImage, string fullPath)
        {
            var beforeLabel = string.IsNullOrEmpty(diff.SourceRevision)
                ? "Before (None)"
                : $"Before ({Short(diff.SourceRevision!)})";
            var afterLabel = string.IsNullOrEmpty(diff.TargetRevision)
                ? "After (Working)"
                : $"After ({Short(diff.TargetRevision!)})";

            var beforeFallback = string.IsNullOrEmpty(diff.SourceRevision) || !diff.SourceSizeBytes.HasValue
                ? "File did not exist yet\n(new asset in this change)."
                : (isImage
                    ? "Preview bytes exceeded inline cap or could not be decoded."
                    : "No pixel preview available for this binary format.");

            var afterSize = diff.TargetSizeBytes ?? (File.Exists(fullPath) ? new FileInfo(fullPath).Length : (long?)null);
            var afterFallback = !afterSize.HasValue
                ? "Removed in this change."
                : (isImage
                    ? "Could not decode image preview."
                    : "No Unity preview available for this binary format.");

            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true), GUILayout.ExpandWidth(true));
            DrawPreviewCard(beforeLabel, _beforeTex, diff.SourceSizeBytes, beforeFallback);
            GUILayout.Space(8);
            DrawPreviewCard(afterLabel, _afterTex, afterSize, afterFallback);
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawPreviewCard(
            string heading,
            Texture? texture,
            long? sizeBytes,
            string fallbackText)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(heading, EditorStyles.miniBoldLabel);
            GUILayout.FlexibleSpace();
            var dims = texture != null ? $"{texture.width}×{texture.height} px  •  " : string.Empty;
            GUILayout.Label($"{dims}{(sizeBytes.HasValue ? FormatBytes(sizeBytes.Value) : "—")}", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            var previewRect = GUILayoutUtility.GetRect(220, 260, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCheckerBackdrop(previewRect);

            if (texture != null)
            {
                var fitRect = FitAspect(previewRect, texture.width, texture.height);
                GUI.DrawTexture(fitRect, texture, ScaleMode.StretchToFill, true);
            }
            else
            {
                var centered = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { wordWrap = true, padding = new RectOffset(14, 14, 8, 8) };
                GUI.Label(previewRect, fallbackText, centered);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawSwipeView(LoreDiffResult diff)
        {
            if (_beforeTex == null || _afterTex == null) return;

            var previewRect = GUILayoutUtility.GetRect(300, 300, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCheckerBackdrop(previewRect);

            var fitRect = FitAspect(previewRect, _afterTex.width, _afterTex.height);
            var splitX = fitRect.x + fitRect.width * _swipeRatio;

            // Handle mouse drag across the image
            var e = Event.current;
            var hitRect = new Rect(fitRect.x - SwipeHandleHitHalfWidth, fitRect.y, fitRect.width + SwipeHandleHitHalfWidth * 2f, fitRect.height);
            if (e.type == EventType.MouseDown && hitRect.Contains(e.mousePosition))
            {
                _isDraggingSwipe = true;
                _swipeRatio = Mathf.Clamp01((e.mousePosition.x - fitRect.x) / Mathf.Max(1f, fitRect.width));
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _isDraggingSwipe)
            {
                _swipeRatio = Mathf.Clamp01((e.mousePosition.x - fitRect.x) / Mathf.Max(1f, fitRect.width));
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _isDraggingSwipe)
            {
                _isDraggingSwipe = false;
                e.Use();
            }

            // Left side: Before (clipped via UV coordinates)
            var leftWidth = Mathf.Max(0f, splitX - fitRect.x);
            if (leftWidth > 0.5f)
            {
                var leftRect = new Rect(fitRect.x, fitRect.y, leftWidth, fitRect.height);
                var leftUv = new Rect(0f, 0f, _swipeRatio, 1f);
                GUI.DrawTextureWithTexCoords(leftRect, _beforeTex, leftUv, true);
            }

            // Right side: After (clipped via UV coordinates)
            var rightWidth = Mathf.Max(0f, fitRect.xMax - splitX);
            if (rightWidth > 0.5f)
            {
                var rightRect = new Rect(splitX, fitRect.y, rightWidth, fitRect.height);
                var rightUv = new Rect(_swipeRatio, 0f, 1f - _swipeRatio, 1f);
                GUI.DrawTextureWithTexCoords(rightRect, _afterTex, rightUv, true);
            }

            // Cyan vertical divider + grab knob
            EditorGUI.DrawRect(new Rect(splitX - 1f, fitRect.y, 2f, fitRect.height), DividerCyan);
            var knobRect = new Rect(splitX - 10f, fitRect.center.y - 14f, 20f, 28f);
            EditorGUI.DrawRect(knobRect, PillBg);
            EditorGUI.DrawRect(new Rect(splitX - 1f, knobRect.y + 6f, 2f, knobRect.height - 12f), DividerCyan);
            EditorGUIUtility.AddCursorRect(fitRect, MouseCursor.ResizeHorizontal);

            // Corner pills (clamped so they never collide on narrow panes)
            var pillW = Mathf.Min(132f, fitRect.width * 0.45f);
            var beforeTag = string.IsNullOrEmpty(diff.SourceRevision) ? "BEFORE" : $"BEFORE · {Short(diff.SourceRevision!)}";
            var afterTag = string.IsNullOrEmpty(diff.TargetRevision) ? "AFTER · WORKING" : $"AFTER · {Short(diff.TargetRevision!)}";
            DrawCornerPill(new Rect(fitRect.x + 8f, fitRect.y + 8f, pillW, 20f), beforeTag);
            DrawCornerPill(new Rect(fitRect.xMax - pillW - 8f, fitRect.y + 8f, pillW, 20f), afterTag);

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Before", EditorStyles.miniLabel, GUILayout.Width(46));
            _swipeRatio = GUILayout.HorizontalSlider(_swipeRatio, 0f, 1f);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "{0:F0}%", _swipeRatio * 100f), EditorStyles.miniBoldLabel, GUILayout.Width(34));
            GUILayout.Label("After", EditorStyles.miniLabel, GUILayout.Width(36));
            EditorGUILayout.EndHorizontal();
        }

        private static void DrawPixelDiffView(LoreDiffResult diff)
        {
            var tex = _diffTex;
            var previewRect = GUILayoutUtility.GetRect(300, 300, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawCheckerBackdrop(previewRect);

            if (tex != null)
            {
                var fitRect = FitAspect(previewRect, tex.width, tex.height);
                GUI.DrawTexture(fitRect, tex, ScaleMode.StretchToFill, false);
                var topW = Mathf.Min(164f, fitRect.width * 0.48f);
                var botW = Mathf.Min(176f, fitRect.width * 0.52f);
                DrawCornerPill(
                    new Rect(fitRect.x + 8f, fitRect.y + 8f, topW, 20f),
                    string.Format(CultureInfo.InvariantCulture, "{0:F1}% pixels changed", _changedPercent));
                DrawCornerPill(
                    new Rect(fitRect.xMax - botW - 8f, fitRect.yMax - 28f, botW, 20f),
                    $"{Short(diff.SourceRevision ?? "—")} → {Short(diff.TargetRevision ?? "working")}");
            }
            else
            {
                GUI.Label(previewRect, "Could not generate pixel difference heatmap.", EditorStyles.centeredGreyMiniLabel);
            }
        }

        private static void DrawCornerPill(Rect rect, string text)
        {
            EditorGUI.DrawRect(rect, PillBg);
            var style = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color32(0xF1, 0xF5, 0xF9, 0xFF) }
            };
            GUI.Label(rect, text, style);
        }

        private static void DrawCheckerBackdrop(Rect rect)
        {
            EditorGUI.DrawRect(rect, StudioBackdrop);
            if (_checkerTex != null)
            {
                var uv = new Rect(0f, 0f, rect.width / 16f, rect.height / 16f);
                GUI.DrawTextureWithTexCoords(rect, _checkerTex, uv, false);
            }
        }

        private static Rect FitAspect(Rect container, float texW, float texH)
        {
            if (texW <= 0f || texH <= 0f) return container;
            var pad = 6f;
            var availW = Mathf.Max(1f, container.width - pad * 2f);
            var availH = Mathf.Max(1f, container.height - pad * 2f);
            var scale = Mathf.Min(availW / texW, availH / texH);
            var drawW = texW * scale;
            var drawH = texH * scale;
            return new Rect(
                container.x + (container.width - drawW) * 0.5f,
                container.y + (container.height - drawH) * 0.5f,
                drawW,
                drawH);
        }

        private static void EnsureTexturesCached(LoreDiffResult diff, string repoRelativePath, string fullPath)
        {
            var stamp = File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath).Ticks : 0L;
            var key = $"{repoRelativePath}|{diff.SourceRevision}|{diff.TargetRevision}|{diff.SourceSizeBytes}|{diff.TargetSizeBytes}|{stamp}|{(diff.SourcePreviewBytes?.Length ?? 0)}|{(diff.TargetPreviewBytes?.Length ?? 0)}";
            if (_cacheKey == key) return;

            ClearTextureCache();
            _cacheKey = key;

            // Before (from committed historical bytes)
            if (diff.SourcePreviewBytes != null && diff.SourcePreviewBytes.Length > 0)
            {
                _beforeTex = DecodeImageBytes(diff.SourcePreviewBytes);
                _ownsBeforeTex = _beforeTex != null;
            }

            // After (from target revision bytes, disk PNG/JPG, or Unity AssetPreview fallback)
            if (diff.TargetPreviewBytes != null && diff.TargetPreviewBytes.Length > 0)
            {
                _afterTex = DecodeImageBytes(diff.TargetPreviewBytes);
                _ownsAfterTex = _afterTex != null;
            }
            else if (File.Exists(fullPath) && LorePathUtils.IsImageExtension(repoRelativePath))
            {
                var ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(fullPath);
                        _afterTex = DecodeImageBytes(bytes);
                        _ownsAfterTex = _afterTex != null;
                    }
                    catch
                    {
                        // Fall through to AssetPreview.
                    }
                }
            }

            if (_afterTex == null)
            {
                var assetsIdx = repoRelativePath.IndexOf("Assets/", StringComparison.OrdinalIgnoreCase);
                if (assetsIdx >= 0)
                {
                    var unityPath = repoRelativePath.Substring(assetsIdx);
                    var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(unityPath);
                    if (obj != null)
                    {
                        _afterTex = (AssetPreview.GetAssetPreview(obj) ?? AssetPreview.GetMiniThumbnail(obj)) as Texture2D;
                        _ownsAfterTex = false;
                    }
                }
            }
        }

        private static void EnsurePixelDiffComputed()
        {
            if (_diffTex != null || _beforeTex == null || _afterTex == null) return;

            var maxSrc = Math.Max(_beforeTex.width, _afterTex.width);
            var maxSrcH = Math.Max(_beforeTex.height, _afterTex.height);
            var scale = Mathf.Min(1f, (float)MaxPixelDiffDim / Mathf.Max(1, Math.Max(maxSrc, maxSrcH)));
            var w = Mathf.Max(1, Mathf.RoundToInt(maxSrc * scale));
            var h = Mathf.Max(1, Mathf.RoundToInt(maxSrcH * scale));

            Color[] beforePixels;
            Color[] afterPixels;
            try
            {
                beforePixels = SamplePixels(_beforeTex, w, h);
                afterPixels = SamplePixels(_afterTex, w, h);
            }
            catch
            {
                return;
            }

            var outPixels = new Color[w * h];
            var changed = 0;

            for (var i = 0; i < outPixels.Length; i++)
            {
                var b = beforePixels[i];
                var a = afterPixels[i];
                var delta = (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a)) * 0.25f;

                if (delta > 0.025f)
                {
                    changed++;
                    var intensity = Mathf.Clamp01(delta * 2.5f);
                    var tint = Color.Lerp(DiffHighlightCyan, DiffHighlightMagenta, intensity);
                    var lum = Mathf.Clamp01(0.25f + intensity * 0.75f);
                    outPixels[i] = new Color(tint.r * lum, tint.g * lum, tint.b * lum, 1f);
                }
                else
                {
                    var gray = (a.r * 0.299f + a.g * 0.587f + a.b * 0.114f) * 0.25f;
                    outPixels[i] = new Color(gray, gray, gray, 1f);
                }
            }

            _changedPercent = outPixels.Length > 0 ? (changed * 100f / outPixels.Length) : 0f;
            var diffTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };
            diffTex.SetPixels(outPixels);
            diffTex.Apply();
            _diffTex = diffTex;
        }

        private static Color[] SamplePixels(Texture2D source, int targetW, int targetH)
        {
            var pixels = new Color[targetW * targetH];
            var srcW = source.width;
            var srcH = source.height;
            var srcPixels = source.GetPixels();

            for (var y = 0; y < targetH; y++)
            {
                var sy = Mathf.Clamp(Mathf.FloorToInt((y + 0.5f) * srcH / targetH), 0, srcH - 1);
                var srcRow = sy * srcW;
                var dstRow = y * targetW;
                for (var x = 0; x < targetW; x++)
                {
                    var sx = Mathf.Clamp(Mathf.FloorToInt((x + 0.5f) * srcW / targetW), 0, srcW - 1);
                    pixels[dstRow + x] = srcPixels[srcRow + sx];
                }
            }
            return pixels;
        }

        private static Texture2D? DecodeImageBytes(byte[] bytes)
        {
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (tex.LoadImage(bytes, markNonReadable: false))
                {
                    return tex;
                }
                UnityEngine.Object.DestroyImmediate(tex);
            }
            catch
            {
                // Ignore corrupt image bytes.
            }
            return null;
        }

        private static void EnsureCheckerTexture()
        {
            if (_checkerTex != null) return;
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point
            };
            var px = new Color[16 * 16];
            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    var light = ((x / 8) + (y / 8)) % 2 == 0;
                    px[y * 16 + x] = light ? CheckerLight : CheckerDark;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            _checkerTex = tex;
        }

        private static void ClearTextureCache()
        {
            if (_ownsBeforeTex && _beforeTex != null) UnityEngine.Object.DestroyImmediate(_beforeTex);
            if (_ownsAfterTex && _afterTex != null) UnityEngine.Object.DestroyImmediate(_afterTex);
            if (_diffTex != null) UnityEngine.Object.DestroyImmediate(_diffTex);

            _beforeTex = null;
            _ownsBeforeTex = false;
            _afterTex = null;
            _ownsAfterTex = false;
            _diffTex = null;
            _changedPercent = 0f;
        }

        private static string Short(string rev) => rev.Length > 8 ? rev.Substring(0, 8) : rev;

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return string.Format(CultureInfo.InvariantCulture, "{0} B", bytes);
            if (bytes < 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / 1024.0);
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", bytes / (1024.0 * 1024.0));
        }
    }
}
