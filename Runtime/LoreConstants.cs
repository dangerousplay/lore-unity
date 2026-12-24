#nullable enable

namespace Lore.Unity
{
    public static class LoreToolNames
    {
        public const string Status = "lore_status";
        public const string Diff = "lore_diff";
        public const string History = "lore_history";
        public const string RevisionInfo = "lore_revision_info";
        public const string BranchList = "lore_branch_list";
        public const string Stage = "lore_stage";
        public const string Unstage = "lore_unstage";
        public const string Commit = "lore_commit";
        public const string BranchSwitchAndReload = "lore_branch_switch_and_reload";
        public const string AvatarReload = "lore_avatar_reload";
        public const string Push = "lore_push";
        public const string FileHistory = "lore_file_history";
        public const string ShelfSave = "lore_shelf_save";
        public const string ShelfList = "lore_shelf_list";
        public const string ShelfApply = "lore_shelf_apply";
    }

    public static class LoreToolArgs
    {
        public const string Scan = "scan";
        public const string Path = "path";
        public const string Paths = "paths";
        public const string SourceRevision = "sourceRevision";
        public const string TargetRevision = "targetRevision";
        public const string Branch = "branch";
        public const string Revision = "revision";
        public const string Limit = "limit";
        public const string IncludeDelta = "includeDelta";
        public const string Message = "message";
        public const string LocalOnly = "localOnly";
        public const string Reset = "reset";
        public const string ConfirmReset = "confirmReset";
        public const string FastForwardMerge = "fastForwardMerge";
        public const string Label = "label";
        public const string ShelfId = "shelfId";
    }

    public static class LoreErrorCodes
    {
        public const string InvalidTool = "INVALID_TOOL";
        public const string UnknownTool = "UNKNOWN_TOOL";
        public const string MissingArgument = "MISSING_ARGUMENT";
        public const string InvalidJson = "INVALID_JSON";
        public const string InternalError = "INTERNAL_ERROR";
        public const string StatusFailed = "STATUS_FAILED";
        public const string DiffFailed = "DIFF_FAILED";
        public const string RevisionNotFound = "REVISION_NOT_FOUND";
        public const string StageFailed = "STAGE_FAILED";
        public const string UnstageFailed = "UNSTAGE_FAILED";
        public const string CommitFailed = "COMMIT_FAILED";
        public const string PushFailed = "PUSH_FAILED";
        public const string SwitchFailed = "SWITCH_FAILED";
        public const string SwitchInProgress = "SWITCH_IN_PROGRESS";
        public const string SwitchException = "SWITCH_EXCEPTION";
        public const string InvalidBranch = "INVALID_BRANCH";
        public const string UnsavedScenes = "UNSAVED_SCENES";
        public const string SaveScenesFailed = "SAVE_SCENES_FAILED";
        public const string ResetConfirmationRequired = "RESET_CONFIRMATION_REQUIRED";
        public const string HostUnavailable = "HOST_UNAVAILABLE";
        public const string ReloadFailed = "RELOAD_FAILED";
        public const string ShelfUnavailable = "SHELF_UNAVAILABLE";
        public const string ShelfNotFound = "SHELF_NOT_FOUND";
        public const string ShelfInvalid = "SHELF_INVALID";
        public const string ShelfApplyFailed = "SHELF_APPLY_FAILED";
        public const string NativeUnavailable = "NATIVE_UNAVAILABLE";
    }

    public static class LoreJsonRpc
    {
        public const string Version = "2.0";
        public const string ProtocolVersion = "2024-11-05";
        public const string ServerName = "lore-unity-mcp";
        public const string ServerVersion = "0.2.0";

        public const string MethodInitialize = "initialize";
        public const string MethodNotificationsInitialized = "notifications/initialized";
        public const string MethodToolsList = "tools/list";
        public const string MethodToolsCall = "tools/call";

        public const int ParseError = -32700;
        public const int InvalidRequest = -32600;
        public const int MethodNotFound = -32601;
        public const int InvalidParams = -32602;
        public const int InternalError = -32603;

        public const string ContentTypeText = "text";
        public const string HttpContentTypeJson = "application/json; charset=utf-8";
        public const string HttpPost = "POST";
        public const string AuthorizationHeader = "Authorization";
        public const string BearerPrefix = "Bearer ";
    }

    public static class LoreVcsConstants
    {
        public const string MetadataDirectoryName = ".lore";
        public const string DefaultShelfLabel = "Work in Progress";
        public const string DefaultAgentShelfLabel = "Agent WIP";
        public const string ShelfManifestFileName = "manifest.json";
        public const string ShelfFilesFolderName = "files";
        public const string VrcAvatarDescriptorTypeName = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
    }

    public static class LoreNativeRuntimeConstants
    {
        public const string DefaultVersion = "0.15.0";
        public const string DefaultNuGetBaseUrl = "https://api.nuget.org/v3-flatcontainer";
        public const string PackageIdPrefix = "LoreVcs.runtime.";

        public const string RidWinX64 = "win-x64";
        public const string RidLinuxX64 = "linux-x64";
        public const string RidOsxArm64 = "osx-arm64";

        public const string BinaryWin = "lorelib.dll";
        public const string BinaryLinux = "liblorelib.so";
        public const string BinaryMac = "liblorelib.dylib";

        public const string PluginRelDirWin = "Plugins/x86_64";
        public const string PluginRelDirLinux = "Plugins/Linux/x86_64";
        public const string PluginRelDirMac = "Plugins/macOS/arm64";

        public const string PluginRelPathWin = "Plugins/x86_64/lorelib.dll";
        public const string PluginRelPathLinux = "Plugins/Linux/x86_64/liblorelib.so";
        public const string PluginRelPathMac = "Plugins/macOS/arm64/liblorelib.dylib";

        public const string VersionManifestRelPath = "tools/lore-version.json";
        public const string CacheEnvVar = "LORE_UNITY_RUNTIME_CACHE";
        public const string AssetsFallbackRootRel = "Assets/Plugins/LoreVcs";
        public const string PartExtension = ".part";
        public const string UserAgent = "com.lore.unity/0.2.0";
    }
}
