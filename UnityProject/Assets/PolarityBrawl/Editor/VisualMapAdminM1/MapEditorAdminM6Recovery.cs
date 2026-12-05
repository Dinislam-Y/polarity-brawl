using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable]
    public sealed class WorkshopM6RecoveryRecord
    {
        public int schemaVersion = 1;
        public string draftIdentity;
        public string sourcePath;
        public string destinationPath;
        public string createdUtc;
    }

    public interface IWorkshopM6RecoveryIndex
    {
        bool TryLoad(string draftIdentity, out WorkshopM6RecoveryRecord record);
        void Save(WorkshopM6RecoveryRecord record);
    }

    public sealed class WorkshopM6FileRecoveryIndex : IWorkshopM6RecoveryIndex
    {
        readonly string root;

        public WorkshopM6FileRecoveryIndex(string rootOverride = null)
        {
            root = Path.GetFullPath(rootOverride ??
                Path.Combine(WorkshopPaths.DraftRoot, "m6a", "recovery-index"));
        }

        string RecordPath(string draftIdentity)
        {
            if (string.IsNullOrEmpty(draftIdentity) || draftIdentity.Length != 64 ||
                draftIdentity.Any(c => !Uri.IsHexDigit(c)))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidIdentifier,
                    "Recovery draft identity must be a 64-character SHA-256 value.");
            string directory = Path.GetFullPath(root);
            string path = Path.GetFullPath(Path.Combine(directory,
                draftIdentity.ToLowerInvariant() + ".json"));
            string prefix = directory.TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidPath,
                    "Recovery index path escapes its storage root.");
            return path;
        }

        public bool TryLoad(string draftIdentity, out WorkshopM6RecoveryRecord record)
        {
            string path = RecordPath(draftIdentity);
            record = null;
            if (!File.Exists(path)) return false;
            try
            {
                record = JsonUtility.FromJson<WorkshopM6RecoveryRecord>(File.ReadAllText(path));
                if (record == null || record.schemaVersion != 1 ||
                    !string.Equals(record.draftIdentity, draftIdentity,
                        StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrEmpty(record.sourcePath) ||
                    string.IsNullOrEmpty(record.destinationPath))
                    throw new InvalidDataException("Recovery index identity/schema mismatch.");
                WorkshopPaths.RequireAssetPath(record.sourcePath, ".unity");
                WorkshopPaths.RequireAssetPath(record.destinationPath, ".unity");
                return true;
            }
            catch (WorkshopM6Exception) { throw; }
            catch (Exception e)
            {
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Unreadable recovery index for draft " + draftIdentity + ": " + e.Message);
            }
        }

        public void Save(WorkshopM6RecoveryRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            WorkshopPaths.RequireAssetPath(record.sourcePath, ".unity");
            WorkshopPaths.RequireAssetPath(record.destinationPath, ".unity");
            Directory.CreateDirectory(root);
            WorkshopPaths.AtomicText(RecordPath(record.draftIdentity), JsonUtility.ToJson(record));
        }
    }

    /// <summary>
    /// Explicit service commands. Every persisted command has a validated identity and
    /// every authoring mutation uses the existing Visual Admin writer for the exact source.
    /// </summary>
    public static class MapEditorAdminM6Recovery
    {
        public static WorkshopM6Result Dispatch(
            WorkshopM6ServiceRequest request,
            IWorkshopM6Receipts receipts = null,
            IWorkshopM6Lease lease = null,
            IWorkshopM6Clock clock = null,
            IWorkshopM6RecoveryIndex recoveryIndex = null)
        {
            receipts ??= new WorkshopM6FileReceipts();
            lease ??= new WorkshopM6WriteLease();
            clock ??= new WorkshopM6UtcClock();
            recoveryIndex ??= new WorkshopM6FileRecoveryIndex(
                receipts is WorkshopM6FileReceipts files
                    ? Path.Combine(files.Root, "recovery-index") : null);
            if (request == null)
                return Failure("", WorkshopM6ErrorCode.InvalidRequest, "Empty service request.");
            if (!MapEditorAdminM6Validation.IsValidOperationId(request.operationId))
                return Failure(request.operationId, WorkshopM6ErrorCode.InvalidIdentifier,
                    "Invalid service operationId.");
            if (!Enum.IsDefined(typeof(WorkshopM6ServiceCommand), request.command) ||
                request.command == WorkshopM6ServiceCommand.None)
                return Failure(request.operationId, WorkshopM6ErrorCode.InvalidRequest,
                    "Unknown service command.");

            string fingerprint = ServiceFingerprint(request);
            WorkshopM6Receipt receipt;
            try { receipt = receipts.Load(request.operationId); }
            catch (WorkshopM6Exception e)
            {
                return Failure(request.operationId, e.Code, e.Message);
            }
            MapEditorAdminM6ResumeGuard.ReplayAdmission replayAdmission = null;
            if (receipt != null)
            {
                if (receipt.receiptKind != WorkshopM6ReceiptKind.ServiceCommand)
                    return Failure(request.operationId, WorkshopM6ErrorCode.OperationConflict,
                        "operationId belongs to a save transaction, not a service command.",
                        WorkshopM6Status.Conflicted, WorkshopM6Phase.Conflicted);
                if (!string.Equals(receipt.requestFingerprint, fingerprint, StringComparison.Ordinal))
                    return Failure(request.operationId, WorkshopM6ErrorCode.OperationConflict,
                        "operationId is already bound to a different service command.",
                        WorkshopM6Status.Conflicted, WorkshopM6Phase.Conflicted);
                if (receipt.terminal) return MapEditorAdminM6Transaction.ToResult(receipt);
                if (receipt.phase != WorkshopM6Phase.Created)
                    return Failure(request.operationId, WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Non-terminal service receipt has an unsupported phase: " + receipt.phase);
                // Replay choke point for the destructive commands: the registered M6B
                // guard must approve before any attempt increment, writer lease,
                // receipt write, or command effect. ResumePending, Resume(operationId)
                // and duplicate Dispatch all reach this branch. An approved replay
                // holds a ReplayAdmission until its outcome is persisted, so
                // Unregister/refresh cannot revoke the approving registration
                // between the admission boundary and the effects.
                if (request.command is WorkshopM6ServiceCommand.ReloadSource or
                        WorkshopM6ServiceCommand.DiscardDraft &&
                    MapEditorAdminM6ResumeGuard.ApproveReplay(receipt, request,
                        receipts, out replayAdmission) is WorkshopM6Result denied)
                    return denied;
                receipt.attempts++;
            }
            else
            {
                receipt = new WorkshopM6Receipt
                {
                    operationId = request.operationId,
                    receiptKind = WorkshopM6ReceiptKind.ServiceCommand,
                    phase = WorkshopM6Phase.Created,
                    status = WorkshopM6Status.Pending,
                    requestFingerprint = fingerprint,
                    requestJson = JsonUtility.ToJson(request),
                    writerOwner = MapEditorAdminM1Controller.WriterOwner,
                    createdUtc = clock.UtcNow(),
                    updatedUtc = clock.UtcNow(),
                    attempts = 1
                };
                receipts.Save(receipt);
            }

            bool acquired = false;
            try
            {
                try
                {
                    switch (request.command)
                    {
                        case WorkshopM6ServiceCommand.ResetTest:
                            ResetTest();
                            break;
                        case WorkshopM6ServiceCommand.ReloadSource:
                            ReloadSource(request, receipt, lease, ref acquired);
                            break;
                        case WorkshopM6ServiceCommand.DiscardDraft:
                            DiscardDraft(request, receipt, lease, ref acquired);
                            break;
                        case WorkshopM6ServiceCommand.Recover:
                            Recover(request, receipt, lease, recoveryIndex, clock, ref acquired);
                            break;
                        default:
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                                "Unknown service command.");
                    }
                    receipt.phase = WorkshopM6Phase.Completed;
                    receipt.status = WorkshopM6Status.Completed;
                    receipt.errorCode = WorkshopM6ErrorCode.None;
                    receipt.terminal = true;
                    receipt.reconciled = true;
                    receipt.message = ServiceMessage(request.command);
                }
                catch (WorkshopM6Exception e)
                {
                    bool conflict = e.Code is WorkshopM6ErrorCode.SourceConflict
                        or WorkshopM6ErrorCode.WriterLeaseLost
                        or WorkshopM6ErrorCode.OperationConflict;
                    receipt.phase = conflict ? WorkshopM6Phase.Conflicted : WorkshopM6Phase.Failed;
                    receipt.status = conflict ? WorkshopM6Status.Conflicted : WorkshopM6Status.Failed;
                    receipt.errorCode = e.Code;
                    receipt.verdict = e.Verdict;
                    receipt.message = e.Message;
                    receipt.terminal = true;
                }
                catch (Exception e)
                {
                    receipt.phase = WorkshopM6Phase.Failed;
                    receipt.status = WorkshopM6Status.Failed;
                    receipt.errorCode = WorkshopM6ErrorCode.InternalError;
                    receipt.message = e.Message;
                    receipt.terminal = true;
                }

                if (acquired)
                {
                    try { lease.Release(MapEditorAdminM1Controller.WriterOwner); }
                    catch (Exception e)
                    {
                        receipt.phase = WorkshopM6Phase.Failed;
                        receipt.status = WorkshopM6Status.Failed;
                        receipt.errorCode = WorkshopM6ErrorCode.WriterLeaseLost;
                        receipt.message = "Service command completed but writer lease release failed: " + e.Message;
                        receipt.terminal = true;
                    }
                }
                receipt.updatedUtc = clock.UtcNow();
                try { receipts.Save(receipt); }
                catch (Exception e)
                {
                    return Failure(receipt.operationId, WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Service outcome could not be persisted: " + e.Message);
                }
                return MapEditorAdminM6Transaction.ToResult(receipt);
            }
            finally
            {
                // An admitted replay keeps its approving registration alive until
                // the command outcome is persisted (or the dispatch faults out).
                replayAdmission?.Dispose();
            }
        }

        public static WorkshopM6Result Resume(
            string operationId,
            IWorkshopM6Receipts receipts = null,
            IWorkshopM6Lease lease = null,
            IWorkshopM6Clock clock = null,
            IWorkshopM6RecoveryIndex recoveryIndex = null)
        {
            receipts ??= new WorkshopM6FileReceipts();
            if (!MapEditorAdminM6Validation.IsValidOperationId(operationId))
                return Failure(operationId, WorkshopM6ErrorCode.InvalidIdentifier,
                    "Invalid service operationId.");
            WorkshopM6Receipt receipt;
            try { receipt = receipts.Load(operationId); }
            catch (WorkshopM6Exception e) { return Failure(operationId, e.Code, e.Message); }
            if (receipt == null)
                return Failure(operationId, WorkshopM6ErrorCode.InvalidRequest,
                    "No service receipt for operation " + operationId + ".");
            if (receipt.receiptKind != WorkshopM6ReceiptKind.ServiceCommand)
                return Failure(operationId, WorkshopM6ErrorCode.OperationConflict,
                    "operationId belongs to a save transaction, not a service command.",
                    WorkshopM6Status.Conflicted, WorkshopM6Phase.Conflicted);
            if (receipt.terminal) return MapEditorAdminM6Transaction.ToResult(receipt);
            WorkshopM6ServiceRequest request;
            try { request = JsonUtility.FromJson<WorkshopM6ServiceRequest>(receipt.requestJson); }
            catch (Exception e)
            {
                return FailPendingReceipt(receipts, receipt,
                    "Unreadable service request payload: " + e.Message);
            }
            if (request == null ||
                !string.Equals(ServiceFingerprint(request), receipt.requestFingerprint,
                    StringComparison.Ordinal))
                return FailPendingReceipt(receipts, receipt,
                    "Service receipt request payload failed its fingerprint check.");
            // ServiceFingerprint excludes operationId by design, so an embedded
            // request naming a different operationId still passes the check
            // above — but dispatching it would create or replay that foreign
            // operation outside the approval bound to this receipt. Route only
            // the exact durable identity; anything else fails closed here.
            if (!string.Equals(request.operationId, receipt.operationId,
                    StringComparison.Ordinal))
                return FailPendingReceipt(receipts, receipt,
                    "Service receipt request payload operationId does not match " +
                    "the receipt identity.");
            return Dispatch(request, receipts, lease, clock, recoveryIndex);
        }

        public static List<WorkshopM6Result> ResumePending(
            IWorkshopM6Receipts receipts = null,
            IWorkshopM6Lease lease = null,
            IWorkshopM6Clock clock = null,
            IWorkshopM6RecoveryIndex recoveryIndex = null)
        {
            receipts ??= new WorkshopM6FileReceipts();
            var results = new List<WorkshopM6Result>();
            foreach (var receipt in receipts.Pending().Where(r => r != null && !r.terminal &&
                         r.receiptKind == WorkshopM6ReceiptKind.ServiceCommand))
            {
                WorkshopM6ServiceRequest request;
                try { request = JsonUtility.FromJson<WorkshopM6ServiceRequest>(receipt.requestJson); }
                catch (Exception e)
                {
                    results.Add(FailPendingReceipt(receipts, receipt,
                        "Unreadable service request payload: " + e.Message));
                    continue;
                }
                if (request == null ||
                    !string.Equals(ServiceFingerprint(request), receipt.requestFingerprint,
                        StringComparison.Ordinal))
                {
                    results.Add(FailPendingReceipt(receipts, receipt,
                        "Service receipt request payload failed its fingerprint check."));
                    continue;
                }
                // Same identity rule as Resume: the embedded payload must name
                // this exact receipt, never a different operationId.
                if (!string.Equals(request.operationId, receipt.operationId,
                        StringComparison.Ordinal))
                {
                    results.Add(FailPendingReceipt(receipts, receipt,
                        "Service receipt request payload operationId does not " +
                        "match the receipt identity."));
                    continue;
                }
                results.Add(Dispatch(request, receipts, lease, clock, recoveryIndex));
            }
            return results;
        }

        internal static WorkshopM6Result FailPendingReceipt(IWorkshopM6Receipts receipts,
            WorkshopM6Receipt receipt, string message)
        {
            // Preserve corrupt durable evidence byte-for-byte. Returning a typed failure
            // must not replace the original receipt that explains what actually broke.
            return new WorkshopM6Result
            {
                operationId = receipt?.operationId ?? "",
                receiptKind = WorkshopM6ReceiptKind.ServiceCommand,
                phase = WorkshopM6Phase.Failed,
                status = WorkshopM6Status.Failed,
                errorCode = WorkshopM6ErrorCode.ReceiptCorrupt,
                message = message,
                createdUtc = receipt?.createdUtc,
                updatedUtc = receipt?.updatedUtc
            };
        }

        static void ResetTest()
        {
            if (EditorApplication.isPlaying)
            {
                WorkshopTrials.ResetVisualAdminSession();
                return;
            }
            if (WorkshopTrials.Running) WorkshopTrials.Cancel();
            WorkshopAnimation.StopPreview();
            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
                foreach (var pose in WorkshopWorld.InScene<WorkshopPoseAnimation>(scene))
                    pose.RestoreBaseline();
            WorkshopTrials.VisualReplayPrepared = null;
        }

        static void ReloadSource(WorkshopM6ServiceRequest request, WorkshopM6Receipt receipt,
            IWorkshopM6Lease lease, ref bool acquired)
        {
            RequireEditMode("Reload Source");
            string path = ResolveScenePath(request.scenePath);
            acquired = RequireLease(lease, path);
            // ReloadSource is the explicit destructive command for this source.
            // Other dirty loaded scenes remain protected from displacement.
            EnsureNoDirtyLoadedScenes(path);
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            WorkshopDocument.AcceptSavedSource(path);
            WorkshopJournal.Clear();
            ClearStaleProjections();
            receipt.sourcePath = path;
            receipt.savedHashAfter = WorkshopPaths.FileHash(path);
        }

        static void DiscardDraft(WorkshopM6ServiceRequest request, WorkshopM6Receipt receipt,
            IWorkshopM6Lease lease, ref bool acquired)
        {
            RequireEditMode("Discard Draft");
            if (!request.confirmRecoveryPurge)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                    "DiscardDraft requires confirmRecoveryPurge=true.");
            string path = ResolveScenePath(request.scenePath);
            acquired = RequireLease(lease, path);
            EnsureNoDirtyLoadedScenes(path);
            WorkshopAnimation.ClearDraft();
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            WorkshopJournal.Clear();
            WorkshopDocument.AcceptSavedSource(path);
            if (File.Exists(WorkshopDocument.DraftPath)) File.Delete(WorkshopDocument.DraftPath);
            ClearStaleProjections();
            receipt.sourcePath = path;
            receipt.savedHashAfter = WorkshopPaths.FileHash(path);
        }

        static void Recover(WorkshopM6ServiceRequest request, WorkshopM6Receipt receipt,
            IWorkshopM6Lease lease, IWorkshopM6RecoveryIndex recoveryIndex,
            IWorkshopM6Clock clock, ref bool acquired)
        {
            RequireEditMode("Recovery");
            if (!File.Exists(WorkshopDocument.DraftPath))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "No complete recovery draft exists.");
            WorkshopDraft draft;
            try { draft = WorkshopDocument.ReadDraft(); }
            catch (Exception e)
            {
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Unreadable recovery draft: " + e.Message);
            }
            string sourcePath = ResolveScenePath(draft.sourcePath);
            acquired = RequireLease(lease, sourcePath);
            EnsureNoDirtyLoadedScenes();
            string draftIdentity = WorkshopPaths.FileHash(WorkshopDocument.DraftPath);
            string destination;
            if (recoveryIndex.TryLoad(draftIdentity, out var record))
            {
                if (!string.Equals(record.sourcePath, draft.sourcePath, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Recovery index source does not match the draft.");
                destination = record.destinationPath;
            }
            else
            {
                destination = RecoveryDestination(draft, request.recoveredName);
                if (File.Exists(destination))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                        "Recovered destination already exists without a matching recovery record: " +
                        destination, WorkshopM6ScopeVerdict.RejectedSourceConflict);
                recoveryIndex.Save(new WorkshopM6RecoveryRecord
                {
                    draftIdentity = draftIdentity,
                    sourcePath = draft.sourcePath,
                    destinationPath = destination,
                    createdUtc = clock.UtcNow()
                });
            }
            if (File.Exists(destination))
            {
                if (!string.Equals(WorkshopPaths.FileHash(destination), draft.sceneHash,
                        StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                        "Recovered copy changed outside M6A; recovery will not overwrite it: " +
                        destination, WorkshopM6ScopeVerdict.RejectedSourceConflict);
                OpenExistingRecovery(draft, destination);
            }
            else
                WorkshopDocument.RestoreDraft(draft, destination);
            receipt.sourcePath = draft.sourcePath;
            receipt.sourceHashBefore = draft.sourceHash;
            receipt.sourceHashAfter = WorkshopPaths.FileHash(draft.sourcePath);
            receipt.savedHashAfter = WorkshopPaths.FileHash(destination);
            receipt.recoveredPath = destination;
            receipt.undoRestored = false;
        }

        static void OpenExistingRecovery(WorkshopDraft draft, string destination)
        {
            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceUpdate);
            var scene = EditorSceneManager.OpenScene(destination, OpenSceneMode.Single);
            WorkshopDocument.Attach(scene);
            WorkshopJournal.Clear();
            WorkshopJournal.Changes.AddRange(draft.changes ?? new List<WorkshopFieldChange>());
            WorkshopJournal.Operations.AddRange(draft.journal ?? new List<string>());
            foreach (var change in WorkshopJournal.Changes)
                change.sourcePath = destination;
            WorkshopCommand.Run("Восстановить явные правки", () =>
            {
                foreach (var change in WorkshopJournal.Changes.Where(c => c.fromPlay))
                    WorkshopJournal.Apply(change, true);
                foreach (var change in WorkshopJournal.Changes) change.fromPlay = false;
                WorkshopCommand.RefreshCaches();
            });
            WorkshopAnimation.ImportDraft(draft.animationState);
            WorkshopJournal.Note("Повторно открыта та же восстановленная копия; исходник не перезаписан.");
        }

        static bool RequireLease(IWorkshopM6Lease lease, string sourcePath)
        {
            string owner = MapEditorAdminM1Controller.WriterOwner;
            if (string.Equals(lease.ActiveOwner, owner, StringComparison.Ordinal))
            {
                if (!string.Equals(lease.ActiveScenePath, sourcePath, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                        "Visual Admin writer is bound to another source: " + lease.ActiveScenePath,
                        WorkshopM6ScopeVerdict.RejectedLeaseLost);
                return false;
            }
            if (!string.IsNullOrEmpty(lease.ActiveOwner))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                    "Writer lease is held by " + lease.ActiveOwner,
                    WorkshopM6ScopeVerdict.RejectedLeaseLost);
            if (!lease.Claim(owner, sourcePath, out string reason))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                    reason ?? "Writer lease unavailable.",
                    WorkshopM6ScopeVerdict.RejectedLeaseLost);
            lease.RequireOwned(owner, sourcePath);
            return true;
        }

        static string ResolveScenePath(string requested)
        {
            string path = string.IsNullOrWhiteSpace(requested)
                ? SceneManager.GetActiveScene().path
                : requested.Trim().Replace('\\', '/');
            if (string.IsNullOrEmpty(path) ||
                !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".unity", StringComparison.Ordinal) || !File.Exists(path))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidPath,
                    "A saved Assets/*.unity source scene is required.",
                    WorkshopM6ScopeVerdict.RejectedUnsupportedSource);
            WorkshopPaths.RequireAssetPath(path, ".unity");
            return path;
        }

        static string RecoveryDestination(WorkshopDraft draft, string requestedName)
        {
            if (draft == null || string.IsNullOrEmpty(draft.sceneHash) ||
                draft.sceneHash.Length < 12)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Recovery draft has no valid scene identity.");
            string name = string.IsNullOrWhiteSpace(requestedName)
                ? "Recovered_" + Path.GetFileNameWithoutExtension(draft.sourcePath) + "_" +
                  draft.sceneHash.Substring(0, 12)
                : requestedName.Trim();
            if (name.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - ".unity".Length);
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 ||
                name == "." || name == ".." || name.Contains("..") ||
                !string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal) ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidPath,
                    "Recovered map name contains an unsafe path fragment.");
            string directory = Path.GetDirectoryName(draft.sourcePath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(directory)) directory = "Assets";
            string destination = directory + "/" + name + ".unity";
            WorkshopPaths.RequireAssetPath(destination, ".unity");
            return destination;
        }
        static void RequireEditMode(string command)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                    command + " requires Edit Mode.",
                    WorkshopM6ScopeVerdict.RejectedSimulationState);
        }

        static void EnsureNoDirtyLoadedScenes(string allowSourcePath = null)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded || !scene.isDirty) continue;
                if (!string.IsNullOrEmpty(allowSourcePath) &&
                    string.Equals(scene.path, allowSourcePath, StringComparison.Ordinal)) continue;
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                    "A loaded scene has unsaved changes: " +
                    (string.IsNullOrEmpty(scene.path) ? scene.name : scene.path),
                    WorkshopM6ScopeVerdict.RejectedSimulationState);
            }
        }

        internal static string ServiceFingerprint(WorkshopM6ServiceRequest request)
        {
            var copy = JsonUtility.FromJson<WorkshopM6ServiceRequest>(JsonUtility.ToJson(request));
            copy.operationId = "";
            return WorkshopPaths.Hash(JsonUtility.ToJson(copy));
        }
        static WorkshopM6Result Failure(string operationId, WorkshopM6ErrorCode code,
            string message, WorkshopM6Status status = WorkshopM6Status.Failed,
            WorkshopM6Phase phase = WorkshopM6Phase.Failed) => new()
        {
            operationId = operationId ?? "",
            phase = phase,
            status = status,
            errorCode = code,
            message = message
        };

        static string ServiceMessage(WorkshopM6ServiceCommand command) => command switch
        {
            WorkshopM6ServiceCommand.ResetTest =>
                "Test state reset; authored draft/source preserved.",
            WorkshopM6ServiceCommand.ReloadSource =>
                "Saved source reloaded; recovery draft preserved.",
            WorkshopM6ServiceCommand.DiscardDraft =>
                "Unsaved authoring state and recovery draft discarded.",
            WorkshopM6ServiceCommand.Recover =>
                "Separate recovered map copy created or reused.",
            _ => "Completed."
        };

        static void ClearStaleProjections()
        {
            MapEditorAdminM1State.ClearPending();
            MapEditorAdminM3State.ClearPending();
            MapEditorAdminM3State.ClearDraft();
            MapEditorAdminM4State.ClearPending();
            MapEditorAdminM4State.ClearDraft();
            MapEditorAdminM4State.ClearAction();
            MapEditorAdminM5State.ClearPending();
        }
    }

    /// <summary>
    /// Exclusive, owner-token-scoped, fail-closed approval gate for replaying
    /// nonterminal ReloadSource/DiscardDraft service receipts. M6B registers one
    /// callback after every domain reload; without a registered approval the replay
    /// is denied before any attempt increment, writer lease, receipt write, or
    /// command effect. The class also owns the shared read-only complete receipt
    /// inventory/classifier that M6B calls before a first dispatch.
    /// </summary>
    public static class MapEditorAdminM6ResumeGuard
    {
        /// <summary>
        /// One immutable registration generation. Any Unregister or re-Register
        /// swaps the record, so a replay can prove the approval it received still
        /// belongs to the current owner registration before effects are allowed.
        /// </summary>
        sealed class Registration
        {
            internal readonly object token;
            internal readonly WorkshopM6ResumeGuardCallback callback;
            internal Registration(object token, WorkshopM6ResumeGuardCallback callback)
            {
                this.token = token;
                this.callback = callback;
            }
        }

        /// <summary>
        /// Proof that an admitted replay still owns its approving registration.
        /// Held from the guarded admission boundary until the replay's command
        /// effects and outcome write are done. While any admission is held,
        /// Unregister and owner refresh refuse to supersede the registration —
        /// the approval can no longer be revoked between the boundary and the
        /// effects it authorized. Callbacks never run under Sync; the admission
        /// exists precisely so the effects do not have to.
        /// </summary>
        internal sealed class ReplayAdmission : IDisposable
        {
            bool released;
            ReplayAdmission() { }
            // Called only by the enclosing class while holding Sync: the grant
            // and the in-flight mark are one indivisible admission step.
            internal static ReplayAdmission Grant()
            {
                inFlightReplays++;
                return new ReplayAdmission();
            }
            public void Dispose()
            {
                lock (Sync)
                {
                    if (released) return;
                    released = true;
                    inFlightReplays--;
                }
            }
        }

        static readonly object Sync = new();
        static Registration registration;
        // Replays that crossed the admission boundary and are still executing.
        // While >0 the current registration cannot be unregistered or refreshed:
        // the admission would otherwise outlive the approval it binds.
        static int inFlightReplays;

        /// <summary>
        /// Register the exclusive resume guard for this owner token. A different
        /// owner cannot replace an active registration; the same owner may refresh
        /// its own — but only while no admitted replay holds the registration,
        /// because a superseded approval can no longer be denied once the replay
        /// has crossed the guarded admission boundary. Registration lives in
        /// memory only — a domain reload clears it, so the owner must
        /// re-register; nothing auto-approves or rotates IDs.
        /// </summary>
        public static bool Register(object token, WorkshopM6ResumeGuardCallback guard)
        {
            if (token == null || guard == null) return false;
            lock (Sync)
            {
                if (registration != null &&
                    !ReferenceEquals(registration.token, token)) return false;
                if (inFlightReplays > 0) return false;
                registration = new Registration(token, guard);
                return true;
            }
        }

        /// <summary>
        /// Unregister this token's own registration; never another owner's.
        /// Fails while an admitted replay holds the registration — revoking the
        /// guard there would orphan an approval that already crossed the
        /// admission boundary, so the caller must retry once the replay settles.
        /// </summary>
        public static bool Unregister(object token)
        {
            if (token == null) return false;
            lock (Sync)
            {
                if (registration == null ||
                    !ReferenceEquals(registration.token, token)) return false;
                if (inFlightReplays > 0) return false;
                registration = null;
                return true;
            }
        }

        /// <summary>
        /// The single replay gate reached by ResumePending, Resume(operationId) and
        /// duplicate Dispatch for a nonterminal ReloadSource/DiscardDraft receipt —
        /// before attempts++, lease acquisition, receipt writes, or command effects.
        /// Returns null when the replay is approved; otherwise the in-memory result
        /// to return. On approval, admission holds a ReplayAdmission the caller must
        /// keep until the replay's effects and outcome write are done: while it is
        /// held the approving registration cannot be unregistered or refreshed.
        /// The durable receipt is never modified here.
        /// </summary>
        internal static WorkshopM6Result ApproveReplay(
            WorkshopM6Receipt receipt, WorkshopM6ServiceRequest dispatched,
            IWorkshopM6Receipts receipts, out ReplayAdmission admission)
        {
            admission = null;
            // Identify the replay from the durable stored request, never from caller
            // state. A payload that cannot be parsed or fails its fingerprint check
            // cannot be identified as an authorized replay: keep the existing
            // read-only ReceiptCorrupt result path and leave the evidence untouched.
            WorkshopM6ServiceRequest stored;
            try { stored = JsonUtility.FromJson<WorkshopM6ServiceRequest>(receipt.requestJson); }
            catch (Exception e)
            {
                return MapEditorAdminM6Recovery.FailPendingReceipt(receipts, receipt,
                    "Unreadable service request payload: " + e.Message);
            }
            if (stored == null ||
                !string.Equals(stored.operationId, receipt.operationId,
                    StringComparison.Ordinal) ||
                !string.Equals(MapEditorAdminM6Recovery.ServiceFingerprint(stored),
                    receipt.requestFingerprint, StringComparison.Ordinal) ||
                stored.command != dispatched.command)
            {
                return MapEditorAdminM6Recovery.FailPendingReceipt(receipts, receipt,
                    "Service receipt request payload failed its fingerprint check.");
            }

            Registration reg;
            lock (Sync) reg = registration;
            if (reg == null)
                return DenyReplay(receipt,
                    "No registered resume approval guard; the operation stays pending.");

            // The receipt inventory is an M6A-owned hard gate: no approval can
            // override an unreadable, corrupt, foreign, or unclassifiable store.
            // Replay mode also proves the exact durable pending receipt is among
            // the enumerated direct entries — an empty store, a store holding
            // only terminal receipts, a changed payload, or a duplicated match
            // all deny here, before the callback ever runs.
            var inventory = ScanReceiptInventory(stored, receipts, receipt);
            if (!inventory.allowed)
                return DenyReplay(receipt,
                    "Receipt inventory is not clean for replay: " + inventory.reason);

            WorkshopM6ResumeGuardDecision decision;
            try
            {
                // The callback inspects defensive snapshots only: mutating the
                // context must not change the live receipt Dispatch later
                // increments and persists, the stored request, or the inventory
                // verdict. A snapshot failure lands in the same denial path.
                decision = reg.callback(new WorkshopM6ResumeGuardContext
                {
                    receipt = JsonUtility.FromJson<WorkshopM6Receipt>(
                        JsonUtility.ToJson(receipt)),
                    request = JsonUtility.FromJson<WorkshopM6ServiceRequest>(
                        JsonUtility.ToJson(stored)),
                    inventory = new WorkshopM6ReceiptInventory
                    {
                        allowed = inventory.allowed,
                        operationId = inventory.operationId,
                        scanned = inventory.scanned,
                        terminalCompleted = inventory.terminalCompleted,
                        approvedNonterminal = inventory.approvedNonterminal,
                        blockedBy = inventory.blockedBy,
                        reason = inventory.reason,
                        entries = inventory.entries?.Select(e =>
                            JsonUtility.FromJson<WorkshopM6ReceiptSummary>(
                                JsonUtility.ToJson(e))).ToList()
                    }
                });
            }
            catch
            {
                return DenyReplay(receipt,
                    "Resume approval guard callback failed; the operation stays pending.");
            }
            if (decision == null || !decision.approved)
                return DenyReplay(receipt,
                    string.IsNullOrEmpty(decision?.message)
                        ? "Resume approval was not granted; the operation stays pending."
                        : decision.message);
            // The admission boundary is one indivisible step inside Sync: prove
            // the approving registration is still installed, re-prove the durable
            // receipt still exists and still equals the approved in-memory object
            // (deletion or drift during the callback review denies the replay),
            // then mark the replay admitted. Unregister/refresh need the same
            // lock and refuse while an admission is held, so no interleaving can
            // revoke the guard between this boundary and the replay's effects.
            lock (Sync)
            {
                if (!ReferenceEquals(registration, reg))
                    return DenyReplay(receipt,
                        "Resume approval guard was superseded during evaluation; " +
                        "the operation stays pending.");
                if (!DurableReceiptStillCurrent(receipts, receipt,
                        out string durableReason))
                    return DenyReplay(receipt, durableReason);
                admission = ReplayAdmission.Grant();
            }
            return null;
        }

        static WorkshopM6Result DenyReplay(WorkshopM6Receipt receipt, string message) => new()
        {
            operationId = receipt?.operationId ?? "",
            receiptKind = receipt?.receiptKind ?? WorkshopM6ReceiptKind.ServiceCommand,
            phase = receipt?.phase ?? WorkshopM6Phase.Created,
            status = WorkshopM6Status.Pending,
            errorCode = WorkshopM6ErrorCode.ResumeApprovalRequired,
            requestFingerprint = receipt?.requestFingerprint,
            message = message,
            createdUtc = receipt?.createdUtc,
            updatedUtc = receipt?.updatedUtc,
            writerOwner = receipt?.writerOwner
        };

        /// <summary>
        /// Re-prove the durable receipt inside the admission boundary: it must
        /// still load from the receipt store, still be the nonterminal pending
        /// service receipt, and still serialize identically to the in-memory
        /// object the approval binds — a receipt deleted or rewritten during the
        /// callback review cannot be replayed from stale memory.
        /// </summary>
        static bool DurableReceiptStillCurrent(IWorkshopM6Receipts receipts,
            WorkshopM6Receipt expected, out string reason)
        {
            reason = null;
            WorkshopM6Receipt durable;
            try { durable = receipts.Load(expected.operationId); }
            catch (Exception e)
            {
                reason = "The approved receipt cannot be re-read for replay " +
                         "admission: " + e.Message;
                return false;
            }
            if (durable == null)
            {
                reason = "The approved receipt vanished during approval review; " +
                         "the operation stays pending.";
                return false;
            }
            if (durable.terminal || durable.phase != WorkshopM6Phase.Created ||
                durable.status != WorkshopM6Status.Pending)
            {
                reason = "The approved receipt is no longer a nonterminal pending " +
                         "service receipt; the operation stays pending.";
                return false;
            }
            try
            {
                if (ReceiptsEqual(durable, expected)) return true;
            }
            catch (Exception e)
            {
                reason = "The approved receipt cannot be compared for replay " +
                         "admission: " + e.Message;
                return false;
            }
            reason = "The approved receipt changed during approval review; " +
                     "the operation stays pending.";
            return false;
        }

        /// <summary>Whole-payload equality: every persisted field must match.</summary>
        static bool ReceiptsEqual(WorkshopM6Receipt a, WorkshopM6Receipt b) =>
            string.Equals(JsonUtility.ToJson(a), JsonUtility.ToJson(b),
                StringComparison.Ordinal);

        /// <summary>
        /// Shared read-only complete receipt inventory for M6B preflight and the
        /// replay gate. Enumerates every direct entry in the receipt store's
        /// ReceiptsDir — never Pending() or caller-supplied IDs — and classifies
        /// each entry as either the exact approved nonterminal service receipt or a
        /// structurally valid terminal Completed/reconciled receipt. Any other
        /// entry blocks. Every successfully classified entry also yields a safe
        /// typed summary in inventory.entries so callers can render each
        /// receipt without parsing the store themselves. Read-only: nothing is
        /// created, written, or deleted.
        /// </summary>
        public static WorkshopM6ReceiptInventory ScanReceiptInventory(
            WorkshopM6ServiceRequest approvedRequest) =>
            ScanReceiptInventory(approvedRequest, new WorkshopM6FileReceipts());

        /// <summary>
        /// When expectedReceipt is non-null (guarded replay) the scan must also
        /// prove exactly one enumerated direct entry is the approved nonterminal
        /// service receipt whose durable payload still equals that in-memory
        /// object — absent, changed, or duplicated matches all block. When
        /// expectedReceipt is null (first-dispatch preflight) a proven-empty or
        /// all-terminal store is still allowed; a duplicated approved match still
        /// blocks because the store state is then ambiguous.
        /// </summary>
        internal static WorkshopM6ReceiptInventory ScanReceiptInventory(
            WorkshopM6ServiceRequest approvedRequest, IWorkshopM6Receipts receipts,
            WorkshopM6Receipt expectedReceipt = null)
        {
            var inventory = new WorkshopM6ReceiptInventory
            {
                operationId = approvedRequest?.operationId
            };
            if (receipts is not WorkshopM6FileReceipts files)
            {
                inventory.reason =
                    "Receipt store cannot provide a complete direct-entry inventory.";
                return inventory;
            }
            if (!TryEnumerateReceiptsDir(files.ReceiptsDir, out string[] entries,
                    out string storageReason))
            {
                inventory.reason = storageReason;
                return inventory;
            }
            foreach (var entry in entries.OrderBy(e => e, StringComparer.Ordinal))
            {
                inventory.scanned++;
                if (!ClassifyEntry(entry, approvedRequest, files, expectedReceipt,
                        out string entryReason, out bool terminalCompleted,
                        out WorkshopM6ReceiptSummary summary))
                {
                    inventory.blockedBy = Path.GetFileName(entry);
                    inventory.reason = entryReason;
                    return inventory;
                }
                inventory.entries.Add(summary);
                if (terminalCompleted) inventory.terminalCompleted++;
                // A nonterminal pass means the entry proved to be the approved
                // receipt; a second such entry is an ambiguous duplicate.
                else if (++inventory.approvedNonterminal > 1)
                {
                    inventory.blockedBy = Path.GetFileName(entry);
                    inventory.reason = "The approved nonterminal receipt is " +
                                       "duplicated in the receipts store.";
                    return inventory;
                }
            }
            if (expectedReceipt != null && inventory.approvedNonterminal == 0)
            {
                inventory.reason = "The approved nonterminal receipt is absent " +
                                   "from the receipts store inventory.";
                return inventory;
            }
            inventory.allowed = true;
            return inventory;
        }

        /// <summary>
        /// Enumerate the receipts directory without creating anything. Every
        /// existing path component from the filesystem root down to ReceiptsDir —
        /// or to the nearest existing ancestor — must be an accessible ordinary
        /// directory, never a reparse/link or a non-directory entry. A missing
        /// directory counts as empty only when absence is proven through the
        /// nearest existing ancestor: readable, enumerable, and not containing
        /// the first missing segment. Ambiguity fails closed.
        /// </summary>
        static bool TryEnumerateReceiptsDir(string receiptsDir, out string[] entries,
            out string reason)
        {
            entries = null;
            reason = null;
            string dir;
            try { dir = Path.GetFullPath(receiptsDir); }
            catch (Exception e)
            {
                reason = "Invalid receipts directory path: " + e.Message;
                return false;
            }
            if (!ValidateReceiptsPathComponents(dir, out string ancestor,
                    out List<string> missing, out reason))
                return false;
            if (missing.Count > 0)
                return ProveAbsentReceiptsDir(dir, ancestor, missing,
                    out entries, out reason);
            try
            {
                entries = Directory.GetFileSystemEntries(dir);
                return true;
            }
            catch (Exception e)
            {
                reason = "Receipts directory cannot be enumerated: " + e.Message;
                return false;
            }
        }

        /// <summary>
        /// Walk every component of the absolute receipts path from the filesystem
        /// root downward. Each existing component must be an accessible ordinary
        /// directory — a reparse/link or a plain file anywhere on the path blocks,
        /// because the scan could otherwise run against a different location than
        /// the real receipt store. The first absent component ends the existence
        /// claim: the walk returns the nearest existing ancestor and the missing
        /// segment names top-down for the absence proof. Nothing is created,
        /// written, or deleted.
        /// </summary>
        static bool ValidateReceiptsPathComponents(string dir,
            out string nearestAncestor, out List<string> missing, out string reason)
        {
            nearestAncestor = null;
            missing = new List<string>();
            reason = null;
            var chain = new List<string>();
            try
            {
                for (string p = dir; !string.IsNullOrEmpty(p);)
                {
                    chain.Add(p);
                    string parent = Path.GetDirectoryName(p);
                    if (string.IsNullOrEmpty(parent) ||
                        string.Equals(parent, p, StringComparison.Ordinal))
                        break;
                    p = parent;
                }
            }
            catch (Exception e)
            {
                reason = "Receipts path cannot be decomposed: " + e.Message;
                return false;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                string component = chain[i];
                if (!Directory.Exists(component))
                {
                    if (File.Exists(component))
                    {
                        reason = "A non-directory component blocks the receipts " +
                                 "path: " + component;
                        return false;
                    }
                    string name = Path.GetFileName(component);
                    if (string.IsNullOrEmpty(name))
                    {
                        reason = "No existing ancestor proves the receipts path " +
                                 "absent.";
                        return false;
                    }
                    missing.Add(name);
                    continue;
                }
                if (missing.Count > 0)
                {
                    reason = "Inconsistent observation: a receipts path component " +
                             "exists below a missing segment.";
                    return false;
                }
                FileAttributes attributes;
                try { attributes = File.GetAttributes(component); }
                catch (Exception e)
                {
                    reason = "A receipts path component cannot be inspected: " +
                             component + ": " + e.Message;
                    return false;
                }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    reason = "A receipts path component is a reparse point: " +
                             component;
                    return false;
                }
                if ((attributes & FileAttributes.Directory) == 0)
                {
                    reason = "A non-directory component blocks the receipts " +
                             "path: " + component;
                    return false;
                }
                nearestAncestor = component;
            }
            return true;
        }

        static bool ProveAbsentReceiptsDir(string dir, string ancestor,
            List<string> missing, out string[] entries, out string reason)
        {
            entries = null;
            reason = null;
            if (string.IsNullOrEmpty(ancestor) || missing.Count == 0)
            {
                reason = "No existing ancestor proves the receipts path absent.";
                return false;
            }
            try
            {
                // The ancestor must be a readable, enumerable directory.
                var ancestorEntries = Directory.GetFileSystemEntries(ancestor);
                // missing[0] is the segment directly under the ancestor; its
                // absence there transitively proves every deeper missing
                // segment absent.
                string topMissing = missing[0];
                if (ancestorEntries.Any(e => string.Equals(Path.GetFileName(e),
                        topMissing, StringComparison.OrdinalIgnoreCase)))
                {
                    reason = "Inconsistent observation: a missing receipts segment " +
                             "appeared in its parent.";
                    return false;
                }
                if (Directory.Exists(dir))
                {
                    reason = "Inconsistent observation: the receipts directory " +
                             "appeared during the absence proof.";
                    return false;
                }
            }
            catch (Exception e)
            {
                reason = "Receipts directory absence cannot be proven: " + e.Message;
                return false;
            }
            entries = Array.Empty<string>();
            return true;
        }

        /// <summary>
        /// Classify one direct receipts entry: only an ordinary
        /// <operationId>.json file whose store-loaded receipt passes canonical
        /// identity/fingerprint and typed consistency may pass. When expected is
        /// non-null (guarded replay) an entry classified as the approved
        /// nonterminal receipt must also serialize identically to it — the
        /// enumerated durable payload is what the approval binds, not the
        /// caller's in-memory copy. Returns false for unexpected, corrupt,
        /// foreign, unknown, or unclassifiable entries. On success summary is a
        /// safe typed view of the entry; on failure it is null.
        /// </summary>
        static bool ClassifyEntry(string entry, WorkshopM6ServiceRequest approved,
            WorkshopM6FileReceipts files, WorkshopM6Receipt expected,
            out string reason, out bool terminalCompleted,
            out WorkshopM6ReceiptSummary summary)
        {
            reason = null;
            terminalCompleted = false;
            summary = null;
            string name = Path.GetFileName(entry);
            try
            {
                if (Directory.Exists(entry))
                {
                    reason = "Unexpected directory inside the receipts store: " + name;
                    return false;
                }
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                {
                    reason = "Reparse/link entry inside the receipts store: " + name;
                    return false;
                }
                if (!name.EndsWith(".json", StringComparison.Ordinal))
                {
                    reason = "Unexpected non-receipt entry: " + name;
                    return false;
                }
                string operationId = Path.GetFileNameWithoutExtension(name);
                if (!MapEditorAdminM6Validation.IsValidOperationId(operationId))
                {
                    reason = "Receipt file name is not a valid operationId: " + name;
                    return false;
                }
                WorkshopM6Receipt receipt;
                try { receipt = files.Load(operationId); }
                catch (WorkshopM6Exception e)
                {
                    reason = "Unreadable or corrupt receipt " + operationId + ": " +
                             e.Message;
                    return false;
                }
                if (receipt == null)
                {
                    reason = "Receipt vanished during classification: " + name;
                    return false;
                }
                if (!ClassifyReceipt(receipt, approved, out reason,
                        out terminalCompleted, out summary))
                    return false;
                if (!terminalCompleted && expected != null &&
                    !ReceiptsEqual(receipt, expected))
                {
                    reason = "The approved receipt changed on disk after it " +
                             "was loaded: " + name;
                    return false;
                }
                return true;
            }
            catch (Exception)
            {
                reason = "Receipt entry cannot be classified: " + name;
                return false;
            }
        }

        /// <summary>
        /// Typed consistency for one store-loaded receipt: known enums, canonical
        /// request fingerprint/identity, coherent phase/status/terminal, then the
        /// allow rule — the exact approved nonterminal service receipt, or a
        /// terminal Completed outcome with matching status, reconciled=true, and
        /// the verification data its own M6A success path writes. summary is a
        /// safe typed view of the classified receipt for display; it is filled
        /// before the allow rule runs so the caller can render the entry that
        /// passed.
        /// </summary>
        static bool ClassifyReceipt(WorkshopM6Receipt receipt,
            WorkshopM6ServiceRequest approved, out string reason,
            out bool terminalCompleted, out WorkshopM6ReceiptSummary summary)
        {
            reason = null;
            terminalCompleted = false;
            string id = receipt.operationId;
            summary = new WorkshopM6ReceiptSummary
            {
                operationId = id,
                kind = receipt.receiptKind,
                phase = receipt.phase,
                status = receipt.status,
                terminal = receipt.terminal,
                reconciled = receipt.reconciled,
                requestFingerprint = receipt.requestFingerprint,
                sourcePath = receipt.sourcePath,
                sourceHashBefore = receipt.sourceHashBefore,
                sourceHashAfter = receipt.sourceHashAfter,
                writtenHashBefore = receipt.writtenHashBefore,
                savedHashAfter = receipt.savedHashAfter,
                diffFingerprint = receipt.diffFingerprint,
                verificationFingerprint = receipt.verificationFingerprint,
                recoveredPath = receipt.recoveredPath
            };
            if (!Enum.IsDefined(typeof(WorkshopM6ReceiptKind), receipt.receiptKind) ||
                !Enum.IsDefined(typeof(WorkshopM6Phase), receipt.phase) ||
                receipt.phase == WorkshopM6Phase.None ||
                !Enum.IsDefined(typeof(WorkshopM6Status), receipt.status) ||
                !Enum.IsDefined(typeof(WorkshopM6ErrorCode), receipt.errorCode) ||
                !Enum.IsDefined(typeof(WorkshopM6ScopeVerdict), receipt.verdict) ||
                !Enum.IsDefined(typeof(WorkshopM6SaveScope), receipt.scope) ||
                receipt.undoRestored ||
                string.IsNullOrEmpty(receipt.requestFingerprint))
            {
                reason = "Receipt carries unknown or inconsistent typed fields: " + id;
                return false;
            }

            WorkshopM6ServiceRequest serviceRequest = null;
            if (receipt.receiptKind == WorkshopM6ReceiptKind.ServiceCommand)
            {
                try
                {
                    serviceRequest =
                        JsonUtility.FromJson<WorkshopM6ServiceRequest>(receipt.requestJson);
                }
                catch { /* reported below as malformed payload */ }
                if (serviceRequest == null ||
                    !string.Equals(serviceRequest.operationId, id,
                        StringComparison.Ordinal) ||
                    !Enum.IsDefined(typeof(WorkshopM6ServiceCommand),
                        serviceRequest.command) ||
                    serviceRequest.command == WorkshopM6ServiceCommand.None ||
                    !string.Equals(
                        MapEditorAdminM6Recovery.ServiceFingerprint(serviceRequest),
                        receipt.requestFingerprint, StringComparison.Ordinal))
                {
                    reason = "Service receipt request payload failed validation: " + id;
                    return false;
                }
                summary.hasCommand = true;
                summary.command = serviceRequest.command;
            }
            else if (receipt.receiptKind == WorkshopM6ReceiptKind.SaveTransaction)
            {
                WorkshopM6Request saveRequest;
                try
                {
                    saveRequest = JsonUtility.FromJson<WorkshopM6Request>(receipt.requestJson);
                }
                catch { saveRequest = null; }
                if (saveRequest == null ||
                    !string.Equals(saveRequest.operationId, id,
                        StringComparison.Ordinal) ||
                    !string.Equals(
                        MapEditorAdminM6Transaction.RequestFingerprint(saveRequest),
                        receipt.requestFingerprint, StringComparison.Ordinal))
                {
                    reason = "Save receipt request payload failed validation: " + id;
                    return false;
                }
            }
            else
            {
                reason = "Unknown receipt kind: " + id;
                return false;
            }

            if (!receipt.terminal)
            {
                if (receipt.status is not (WorkshopM6Status.Pending or
                        WorkshopM6Status.Running) || IsTerminalPhase(receipt.phase))
                {
                    reason = "Non-terminal receipt carries an inconsistent " +
                             "phase/status: " + id;
                    return false;
                }
                // Only the exact approved service receipt may be nonterminal.
                if (approved == null ||
                    receipt.receiptKind != WorkshopM6ReceiptKind.ServiceCommand ||
                    serviceRequest == null ||
                    !string.Equals(id, approved.operationId, StringComparison.Ordinal) ||
                    serviceRequest.command != approved.command ||
                    serviceRequest.confirmRecoveryPurge !=
                        approved.confirmRecoveryPurge ||
                    !string.Equals(receipt.requestFingerprint,
                        MapEditorAdminM6Recovery.ServiceFingerprint(approved),
                        StringComparison.Ordinal) ||
                    receipt.phase != WorkshopM6Phase.Created ||
                    // Service receipts only ever persist Pending while nonterminal;
                    // Running exists solely on the save-transaction write path.
                    receipt.status != WorkshopM6Status.Pending ||
                    receipt.errorCode != WorkshopM6ErrorCode.None)
                {
                    reason = "Non-approved nonterminal receipt blocks the inventory: " +
                             id;
                    return false;
                }
                summary.approvedNonterminal = true;
                return true;
            }

            bool coherent = receipt.phase switch
            {
                WorkshopM6Phase.Completed => receipt.status == WorkshopM6Status.Completed,
                WorkshopM6Phase.Rejected => receipt.status == WorkshopM6Status.Rejected,
                WorkshopM6Phase.Conflicted => receipt.status == WorkshopM6Status.Conflicted,
                WorkshopM6Phase.RolledBack => receipt.status == WorkshopM6Status.RolledBack,
                WorkshopM6Phase.Failed => receipt.status == WorkshopM6Status.Failed,
                _ => false
            };
            if (!coherent)
            {
                reason = "Terminal receipt carries an inconsistent phase/status: " + id;
                return false;
            }
            if (receipt.phase != WorkshopM6Phase.Completed || !receipt.reconciled ||
                receipt.errorCode != WorkshopM6ErrorCode.None)
            {
                reason = "Receipt is not a verified completed outcome: " + id;
                return false;
            }
            if (receipt.receiptKind == WorkshopM6ReceiptKind.ServiceCommand)
            {
                // Only what each command's own success path durably writes.
                bool verified = serviceRequest.command switch
                {
                    WorkshopM6ServiceCommand.ResetTest => true,
                    WorkshopM6ServiceCommand.ReloadSource or
                        WorkshopM6ServiceCommand.DiscardDraft =>
                        !string.IsNullOrEmpty(receipt.sourcePath) &&
                        !string.IsNullOrEmpty(receipt.savedHashAfter),
                    WorkshopM6ServiceCommand.Recover =>
                        !string.IsNullOrEmpty(receipt.sourcePath) &&
                        !string.IsNullOrEmpty(receipt.savedHashAfter) &&
                        !string.IsNullOrEmpty(receipt.recoveredPath),
                    _ => false
                };
                if (!verified)
                {
                    reason = "Completed service receipt lacks command verification " +
                             "data: " + id;
                    return false;
                }
            }
            else if (string.IsNullOrEmpty(receipt.sourcePath) ||
                     string.IsNullOrEmpty(receipt.savedHashAfter) ||
                     string.IsNullOrEmpty(receipt.verificationFingerprint))
            {
                reason = "Completed save receipt lacks verification data: " + id;
                return false;
            }
            terminalCompleted = true;
            return true;
        }

        static bool IsTerminalPhase(WorkshopM6Phase phase) =>
            phase is WorkshopM6Phase.Completed or WorkshopM6Phase.Rejected or
                WorkshopM6Phase.Conflicted or WorkshopM6Phase.RolledBack or
                WorkshopM6Phase.Failed;
    }
}
