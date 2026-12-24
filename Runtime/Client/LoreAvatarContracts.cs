#nullable enable
using System;

namespace Lore.Unity
{
    public sealed class LoreAvatarSnapshot
    {
        public string Name { get; set; } = string.Empty;
        public string HierarchyPath { get; set; } = string.Empty;
        public string? PrefabAssetPath { get; set; }
        public bool IsPrefabInstance { get; set; }
        public bool HasAvatarDescriptor { get; set; }
        public string? TargetBranch { get; set; }
        public string? TargetRevision { get; set; }
    }

    public sealed class LoreAvatarReloadReport
    {
        public bool Success { get; set; }
        public bool Reloaded { get; set; }
        public string AvatarName { get; set; } = string.Empty;
        public string Branch { get; set; } = string.Empty;
        public string Revision { get; set; } = string.Empty;
        public double ElapsedMs { get; set; }
        public string Summary { get; set; } = string.Empty;
        public string? ErrorMessage { get; set; }
    }

    /// <summary>
    /// Abstraction allowing BranchSwitchOrchestrator and LoreAgentCommandRouter
    /// to be thoroughly unit-tested without launching Unity Editor.
    /// </summary>
    public interface ILoreAvatarReloadHost
    {
        LoreAvatarSnapshot? CaptureActiveAvatar();
        LoreAvatarReloadReport ReloadAvatar(LoreAvatarSnapshot? snapshot, string branch, string revision);
        bool HasUnsavedScenes();
        bool SaveOpenScenes();
        void LockReloadAssemblies();
        void UnlockReloadAssemblies();
        void RefreshAssetDatabase();
    }
}
