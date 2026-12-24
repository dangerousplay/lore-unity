#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Lore.Unity.Editor
{
    /// <summary>
    /// Detects, snapshots, persists across domain reloads (SessionState), and reloads
    /// the active VRChat avatar prefab / scene instance without requiring a hard VRCSDK reference.
    /// </summary>
    [InitializeOnLoad]
    public sealed class AvatarReloadService : ILoreAvatarReloadHost
    {
        private const string VrcAvatarDescriptorTypeName = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
        private const string PendingReloadSessionKey = "Lore.Unity.PendingAvatarReload";

        public static event Action<LoreAvatarReloadReport>? OnAvatarReloaded;

        public static AvatarReloadService Instance { get; } = new AvatarReloadService();

        static AvatarReloadService()
        {
            EditorApplication.delayCall += TryResumePendingReload;
        }

        public static List<LoreAvatarSnapshot> FindSceneAvatars()
        {
            var results = new List<LoreAvatarSnapshot>();
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return results;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                CollectAvatarsRecursive(root.transform, root.name, results);
            }

            return results;
        }

        private static void CollectAvatarsRecursive(Transform node, string hierarchyPath, List<LoreAvatarSnapshot> results)
        {
            var hasDescriptor = HasVrcAvatarDescriptor(node.gameObject);
            if (hasDescriptor)
            {
                var isPrefab = PrefabUtility.IsPartOfPrefabInstance(node.gameObject);
                var prefabPath = isPrefab
                    ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(node.gameObject)
                    : null;

                results.Add(new LoreAvatarSnapshot
                {
                    Name = node.gameObject.name,
                    HierarchyPath = hierarchyPath,
                    IsPrefabInstance = isPrefab,
                    PrefabAssetPath = prefabPath,
                    HasAvatarDescriptor = true
                });
            }

            for (var i = 0; i < node.childCount; i++)
            {
                var child = node.GetChild(i);
                CollectAvatarsRecursive(child, hierarchyPath + "/" + child.name, results);
            }
        }

        private static bool HasVrcAvatarDescriptor(GameObject go)
        {
            var components = go.GetComponents<Component>();
            for (var i = 0; i < components.Length; i++)
            {
                var comp = components[i];
                if (comp != null && comp.GetType().FullName == VrcAvatarDescriptorTypeName)
                {
                    return true;
                }
            }
            return false;
        }

        public LoreAvatarSnapshot? CaptureActiveAvatar()
        {
            var pinnedHierarchy = LoreEditorSettings.Current.pinnedAvatarHierarchyPath;
            if (!string.IsNullOrWhiteSpace(pinnedHierarchy))
            {
                var pinnedObj = FindGameObjectByHierarchyPath(pinnedHierarchy);
                if (pinnedObj != null)
                {
                    var isPrefab = PrefabUtility.IsPartOfPrefabInstance(pinnedObj);
                    return new LoreAvatarSnapshot
                    {
                        Name = pinnedObj.name,
                        HierarchyPath = pinnedHierarchy,
                        IsPrefabInstance = isPrefab,
                        PrefabAssetPath = isPrefab
                            ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(pinnedObj)
                            : null,
                        HasAvatarDescriptor = HasVrcAvatarDescriptor(pinnedObj)
                    };
                }
            }

            var selected = Selection.activeGameObject;
            if (selected != null && HasVrcAvatarDescriptor(selected))
            {
                var isPrefab = PrefabUtility.IsPartOfPrefabInstance(selected);
                return new LoreAvatarSnapshot
                {
                    Name = selected.name,
                    HierarchyPath = BuildHierarchyPath(selected.transform),
                    IsPrefabInstance = isPrefab,
                    PrefabAssetPath = isPrefab
                        ? PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(selected)
                        : null,
                    HasAvatarDescriptor = true
                };
            }

            var avatars = FindSceneAvatars();
            return avatars.Count > 0 ? avatars[0] : null;
        }

        public void SavePendingReload(LoreAvatarSnapshot snapshot, string branch, string revision)
        {
            snapshot.TargetBranch = branch;
            snapshot.TargetRevision = revision;
            SessionState.SetString(PendingReloadSessionKey, JsonUtility.ToJson(snapshot));
        }

        public void ClearPendingReload()
        {
            SessionState.EraseString(PendingReloadSessionKey);
        }

        private static void TryResumePendingReload()
        {
            var raw = SessionState.GetString(PendingReloadSessionKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }

            SessionState.EraseString(PendingReloadSessionKey);
            try
            {
                var snapshot = JsonUtility.FromJson<LoreAvatarSnapshot>(raw);
                if (snapshot != null)
                {
                    Instance.ReloadAvatar(snapshot, snapshot.TargetBranch ?? string.Empty, snapshot.TargetRevision ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Lore] Failed to resume pending avatar reload: {ex.Message}");
            }
        }

        public LoreAvatarReloadReport ReloadAvatar(LoreAvatarSnapshot? snapshot, string branch, string revision)
        {
            var sw = Stopwatch.StartNew();
            var report = new LoreAvatarReloadReport
            {
                Branch = branch,
                Revision = revision
            };

            if (snapshot == null)
            {
                sw.Stop();
                report.Success = true;
                report.Reloaded = false;
                report.ElapsedMs = sw.Elapsed.TotalMilliseconds;
                report.Summary = $"Switched to {branch} (no active VRChat avatar pinned or found in scene).";
                OnAvatarReloaded?.Invoke(report);
                return report;
            }

            report.AvatarName = snapshot.Name;
            try
            {
                var target = FindGameObjectByHierarchyPath(snapshot.HierarchyPath);
                if (snapshot.IsPrefabInstance && !string.IsNullOrEmpty(snapshot.PrefabAssetPath))
                {
                    AssetDatabase.ImportAsset(snapshot.PrefabAssetPath, ImportAssetOptions.ForceUpdate);
                    var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(snapshot.PrefabAssetPath);

                    if (target != null && PrefabUtility.IsPartOfPrefabInstance(target))
                    {
                        PrefabUtility.RevertPrefabInstance(target, InteractionMode.AutomatedAction);
                        Selection.activeGameObject = target;
                        report.Reloaded = true;
                        report.Summary = $"Reloaded avatar prefab '{snapshot.Name}' on branch '{branch}'.";
                    }
                    else if (prefabAsset != null)
                    {
                        var instantiated = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset);
                        instantiated.name = snapshot.Name;
                        Selection.activeGameObject = instantiated;
                        report.Reloaded = true;
                        report.Summary = $"Re-instantiated avatar prefab '{snapshot.Name}' on branch '{branch}'.";
                    }
                    else
                    {
                        report.Reloaded = false;
                        report.Summary = $"Avatar prefab '{snapshot.PrefabAssetPath}' is not present on branch '{branch}'.";
                    }
                }
                else if (target != null)
                {
                    Selection.activeGameObject = target;
                    report.Reloaded = false;
                    report.Summary = $"Avatar '{snapshot.Name}' is unpacked (not a prefab); refreshed project assets and selected it.";
                }
                else
                {
                    report.Reloaded = false;
                    report.Summary = $"Avatar '{snapshot.Name}' was not found in the active scene after switch.";
                }

                sw.Stop();
                report.Success = true;
                report.ElapsedMs = sw.Elapsed.TotalMilliseconds;
                Debug.Log($"[Lore] {report.Summary} ({report.ElapsedMs:F0} ms)");
                OnAvatarReloaded?.Invoke(report);
                return report;
            }
            catch (Exception ex)
            {
                sw.Stop();
                report.Success = false;
                report.Reloaded = false;
                report.ElapsedMs = sw.Elapsed.TotalMilliseconds;
                report.ErrorMessage = ex.Message;
                report.Summary = $"Failed to reload avatar '{snapshot.Name}': {ex.Message}";
                Debug.LogError($"[Lore] {report.Summary}");
                OnAvatarReloaded?.Invoke(report);
                return report;
            }
        }

        public bool HasUnsavedScenes()
        {
            var count = SceneManager.sceneCount;
            for (var i = 0; i < count; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    return true;
                }
            }
            return false;
        }

        public bool SaveOpenScenes()
        {
            return EditorSceneManager.SaveOpenScenes();
        }

        public void LockReloadAssemblies() => EditorApplication.LockReloadAssemblies();
        public void UnlockReloadAssemblies() => EditorApplication.UnlockReloadAssemblies();
        public void RefreshAssetDatabase() => AssetDatabase.Refresh();

        private static string BuildHierarchyPath(Transform transform)
        {
            var stack = new Stack<string>();
            var current = transform;
            while (current != null)
            {
                stack.Push(current.name);
                current = current.parent;
            }
            return string.Join("/", stack);
        }

        private static GameObject? FindGameObjectByHierarchyPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            var parts = path.Split('/');
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != parts[0])
                {
                    continue;
                }

                var current = root.transform;
                for (var i = 1; i < parts.Length; i++)
                {
                    current = current.Find(parts[i]);
                    if (current == null)
                    {
                        break;
                    }
                }

                if (current != null)
                {
                    return current.gameObject;
                }
            }

            return null;
        }
    }
}
