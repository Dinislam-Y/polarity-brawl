using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// M6A transaction coordinator. Pure phase machine over durable receipts:
    ///
    ///   Created → (BeforeValidation) → Diffed → (AfterValidation) → Validated →
    ///   Prepared → (BeforeApply) → Applying → (DuringApply) → (AfterApplyBeforeSave) →
    ///   SourceSaved → (AfterSaveBeforeReopen) → Reopened → (AfterReopenBeforeVerify) →
    ///   Verified → (AfterVerifyBeforeReceipt) → Completed
    ///                                          ↘ rollback → RolledBack / Failed
    ///
    /// Every phase transition is persisted before the next side effect, so a process
    /// stop at any boundary leaves a resumable or safely terminal receipt. Duplicate
    /// submissions of the same operationId return the stored outcome and never
    /// re-apply. Resume() continues a non-terminal receipt without double-applying:
    /// below SourceSaved the source is proven unchanged (hash) before re-running;
    /// at/above SourceSaved the pipeline skips apply/save and only re-verifies.
    /// </summary>
    public sealed class MapEditorAdminM6Transaction
    {
        readonly WorkshopM6Ports ports;

        public MapEditorAdminM6Transaction(WorkshopM6Ports ports)
        {
            this.ports = ports ?? throw new ArgumentNullException(nameof(ports));
            if (ports.Clock == null || ports.Receipts == null || ports.Lease == null ||
                ports.Source == null || ports.Scenes == null)
                throw new ArgumentException("M6A ports are incomplete.");
            ports.Faults ??= WorkshopM6NoFaults.Instance;
        }

        public WorkshopM6Result Submit(WorkshopM6Request request)
        {
            if (request == null)
                return RejectedInput("", WorkshopM6ErrorCode.InvalidRequest, "Empty request.");
            if (!MapEditorAdminM6Validation.IsValidOperationId(request.operationId))
                return RejectedInput(request.operationId, WorkshopM6ErrorCode.InvalidIdentifier,
                    "operationId must match ^[A-Za-z0-9._-]{1,96}$.");

            string fingerprint = RequestFingerprint(request);
            WorkshopM6Receipt existing;
            try { existing = ports.Receipts.Load(request.operationId); }
            catch (WorkshopM6Exception e)
            {
                return Failed(null, e.Code, e.Message);
            }
            if (existing != null)
            {
                if (existing.receiptKind != WorkshopM6ReceiptKind.SaveTransaction)
                    return Conflict(existing.operationId, WorkshopM6ErrorCode.OperationConflict,
                        "operationId belongs to a service command, not a save transaction.");
                if (!string.Equals(existing.requestFingerprint, fingerprint, StringComparison.Ordinal))
                    return Conflict(existing.operationId, WorkshopM6ErrorCode.OperationConflict,
                        "operationId is already bound to a different request.");
                return existing.terminal ? FinalizeReconciliation(existing) : ResumeInternal(existing);
            }

            var issues = MapEditorAdminM6Validation.ValidateRequest(request, ports);
            if (issues.Count > 0) return RejectedWithoutReceipt(request.operationId, issues);
            request.requestFingerprint = fingerprint;
            var receipt = NewReceipt(request, fingerprint);
            var ctx = new WorkshopM6TxContext { Ports = ports, Request = request, Receipt = receipt };
            return Run(ctx, requestAlreadyValidated: true);
        }

        public WorkshopM6Result Resume(string operationId)
        {
            if (!MapEditorAdminM6Validation.IsValidOperationId(operationId))
                return Failed(null, WorkshopM6ErrorCode.InvalidIdentifier,
                    "Invalid operationId.");
            WorkshopM6Receipt receipt;
            try { receipt = ports.Receipts.Load(operationId); }
            catch (WorkshopM6Exception e) { return Failed(null, e.Code, e.Message); }
            if (receipt == null)
                return Failed(null, WorkshopM6ErrorCode.InvalidRequest,
                    "No receipt for operation " + operationId);
            if (receipt.receiptKind != WorkshopM6ReceiptKind.SaveTransaction)
                return Conflict(operationId, WorkshopM6ErrorCode.OperationConflict,
                    "operationId belongs to a service command, not a save transaction.");
            return receipt.terminal ? FinalizeReconciliation(receipt) : ResumeInternal(receipt);
        }

        public List<WorkshopM6Receipt> Pending() => ports.Receipts.Pending()
            .Where(r => r != null && !r.terminal &&
                        r.receiptKind == WorkshopM6ReceiptKind.SaveTransaction).ToList();

        /// <summary>Resume every non-terminal receipt — safe to call after a domain reload.</summary>
        public List<WorkshopM6Result> ResumePending()
        {
            var results = new List<WorkshopM6Result>();
            foreach (var receipt in Pending())
                results.Add(ResumeInternal(receipt));
            return results;
        }

        WorkshopM6Result ResumeInternal(WorkshopM6Receipt receipt)
        {
            WorkshopM6Request request;
            try { request = JsonUtility.FromJson<WorkshopM6Request>(receipt.requestJson); }
            catch (Exception e)
            {
                return Failed(receipt, WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Unreadable request payload: " + e.Message);
            }
            if (request == null)
                return Failed(receipt, WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Receipt carries no request payload.");
            string fingerprint = RequestFingerprint(request);
            if (!string.Equals(fingerprint, receipt.requestFingerprint, StringComparison.Ordinal))
                return Conflict(receipt.operationId, WorkshopM6ErrorCode.OperationConflict,
                    "Stored request payload no longer matches its operation fingerprint.");
            WorkshopM6TxContext ctx;
            try { ctx = HydrateContext(request, receipt); }
            catch (WorkshopM6Exception e)
            {
                // Preserve corrupt durable evidence byte-for-byte. A repair tool or owner can
                // inspect it later; the coordinator must not replace it with a cleaner-looking
                // failure receipt and thereby destroy the original failure source.
                if (e.Code == WorkshopM6ErrorCode.ReceiptCorrupt)
                    return Failed(receipt, e.Code, e.Message);
                return Terminal(receipt, WorkshopM6Phase.Failed, WorkshopM6Status.Failed,
                    e.Code, e.Message, e.Verdict);
            }
            receipt.attempts++;
            if (receipt.phase is WorkshopM6Phase.SourceSaved or WorkshopM6Phase.Reopened
                or WorkshopM6Phase.Verified)
                return ResumeAfterSave(ctx);
            if (receipt.phase is WorkshopM6Phase.Rejected or WorkshopM6Phase.Conflicted
                or WorkshopM6Phase.RolledBack or WorkshopM6Phase.Failed
                or WorkshopM6Phase.Completed)
                return Failed(receipt, WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Non-terminal receipt carries a terminal phase: " + receipt.phase);

            // Below SourceSaved the written bytes must still equal their own recorded pre-write hash.
            string path = receipt.backupAssetPath ?? request.sourcePath;
            string expected = receipt.writtenHashBefore ?? receipt.sourceHashBefore;
            string current = ports.Source.Exists(path) ? ports.Source.HashOf(path) : null;
            if (receipt.phase < WorkshopM6Phase.Prepared ||
                string.Equals(current, expected, StringComparison.Ordinal))
                return Run(ctx, resumingPending: true); // reopen baseline and re-apply once
            // Bytes differ although SourceSaved was not persisted: prove whether our save committed.
            return ProbeCompletedWrite(ctx, current);
        }

        WorkshopM6Result ProbeCompletedWrite(WorkshopM6TxContext ctx, string observedHash)
        {
            IWorkshopM6ScopeExecutor executor = null;
            try
            {
                ClaimLease(ctx);
                executor = Executor(ctx.Request);
                ctx.SavedAssetPath = ctx.Receipt.backupAssetPath ?? ctx.Request.sourcePath;
                ports.Lease.RequireOwned(ctx.LeaseOwner, ctx.Request.sourcePath);
                string currentHash = ports.Source.Exists(ctx.SavedAssetPath)
                    ? ports.Source.HashOf(ctx.SavedAssetPath) : null;
                if (string.IsNullOrEmpty(observedHash) ||
                    !string.Equals(currentHash, observedHash, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                        "Written asset changed while acquiring the recovery lease.",
                        WorkshopM6ScopeVerdict.RejectedSourceConflict);
                executor.Reopen(ctx);
                executor.Verify(ctx);
                // The reopened content already satisfies the declared intent: our save did
                // commit. Record it and finish without re-applying.
                ctx.Receipt.savedHashAfter = ports.Source.HashOf(ctx.SavedAssetPath);
                EnsureSourceHashAfter(ctx);
                SetVerificationFingerprint(ctx);
                Persist(ctx.Receipt, WorkshopM6Phase.SourceSaved);
                Persist(ctx.Receipt, WorkshopM6Phase.Reopened);
                Persist(ctx.Receipt, WorkshopM6Phase.Verified);
                return Complete(ctx);
            }
            catch (WorkshopM6FaultException)
            {
                ports.Receipts.Save(ctx.Receipt);
                return Interrupted(ctx, "fault during recovery probe");
            }
            catch
            {
                return Terminal(ctx.Receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                    WorkshopM6ErrorCode.SourceConflict,
                    "Source changed under an unfinished operation and does not match its intent.",
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
            }
            finally
            {
                executor?.Cleanup(ctx);
                ReleaseLease(ctx);
            }
        }

        WorkshopM6Result ResumeAfterSave(WorkshopM6TxContext ctx)
        {
            IWorkshopM6ScopeExecutor executor = null;
            try
            {
                ctx.SavedAssetPath = ctx.Receipt.backupAssetPath ?? ctx.Request.sourcePath;
                string currentHash = ports.Source.Exists(ctx.SavedAssetPath)
                    ? ports.Source.HashOf(ctx.SavedAssetPath) : null;
                if (string.IsNullOrEmpty(ctx.Receipt.savedHashAfter) ||
                    !string.Equals(currentHash, ctx.Receipt.savedHashAfter, StringComparison.Ordinal))
                    return Terminal(ctx.Receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                        WorkshopM6ErrorCode.SourceConflict,
                        "Written asset changed after the saved phase; resume will not overwrite it.",
                        WorkshopM6ScopeVerdict.RejectedSourceConflict);

                ClaimLease(ctx);
                ports.Lease.RequireOwned(ctx.LeaseOwner, ctx.Request.sourcePath);
                RequireSavedAssetCurrent(ctx);
                EnsureSourceHashAfter(ctx);
                executor = Executor(ctx.Request);
                executor.Reopen(ctx);
                Persist(ctx.Receipt, WorkshopM6Phase.Reopened);
                ports.Faults.Hit(WorkshopM6FaultPoint.AfterReopenBeforeVerify, ctx.Receipt);
                executor.Verify(ctx);
                SetVerificationFingerprint(ctx);
                Persist(ctx.Receipt, WorkshopM6Phase.Verified);
                ports.Faults.Hit(WorkshopM6FaultPoint.AfterVerifyBeforeReceipt, ctx.Receipt);
                return Complete(ctx);
            }
            catch (WorkshopM6FaultException fault)
            {
                ports.Receipts.Save(ctx.Receipt);
                return Interrupted(ctx, "fault at " + fault.Point);
            }
            catch (WorkshopM6Exception e) when (IsConflict(e.Code))
            {
                return Terminal(ctx.Receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                    e.Code, e.Message, e.Verdict);
            }
            catch (Exception e)
            {
                return Rollback(ctx, e);
            }
            finally
            {
                executor?.Cleanup(ctx);
                ReleaseLease(ctx);
            }
        }

        void ReleaseLease(WorkshopM6TxContext ctx)
        {
            if (!ctx.LeaseAcquired || string.IsNullOrEmpty(ctx.LeaseOwner)) return;
            try { ports.Lease.Release(ctx.LeaseOwner); }
            catch (Exception e) { Debug.LogWarning("[M6A] writer lease release failed: " + e.Message); }
            finally { ctx.LeaseAcquired = false; }
        }

        WorkshopM6Result Run(WorkshopM6TxContext ctx, bool requestAlreadyValidated = false,
            bool resumingPending = false)
        {
            var receipt = ctx.Receipt;
            IWorkshopM6ScopeExecutor executor = null;
            try
            {
                ports.Faults.Hit(WorkshopM6FaultPoint.BeforeValidation, receipt);
                if (!requestAlreadyValidated)
                {
                    var requestIssues = MapEditorAdminM6Validation.ValidateRequest(ctx.Request, ports);
                    if (requestIssues.Count > 0) return Reject(ctx, requestIssues);
                }
                if (ports.Scenes.TryGetDirtyLoadedScene(out string dirtyScene))
                {
                    string message = "A loaded scene has unsaved changes: " + dirtyScene;
                    if (resumingPending)
                        return Interrupted(ctx, message, WorkshopM6ErrorCode.RecoveryRequired,
                            WorkshopM6ScopeVerdict.RejectedSimulationState);
                    return Reject(ctx, new List<WorkshopM6Issue>
                    {
                        MapEditorAdminM6Validation.Issue(WorkshopM6ErrorCode.InvalidRequest,
                            "sourcePath", message,
                            WorkshopM6ScopeVerdict.RejectedSimulationState)
                    });
                }

                ctx.Baseline = ports.Scenes.CaptureSaved(ctx.Request.sourcePath,
                    receipt.sourceHashBefore, out var opened);
                ctx.LiveScene = opened;
                var issues = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(ctx.Baseline, "baseline");
                issues.AddRange(MapEditorAdminM6Validation.ValidateSceneScope(ctx.Request, ctx.LiveScene));
                ctx.Declared = MapEditorAdminM6Diff.Declare(ctx.Request, ctx.Baseline);
                issues.AddRange(MapEditorAdminM6Validation.ValidateTargets(
                    ctx.Request, ctx.Baseline, ctx.Declared));
                if (issues.Count > 0) return Reject(ctx, issues);

                receipt.baselineJson = JsonUtility.ToJson(ctx.Baseline);
                receipt.declaredDiffJson = JsonUtility.ToJson(ctx.Declared);
                receipt.baselineContextHash = WorkshopPaths.Hash(receipt.baselineJson);
                receipt.declaredContextHash = WorkshopPaths.Hash(receipt.declaredDiffJson);
                receipt.diffFingerprint = ctx.Declared.fingerprint;
                Persist(receipt, WorkshopM6Phase.Diffed);
                ports.Faults.Hit(WorkshopM6FaultPoint.AfterValidation, receipt);
                Persist(receipt, WorkshopM6Phase.Validated);

                executor = Executor(ctx.Request);
                ctx.SavedAssetPath = executor.WrittenPath(ctx);
                GuardWrittenAsset(ctx);
                PrepareBackup(ctx);
                ClaimLease(ctx);
                ports.Lease.RequireOwned(ctx.LeaseOwner, ctx.Request.sourcePath);
                RequireCurrentInputs(ctx);
                Persist(receipt, WorkshopM6Phase.Prepared);

                ports.Faults.Hit(WorkshopM6FaultPoint.BeforeApply, receipt);
                Persist(receipt, WorkshopM6Phase.Applying);
                executor.Apply(ctx);
                ctx.PostApply = ports.Scenes.CaptureScene(ctx.LiveScene);
                issues = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(ctx.PostApply, "post-apply");
                if (issues.Count > 0)
                    throw new WorkshopM6Exception(issues[0].code, issues[0].message, issues[0].verdict);
                var observed = MapEditorAdminM6Diff.Compute(ctx.Baseline, ctx.PostApply);
                if (observed.IsEmpty)
                {
                    ports.Scenes.CaptureSaved(ctx.Request.sourcePath, receipt.sourceHashBefore,
                        out var restored);
                    ctx.LiveScene = restored;
                    ports.Receipts.DeleteBackup(receipt.operationId);
                    receipt.backupPath = "";
                    return Terminal(receipt, WorkshopM6Phase.Rejected, WorkshopM6Status.Rejected,
                        WorkshopM6ErrorCode.NoChanges,
                        "Request produces no semantic authoring change.",
                        WorkshopM6ScopeVerdict.RejectedNoChanges);
                }
                GuardContamination(ctx, observed);
                receipt.idMap = new List<WorkshopM6IdMapping>(ctx.IdMap);
                Persist(receipt, WorkshopM6Phase.Applying);
                ports.Faults.Hit(WorkshopM6FaultPoint.AfterApplyBeforeSave, receipt);

                ports.Lease.RequireOwned(ctx.LeaseOwner, ctx.Request.sourcePath);
                executor.Save(ctx);
                receipt.savedHashAfter = ports.Source.HashOf(ctx.SavedAssetPath);
                receipt.sourceHashAfter = ports.Source.HashOf(ctx.Request.sourcePath);
                if (string.IsNullOrEmpty(receipt.savedHashAfter) ||
                    string.IsNullOrEmpty(receipt.sourceHashAfter))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.SaveFailed,
                        "Saved asset has no readable hash: " + ctx.SavedAssetPath);
                Persist(receipt, WorkshopM6Phase.SourceSaved);

                ports.Faults.Hit(WorkshopM6FaultPoint.AfterSaveBeforeReopen, receipt);
                executor.Reopen(ctx);
                Persist(receipt, WorkshopM6Phase.Reopened);

                ports.Faults.Hit(WorkshopM6FaultPoint.AfterReopenBeforeVerify, receipt);
                executor.Verify(ctx);
                if (ctx.PostSave != null)
                {
                    issues = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(ctx.PostSave, "post-save");
                    if (issues.Count > 0)
                        throw new WorkshopM6Exception(issues[0].code, issues[0].message, issues[0].verdict);
                }
                SetVerificationFingerprint(ctx);
                Persist(receipt, WorkshopM6Phase.Verified);

                ports.Faults.Hit(WorkshopM6FaultPoint.AfterVerifyBeforeReceipt, receipt);
                return Complete(ctx);
            }
            catch (WorkshopM6FaultException fault)
            {
                ports.Receipts.Save(receipt);
                return Interrupted(ctx, "fault at " + fault.Point);
            }
            catch (WorkshopM6Exception e) when (IsConflict(e.Code))
            {
                if (receipt.phase >= WorkshopM6Phase.Applying)
                    return ConflictAfterMutation(ctx, e);
                DiscardUnusedBackup(ctx);
                return Terminal(receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                    e.Code, e.Message, e.Verdict);
            }
            catch (Exception e)
            {
                return Rollback(ctx, e);
            }
            finally
            {
                executor?.Cleanup(ctx);
                ReleaseLease(ctx);
            }
        }

        /// <summary>Reject with typed issues before any mutation happened.</summary>
        WorkshopM6Result Reject(WorkshopM6TxContext ctx, List<WorkshopM6Issue> issues)
        {
            var first = issues[0];
            bool conflict = issues.Any(i => i.code is WorkshopM6ErrorCode.SourceConflict
                or WorkshopM6ErrorCode.DependencyConflict or WorkshopM6ErrorCode.WriterLeaseLost);
            return Terminal(ctx.Receipt,
                conflict ? WorkshopM6Phase.Conflicted : WorkshopM6Phase.Rejected,
                conflict ? WorkshopM6Status.Conflicted : WorkshopM6Status.Rejected,
                first.code, first.message, first.verdict);
        }

        /// <summary>
        /// A writer conflict after Apply must never overwrite bytes that may belong to the
        /// new writer. If the written asset is still at our pre-write hash, only discard our
        /// dirty in-memory scene by reopening the saved source. Otherwise preserve the backup
        /// and report a conflict without touching the externally changed bytes.
        /// </summary>
        WorkshopM6Result ConflictAfterMutation(WorkshopM6TxContext ctx, WorkshopM6Exception conflict)
        {
            string path = ctx.Receipt.backupAssetPath ?? ctx.SavedAssetPath;
            string expected = ctx.Receipt.writtenHashBefore;
            string current = !string.IsNullOrEmpty(path) && ports.Source.Exists(path)
                ? ports.Source.HashOf(path) : null;
            if (!string.IsNullOrEmpty(expected) &&
                string.Equals(current, expected, StringComparison.Ordinal))
            {
                try
                {
                    if (ports.Source.Exists(ctx.Request.sourcePath))
                    {
                        ctx.Baseline = ports.Scenes.CaptureSaved(ctx.Request.sourcePath,
                            ctx.Receipt.sourceHashBefore, out var restored);
                        ctx.LiveScene = restored;
                    }
                }
                catch (Exception reopenError)
                {
                    return Terminal(ctx.Receipt, WorkshopM6Phase.Failed, WorkshopM6Status.Failed,
                        WorkshopM6ErrorCode.RollbackFailed,
                        "Writer conflict occurred and the dirty source could not be reopened: " +
                        reopenError.Message);
                }
                return Terminal(ctx.Receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                    conflict.Code, conflict.Message + " Local unsaved changes were discarded.",
                    conflict.Verdict);
            }
            return Terminal(ctx.Receipt, WorkshopM6Phase.Conflicted, WorkshopM6Status.Conflicted,
                conflict.Code, conflict.Message +
                " Written bytes changed while ownership was lost; backup preserved and no overwrite attempted.",
                conflict.Verdict);
        }

        /// <summary>
        /// The written asset (prefab/profile) must be covered by dependency stamps —
        /// otherwise its drift would pass unnoticed while the scene hash still matches.
        /// </summary>
        void GuardWrittenAsset(WorkshopM6TxContext ctx)
        {
            string written = ctx.SavedAssetPath;
            if (string.IsNullOrEmpty(written) ||
                string.Equals(written, ctx.Request.sourcePath, StringComparison.Ordinal)) return;
            var stamp = (ctx.Request.dependencies ?? new List<WorkshopSourceStamp>())
                .FirstOrDefault(d => d != null && d.path == written);
            if (stamp == null || !ports.Source.Exists(written) ||
                !string.Equals(ports.Source.HashOf(written), stamp.hash, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.DependencyConflict,
                    "Written asset is not covered by a matching dependency stamp: " + written,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
        }

        void DiscardUnusedBackup(WorkshopM6TxContext ctx)
        {
            if (ctx?.Receipt == null || ctx.Receipt.phase >= WorkshopM6Phase.Applying) return;
            ports.Receipts.DeleteBackup(ctx.Receipt.operationId);
            ctx.Receipt.backupPath = "";
        }

        void RequireCurrentInputs(WorkshopM6TxContext ctx)
        {
            if (!ports.Source.Exists(ctx.Request.sourcePath) ||
                !string.Equals(ports.Source.HashOf(ctx.Request.sourcePath),
                    ctx.Receipt.sourceHashBefore, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                    "Source changed before apply: " + ctx.Request.sourcePath,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
            foreach (var dependency in ctx.Request.dependencies ?? new List<WorkshopSourceStamp>())
                if (dependency == null || !ports.Source.Exists(dependency.path) ||
                    !string.Equals(ports.Source.HashOf(dependency.path), dependency.hash,
                        StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.DependencyConflict,
                        "Dependency changed before apply: " + dependency?.path,
                        WorkshopM6ScopeVerdict.RejectedSourceConflict);
            string written = ctx.Receipt.backupAssetPath ?? ctx.SavedAssetPath;
            if (!string.IsNullOrEmpty(ctx.Receipt.writtenHashBefore) &&
                (!ports.Source.Exists(written) ||
                 !string.Equals(ports.Source.HashOf(written), ctx.Receipt.writtenHashBefore,
                     StringComparison.Ordinal)))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.DependencyConflict,
                    "Written asset changed before apply: " + written,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
        }

        void EnsureSourceHashAfter(WorkshopM6TxContext ctx)
        {
            if (!ports.Source.Exists(ctx.Request.sourcePath))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                    "Source scene is missing during resume: " + ctx.Request.sourcePath,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
            string current = ports.Source.HashOf(ctx.Request.sourcePath);
            string written = ctx.Receipt.backupAssetPath ?? ctx.SavedAssetPath;
            string expected = string.IsNullOrEmpty(ctx.Receipt.sourceHashAfter)
                ? (string.Equals(written, ctx.Request.sourcePath, StringComparison.Ordinal)
                    ? ctx.Receipt.savedHashAfter : ctx.Receipt.sourceHashBefore)
                : ctx.Receipt.sourceHashAfter;
            if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(expected) ||
                !string.Equals(current, expected, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                    "Source scene changed after save: " + ctx.Request.sourcePath,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
            ctx.Receipt.sourceHashAfter = current;
        }

        void RequireSavedAssetCurrent(WorkshopM6TxContext ctx)
        {
            string path = ctx.Receipt.backupAssetPath ?? ctx.SavedAssetPath;
            if (string.IsNullOrEmpty(path) || !ports.Source.Exists(path) ||
                string.IsNullOrEmpty(ctx.Receipt.savedHashAfter) ||
                !string.Equals(ports.Source.HashOf(path), ctx.Receipt.savedHashAfter,
                    StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.SourceConflict,
                    "Written asset changed after save: " + path,
                    WorkshopM6ScopeVerdict.RejectedSourceConflict);
        }

        void PrepareBackup(WorkshopM6TxContext ctx)
        {
            if (string.IsNullOrEmpty(ctx.SavedAssetPath) || !ports.Source.Exists(ctx.SavedAssetPath))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "Written asset does not exist: " + ctx.SavedAssetPath);
            ctx.SourceBackup = ports.Source.Read(ctx.SavedAssetPath);
            ctx.Receipt.writtenHashBefore = ports.Source.HashOf(ctx.SavedAssetPath);
            if (ports.Receipts is WorkshopM6FileReceipts files)
            {
                files.WriteBackup(ctx.Receipt.operationId, ctx.SourceBackup);
                ctx.Receipt.backupPath = files.BackupPath(ctx.Receipt.operationId);
            }
            ctx.Receipt.backupAssetPath = ctx.SavedAssetPath;
        }

        void ClaimLease(WorkshopM6TxContext ctx)
        {
            ctx.LeaseOwner = MapEditorAdminM1Controller.WriterOwner;
            ctx.Receipt.writerOwner = ctx.LeaseOwner;
            string activeOwner = ports.Lease.ActiveOwner;
            string activeScene = ports.Lease.ActiveScenePath;
            if (string.Equals(activeOwner, ctx.LeaseOwner, StringComparison.Ordinal))
            {
                if (!string.Equals(activeScene, ctx.Request.sourcePath, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                        "Visual Admin writer is bound to another source: " + activeScene,
                        WorkshopM6ScopeVerdict.RejectedLeaseLost);
                ctx.LeaseAcquired = false; // borrowed matching M1 lease; do not release it
                return;
            }
            if (!string.IsNullOrEmpty(activeOwner))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                    "Writer lease is held by another owner: " + activeOwner,
                    WorkshopM6ScopeVerdict.RejectedLeaseLost);
            if (!ports.Lease.Claim(ctx.LeaseOwner, ctx.Request.sourcePath, out string reason))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                    reason ?? "Writer lease is held by another owner.",
                    WorkshopM6ScopeVerdict.RejectedLeaseLost);
            ctx.LeaseAcquired = true;
        }

        /// <summary>Fail closed if the apply step touched anything the request did not declare.</summary>
        void GuardContamination(WorkshopM6TxContext ctx, WorkshopM6Diff observed)
        {
            var declared = MapEditorAdminM6Diff.RemapObjectKeys(ctx.Declared, ctx.IdMap);
            var unexpected = MapEditorAdminM6Diff.Unexpected(declared, observed);
            // Re-saves always bump revision-style fields on touched objects only; anything
            // outside the declared set is contamination or a dirty neighbour.
            if (unexpected.Count > 0)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.RuntimeContamination,
                    "Apply changed undeclared content: " + unexpected[0].objectKey + "/" +
                    unexpected[0].field + (unexpected.Count > 1 ? " (+" + (unexpected.Count - 1) + ")" : ""));
        }

        IWorkshopM6ScopeExecutor Executor(WorkshopM6Request request)
        {
            if (!ports.Executors.TryGetValue(request.scope, out var executor))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnsupportedScope,
                    "No executor for scope " + request.scope, WorkshopM6ScopeVerdict.RejectedInvalidTarget);
            return executor;
        }

        /// <summary>
        /// Restore the durable backup after our own partial write. The backup hash belongs to the
        /// asset actually written by the scope (scene, prefab or profile), never implicitly to the
        /// source scene. The restored scene is reopened so dirty in-memory mutations cannot leak.
        /// </summary>
        WorkshopM6Result Rollback(WorkshopM6TxContext ctx, Exception cause)
        {
            var receipt = ctx.Receipt;
            string path = receipt.backupAssetPath ?? ctx.SavedAssetPath;
            byte[] backup = ctx.SourceBackup ??
                (ports.Receipts as WorkshopM6FileReceipts)?.ReadBackup(receipt.operationId);
            var code = cause is WorkshopM6Exception m6 ? m6.Code : WorkshopM6ErrorCode.InternalError;
            string expected = receipt.writtenHashBefore;
            if (backup == null || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(expected))
                return Terminal(receipt, WorkshopM6Phase.Failed, WorkshopM6Status.Failed,
                    code, cause.Message);
            try
            {
                ports.Faults.Hit(WorkshopM6FaultPoint.DuringRollback, receipt);
                if (!ports.Source.Exists(path) ||
                    !string.Equals(ports.Source.HashOf(path), expected, StringComparison.Ordinal))
                {
                    try { ports.Lease.RequireOwned(ctx.LeaseOwner, ctx.Request.sourcePath); }
                    catch (WorkshopM6Exception leaseError)
                    {
                        return Terminal(receipt, WorkshopM6Phase.Conflicted,
                            WorkshopM6Status.Conflicted, leaseError.Code,
                            "Rollback refused to overwrite bytes after writer ownership was lost; " +
                            "backup preserved. " + leaseError.Message, leaseError.Verdict);
                    }
                    ports.Source.WriteAtomic(path, backup);
                    ports.Source.Reimport(path);
                }
                if (!string.Equals(ports.Source.HashOf(path), expected, StringComparison.Ordinal))
                    return Terminal(receipt, WorkshopM6Phase.Failed, WorkshopM6Status.Failed,
                        WorkshopM6ErrorCode.RollbackFailed,
                        "Rollback did not restore the written-asset hash for " + path);
                if (ports.Source.Exists(ctx.Request.sourcePath))
                {
                    ctx.Baseline = ports.Scenes.CaptureSaved(ctx.Request.sourcePath,
                        receipt.sourceHashBefore, out var restored);
                    ctx.LiveScene = restored;
                }
                return Terminal(receipt, WorkshopM6Phase.RolledBack, WorkshopM6Status.RolledBack,
                    code, cause.Message);
            }
            catch (WorkshopM6FaultException fault)
            {
                receipt.phase = WorkshopM6Phase.Failed;
                receipt.terminal = true;
                receipt.status = WorkshopM6Status.Failed;
                receipt.errorCode = WorkshopM6ErrorCode.RollbackFailed;
                receipt.message = "Rollback interrupted at " + fault.Point + "; backup preserved: " +
                                  receipt.backupPath;
                receipt.updatedUtc = ports.Clock.UtcNow();
                ports.Receipts.Save(receipt);
                return ToResult(receipt);
            }
            catch (Exception rollbackError)
            {
                return Terminal(receipt, WorkshopM6Phase.Failed, WorkshopM6Status.Failed,
                    WorkshopM6ErrorCode.RollbackFailed,
                    "Rollback failed: " + rollbackError.Message + " (cause: " + cause.Message + ")");
            }
        }

        WorkshopM6Result Complete(WorkshopM6TxContext ctx)
        {
            var receipt = ctx.Receipt;
            receipt.idMap = new List<WorkshopM6IdMapping>(ctx.IdMap);
            receipt.phase = WorkshopM6Phase.Completed;
            receipt.terminal = true;
            receipt.status = WorkshopM6Status.Completed;
            receipt.errorCode = WorkshopM6ErrorCode.None;
            receipt.verdict = WorkshopM6ScopeVerdict.Allowed;
            receipt.message = "Completed.";
            receipt.updatedUtc = ports.Clock.UtcNow();
            ports.Receipts.Save(receipt); // durable terminal fact before projection/cleanup
            return FinalizeReconciliation(receipt);
        }

        WorkshopM6Result FinalizeReconciliation(WorkshopM6Receipt receipt)
        {
            if (receipt == null) return null;
            if (receipt.status == WorkshopM6Status.Completed && !receipt.reconciled)
            {
                try
                {
                    ports.Reconciler?.Reconcile(receipt);
                    if (ports.Reconciler == null) receipt.reconciled = true;
                }
                catch (Exception e)
                {
                    receipt.reconciled = false;
                    receipt.message = "Completed. Reconciliation pending: " + e.Message;
                }
                receipt.updatedUtc = ports.Clock.UtcNow();
                try
                {
                    ports.Receipts.Save(receipt);
                }
                catch (Exception e)
                {
                    // The terminal save/verification fact was already persisted by Complete().
                    // Never let projection-receipt persistence re-enter Run's rollback catch.
                    receipt.reconciled = false;
                    receipt.message = "Completed. Reconciliation receipt persistence pending: " +
                                      e.Message;
                    return ToResult(receipt);
                }
            }
            if (receipt.status == WorkshopM6Status.Completed && receipt.reconciled)
            {
                try
                {
                    ports.Receipts.DeleteBackup(receipt.operationId);
                }
                catch (Exception e)
                {
                    // Cleanup is retryable on the next Status/Submit call and must not turn a
                    // durably completed transaction into a rollback/failure.
                    receipt.message = "Completed. Backup cleanup pending: " + e.Message;
                    receipt.updatedUtc = ports.Clock.UtcNow();
                    try { ports.Receipts.Save(receipt); }
                    catch (Exception persistError)
                    {
                        receipt.message += " Receipt update also failed: " +
                                           persistError.Message;
                    }
                }
            }
            return ToResult(receipt);
        }

        WorkshopM6Result Interrupted(WorkshopM6TxContext ctx, string message,
            WorkshopM6ErrorCode code = WorkshopM6ErrorCode.FaultInjected,
            WorkshopM6ScopeVerdict verdict = WorkshopM6ScopeVerdict.Allowed)
        {
            var receipt = ctx.Receipt;
            receipt.terminal = false;
            receipt.status = WorkshopM6Status.Running;
            receipt.errorCode = code;
            receipt.verdict = verdict;
            receipt.message = message;
            receipt.updatedUtc = ports.Clock.UtcNow();
            ports.Receipts.Save(receipt);
            return ToResult(receipt);
        }

        WorkshopM6Result Terminal(WorkshopM6Receipt receipt, WorkshopM6Phase phase,
            WorkshopM6Status status, WorkshopM6ErrorCode code, string message,
            WorkshopM6ScopeVerdict verdict = WorkshopM6ScopeVerdict.Allowed)
        {
            receipt.phase = phase;
            receipt.terminal = true;
            receipt.status = status;
            receipt.errorCode = code;
            receipt.verdict = verdict;
            receipt.message = message;
            receipt.updatedUtc = ports.Clock.UtcNow();
            ports.Receipts.Save(receipt);
            return ToResult(receipt);
        }

        WorkshopM6Receipt NewReceipt(WorkshopM6Request request, string fingerprint)
        {
            string now = ports.Clock.UtcNow();
            request.requestFingerprint = fingerprint;
            var receipt = new WorkshopM6Receipt
            {
                operationId = request.operationId,
                receiptKind = WorkshopM6ReceiptKind.SaveTransaction,
                phase = WorkshopM6Phase.Created,
                status = WorkshopM6Status.Pending,
                scope = request.scope,
                sourcePath = request.sourcePath,
                sourceHashBefore = request.sourceHash ?? ports.Source.HashOf(request.sourcePath),
                targetId = request.targetId,
                requestFingerprint = fingerprint,
                requestJson = JsonUtility.ToJson(request),
                createdUtc = now,
                updatedUtc = now,
                attempts = 1
            };
            ports.Receipts.Save(receipt);
            return receipt;
        }

        WorkshopM6TxContext HydrateContext(WorkshopM6Request request, WorkshopM6Receipt receipt)
        {
            var ctx = new WorkshopM6TxContext
            {
                Ports = ports,
                Request = request,
                Receipt = receipt,
                Resumed = true,
                SavedAssetPath = receipt.backupAssetPath ?? request.sourcePath
            };
            if (receipt.phase >= WorkshopM6Phase.Diffed)
            {
                if (string.IsNullOrEmpty(receipt.baselineJson) ||
                    string.IsNullOrEmpty(receipt.declaredDiffJson) ||
                    string.IsNullOrEmpty(receipt.baselineContextHash) ||
                    string.IsNullOrEmpty(receipt.declaredContextHash) ||
                    !string.Equals(WorkshopPaths.Hash(receipt.baselineJson),
                        receipt.baselineContextHash, StringComparison.Ordinal) ||
                    !string.Equals(WorkshopPaths.Hash(receipt.declaredDiffJson),
                        receipt.declaredContextHash, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Receipt baseline/diff context failed its integrity check.");
                try
                {
                    ctx.Baseline = JsonUtility.FromJson<WorkshopM6AuthoringSnapshot>(receipt.baselineJson);
                    ctx.Declared = JsonUtility.FromJson<WorkshopM6Diff>(receipt.declaredDiffJson);
                }
                catch (Exception e)
                {
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Receipt baseline/diff context is unreadable: " + e.Message);
                }
                if (ctx.Baseline == null || ctx.Declared == null ||
                    !string.Equals(ctx.Declared.fingerprint, receipt.diffFingerprint,
                        StringComparison.Ordinal) ||
                    !string.Equals(MapEditorAdminM6Diff.Fingerprint(ctx.Declared),
                        receipt.diffFingerprint, StringComparison.Ordinal))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                        "Receipt declared-diff fingerprint does not match its durable context.");
                var integrity = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(
                    ctx.Baseline, "receipt-baseline");
                if (integrity.Count > 0)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                        integrity[0].message);
            }
            foreach (var mapping in receipt.idMap ?? new List<WorkshopM6IdMapping>())
                if (mapping != null) ctx.IdMap.Add(mapping);
            if (receipt.phase >= WorkshopM6Phase.Prepared &&
                (ctx.Baseline == null || ctx.Declared == null ||
                 string.IsNullOrEmpty(receipt.writtenHashBefore) ||
                 string.IsNullOrEmpty(receipt.backupAssetPath)))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Receipt lacks durable baseline/diff/backup context for resume.");
            return ctx;
        }

        static WorkshopM6Result RejectedInput(string operationId,
            WorkshopM6ErrorCode code, string message) => new()
        {
            operationId = operationId ?? "",
            phase = WorkshopM6Phase.Rejected,
            status = WorkshopM6Status.Rejected,
            errorCode = code,
            verdict = WorkshopM6ScopeVerdict.RejectedInvalidTarget,
            message = message
        };

        WorkshopM6Result RejectedWithoutReceipt(string operationId, List<WorkshopM6Issue> issues)
        {
            var first = issues[0];
            bool conflict = first.code is WorkshopM6ErrorCode.SourceConflict
                or WorkshopM6ErrorCode.DependencyConflict or WorkshopM6ErrorCode.WriterLeaseLost;
            return new WorkshopM6Result
            {
                operationId = operationId ?? "",
                phase = conflict ? WorkshopM6Phase.Conflicted : WorkshopM6Phase.Rejected,
                status = conflict ? WorkshopM6Status.Conflicted : WorkshopM6Status.Rejected,
                errorCode = first.code,
                verdict = first.verdict,
                message = first.message
            };
        }

        static WorkshopM6Result Conflict(string operationId, WorkshopM6ErrorCode code, string message) =>
            new()
            {
                operationId = operationId ?? "",
                phase = WorkshopM6Phase.Conflicted,
                status = WorkshopM6Status.Conflicted,
                errorCode = code,
                verdict = WorkshopM6ScopeVerdict.RejectedSourceConflict,
                message = message
            };

        /// <summary>Canonical request fingerprint — excludes the fingerprint field itself.</summary>
        public static string RequestFingerprint(WorkshopM6Request request)
        {
            var copy = JsonUtility.FromJson<WorkshopM6Request>(JsonUtility.ToJson(request));
            copy.requestFingerprint = "";
            copy.operationId = ""; // identity is not part of intent
            return WorkshopPaths.Hash(JsonUtility.ToJson(copy));
        }

        void SetVerificationFingerprint(WorkshopM6TxContext ctx)
        {
            ctx.Receipt.verificationFingerprint = ctx.PostSave != null
                ? MapEditorAdminM6Diff.Compute(ctx.Baseline, ctx.PostSave).fingerprint
                : ctx.Receipt.diffFingerprint;
        }

        void Persist(WorkshopM6Receipt receipt, WorkshopM6Phase phase)
        {
            receipt.phase = phase;
            receipt.terminal = false;
            receipt.status = WorkshopM6Status.Running;
            receipt.errorCode = WorkshopM6ErrorCode.None;
            receipt.message = "Running: " + phase;
            receipt.updatedUtc = ports.Clock.UtcNow();
            ports.Receipts.Save(receipt);
        }

        static bool IsConflict(WorkshopM6ErrorCode code) =>
            code is WorkshopM6ErrorCode.SourceConflict or WorkshopM6ErrorCode.DependencyConflict
                or WorkshopM6ErrorCode.WriterLeaseLost or WorkshopM6ErrorCode.OperationConflict;

        public static WorkshopM6Result ToResult(WorkshopM6Receipt receipt) => new()
        {
            operationId = receipt.operationId,
            phase = receipt.phase,
            status = receipt.status,
            errorCode = receipt.errorCode,
            verdict = receipt.verdict,
            message = receipt.message,
            receiptKind = receipt.receiptKind,
            sourcePath = receipt.sourcePath,
            sourceHashBefore = receipt.sourceHashBefore,
            sourceHashAfter = receipt.sourceHashAfter,
            writtenHashBefore = receipt.writtenHashBefore,
            savedHashAfter = receipt.savedHashAfter,
            requestFingerprint = receipt.requestFingerprint,
            diffFingerprint = receipt.diffFingerprint,
            verificationFingerprint = receipt.verificationFingerprint,
            targetId = receipt.targetId,
            idMap = receipt.idMap ?? new List<WorkshopM6IdMapping>(),
            createdUtc = receipt.createdUtc,
            updatedUtc = receipt.updatedUtc,
            writerOwner = receipt.writerOwner,
            reconciled = receipt.reconciled,
            recoveredPath = receipt.recoveredPath,
            undoRestored = receipt.undoRestored
        };

        static WorkshopM6Result Failed(WorkshopM6Receipt receipt, WorkshopM6ErrorCode code, string message) =>
            new()
            {
                operationId = receipt?.operationId ?? "",
                phase = WorkshopM6Phase.Failed,
                status = WorkshopM6Status.Failed,
                errorCode = code,
                message = message
            };
    }
}
