#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Lore.Unity.Agent
{
    public sealed class LoreAgentResponse
    {
        public bool Ok { get; set; }
        public object? Data { get; set; }
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }

        public static LoreAgentResponse Success(object? data) =>
            new LoreAgentResponse { Ok = true, Data = data };

        public static LoreAgentResponse Fail(string errorCode, string errorMessage) =>
            new LoreAgentResponse { Ok = false, ErrorCode = errorCode, ErrorMessage = errorMessage };
    }

    /// <summary>
    /// Engine-independent deterministic command router for AI agents / MCP bridges.
    /// Uses Newtonsoft.Json (bundled with Unity 2022.3), typed DTOs, and LoreConstants.
    /// </summary>
    public sealed class LoreAgentCommandRouter
    {
        private readonly ILoreClient _client;
        private readonly Func<string> _getRepositoryPath;
        private readonly ILoreAvatarReloadHost? _avatarHost;
        private readonly LoreShelfService? _shelfService;

        public LoreAgentCommandRouter(
            ILoreClient client,
            Func<string> getRepositoryPath,
            ILoreAvatarReloadHost? avatarHost = null,
            LoreShelfService? shelfService = null)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _getRepositoryPath = getRepositoryPath ?? throw new ArgumentNullException(nameof(getRepositoryPath));
            _avatarHost = avatarHost;
            _shelfService = shelfService;
        }

        public async Task<LoreAgentResponse> DispatchAsync(
            string toolName,
            string? argumentsJson,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(toolName))
            {
                return LoreAgentResponse.Fail(LoreErrorCodes.InvalidTool, "Tool name is required.");
            }

            try
            {
                JObject? args = null;
                if (!string.IsNullOrWhiteSpace(argumentsJson))
                {
                    var parsed = JToken.Parse(argumentsJson);
                    args = parsed as JObject;
                }

                var repoPath = _getRepositoryPath();

                switch (toolName.Trim())
                {
                    case LoreToolNames.Status:
                    {
                        var scan = GetBool(args, LoreToolArgs.Scan, false);
                        var status = await _client.GetStatusAsync(repoPath, scan, cancellationToken).ConfigureAwait(false);
                        return status.Success
                            ? LoreAgentResponse.Success(status)
                            : LoreAgentResponse.Fail(LoreErrorCodes.StatusFailed, status.ErrorMessage ?? "Failed to read Lore status.");
                    }

                    case LoreToolNames.Diff:
                    {
                        var path = GetString(args, LoreToolArgs.Path);
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Path}' is required.");
                        }

                        var sourceRev = GetString(args, LoreToolArgs.SourceRevision);
                        var targetRev = GetString(args, LoreToolArgs.TargetRevision);
                        var diff = await _client.GetFileDiffAsync(repoPath, path!, sourceRev, targetRev, cancellationToken).ConfigureAwait(false);
                        return diff.Success
                            ? LoreAgentResponse.Success(diff)
                            : LoreAgentResponse.Fail(LoreErrorCodes.DiffFailed, diff.ErrorMessage ?? "Failed to compute diff.");
                    }

                    case LoreToolNames.History:
                    {
                        var branch = GetString(args, LoreToolArgs.Branch);
                        var limit = GetInt(args, LoreToolArgs.Limit, 25);
                        var history = await _client.GetHistoryAsync(repoPath, branch, limit, cancellationToken).ConfigureAwait(false);
                        return LoreAgentResponse.Success(history);
                    }

                    case LoreToolNames.RevisionInfo:
                    {
                        var revision = GetString(args, LoreToolArgs.Revision);
                        if (string.IsNullOrWhiteSpace(revision))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Revision}' is required.");
                        }

                        var includeDelta = GetBool(args, LoreToolArgs.IncludeDelta, true);
                        var info = await _client.GetRevisionInfoAsync(repoPath, revision!, includeDelta, cancellationToken).ConfigureAwait(false);
                        return info != null
                            ? LoreAgentResponse.Success(info)
                            : LoreAgentResponse.Fail(LoreErrorCodes.RevisionNotFound, $"Revision '{revision}' was not found.");
                    }

                    case LoreToolNames.BranchList:
                    {
                        var branches = await _client.ListBranchesAsync(repoPath, cancellationToken).ConfigureAwait(false);
                        return LoreAgentResponse.Success(branches);
                    }

                    case LoreToolNames.Stage:
                    {
                        var paths = GetStringArray(args, LoreToolArgs.Paths);
                        if (paths.Count == 0)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Paths}' must contain at least one path.");
                        }

                        var result = await _client.StageAsync(repoPath, paths, cancellationToken).ConfigureAwait(false);
                        return result.Success
                            ? LoreAgentResponse.Success(result)
                            : LoreAgentResponse.Fail(result.ErrorCode ?? LoreErrorCodes.StageFailed, result.ErrorMessage ?? "Stage failed.");
                    }

                    case LoreToolNames.Unstage:
                    {
                        var paths = GetStringArray(args, LoreToolArgs.Paths);
                        if (paths.Count == 0)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Paths}' must contain at least one path.");
                        }

                        var result = await _client.UnstageAsync(repoPath, paths, cancellationToken).ConfigureAwait(false);
                        return result.Success
                            ? LoreAgentResponse.Success(result)
                            : LoreAgentResponse.Fail(result.ErrorCode ?? LoreErrorCodes.UnstageFailed, result.ErrorMessage ?? "Unstage failed.");
                    }

                    case LoreToolNames.Commit:
                    {
                        var message = GetString(args, LoreToolArgs.Message);
                        if (string.IsNullOrWhiteSpace(message))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Message}' is required.");
                        }

                        var result = await _client.CommitAsync(repoPath, message!, cancellationToken).ConfigureAwait(false);
                        return result.Success
                            ? LoreAgentResponse.Success(result)
                            : LoreAgentResponse.Fail(result.ErrorCode ?? LoreErrorCodes.CommitFailed, result.ErrorMessage ?? "Commit failed.");
                    }

                    case LoreToolNames.Push:
                    {
                        var branch = GetString(args, LoreToolArgs.Branch);
                        var fastForward = GetBool(args, LoreToolArgs.FastForwardMerge, false);
                        var pushRes = await _client.PushBranchAsync(repoPath, branch, fastForward, cancellationToken).ConfigureAwait(false);
                        return pushRes.Success
                            ? LoreAgentResponse.Success(pushRes)
                            : LoreAgentResponse.Fail(pushRes.ErrorCode ?? LoreErrorCodes.PushFailed, pushRes.ErrorMessage ?? "Push failed.");
                    }

                    case LoreToolNames.FileHistory:
                    {
                        var path = GetString(args, LoreToolArgs.Path);
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Path}' is required.");
                        }

                        var branch = GetString(args, LoreToolArgs.Branch);
                        var revision = GetString(args, LoreToolArgs.Revision);
                        var limit = GetInt(args, LoreToolArgs.Limit, 50);
                        var history = await _client.GetFileHistoryAsync(repoPath, path!, branch, revision, limit, cancellationToken).ConfigureAwait(false);
                        return LoreAgentResponse.Success(history);
                    }

                    case LoreToolNames.ShelfSave:
                    {
                        if (_shelfService == null)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.ShelfUnavailable, "No LoreShelfService is configured.");
                        }

                        var label = GetString(args, LoreToolArgs.Label) ?? LoreVcsConstants.DefaultAgentShelfLabel;
                        var status = await _client.GetStatusAsync(repoPath, true, cancellationToken).ConfigureAwait(false);
                        if (!status.Success)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.StatusFailed, status.ErrorMessage ?? "Failed to read status before shelving.");
                        }

                        var manifest = _shelfService.SaveShelf(repoPath, label, status.Branch, status.Revision, status.Entries);
                        return LoreAgentResponse.Success(manifest);
                    }

                    case LoreToolNames.ShelfList:
                    {
                        if (_shelfService == null)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.ShelfUnavailable, "No LoreShelfService is configured.");
                        }

                        return LoreAgentResponse.Success(_shelfService.ListShelves());
                    }

                    case LoreToolNames.ShelfApply:
                    {
                        if (_shelfService == null)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.ShelfUnavailable, "No LoreShelfService is configured.");
                        }

                        var shelfId = GetString(args, LoreToolArgs.ShelfId);
                        if (string.IsNullOrWhiteSpace(shelfId))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.ShelfId}' is required.");
                        }

                        var applied = _shelfService.ApplyShelf(repoPath, shelfId!);
                        return applied.Success
                            ? LoreAgentResponse.Success(applied)
                            : LoreAgentResponse.Fail(applied.ErrorCode ?? LoreErrorCodes.ShelfApplyFailed, applied.ErrorMessage ?? "Failed to apply shelf.");
                    }

                    case LoreToolNames.BranchSwitchAndReload:
                    {
                        var branch = GetString(args, LoreToolArgs.Branch);
                        if (string.IsNullOrWhiteSpace(branch))
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.MissingArgument, $"'{LoreToolArgs.Branch}' is required.");
                        }

                        var reset = GetBool(args, LoreToolArgs.Reset, false);
                        var confirmReset = GetBool(args, LoreToolArgs.ConfirmReset, false);
                        if (reset && !confirmReset)
                        {
                            return LoreAgentResponse.Fail(
                                LoreErrorCodes.ResetConfirmationRequired,
                                "Destructive branch switch with reset=true requires explicit confirmReset=true.");
                        }

                        var revision = GetString(args, LoreToolArgs.Revision);
                        var localOnly = GetBool(args, LoreToolArgs.LocalOnly, false);

                        var snapshot = _avatarHost?.CaptureActiveAvatar();
                        _avatarHost?.LockReloadAssemblies();
                        LoreOperationResult switchResult;
                        try
                        {
                            switchResult = await _client.SwitchBranchAsync(
                                repoPath,
                                new LoreBranchSwitchOptions
                                {
                                    Branch = branch!,
                                    Revision = revision,
                                    LocalOnly = localOnly,
                                    ResetLocalChanges = reset
                                },
                                cancellationToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            _avatarHost?.UnlockReloadAssemblies();
                        }

                        if (!switchResult.Success)
                        {
                            return LoreAgentResponse.Fail(
                                switchResult.ErrorCode ?? LoreErrorCodes.SwitchFailed,
                                switchResult.ErrorMessage ?? "Branch switch failed.");
                        }

                        _avatarHost?.RefreshAssetDatabase();
                        var reloadReport = _avatarHost?.ReloadAvatar(snapshot, branch!, revision ?? string.Empty);

                        return LoreAgentResponse.Success(new LoreBranchSwitchToolPayload
                        {
                            Branch = branch!,
                            Revision = revision ?? string.Empty,
                            SwitchMessage = switchResult.Message,
                            AvatarReload = reloadReport
                        });
                    }

                    case LoreToolNames.AvatarReload:
                    {
                        if (_avatarHost == null)
                        {
                            return LoreAgentResponse.Fail(LoreErrorCodes.HostUnavailable, "No Unity avatar reload host is attached.");
                        }

                        var status = await _client.GetStatusAsync(repoPath, false, cancellationToken).ConfigureAwait(false);
                        var snapshot = _avatarHost.CaptureActiveAvatar();
                        var report = _avatarHost.ReloadAvatar(snapshot, status.Branch, status.Revision);
                        return report.Success
                            ? LoreAgentResponse.Success(report)
                            : LoreAgentResponse.Fail(LoreErrorCodes.ReloadFailed, report.ErrorMessage ?? "Avatar reload failed.");
                    }

                    default:
                        return LoreAgentResponse.Fail(LoreErrorCodes.UnknownTool, $"Unknown Lore MCP tool: '{toolName}'.");
                }
            }
            catch (JsonException ex)
            {
                return LoreAgentResponse.Fail(LoreErrorCodes.InvalidJson, ex.Message);
            }
            catch (Exception ex)
            {
                return LoreAgentResponse.Fail(LoreErrorCodes.InternalError, ex.Message);
            }
        }

        private static string? GetString(JObject? root, string propertyName)
        {
            var token = root?[propertyName];
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }

        private static bool GetBool(JObject? root, string propertyName, bool defaultValue)
        {
            var token = root?[propertyName];
            return token != null && token.Type == JTokenType.Boolean ? token.Value<bool>() : defaultValue;
        }

        private static int GetInt(JObject? root, string propertyName, int defaultValue)
        {
            var token = root?[propertyName];
            return token != null && token.Type == JTokenType.Integer ? token.Value<int>() : defaultValue;
        }

        private static List<string> GetStringArray(JObject? root, string propertyName)
        {
            var result = new List<string>();
            if (root?[propertyName] is JArray arr)
            {
                foreach (var item in arr)
                {
                    if (item.Type == JTokenType.String)
                    {
                        var val = item.Value<string>();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            result.Add(val!);
                        }
                    }
                }
            }
            return result;
        }
    }
}
