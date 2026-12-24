#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lore.Unity.Interop;

namespace Lore.Unity
{
    /// <summary>
    /// Thread-safe managed wrapper over the generated Lore P/Invoke FFI bindings.
    /// Pins all UTF-8 buffers and callback delegates for the duration of each call,
    /// copies event data into managed DTOs inside the callback, and runs blocking work off the main thread.
    /// </summary>
    public sealed class LoreNativeClient : ILoreClient
    {
        private readonly bool _available;
        private readonly string? _diagnostic;
        private readonly bool _offline;
        private bool _disposed;

        public bool IsNativeAvailable => _available;
        public string? AvailabilityDiagnostic => _diagnostic;
        public string? NativeVersion { get; }

        public LoreNativeClient(bool offline = false)
        {
            _offline = offline;
            _available = LoreLibraryLoader.TryGetVersion(out var version, out var diag);
            NativeVersion = version;
            _diagnostic = diag;
        }

        public void Dispose()
        {
            _disposed = true;
        }

        private void EnsureReady()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LoreNativeClient));
            }
        }

        public Task<LoreOperationResult> CreateRepositoryAsync(
            string repositoryPath,
            string? description = null,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreRepositoryCreateArgs
                {
                    Description = scope.AllocString(description ?? string.Empty)
                };

                string? errorMsg = null;
                int completeStatus = 0;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_repository_create(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_repository_create failed with code { (rc != 0 ? rc : completeStatus) }." : errorMsg!,
                        $"LORE_ERR_{(rc != 0 ? rc : completeStatus)}");
                }

                return LoreOperationResult.Ok($"Created Lore repository at {repositoryPath}.");
            }, cancellationToken);
        }

        public Task<LoreStatusResult> GetStatusAsync(
            string repositoryPath,
            bool scan = false,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available)
            {
                return Task.FromResult(new LoreStatusResult
                {
                    Success = false,
                    RepositoryRoot = repositoryPath,
                    ErrorMessage = _diagnostic
                });
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreRepositoryStatusArgs
                {
                    Scan = (byte)(scan ? 1 : 0),
                    Staged = 1
                };

                var result = new LoreStatusResult
                {
                    Success = true,
                    RepositoryRoot = LorePathUtils.NormalizeSeparators(repositoryPath)
                };
                int completeStatus = 0;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_repository_status(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        switch (tag)
                        {
                            case LoreEventTag.REPOSITORY_STATUS_REVISION:
                            {
                                var rev = Marshal.PtrToStructure<LoreRepositoryStatusRevisionEventData>(payload);
                                result.Branch = rev.BranchName.ToManagedString();
                                result.Revision = rev.Revision.ToHexString();
                                var staged = rev.RevisionStaged.ToHexString();
                                result.StagedRevision = string.IsNullOrEmpty(staged) ? null : staged;
                                break;
                            }
                            case LoreEventTag.REPOSITORY_STATUS_FILE:
                            {
                                var f = Marshal.PtrToStructure<LoreRepositoryStatusFileEventData>(payload);
                                var fromPath = f.FromPath.ToManagedString();
                                result.Entries.Add(new LoreStatusEntry
                                {
                                    Path = LorePathUtils.NormalizeRepoRelativePath(f.Path.ToManagedString()),
                                    ChangeKind = MapAction(f.Action, f.FlagConflict != 0),
                                    IsStaged = f.FlagStaged != 0,
                                    IsDirty = f.FlagDirty != 0,
                                    IsConflicted = f.FlagConflict != 0,
                                    PreviousPath = string.IsNullOrEmpty(fromPath) ? null : LorePathUtils.NormalizeRepoRelativePath(fromPath)
                                });
                                break;
                            }
                            case LoreEventTag.COMPLETE:
                            {
                                var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                                completeStatus = data.Status;
                                if (data.Status != 0)
                                {
                                    result.ErrorMessage = data.Error.Message.ToManagedString();
                                }
                                break;
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    result.Success = false;
                    if (string.IsNullOrEmpty(result.ErrorMessage))
                    {
                        result.ErrorMessage = $"lore_repository_status failed with code {(rc != 0 ? rc : completeStatus)}.";
                    }
                }

                return result;
            }, cancellationToken);
        }

        public Task<LoreOperationResult> StageAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            return RunPathOpAsync(repositoryPath, paths, "lore_file_stage",
                (ref LoreGlobalArgs g, LoreStringArray arr, LoreEventCallbackConfig cb) =>
                {
                    var args = new LoreFileStageArgs { Paths = arr, Scan = 0 };
                    return LoreNative.lore_file_stage(ref g, ref args, cb);
                }, cancellationToken);
        }

        public Task<LoreOperationResult> UnstageAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            return RunPathOpAsync(repositoryPath, paths, "lore_file_unstage",
                (ref LoreGlobalArgs g, LoreStringArray arr, LoreEventCallbackConfig cb) =>
                {
                    var args = new LoreFileUnstageArgs { Paths = arr };
                    return LoreNative.lore_file_unstage(ref g, ref args, cb);
                }, cancellationToken);
        }

        public Task<LoreOperationResult> MarkDirtyAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            return RunPathOpAsync(repositoryPath, paths, "lore_file_dirty",
                (ref LoreGlobalArgs g, LoreStringArray arr, LoreEventCallbackConfig cb) =>
                {
                    var args = new LoreFileDirtyArgs { Paths = arr, CheckDirty = 0 };
                    return LoreNative.lore_file_dirty(ref g, ref args, cb);
                }, cancellationToken);
        }

        public Task<LoreOperationResult> ResetAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            return RunPathOpAsync(repositoryPath, paths, "lore_file_reset",
                (ref LoreGlobalArgs g, LoreStringArray arr, LoreEventCallbackConfig cb) =>
                {
                    var args = new LoreFileResetArgs { Paths = arr };
                    return LoreNative.lore_file_reset(ref g, ref args, cb);
                }, cancellationToken);
        }

        public Task<LoreOperationResult> CommitAsync(
            string repositoryPath,
            string message,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreRevisionCommitArgs
                {
                    Message = scope.AllocString(message)
                };

                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_revision_commit(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_revision_commit failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return LoreOperationResult.Ok("Checkpoint committed.");
            }, cancellationToken);
        }

        public Task<LoreDiffResult> GetFileDiffAsync(
            string repositoryPath,
            string relativePath,
            string? sourceRevision = null,
            string? targetRevision = null,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            var normPath = LorePathUtils.NormalizeRepoRelativePath(relativePath);
            if (!_available)
            {
                return Task.FromResult(new LoreDiffResult
                {
                    Success = false,
                    Path = normPath,
                    ErrorMessage = _diagnostic
                });
            }

            if (LorePathUtils.IsLikelyBinaryExtension(normPath))
            {
                return BuildBinaryDiffAsync(repositoryPath, normPath, sourceRevision, targetRevision, cancellationToken);
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreFileDiffArgs
                {
                    Paths = scope.AllocStringArray(new[] { normPath }),
                    SourceRevision = string.IsNullOrEmpty(sourceRevision) ? default : scope.AllocString(sourceRevision!),
                    TargetRevision = string.IsNullOrEmpty(targetRevision) ? default : scope.AllocString(targetRevision!),
                    ContextLines = 3
                };

                var sb = new StringBuilder();
                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_file_diff(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.FILE_DIFF)
                        {
                            var ev = Marshal.PtrToStructure<LoreFileDiffEventData>(payload);
                            sb.Append(ev.Patch.ToManagedString());
                        }
                        else if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return new LoreDiffResult
                    {
                        Success = false,
                        Path = normPath,
                        SourceRevision = sourceRevision,
                        TargetRevision = targetRevision,
                        ErrorMessage = string.IsNullOrEmpty(errorMsg) ? $"lore_file_diff failed with code {code}." : errorMsg
                    };
                }

                return LoreDiffParser.ParseUnifiedDiff(normPath, sb.ToString(), sourceRevision, targetRevision);
            }, cancellationToken);
        }

        public Task<IReadOnlyList<LoreRevisionInfo>> GetHistoryAsync(
            string repositoryPath,
            string? branch = null,
            int limit = 50,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available)
            {
                return Task.FromResult<IReadOnlyList<LoreRevisionInfo>>(Array.Empty<LoreRevisionInfo>());
            }

            return Task.Run<IReadOnlyList<LoreRevisionInfo>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreRevisionHistoryArgs
                {
                    Branch = string.IsNullOrEmpty(branch) ? default : scope.AllocString(branch!),
                    Length = (uint)Math.Max(1, limit)
                };

                var list = new List<LoreRevisionInfo>();
                LoreRevisionInfo? current = null;

                InvokeWithCallback(
                    cb => LoreNative.lore_revision_history(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.REVISION_HISTORY_ENTRY)
                        {
                            var entry = Marshal.PtrToStructure<LoreRevisionHistoryEntryEventData>(payload);
                            var parent = entry.Parent0.ToHexString();
                            var parent1 = entry.Parent1.ToHexString();
                            current = new LoreRevisionInfo
                            {
                                Signature = entry.Revision.ToHexString(),
                                RevisionNumber = entry.RevisionNumber,
                                ParentSignature = string.IsNullOrEmpty(parent) ? null : parent,
                                SecondParentSignature = string.IsNullOrEmpty(parent1) ? null : parent1,
                                Branch = branch ?? string.Empty
                            };
                            list.Add(current);
                        }
                        else if (tag == LoreEventTag.METADATA && current != null)
                        {
                            var md = Marshal.PtrToStructure<LoreMetadataEventData>(payload);
                            ApplyMetadata(current, md);
                        }
                    });

                return list;
            }, cancellationToken);
        }

        public Task<LoreRevisionInfo?> GetRevisionInfoAsync(
            string repositoryPath,
            string revision,
            bool includeDelta = true,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available)
            {
                return Task.FromResult<LoreRevisionInfo?>(null);
            }

            return Task.Run<LoreRevisionInfo?>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreRevisionInfoArgs
                {
                    Revision = scope.AllocString(revision),
                    Delta = (byte)(includeDelta ? 1 : 0),
                    Metadata = 1
                };

                LoreRevisionInfo? info = null;
                int completeStatus = 0;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_revision_info(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.REVISION_INFO)
                        {
                            var ev = Marshal.PtrToStructure<LoreRevisionInfoEventData>(payload);
                            var parent = ev.Parent0.ToHexString();
                            var parent1 = ev.Parent1.ToHexString();
                            info = new LoreRevisionInfo
                            {
                                Signature = ev.Revision.ToHexString(),
                                RevisionNumber = ev.RevisionNumber,
                                ParentSignature = string.IsNullOrEmpty(parent) ? null : parent,
                                SecondParentSignature = string.IsNullOrEmpty(parent1) ? null : parent1
                            };
                        }
                        else if (tag == LoreEventTag.REVISION_INFO_DELTA && info != null)
                        {
                            var d = Marshal.PtrToStructure<LoreRevisionInfoDeltaEventData>(payload);
                            if (d.FlagFile == 0) return;
                            var fromPath = d.FromPath.ToManagedString();
                            info.ChangedFiles.Add(new LoreStatusEntry
                            {
                                Path = LorePathUtils.NormalizeRepoRelativePath(d.Path.ToManagedString()),
                                ChangeKind = MapAction(d.Action, false),
                                PreviousPath = string.IsNullOrEmpty(fromPath) ? null : LorePathUtils.NormalizeRepoRelativePath(fromPath)
                            });
                        }
                        else if (tag == LoreEventTag.METADATA && info != null)
                        {
                            var md = Marshal.PtrToStructure<LoreMetadataEventData>(payload);
                            ApplyMetadata(info, md);
                        }
                        else if (tag == LoreEventTag.COMPLETE)
                        {
                            completeStatus = Marshal.PtrToStructure<LoreCompleteEventData>(payload).Status;
                        }
                    });

                return (rc == 0 && completeStatus == 0) ? info : null;
            }, cancellationToken);
        }

        public Task<IReadOnlyList<LoreBranchInfo>> ListBranchesAsync(
            string repositoryPath,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available)
            {
                return Task.FromResult<IReadOnlyList<LoreBranchInfo>>(Array.Empty<LoreBranchInfo>());
            }

            return Task.Run<IReadOnlyList<LoreBranchInfo>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreBranchListArgs { Archived = 0 };
                var list = new List<LoreBranchInfo>();

                InvokeWithCallback(
                    cb => LoreNative.lore_branch_list(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.BRANCH_LIST_ENTRY)
                        {
                            var ev = Marshal.PtrToStructure<LoreBranchListEntryEventData>(payload);
                            list.Add(new LoreBranchInfo
                            {
                                Name = ev.Name.ToManagedString(),
                                LatestRevision = ev.Latest.ToHexString(),
                                IsCurrent = ev.IsCurrent != 0
                            });
                        }
                    });

                return list;
            }, cancellationToken);
        }

        public Task<LoreOperationResult> CreateBranchAsync(
            string repositoryPath,
            string branchName,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreBranchCreateArgs
                {
                    Branch = scope.AllocString(branchName)
                };

                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_branch_create(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_branch_create failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return LoreOperationResult.Ok($"Created branch '{branchName}'.");
            }, cancellationToken);
        }

        public Task<LoreOperationResult> SwitchBranchAsync(
            string repositoryPath,
            LoreBranchSwitchOptions options,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                if (options.LocalOnly) globals.Local = 1;
                if (options.DryRun) globals.DryRun = 1;

                var args = new LoreBranchSwitchArgs
                {
                    Branch = scope.AllocString(options.Branch),
                    Revision = string.IsNullOrEmpty(options.Revision) ? default : scope.AllocString(options.Revision!),
                    Reset = (byte)(options.ResetLocalChanges ? 1 : 0)
                };

                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_branch_switch(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_branch_switch failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return LoreOperationResult.Ok($"Switched to branch '{options.Branch}'.");
            }, cancellationToken);
        }

        public Task<LoreOperationResult> ResetBranchAsync(
            string repositoryPath,
            string revision,
            string? branch = null,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));
            if (string.IsNullOrWhiteSpace(revision))
            {
                return Task.FromResult(LoreOperationResult.Fail("Target revision is required for branch rollback.", "INVALID_REVISION"));
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreBranchResetArgs
                {
                    Revision = scope.AllocString(revision),
                    Branch = string.IsNullOrEmpty(branch) ? default : scope.AllocString(branch!)
                };

                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_branch_reset(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_branch_reset failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return LoreOperationResult.Ok($"Reset branch '{(string.IsNullOrEmpty(branch) ? "current" : branch)}' to {revision.Substring(0, Math.Min(8, revision.Length))}.");
            }, cancellationToken);
        }

        public Task<IReadOnlyList<LoreAssetHistoryEntry>> GetFileHistoryAsync(
            string repositoryPath,
            string relativePath,
            string? branch = null,
            string? revision = null,
            int limit = 50,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            var normPath = LorePathUtils.NormalizeRepoRelativePath(relativePath);
            if (!_available || string.IsNullOrEmpty(normPath))
            {
                return Task.FromResult<IReadOnlyList<LoreAssetHistoryEntry>>(Array.Empty<LoreAssetHistoryEntry>());
            }

            return Task.Run<IReadOnlyList<LoreAssetHistoryEntry>>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreFileHistoryArgs
                {
                    Path = scope.AllocString(normPath),
                    Branch = string.IsNullOrEmpty(branch) ? default : scope.AllocString(branch!),
                    Revision = string.IsNullOrEmpty(revision) ? default : scope.AllocString(revision!),
                    Length = (uint)Math.Max(1, limit)
                };

                var entries = new List<LoreAssetHistoryEntry>();
                InvokeWithCallback(
                    cb => LoreNative.lore_file_history(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.FILE_HISTORY)
                        {
                            var ev = Marshal.PtrToStructure<LoreFileHistoryEventData>(payload);
                            var parent = ev.Parent0.ToHexString();
                            var fromPath = ev.FromPath.ToManagedString();
                            entries.Add(new LoreAssetHistoryEntry
                            {
                                Path = LorePathUtils.NormalizeRepoRelativePath(ev.Path.ToManagedString()),
                                Revision = ev.Revision.ToHexString(),
                                RevisionNumber = ev.RevisionNumber,
                                ParentRevision = string.IsNullOrEmpty(parent) ? null : parent,
                                SizeBytes = ev.Size,
                                ChangeKind = MapAction(ev.Action, false),
                                PreviousPath = string.IsNullOrEmpty(fromPath) ? null : LorePathUtils.NormalizeRepoRelativePath(fromPath)
                            });
                        }
                    });

                return entries;
            }, cancellationToken);
        }

        public Task<LorePushResult> PushBranchAsync(
            string repositoryPath,
            string? branch = null,
            bool fastForwardMerge = false,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            if (!_available)
            {
                return Task.FromResult(new LorePushResult
                {
                    Success = false,
                    Branch = branch ?? string.Empty,
                    ErrorCode = "NATIVE_UNAVAILABLE",
                    ErrorMessage = _diagnostic
                });
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreBranchPushArgs
                {
                    Branch = string.IsNullOrEmpty(branch) ? default : scope.AllocString(branch!),
                    FastForwardMerge = (byte)(fastForwardMerge ? 1 : 0)
                };

                var result = new LorePushResult
                {
                    Success = true,
                    Branch = branch ?? string.Empty
                };
                int completeStatus = 0;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_branch_push(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.BRANCH_PUSH)
                        {
                            var ev = Marshal.PtrToStructure<LoreBranchPushEventData>(payload);
                            result.Remote = ev.Remote.ToManagedString();
                            var bName = ev.BranchName.ToManagedString();
                            if (!string.IsNullOrEmpty(bName)) result.Branch = bName;
                            result.LocalRevision = ev.LocalRevision.ToHexString();
                            result.RemoteRevision = ev.RemoteRevision.ToHexString();
                            result.AlreadyUpToDate = ev.FlagAlreadyPushed != 0;
                        }
                        else if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                result.ErrorMessage = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    result.Success = false;
                    result.ErrorCode = $"LORE_ERR_{code}";
                    if (string.IsNullOrEmpty(result.ErrorMessage))
                    {
                        result.ErrorMessage = $"lore_branch_push failed with code {code}.";
                    }
                    return result;
                }

                result.Message = result.AlreadyUpToDate
                    ? $"Branch '{result.Branch}' is already up to date."
                    : $"Uploaded branch '{result.Branch}' to {result.Remote}.";
                return result;
            }, cancellationToken);
        }

        private delegate int PathNativeInvoker(ref LoreGlobalArgs globals, LoreStringArray paths, LoreEventCallbackConfig callback);

        private Task<LoreOperationResult> RunPathOpAsync(
            string repositoryPath,
            IReadOnlyList<string> paths,
            string opName,
            PathNativeInvoker invoker,
            CancellationToken cancellationToken)
        {
            EnsureReady();
            if (!_available) return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var normalized = new string[paths.Count];
                for (var i = 0; i < paths.Count; i++)
                {
                    normalized[i] = LorePathUtils.NormalizeRepoRelativePath(paths[i]);
                }

                var arr = scope.AllocStringArray(normalized);
                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => invoker(ref globals, arr, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"{opName} failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return LoreOperationResult.Ok($"{opName} succeeded.");
            }, cancellationToken);
        }

        private LoreGlobalArgs CreateGlobals(NativeCallScope scope, string repositoryPath)
        {
            var normRepo = LorePathUtils.NormalizeSeparators(repositoryPath);
            var repoStr = scope.AllocString(normRepo);
            var globals = new LoreGlobalArgs
            {
                RepositoryPath = repoStr,
                WorkingDirectory = repoStr,
                Offline = (byte)(_offline ? 1 : 0),
                Local = (byte)(_offline ? 1 : 0)
            };
            return globals;
        }

        private static int InvokeWithCallback(
            Func<LoreEventCallbackConfig, int> nativeCall,
            Action<LoreEventTag, IntPtr> handler)
        {
            LoreEventCallback managedDelegate = (eventPtr, _) =>
            {
                if (eventPtr == IntPtr.Zero) return;
                var tag = (LoreEventTag)LoreNative.lore_event_type(eventPtr);
                var payloadPtr = IntPtr.Add(eventPtr, LoreNative.EventPayloadOffset);
                handler(tag, payloadPtr);
            };

            var gcHandle = GCHandle.Alloc(managedDelegate);
            try
            {
                var config = new LoreEventCallbackConfig
                {
                    UserContext = 0,
                    Func = Marshal.GetFunctionPointerForDelegate(managedDelegate)
                };
                return nativeCall(config);
            }
            finally
            {
                gcHandle.Free();
            }
        }

        private static void ApplyMetadata(LoreRevisionInfo target, LoreMetadataEventData md)
        {
            var rawKey = md.Key.ToManagedString();
            if (string.IsNullOrEmpty(rawKey)) return;

            var key = rawKey.ToLowerInvariant();
            if (key.StartsWith("lore.", StringComparison.Ordinal))
            {
                key = key.Substring(5);
            }

            if (md.Value.Type == LoreMetadataType.String)
            {
                var val = new LoreString { Ptr = md.Value.Ptr, Length = md.Value.Length }.ToManagedString();
                if (key == "message" || key == "description")
                {
                    target.Message = val;
                }
                else if (key == "author" || key == "user" || key == "identity" || key == "creator")
                {
                    target.Author = val;
                }
                else if (key == "timestamp" || key == "date" || key == "created")
                {
                    target.Timestamp = val;
                    if (DateTimeOffset.TryParse(val, out var dto))
                    {
                        target.TimestampUnixMs = dto.ToUnixTimeMilliseconds();
                        target.Timestamp = dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    }
                }
            }
            else if (md.Value.Type == LoreMetadataType.Numeric)
            {
                var raw = unchecked((ulong)md.Value.Ptr.ToInt64());
                if (key == "timestamp" || key == "date" || key == "created")
                {
                    var ms = raw < 10_000_000_000UL ? raw * 1000UL : raw;
                    try
                    {
                        target.TimestampUnixMs = (long)ms;
                        target.Timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    }
                    catch
                    {
                        target.Timestamp = raw.ToString();
                    }
                }
            }
        }

        private static LoreFileChangeKind MapAction(LoreFileAction action, bool conflict)
        {
            if (conflict) return LoreFileChangeKind.Conflicted;
            return action switch
            {
                LoreFileAction.Add => LoreFileChangeKind.Added,
                LoreFileAction.Delete => LoreFileChangeKind.Deleted,
                LoreFileAction.Move => LoreFileChangeKind.Renamed,
                LoreFileAction.Copy => LoreFileChangeKind.Copied,
                LoreFileAction.Keep => LoreFileChangeKind.Modified,
                _ => LoreFileChangeKind.Unknown
            };
        }

        private const long MaxInlinePreviewBytes = 32L * 1024L * 1024L;

        public Task<LoreOperationResult> ExportFileAtRevisionAsync(
            string repositoryPath,
            string relativePath,
            string? revision,
            string outputFilePath,
            CancellationToken cancellationToken = default)
        {
            EnsureReady();
            var normPath = LorePathUtils.NormalizeRepoRelativePath(relativePath);
            if (!_available)
            {
                return Task.FromResult(LoreOperationResult.Fail(_diagnostic ?? "Lore native library unavailable.", "NATIVE_UNAVAILABLE"));
            }
            if (string.IsNullOrWhiteSpace(normPath))
            {
                return Task.FromResult(LoreOperationResult.Fail("Repository path is required.", LoreErrorCodes.MissingArgument));
            }
            if (string.IsNullOrWhiteSpace(outputFilePath))
            {
                return Task.FromResult(LoreOperationResult.Fail("Output file path is required.", LoreErrorCodes.MissingArgument));
            }

            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var outDir = Path.GetDirectoryName(outputFilePath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir!);
                }

                using var scope = new NativeCallScope();
                var globals = CreateGlobals(scope, repositoryPath);
                var args = new LoreFileWriteArgs
                {
                    Path = scope.AllocString(normPath),
                    Revision = string.IsNullOrEmpty(revision) ? default : scope.AllocString(revision!),
                    Output = scope.AllocString(outputFilePath)
                };

                int completeStatus = 0;
                string? errorMsg = null;

                var rc = InvokeWithCallback(
                    cb => LoreNative.lore_file_write(ref globals, ref args, cb),
                    (tag, payload) =>
                    {
                        if (tag == LoreEventTag.COMPLETE)
                        {
                            var data = Marshal.PtrToStructure<LoreCompleteEventData>(payload);
                            completeStatus = data.Status;
                            if (data.Status != 0)
                            {
                                errorMsg = data.Error.Message.ToManagedString();
                            }
                        }
                    });

                if (rc != 0 || completeStatus != 0)
                {
                    var code = rc != 0 ? rc : completeStatus;
                    return LoreOperationResult.Fail(
                        string.IsNullOrEmpty(errorMsg) ? $"lore_file_write failed with code {code}." : errorMsg!,
                        $"LORE_ERR_{code}");
                }

                return File.Exists(outputFilePath)
                    ? LoreOperationResult.Ok(outputFilePath)
                    : LoreOperationResult.Fail($"lore_file_write succeeded but '{outputFilePath}' was not created.", "FILE_NOT_WRITTEN");
            }, cancellationToken);
        }

        private async Task<LoreDiffResult> BuildBinaryDiffAsync(
            string repoPath,
            string normPath,
            string? sourceRevision,
            string? targetRevision,
            CancellationToken cancellationToken)
        {
            var resolvedSourceRev = sourceRevision;
            if (string.IsNullOrEmpty(resolvedSourceRev) && string.IsNullOrEmpty(targetRevision))
            {
                var status = await GetStatusAsync(repoPath, scan: false, cancellationToken).ConfigureAwait(false);
                if (status.Success && !string.IsNullOrEmpty(status.Revision))
                {
                    resolvedSourceRev = status.Revision;
                }
            }

            var isImage = LorePathUtils.IsImageExtension(normPath);
            long? sourceSize = null;
            byte[]? sourceBytes = null;
            long? targetSize = null;
            byte[]? targetBytes = null;

            // Source ("Before") exported from Lore history via native lore_file_write
            if (!string.IsNullOrEmpty(resolvedSourceRev))
            {
                var tempSrc = Path.Combine(Path.GetTempPath(), $"lore_prev_src_{Guid.NewGuid():N}{Path.GetExtension(normPath)}");
                try
                {
                    var exported = await ExportFileAtRevisionAsync(repoPath, normPath, resolvedSourceRev, tempSrc, cancellationToken).ConfigureAwait(false);
                    if (exported.Success && File.Exists(tempSrc))
                    {
                        sourceSize = new FileInfo(tempSrc).Length;
                        if (isImage && sourceSize.Value > 0 && sourceSize.Value <= MaxInlinePreviewBytes)
                        {
                            sourceBytes = File.ReadAllBytes(tempSrc);
                        }
                    }
                }
                catch
                {
                    // File may not have existed at sourceRevision (newly added asset).
                }
                finally
                {
                    try { if (File.Exists(tempSrc)) File.Delete(tempSrc); } catch { }
                }
            }

            // Target ("After") exported from targetRevision or read directly from the working tree
            if (!string.IsNullOrEmpty(targetRevision))
            {
                var tempDst = Path.Combine(Path.GetTempPath(), $"lore_prev_dst_{Guid.NewGuid():N}{Path.GetExtension(normPath)}");
                try
                {
                    var exported = await ExportFileAtRevisionAsync(repoPath, normPath, targetRevision, tempDst, cancellationToken).ConfigureAwait(false);
                    if (exported.Success && File.Exists(tempDst))
                    {
                        targetSize = new FileInfo(tempDst).Length;
                        if (isImage && targetSize.Value > 0 && targetSize.Value <= MaxInlinePreviewBytes)
                        {
                            targetBytes = File.ReadAllBytes(tempDst);
                        }
                    }
                }
                catch
                {
                    // File may have been deleted in targetRevision.
                }
                finally
                {
                    try { if (File.Exists(tempDst)) File.Delete(tempDst); } catch { }
                }
            }
            else
            {
                try
                {
                    var full = Path.Combine(repoPath, normPath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(full))
                    {
                        targetSize = new FileInfo(full).Length;
                        if (isImage && targetSize.Value > 0 && targetSize.Value <= MaxInlinePreviewBytes)
                        {
                            targetBytes = File.ReadAllBytes(full);
                        }
                    }
                }
                catch
                {
                    // Ignore IO errors when reading optional preview.
                }
            }

            return new LoreDiffResult
            {
                Success = true,
                Path = normPath,
                SourceRevision = resolvedSourceRev,
                TargetRevision = targetRevision,
                IsBinary = true,
                SourceSizeBytes = sourceSize,
                TargetSizeBytes = targetSize,
                SourcePreviewBytes = sourceBytes,
                TargetPreviewBytes = targetBytes
            };
        }

        private sealed class NativeCallScope : IDisposable
        {
            private readonly List<IntPtr> _allocations = new List<IntPtr>();

            public LoreString AllocString(string value)
            {
                if (string.IsNullOrEmpty(value))
                {
                    return default;
                }

                var bytes = Encoding.UTF8.GetBytes(value);
                var ptr = Marshal.AllocHGlobal(bytes.Length + 1);
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                Marshal.WriteByte(ptr, bytes.Length, 0);
                _allocations.Add(ptr);

                return new LoreString
                {
                    Ptr = ptr,
                    Length = (UIntPtr)bytes.Length
                };
            }

            public LoreStringArray AllocStringArray(IReadOnlyList<string> values)
            {
                if (values.Count == 0)
                {
                    return default;
                }

                var itemSize = Marshal.SizeOf<LoreString>();
                var arrayPtr = Marshal.AllocHGlobal(itemSize * values.Count);
                _allocations.Add(arrayPtr);

                for (var i = 0; i < values.Count; i++)
                {
                    var str = AllocString(values[i]);
                    Marshal.StructureToPtr(str, IntPtr.Add(arrayPtr, i * itemSize), false);
                }

                return new LoreStringArray
                {
                    Ptr = arrayPtr,
                    Count = (UIntPtr)values.Count
                };
            }

            public void Dispose()
            {
                for (var i = _allocations.Count - 1; i >= 0; i--)
                {
                    Marshal.FreeHGlobal(_allocations[i]);
                }
                _allocations.Clear();
            }
        }
    }
}
