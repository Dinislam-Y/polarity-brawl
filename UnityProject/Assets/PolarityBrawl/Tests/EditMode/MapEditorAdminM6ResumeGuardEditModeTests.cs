using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PolarityBrawl.VisualMapAdminM1.Editor;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// M6B variant-1 prerequisite coverage: a denied replay of the guarded
    /// destructive service commands (ReloadSource / DiscardDraft) must return the
    /// typed in-memory Pending + ResumeApprovalRequired result and must not touch
    /// durable receipt bytes, receipt identity, the attempt count, the source
    /// scene, the writer lease, or any command effect. Exercises all three public
    /// replay routes — ResumePending, Resume(operationId), and duplicate
    /// Dispatch — across the approval conditions the guard actually implements:
    /// absent registration, denying/null/throwing approvals, unclean or
    /// unprovable receipt inventory, and staleness introduced during the
    /// approval review. Malformed stored payloads stay on the pre-existing
    /// ReceiptCorrupt path and are deliberately not mixed into these cases.
    /// </summary>
    public sealed class MapEditorAdminM6ResumeGuardEditModeTests
    {
        string receiptsRoot;
        WorkshopM6FileReceipts receipts;
        string tempFolder;
        string scenePath;
        string sceneHash;
        object guardToken;
        int guardCalls;

        [SetUp]
        public void SetUp()
        {
            MapEditorAdminM6Faults.Disarm();
            // The replay inventory validates every receipts-path component:
            // Path.GetTempPath() fails closed on macOS (/var is a reparse
            // point), so the fixture lives under the project Temp folder —
            // a fully resolvable chain of ordinary directories.
            receiptsRoot = Path.GetFullPath(Path.Combine("Temp",
                "m6a-guard-" + Guid.NewGuid().ToString("N")));
            receipts = new WorkshopM6FileReceipts(rootOverride: receiptsRoot);
            tempFolder = "Assets/PolarityBrawl/Tests/TempGuard_" +
                         Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(tempFolder);
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            scenePath = tempFolder + "/Guard.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, scenePath));
            sceneHash = WorkshopPaths.FileHash(scenePath);
            guardToken = new object();
            guardCalls = 0;
        }

        [TearDown]
        public void TearDown()
        {
            MapEditorAdminM6Faults.Disarm();
            MapEditorAdminM6ResumeGuard.Unregister(guardToken);
            MapEditorAdminM1State.ClearAll();
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            MapEditorAdminM5State.ClearAll();
            WorkshopJournal.Clear();
            WorkshopWriteLease.Release(WorkshopWriteLease.ActiveOwner);
            if (Directory.Exists(receiptsRoot)) Directory.Delete(receiptsRoot, true);
            if (!string.IsNullOrEmpty(tempFolder))
                AssetDatabase.DeleteAsset(tempFolder);
        }

        // ---------- fakes ----------

        sealed class CountingLease : IWorkshopM6Lease
        {
            public bool GrantClaims;
            public int ClaimCalls;
            public int ReleaseCalls;
            public string ActiveOwner { get; private set; }
            public string ActiveScenePath { get; private set; }
            // Invoked inside Claim. For an admitted replay Dispatch holds its
            // ReplayAdmission across the whole command execution, so callbacks
            // here observe the real in-flight window between the approval
            // boundary and the persisted outcome.
            public Action OnClaim;

            public bool Claim(string owner, string scene, out string reason)
            {
                ClaimCalls++;
                if (!GrantClaims)
                {
                    reason = "lease denied by test fixture";
                    return false;
                }
                ActiveOwner = owner;
                ActiveScenePath = scene;
                reason = null;
                OnClaim?.Invoke();
                return true;
            }

            public void RequireOwned(string owner, string scene)
            {
                if (ActiveOwner != owner || ActiveScenePath != scene)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                        "fixture lease is not bound to this owner and source");
            }

            public IDisposable AsWriter(string owner) => new NoopWriter();

            public void Release(string owner)
            {
                ReleaseCalls++;
                if (ActiveOwner != owner) return;
                ActiveOwner = null;
                ActiveScenePath = null;
            }

            sealed class NoopWriter : IDisposable { public void Dispose() { } }
        }

        sealed class FakeReceipts : IWorkshopM6Receipts
        {
            public readonly WorkshopM6Receipt Receipt;
            public int SaveCalls;

            public FakeReceipts(WorkshopM6Receipt receipt) => Receipt = receipt;

            public WorkshopM6Receipt Load(string operationId) =>
                operationId == Receipt.operationId ? Receipt : null;
            public void Save(WorkshopM6Receipt receipt) => SaveCalls++;
            public bool Exists(string operationId) => Load(operationId) != null;
            public List<WorkshopM6Receipt> Pending() => Receipt.terminal
                ? new List<WorkshopM6Receipt>()
                : new List<WorkshopM6Receipt> { Receipt };
            public void DeleteBackup(string operationId) { }
        }

        // ---------- helpers ----------

        WorkshopM6ServiceRequest GuardedRequest(string operationId,
            WorkshopM6ServiceCommand command, bool confirmPurge = false) => new()
        {
            operationId = operationId,
            command = command,
            scenePath = scenePath,
            confirmRecoveryPurge = confirmPurge
        };

        static WorkshopM6Receipt PendingReceipt(WorkshopM6ServiceRequest request) => new()
        {
            operationId = request.operationId,
            receiptKind = WorkshopM6ReceiptKind.ServiceCommand,
            phase = WorkshopM6Phase.Created,
            status = WorkshopM6Status.Pending,
            terminal = false,
            errorCode = WorkshopM6ErrorCode.None,
            requestFingerprint = MapEditorAdminM6Recovery.ServiceFingerprint(request),
            requestJson = JsonUtility.ToJson(request),
            writerOwner = MapEditorAdminM1Controller.WriterOwner,
            createdUtc = "2026-09-24T00:00:00.0000000Z",
            updatedUtc = "2026-09-24T00:00:00.0000000Z",
            attempts = 1
        };

        string SeedPendingReceipt(WorkshopM6ServiceRequest request)
        {
            receipts.Save(PendingReceipt(request));
            return File.ReadAllText(receipts.ReceiptPath(request.operationId));
        }

        void AssertDenied(WorkshopM6Result result, WorkshopM6ServiceRequest request,
            string durableBefore, CountingLease lease)
        {
            Assert.AreEqual(WorkshopM6Status.Pending, result.status,
                "denied replay must stay pending: " + result.message);
            Assert.AreEqual(WorkshopM6Phase.Created, result.phase, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ResumeApprovalRequired,
                result.errorCode, result.message);
            Assert.AreEqual(request.operationId, result.operationId);
            Assert.AreEqual(WorkshopM6ReceiptKind.ServiceCommand, result.receiptKind);
            Assert.AreEqual(MapEditorAdminM6Recovery.ServiceFingerprint(request),
                result.requestFingerprint);
            Assert.AreEqual(durableBefore,
                File.ReadAllText(receipts.ReceiptPath(request.operationId)),
                "denial must not rewrite durable receipt bytes");
            var durable = receipts.Load(request.operationId);
            Assert.IsFalse(durable.terminal);
            Assert.AreEqual(1, durable.attempts,
                "denial must precede the attempt increment");
            Assert.AreEqual(WorkshopM6Status.Pending, durable.status);
            Assert.AreEqual(0, lease.ClaimCalls,
                "denial must precede writer lease acquisition");
            Assert.AreEqual(0, lease.ReleaseCalls);
            Assert.AreEqual(sceneHash, WorkshopPaths.FileHash(scenePath),
                "denial must not reopen or rewrite the source scene");
        }

        static bool IsDiscard(WorkshopM6ServiceCommand command) =>
            command == WorkshopM6ServiceCommand.DiscardDraft;

        // DiscardDraft purges WorkshopDocument.DraftPath on the executed path.
        // Tests that may reach the effect (approved replays, or a regression
        // running unfixed code) keep the exact prior draft state either way.
        static void WithPreservedRecoveryDraft(Action body)
        {
            string draftPath = WorkshopDocument.DraftPath;
            bool preExisting = File.Exists(draftPath);
            string prior = preExisting ? File.ReadAllText(draftPath) : null;
            try { body(); }
            finally
            {
                if (preExisting) File.WriteAllText(draftPath, prior);
                else if (File.Exists(draftPath)) File.Delete(draftPath);
            }
        }

        // ---------- absent approval: no registered guard ----------

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_DuplicateDispatch_NoRegisteredGuard_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-no-reg-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
        }

        // ---------- denying / absent / throwing approvals ----------

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_DuplicateDispatch_GuardDenies_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-deny-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                return WorkshopM6ResumeGuardDecision.Deny("owner has not confirmed");
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(1, guardCalls);
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_DuplicateDispatch_NullDecision_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-null-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                return null;
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(1, guardCalls);
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_DuplicateDispatch_ThrowingGuard_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-throw-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                throw new InvalidOperationException("approval pipeline fault");
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(1, guardCalls);
        }

        // ---------- unclean or unprovable receipt inventory ----------

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_ForeignStoreEntry_BlocksBeforeApproval(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-foreign-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            File.WriteAllText(Path.Combine(receipts.ReceiptsDir, "stray.tmp"), "junk");
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(0, guardCalls,
                "an unclean inventory must block before the approval callback");
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_NonFileReceiptStore_FailsClosed(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-fake-store-" + command, command,
                confirmPurge: IsDiscard(command));
            var pending = PendingReceipt(request);
            var fake = new FakeReceipts(pending);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, fake, lease);

            Assert.AreEqual(WorkshopM6Status.Pending, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ResumeApprovalRequired,
                result.errorCode, result.message);
            Assert.AreEqual(0, fake.SaveCalls,
                "denial must not write the receipt through the store");
            Assert.AreEqual(1, pending.attempts,
                "denial must precede the attempt increment");
            Assert.AreEqual(0, lease.ClaimCalls);
            Assert.AreEqual(0, guardCalls,
                "a store that cannot prove a complete inventory blocks before approval");
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_SecondPendingReceipt_BlocksReplay(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-second-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var other = GuardedRequest("guard-other-" + command,
                WorkshopM6ServiceCommand.ResetTest);
            string otherBefore = SeedPendingReceipt(other);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(otherBefore,
                File.ReadAllText(receipts.ReceiptPath(other.operationId)),
                "the blocking receipt must also stay untouched");
            Assert.AreEqual(0, guardCalls);
        }

        // ---------- staleness introduced during the approval review ----------

        [Test]
        public void DeniedReplay_ReceiptMutatedDuringApproval_StaysDenied()
        {
            var request = GuardedRequest("guard-mutated",
                WorkshopM6ServiceCommand.ReloadSource);
            SeedPendingReceipt(request);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                var tampered = receipts.Load(request.operationId);
                tampered.attempts = 99;
                receipts.Save(tampered);
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            Assert.AreEqual(WorkshopM6Status.Pending, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ResumeApprovalRequired,
                result.errorCode, result.message);
            var durable = receipts.Load(request.operationId);
            Assert.AreEqual(99, durable.attempts,
                "denial preserves the durable receipt as it actually is on disk");
            Assert.IsFalse(durable.terminal);
            Assert.AreEqual(0, lease.ClaimCalls);
            Assert.AreEqual(1, guardCalls);
        }

        [Test]
        public void DeniedReplay_ReceiptDeletedDuringApproval_StaysDenied()
        {
            var request = GuardedRequest("guard-deleted",
                WorkshopM6ServiceCommand.ReloadSource);
            SeedPendingReceipt(request);
            var lease = new CountingLease();
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                File.Delete(receipts.ReceiptPath(request.operationId));
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            Assert.AreEqual(WorkshopM6Status.Pending, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ResumeApprovalRequired,
                result.errorCode, result.message);
            Assert.IsFalse(File.Exists(receipts.ReceiptPath(request.operationId)),
                "denial must not resurrect the deleted durable receipt");
            Assert.AreEqual(0, lease.ClaimCalls);
            Assert.AreEqual(1, guardCalls);
        }

        [Test]
        public void DeniedReplay_RegistrationSupersededDuringApproval_StaysDenied()
        {
            var request = GuardedRequest("guard-superseded",
                WorkshopM6ServiceCommand.ReloadSource);
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();
            bool unregisteredDuringReview = false;
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
            {
                guardCalls++;
                unregisteredDuringReview =
                    MapEditorAdminM6ResumeGuard.Unregister(guardToken);
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            Assert.IsTrue(unregisteredDuringReview,
                "fixture must revoke the registration inside the review");
            AssertDenied(result, request, durableBefore, lease);
            Assert.AreEqual(1, guardCalls);
        }

        // ---------- admission hold while a replay is in flight ----------

        // After approval is granted, Dispatch holds its ReplayAdmission across
        // attempts++, lease acquisition, command effects, and the outcome write.
        // The injected lease Claim runs inside that admitted window: owner
        // Unregister and same-owner Register refresh must be refused until the
        // replay completes, and a foreign token must never move the
        // registration. Public Dispatch only — no internal Grant call.

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void Admission_InFlight_OwnerUnregisterAndRefresh_RefusedUntilCompletion(
            WorkshopM6ServiceCommand command)
        {
            WithPreservedRecoveryDraft(() =>
            {
                var request = GuardedRequest("inflight-owner-" + command, command,
                    confirmPurge: IsDiscard(command));
                SeedPendingReceipt(request);
                bool? unregisteredInFlight = null;
                bool? refreshedInFlight = null;
                var lease = new CountingLease
                {
                    GrantClaims = true,
                    OnClaim = () =>
                    {
                        unregisteredInFlight =
                            MapEditorAdminM6ResumeGuard.Unregister(guardToken);
                        refreshedInFlight = MapEditorAdminM6ResumeGuard.Register(
                            guardToken, _ => WorkshopM6ResumeGuardDecision.Approve());
                    }
                };
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken,
                    _ => WorkshopM6ResumeGuardDecision.Approve()));

                var result = MapEditorAdminM6Recovery.Dispatch(request,
                    receipts, lease);

                Assert.AreEqual(WorkshopM6Status.Completed, result.status,
                    result.message);
                Assert.IsTrue(unregisteredInFlight.HasValue,
                    "the fixture must run inside the admitted replay window");
                Assert.IsFalse(unregisteredInFlight.Value,
                    "owner Unregister must be refused while the replay is in flight");
                Assert.IsFalse(refreshedInFlight.Value,
                    "owner Register refresh must be refused while the replay is in flight");
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Unregister(guardToken),
                    "after the replay completes the owner can unregister again");
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken,
                    _ => WorkshopM6ResumeGuardDecision.Approve()),
                    "after the replay completes the owner can register again");
            });
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void Admission_InFlight_ForeignToken_CannotReplaceOwnerRegistration(
            WorkshopM6ServiceCommand command)
        {
            WithPreservedRecoveryDraft(() =>
            {
                var request = GuardedRequest("inflight-foreign-" + command, command,
                    confirmPurge: IsDiscard(command));
                SeedPendingReceipt(request);
                var foreign = new object();
                bool? foreignRegistered = null;
                bool? foreignUnregistered = null;
                var lease = new CountingLease
                {
                    GrantClaims = true,
                    OnClaim = () =>
                    {
                        foreignRegistered = MapEditorAdminM6ResumeGuard.Register(
                            foreign, _ => WorkshopM6ResumeGuardDecision.Approve());
                        foreignUnregistered =
                            MapEditorAdminM6ResumeGuard.Unregister(foreign);
                    }
                };
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken,
                    _ => WorkshopM6ResumeGuardDecision.Approve()));

                var result = MapEditorAdminM6Recovery.Dispatch(request,
                    receipts, lease);

                Assert.AreEqual(WorkshopM6Status.Completed, result.status,
                    result.message);
                Assert.IsTrue(foreignRegistered.HasValue,
                    "the fixture must run inside the admitted replay window");
                Assert.IsFalse(foreignRegistered.Value,
                    "a foreign token must not replace the owner registration");
                Assert.IsFalse(foreignUnregistered.Value,
                    "a foreign token must not unregister the owner registration");
                // The owner's registration is still the installed one.
                Assert.IsFalse(MapEditorAdminM6ResumeGuard.Register(foreign,
                    _ => WorkshopM6ResumeGuardDecision.Approve()),
                    "a foreign token must not replace the owner registration " +
                    "after the replay either");
                Assert.IsFalse(MapEditorAdminM6ResumeGuard.Unregister(foreign));
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Unregister(guardToken),
                    "the original owner registration survived the replay");
            });
        }

        // ---------- the other public replay routes ----------

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_Resume_NoRegisteredGuard_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-resume-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();

            var result = MapEditorAdminM6Recovery.Resume(request.operationId,
                receipts, lease);

            AssertDenied(result, request, durableBefore, lease);
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_ResumePending_NoRegisteredGuard_PreservesDurableState(
            WorkshopM6ServiceCommand command)
        {
            var request = GuardedRequest("guard-pump-" + command, command,
                confirmPurge: IsDiscard(command));
            string durableBefore = SeedPendingReceipt(request);
            var lease = new CountingLease();

            var results = MapEditorAdminM6Recovery.ResumePending(receipts, lease);

            Assert.AreEqual(1, results.Count);
            AssertDenied(results[0], request, durableBefore, lease);
        }

        // ---------- embedded identity laundering ----------

        // A durable receipt is keyed by its loaded operationId (A). Because
        // ServiceFingerprint excludes operationId by design, a receipt whose
        // embedded requestJson names a different operationId (B) still passes
        // the fingerprint check — yet dispatching that payload would create or
        // replay B without the approval bound to receipt A. Both resume entry
        // points must reject the mismatch on the typed corruption path instead:
        // the pending receipt stays byte-for-byte pending, no B receipt is
        // created, and no lease or effect runs.

        static WorkshopM6Receipt LaunderedReceipt(WorkshopM6ServiceRequest receiptRequest,
            WorkshopM6ServiceRequest embeddedRequest)
        {
            var receipt = PendingReceipt(receiptRequest);
            receipt.requestJson = JsonUtility.ToJson(embeddedRequest);
            return receipt;
        }

        void AssertLaunderingDenied(WorkshopM6Result result, string receiptId,
            string embeddedId, string durableBefore, CountingLease lease)
        {
            Assert.AreEqual(WorkshopM6Status.Failed, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ReceiptCorrupt, result.errorCode,
                result.message);
            Assert.AreEqual(receiptId, result.operationId);
            Assert.AreEqual(durableBefore,
                File.ReadAllText(receipts.ReceiptPath(receiptId)),
                "a laundered request must not rewrite the durable receipt");
            var durable = receipts.Load(receiptId);
            Assert.IsFalse(durable.terminal);
            Assert.AreEqual(1, durable.attempts,
                "a laundered request must not reach the attempt increment");
            Assert.AreEqual(WorkshopM6Status.Pending, durable.status);
            Assert.IsNull(receipts.Load(embeddedId),
                "no receipt for the laundered operationId may be created");
            Assert.IsFalse(File.Exists(receipts.ReceiptPath(embeddedId)));
            Assert.AreEqual(0, lease.ClaimCalls,
                "a laundered request must never reach the writer lease");
            Assert.AreEqual(0, lease.ReleaseCalls);
            Assert.AreEqual(0, guardCalls,
                "the approval callback must never evaluate a laundered dispatch");
            Assert.AreEqual(sceneHash, WorkshopPaths.FileHash(scenePath),
                "a laundered request must not reopen or rewrite the source scene");
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_Resume_EmbeddedOperationIdMismatch_FailsClosedWithoutDispatch(
            WorkshopM6ServiceCommand command)
        {
            WithPreservedRecoveryDraft(() =>
            {
                string receiptId = "laundered-a-" + command;
                string embeddedId = "laundered-b-" + command;
                var receiptRequest = GuardedRequest(receiptId, command,
                    confirmPurge: IsDiscard(command));
                var embedded = GuardedRequest(embeddedId, command,
                    confirmPurge: IsDiscard(command));
                receipts.Save(LaunderedReceipt(receiptRequest, embedded));
                string durableBefore =
                    File.ReadAllText(receipts.ReceiptPath(receiptId));
                var lease = new CountingLease { GrantClaims = true };
                // Even a registered approving guard cannot legitimize routing
                // the embedded foreign operationId through receipt A's resume.
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
                {
                    guardCalls++;
                    return WorkshopM6ResumeGuardDecision.Approve();
                }));

                var result = MapEditorAdminM6Recovery.Resume(receiptId,
                    receipts, lease);

                AssertLaunderingDenied(result, receiptId, embeddedId,
                    durableBefore, lease);
            });
        }

        [TestCase(WorkshopM6ServiceCommand.ReloadSource)]
        [TestCase(WorkshopM6ServiceCommand.DiscardDraft)]
        public void DeniedReplay_ResumePending_EmbeddedOperationIdMismatch_FailsClosedWithoutDispatch(
            WorkshopM6ServiceCommand command)
        {
            WithPreservedRecoveryDraft(() =>
            {
                string receiptId = "laundered-pa-" + command;
                string embeddedId = "laundered-pb-" + command;
                var receiptRequest = GuardedRequest(receiptId, command,
                    confirmPurge: IsDiscard(command));
                var embedded = GuardedRequest(embeddedId, command,
                    confirmPurge: IsDiscard(command));
                receipts.Save(LaunderedReceipt(receiptRequest, embedded));
                string durableBefore =
                    File.ReadAllText(receipts.ReceiptPath(receiptId));
                var lease = new CountingLease { GrantClaims = true };
                Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, _ =>
                {
                    guardCalls++;
                    return WorkshopM6ResumeGuardDecision.Approve();
                }));

                var results = MapEditorAdminM6Recovery.ResumePending(receipts, lease);

                Assert.AreEqual(1, results.Count);
                AssertLaunderingDenied(results[0], receiptId, embeddedId,
                    durableBefore, lease);
            });
        }

        // ---------- destructive effects stay cold ----------

        [Test]
        public void DeniedReplay_DiscardDraft_RecoveryDraftSurvives()
        {
            string draftPath = WorkshopDocument.DraftPath;
            Directory.CreateDirectory(WorkshopPaths.DraftRoot);
            bool preExisting = File.Exists(draftPath);
            string prior = preExisting ? File.ReadAllText(draftPath) : null;
            if (!preExisting) File.WriteAllText(draftPath, "{}");
            try
            {
                var request = GuardedRequest("guard-discard-keeps-draft",
                    WorkshopM6ServiceCommand.DiscardDraft, confirmPurge: true);
                string durableBefore = SeedPendingReceipt(request);
                var lease = new CountingLease();

                var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

                AssertDenied(result, request, durableBefore, lease);
                string expected = preExisting ? prior : "{}";
                Assert.AreEqual(expected, File.ReadAllText(draftPath),
                    "a denied DiscardDraft must not purge the recovery draft");
            }
            finally
            {
                if (!preExisting && File.Exists(draftPath)) File.Delete(draftPath);
            }
        }

        // ---------- approval still works, and callback input is a snapshot ----------

        [Test]
        public void ApprovedReplay_ReloadSource_CompletesAndContextIsDefensive()
        {
            var request = GuardedRequest("guard-approved",
                WorkshopM6ServiceCommand.ReloadSource);
            SeedPendingReceipt(request);
            var lease = new CountingLease { GrantClaims = true };
            int seenAttempts = -1;
            int seenApprovedEntries = -1;
            Assert.IsTrue(MapEditorAdminM6ResumeGuard.Register(guardToken, context =>
            {
                guardCalls++;
                seenAttempts = context.receipt.attempts;
                seenApprovedEntries = context.inventory.approvedNonterminal;
                // Mutating the defensive snapshot must not reach the live
                // receipt, the stored request, or the inventory verdict.
                context.receipt.attempts = 999;
                context.receipt.terminal = true;
                context.request.command = WorkshopM6ServiceCommand.ResetTest;
                context.inventory.allowed = false;
                return WorkshopM6ResumeGuardDecision.Approve();
            }));

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts, lease);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(WorkshopM6Phase.Completed, result.phase);
            var durable = receipts.Load(request.operationId);
            Assert.IsTrue(durable.terminal);
            Assert.AreEqual(2, durable.attempts,
                "context mutation must not reach the replayed receipt");
            Assert.AreEqual(WorkshopM6Status.Completed, durable.status);
            Assert.AreEqual(scenePath, durable.sourcePath,
                "the stored ReloadSource request, not the mutated context, drives the effect");
            Assert.AreEqual(sceneHash, durable.savedHashAfter);
            Assert.IsTrue(durable.reconciled);
            Assert.AreEqual(1, seenAttempts,
                "the context must show the durable pre-replay receipt");
            Assert.AreEqual(1, seenApprovedEntries,
                "the inventory must prove the approved pending receipt is present");
            Assert.AreEqual(1, lease.ClaimCalls);
            Assert.AreEqual(1, lease.ReleaseCalls);
            Assert.AreEqual(1, guardCalls);
        }

        // ---------- inventory contract used by the replay gate ----------

        [Test]
        public void ScanReceiptInventory_ApprovedReceiptMissingFromStore_Blocks()
        {
            var request = GuardedRequest("guard-absent-entry",
                WorkshopM6ServiceCommand.ReloadSource);
            SeedPendingReceipt(request);
            var durable = receipts.Load(request.operationId);
            var stored = JsonUtility.FromJson<WorkshopM6ServiceRequest>(
                durable.requestJson);
            File.Delete(receipts.ReceiptPath(request.operationId));

            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(
                stored, receipts, durable);

            Assert.IsFalse(inventory.allowed, inventory.reason);
            StringAssert.Contains("absent", inventory.reason);
        }
    }
}
