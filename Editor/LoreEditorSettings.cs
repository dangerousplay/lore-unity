#nullable enable
using System;
using System.IO;
using UnityEngine;

namespace Lore.Unity.Editor
{
    [Serializable]
    public sealed class LoreEditorSettingsData
    {
        public string repositoryPathOverride = string.Empty;
        public string pinnedAvatarHierarchyPath = string.Empty;
        public string pinnedAvatarPrefabPath = string.Empty;
        public bool autoLiveReloadAssist = true;
        public float liveReloadDebounceSeconds = 0.75f;
        public bool reloadAvatarOnBranchSwitch = true;
        public bool autoDownloadNativeRuntime = true;
        public int maxDiffLines = 5000;
        public string externalDiffToolPath = string.Empty;
        public string externalMergeToolPath = string.Empty;
        public bool enableMcpBridge = false;
        public int mcpPort = 8765;
        public string mcpBearerToken = string.Empty;
    }

    /// <summary>
    /// Stores project-local Lore Unity settings under UserSettings/LoreUnitySettings.json
    /// so developer preferences and MCP tokens are never accidentally committed to the repository.
    /// </summary>
    public static class LoreEditorSettings
    {
        private const string RelativePath = "UserSettings/LoreUnitySettings.json";
        private static LoreEditorSettingsData? _cached;

        public static string SettingsFilePath
        {
            get
            {
                var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? ".";
                return Path.Combine(projectRoot, RelativePath);
            }
        }

        public static LoreEditorSettingsData Current
        {
            get
            {
                if (_cached == null)
                {
                    Load();
                }
                return _cached!;
            }
        }

        public static LoreEditorSettingsData Load()
        {
            var path = SettingsFilePath;
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    _cached = JsonUtility.FromJson<LoreEditorSettingsData>(json) ?? new LoreEditorSettingsData();
                    return _cached;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lore] Failed to load settings from {path}: {ex.Message}");
            }

            _cached = new LoreEditorSettingsData();
            return _cached;
        }

        public static void Save()
        {
            if (_cached == null)
            {
                return;
            }

            var path = SettingsFilePath;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var json = JsonUtility.ToJson(_cached, true);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lore] Failed to save settings to {path}: {ex.Message}");
            }
        }

        public static string ResolveRepositoryRoot()
        {
            if (!string.IsNullOrWhiteSpace(Current.repositoryPathOverride))
            {
                return LorePathUtils.NormalizeSeparators(Current.repositoryPathOverride);
            }

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            return LorePathUtils.FindRepositoryRoot(projectRoot) ?? LorePathUtils.NormalizeSeparators(projectRoot);
        }
    }
}
