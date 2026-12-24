#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lore.Unity
{
    public sealed class LoreBranchSwitchReport
    {
        public bool Success { get; set; }
        public string Branch { get; set; } = string.Empty;
        public string? Revision { get; set; }
        public LoreAvatarReloadReport? AvatarReload { get; set; }
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>
    /// Coordinates safe branch switching with assembly reload locking, asset database refresh,
    /// and VRChat avatar snapshot/reload. Engine-independent via ILoreAvatarReloadHost for unit testing.
    /// </summary>
    public sealed class BranchSwitchOrchestrator
    {
        private readonly ILoreClient _client;
        private readonly ILoreAvatarReloadHost _host;
        private readonly Action<LoreAvatarSnapshot, string, string>? _persistPendingReload;
        private readonly Action? _clearPendingReload;
        private int _isSwitching;

        public bool IsSwitching => Volatile.Read(ref _isSwitching) != 0;

        public BranchSwitchOrchestrator(
            ILoreClient client,
            ILoreAvatarReloadHost host,
            Action<LoreAvatarSnapshot, string, string>? persistPendingReload = null,
            Action? clearPendingReload = null)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _persistPendingReload = persistPendingReload;
            _clearPendingReload = clearPendingReload;
        }

        public async Task<LoreBranchSwitchReport> SwitchAndReloadAsync(
            string repositoryPath,
            LoreBranchSwitchOptions options,
            bool reloadAvatar = true,
            bool saveUnsavedScenes = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(options.Branch))
            {
                return new LoreBranchSwitchReport
                {
                    Success = false,
                    ErrorCode = "INVALID_BRANCH",
                    ErrorMessage = "Target branch name is required."
                };
            }

            if (Interlocked.CompareExchange(ref _isSwitching, 1, 0) != 0)
            {
                return new LoreBranchSwitchReport
                {
                    Success = false,
                    Branch = options.Branch,
                    ErrorCode = "SWITCH_IN_PROGRESS",
                    ErrorMessage = "A branch switch is already in progress."
                };
            }

            try
            {
                if (_host.HasUnsavedScenes())
                {
                    if (saveUnsavedScenes)
                    {
                        if (!_host.SaveOpenScenes())
                        {
                            return new LoreBranchSwitchReport
                            {
                                Success = false,
                                Branch = options.Branch,
                                ErrorCode = "SAVE_SCENES_FAILED",
                                ErrorMessage = "Failed to save open Unity scenes before switching branches."
                            };
                        }
                    }
                    else
                    {
                        return new LoreBranchSwitchReport
                        {
                            Success = false,
                            Branch = options.Branch,
                            ErrorCode = "UNSAVED_SCENES",
                            ErrorMessage = "There are unsaved Unity scenes. Save or confirm discard before switching branches."
                        };
                    }
                }

                var snapshot = reloadAvatar ? _host.CaptureActiveAvatar() : null;
                if (snapshot != null)
                {
                    _persistPendingReload?.Invoke(snapshot, options.Branch, options.Revision ?? string.Empty);
                }

                _host.LockReloadAssemblies();
                LoreOperationResult switchResult;
                try
                {
                    switchResult = await _client.SwitchBranchAsync(repositoryPath, options, cancellationToken)
                        .ConfigureAwait(false);
                }
                finally
                {
                    _host.UnlockReloadAssemblies();
                }

                if (!switchResult.Success)
                {
                    _clearPendingReload?.Invoke();
                    return new LoreBranchSwitchReport
                    {
                        Success = false,
                        Branch = options.Branch,
                        Revision = options.Revision,
                        ErrorCode = switchResult.ErrorCode ?? "SWITCH_FAILED",
                        ErrorMessage = switchResult.ErrorMessage ?? "Branch switch failed."
                    };
                }

                _host.RefreshAssetDatabase();

                LoreAvatarReloadReport? reloadReport = null;
                if (reloadAvatar)
                {
                    reloadReport = _host.ReloadAvatar(snapshot, options.Branch, options.Revision ?? string.Empty);
                    _clearPendingReload?.Invoke();
                }

                return new LoreBranchSwitchReport
                {
                    Success = true,
                    Branch = options.Branch,
                    Revision = options.Revision,
                    AvatarReload = reloadReport
                };
            }
            catch (Exception ex)
            {
                _clearPendingReload?.Invoke();
                return new LoreBranchSwitchReport
                {
                    Success = false,
                    Branch = options.Branch,
                    Revision = options.Revision,
                    ErrorCode = "SWITCH_EXCEPTION",
                    ErrorMessage = ex.Message
                };
            }
            finally
            {
                Volatile.Write(ref _isSwitching, 0);
            }
        }
    }
}
