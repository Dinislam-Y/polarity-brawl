using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.VisualMapAdminM1.Editor;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// M6A contract/diff/validation/fault-matrix coverage. The lifecycle tests run on
    /// fully fake ports (in-memory source bytes, fabricated snapshots, counting
    /// executor) so every fault point is exercised without scene churn; integration
    /// coverage on real scenes lives in MapEditorAdminM6IntegrationEditModeTests.
    /// </summary>
    public sealed class MapEditorAdminM6EditModeTests
    {
        string receiptsRoot;
        WorkshopM6FileReceipts receipts;

        [SetUp]
        public void SetUp()
        {
            MapEditorAdminM6Faults.Disarm();
            receiptsRoot = Path.Combine(Path.GetTempPath(), "m6a-tests-" + Guid.NewGuid().ToString("N"));
            receipts = new WorkshopM6FileReceipts(rootOverride: receiptsRoot);
        }

        [TearDown]
        public void TearDown()
        {
            MapEditorAdminM6Faults.Disarm();
            if (Directory.Exists(receiptsRoot)) Directory.Delete(receiptsRoot, true);
        }

        // ---------- fakes ----------

        sealed class FakeSource : IWorkshopM6SourceStore
        {
            public readonly Dictionary<string, byte[]> Bytes = new(StringComparer.Ordinal);
            public int Writes;
            public bool Exists(string path) => Bytes.ContainsKey(path);
            public byte[] Read(string path) => Bytes.TryGetValue(path, out var b) ? b : null;
            public void WriteAtomic(string path, byte[] bytes) { Bytes[path] = bytes; Writes++; }
            public string HashOf(string path) =>
                Bytes.TryGetValue(path, out var b) ? WorkshopPaths.HashBytes(b) : null;
            public void Reimport(string path) { }
        }

        sealed class FakeScenes : IWorkshopM6SceneAccess
        {
            public Func<string, WorkshopM6AuthoringSnapshot> Saved;
            public WorkshopM6AuthoringSnapshot Captured;
            public string DirtyPath;
            public int SavedCaptures;
            public bool TryGetDirtyLoadedScene(out string scenePath)
            { scenePath = DirtyPath; return !string.IsNullOrEmpty(DirtyPath); }
            public WorkshopM6AuthoringSnapshot CaptureSaved(string path, string hash, out Scene opened)
            {
                SavedCaptures++;
                opened = default;
                return Saved?.Invoke(path) ?? new WorkshopM6AuthoringSnapshot
                    { sourcePath = path, sourceHash = hash };
            }
            public WorkshopM6AuthoringSnapshot CaptureScene(Scene scene) =>
                Captured ?? new WorkshopM6AuthoringSnapshot();
            public GameObject FindIn(Scene scene, string objectKey) => null;
        }

        sealed class FakeLease : IWorkshopM6Lease
        {
            public string HeldBy;
            public string HeldScene;
            public Action OnClaim;
            public string ActiveOwner => HeldBy;
            public string ActiveScenePath => HeldScene;
            public bool Claim(string owner, string scenePath, out string reason)
            {
                if (HeldBy != null && (!string.Equals(HeldBy, owner, StringComparison.Ordinal) ||
                                       !string.Equals(HeldScene, scenePath, StringComparison.Ordinal)))
                { reason = "held by " + HeldBy + " @ " + HeldScene; return false; }
                HeldBy = owner; HeldScene = scenePath; reason = null;
                OnClaim?.Invoke();
                return true;
            }
            public void RequireOwned(string owner, string scenePath)
            {
                if (HeldBy != owner || HeldScene != scenePath)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                        "lease mismatch", WorkshopM6ScopeVerdict.RejectedLeaseLost);
            }
            public IDisposable AsWriter(string owner) => new Writer(this, owner);
            public void Release(string owner)
            {
                if (HeldBy != owner) return;
                HeldBy = null; HeldScene = null;
            }
            sealed class Writer : IDisposable
            {
                readonly FakeLease lease; readonly string owner;
                public Writer(FakeLease lease, string owner) { this.lease = lease; this.owner = owner; }
                public void Dispose() { }
            }
        }

        sealed class FakeExecutor : IWorkshopM6ScopeExecutor
        {
            public int Applies, Saves, Reopens, Verifies;
            public bool MutateSourceOnSave = true;
            public bool BreakSave;
            public bool WriteBeforeThrow;
            public string OverrideWrittenPath;
            public Action<WorkshopM6TxContext> AfterApply;
            public WorkshopM6SaveScope Scope { get; }
            public FakeExecutor(WorkshopM6SaveScope scope) { Scope = scope; }
            public string WrittenPath(WorkshopM6TxContext ctx) =>
                OverrideWrittenPath ?? ctx.Request.sourcePath;
            public void Apply(WorkshopM6TxContext ctx)
            {
                Applies++;
                var mapEntry = (ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>())
                    .FirstOrDefault(c => c.kind == WorkshopM6ChangeKind.SetMapSettings);
                var payload = mapEntry == null ? null :
                    JsonUtility.FromJson<WorkshopM6MapPayload>(mapEntry.payloadJson);
                if (ctx.Ports.Scenes is FakeScenes scenes && payload != null)
                    scenes.Captured = Snapshot(payload.spawn);
                ctx.Ports.Faults.Hit(WorkshopM6FaultPoint.DuringApply, ctx.Receipt);
                AfterApply?.Invoke(ctx);
            }
            public void Save(WorkshopM6TxContext ctx)
            {
                Saves++;
                string path = ctx.SavedAssetPath ?? ctx.Request.sourcePath;
                if (WriteBeforeThrow)
                    ctx.Ports.Source.WriteAtomic(path,
                        System.Text.Encoding.UTF8.GetBytes("partial:" + ctx.Receipt.operationId));
                if (BreakSave) throw new InvalidOperationException("simulated save failure");
                if (MutateSourceOnSave)
                    ctx.Ports.Source.WriteAtomic(path,
                        System.Text.Encoding.UTF8.GetBytes("saved:" + ctx.Receipt.operationId));
            }
            public void Reopen(WorkshopM6TxContext ctx) => Reopens++;
            public void Cleanup(WorkshopM6TxContext ctx) { }
            public void Verify(WorkshopM6TxContext ctx)
            {
                Verifies++;
                // Semantic check: our saves always write "saved:<opId>" bytes, so verify
                // passes iff the persisted content carries our marker. An external write
                // fails verification — that is what the recovery probe relies on.
                string path = ctx.SavedAssetPath ?? ctx.Request.sourcePath;
                byte[] bytes = ctx.Ports.Source.Read(path);
                if (bytes == null || !System.Text.Encoding.UTF8.GetString(bytes).Contains("saved:"))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                        "Persisted content does not carry this operation's write.");
                if (ctx.Ports.Scenes is FakeScenes scenes)
                    ctx.PostSave = scenes.Captured;
            }
        }

        sealed class FaultingReceipts : IWorkshopM6Receipts
        {
            readonly IWorkshopM6Receipts inner;
            public bool ThrowOnReconciledSaveOnce;
            public bool ThrowOnDeleteBackupOnce;
            public int DeleteBackupCalls;

            public FaultingReceipts(IWorkshopM6Receipts inner) =>
                this.inner = inner ?? throw new ArgumentNullException(nameof(inner));

            public WorkshopM6Receipt Load(string operationId) => inner.Load(operationId);
            public bool Exists(string operationId) => inner.Exists(operationId);
            public List<WorkshopM6Receipt> Pending() => inner.Pending();

            public void Save(WorkshopM6Receipt receipt)
            {
                if (ThrowOnReconciledSaveOnce && receipt != null && receipt.terminal &&
                    receipt.reconciled)
                {
                    ThrowOnReconciledSaveOnce = false;
                    throw new IOException("simulated reconciled-receipt persistence failure");
                }
                inner.Save(receipt);
            }

            public void DeleteBackup(string operationId)
            {
                DeleteBackupCalls++;
                if (ThrowOnDeleteBackupOnce)
                {
                    ThrowOnDeleteBackupOnce = false;
                    throw new IOException("simulated backup cleanup failure");
                }
                inner.DeleteBackup(operationId);
            }
        }

        sealed class ThrowOnceReconciler : IWorkshopM6Reconciler
        {
            public int Calls;
            public void Reconcile(WorkshopM6Receipt receipt)
            {
                Calls++;
                if (Calls == 1) throw new InvalidOperationException("projection interrupted");
                receipt.reconciled = true;
            }
        }

        sealed class FixedClock : IWorkshopM6Clock
        {
            public int Tick;
            public string UtcNow() => "2026-01-01T00:00:" + (Tick++ % 60).ToString("00") + "Z";
        }

        sealed class Ports
        {
            public FakeSource Source = new();
            public FakeScenes Scenes = new();
            public FakeLease Lease = new();
            public FakeExecutor Executor = new(WorkshopM6SaveScope.Map);
            public WorkshopM6Ports Inner;
            public MapEditorAdminM6Transaction Tx;

            public Ports(MapEditorAdminM6EditModeTests host)
            {
                Source.Bytes["Assets/Maps/T.unity"] = System.Text.Encoding.UTF8.GetBytes("original");
                Scenes.Saved = _ => Snapshot(Vector2.zero);
                Scenes.Captured = Snapshot(Vector2.zero);
                Inner = new WorkshopM6Ports
                {
                    Clock = new FixedClock(),
                    Receipts = host.receipts,
                    Lease = Lease,
                    Source = Source,
                    Scenes = Scenes,
                    Faults = new MapEditorAdminM6Faults.Hook(),
                    Reconciler = null,
                    Executors = { [WorkshopM6SaveScope.Map] = Executor }
                };
                Tx = new MapEditorAdminM6Transaction(Inner);
            }

            /// <summary>A brand-new coordinator over the same stores — the domain-reload boundary.</summary>
            public MapEditorAdminM6Transaction FreshTx() => new(Inner);
        }

        static WorkshopM6Request Request(string opId, string hash = null) => new()
        {
            operationId = opId,
            scope = WorkshopM6SaveScope.Map,
            sourcePath = "Assets/Maps/T.unity",
            sourceHash = hash,
            targetId = "map",
            changes = new List<WorkshopM6ChangeEntry>
            {
                new()
                {
                    kind = WorkshopM6ChangeKind.SetMapSettings, targetId = "map",
                    payloadJson = JsonUtility.ToJson(new WorkshopM6MapPayload { spawn = new Vector2(1, 2) })
                }
            }
        };

        static string HashOf(string s) => WorkshopPaths.HashBytes(System.Text.Encoding.UTF8.GetBytes(s));

        static WorkshopM6AuthoringSnapshot Snapshot(Vector2 spawn) => new()
        {
            sourcePath = "Assets/Maps/T.unity",
            objects = new List<WorkshopM6ObjectSnapshot>(),
            map = new WorkshopM6MapSnapshot
            {
                spawn = spawn,
                replenishments = new List<WorkshopM6ReplenishmentEntry>(),
                turns = new List<WorkshopM6TurnSnapshot>(),
                routes = new List<WorkshopM6RouteSnapshot>()
            }
        };

        // ---------- contracts ----------

        [Test]
        public void LegacyServiceReceiptWithoutKind_IsMigratedOnLoad()
        {
            var request = new WorkshopM6ServiceRequest
            {
                operationId = "legacy-service-receipt",
                command = WorkshopM6ServiceCommand.ResetTest
            };
            var legacy = new WorkshopM6Receipt
            {
                operationId = request.operationId,
                receiptKind = WorkshopM6ReceiptKind.ServiceCommand,
                phase = WorkshopM6Phase.Created,
                status = WorkshopM6Status.Pending,
                requestJson = JsonUtility.ToJson(request),
                requestFingerprint = WorkshopPaths.Hash(JsonUtility.ToJson(
                    new WorkshopM6ServiceRequest
                    {
                        operationId = "",
                        command = request.command,
                        scenePath = request.scenePath,
                        confirmRecoveryPurge = request.confirmRecoveryPurge,
                        recoveredName = request.recoveredName
                    })),
                createdUtc = DateTime.UtcNow.ToString("O"),
                updatedUtc = DateTime.UtcNow.ToString("O")
            };
            Directory.CreateDirectory(receipts.ReceiptsDir);
            string raw = JsonUtility.ToJson(legacy)
                .Replace("\"receiptKind\":1,", "")
                .Replace(",\"receiptKind\":1", "");
            File.WriteAllText(receipts.ReceiptPath(request.operationId), raw);

            var loaded = receipts.Load(request.operationId);

            Assert.AreEqual(WorkshopM6ReceiptKind.ServiceCommand, loaded.receiptKind);
            var resumed = MapEditorAdminM6Recovery.Resume(request.operationId, receipts);
            Assert.AreEqual(WorkshopM6Status.Completed, resumed.status, resumed.message);
            Assert.AreEqual(WorkshopM6ReceiptKind.ServiceCommand, resumed.receiptKind);
        }

        [Test]
        public void Receipt_SurvivesJsonRoundTrip()
        {
            var receipt = new WorkshopM6Receipt
            {
                operationId = "op1", phase = WorkshopM6Phase.Verified,
                scope = WorkshopM6SaveScope.Instance, sourcePath = "Assets/M.unity",
                sourceHashBefore = "abc", savedHashAfter = "def",
                idMap = new List<WorkshopM6IdMapping>
                    { new() { localId = "d1", savedId = "s1", kind = "draft" } }
            };
            var restored = JsonUtility.FromJson<WorkshopM6Receipt>(JsonUtility.ToJson(receipt));
            Assert.AreEqual(WorkshopM6Phase.Verified, restored.phase);
            Assert.AreEqual(WorkshopM6SaveScope.Instance, restored.scope);
            Assert.AreEqual("s1", restored.idMap[0].savedId);
        }

        [Test]
        public void Validation_BadOperationId_IsTyped()
        {
            var ports = new Ports(this);
            var request = Request("bad id!");
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidIdentifier, result.errorCode);
        }

        [Test]
        public void Validation_NonFinitePayload_IsRejectedBeforeMutation()
        {
            var ports = new Ports(this);
            var request = Request("nf");
            request.changes[0] = new WorkshopM6ChangeEntry
            {
                kind = WorkshopM6ChangeKind.SetInstanceTransform, targetId = "body:x",
                payloadJson = JsonUtility.ToJson(new WorkshopM6TransformPayload
                    { position = new Vector3(float.NaN, 0, 0) })
            };
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.NonFiniteValue, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        // ---------- diff ----------

        [Test]
        public void Diff_DeterministicOrderAndFingerprint()
        {
            var before = SnapshotWith(("body:a", "p1"), ("body:b", "p2"));
            var after = SnapshotWith(("body:a", "p9"), ("body:c", "p3"));
            var first = MapEditorAdminM6Diff.Compute(before, after);
            var second = MapEditorAdminM6Diff.Compute(before, after);
            Assert.AreEqual(first.fingerprint, second.fingerprint);
            var keys = first.rows.Select(r => r.key).ToList();
            Assert.AreEqual(keys.OrderBy(k => k, StringComparer.Ordinal).ToList(), keys);
            Assert.IsTrue(first.rows.Any(r => r.kind == WorkshopM6DiffKind.ObjectRemoved));
            Assert.IsTrue(first.rows.Any(r => r.kind == WorkshopM6DiffKind.ObjectAdded));
        }

        [Test]
        public void Diff_NoOp_HasEmptyStableFingerprint()
        {
            var a = SnapshotWith(("body:a", "p1"));
            var diff = MapEditorAdminM6Diff.Compute(a, a);
            Assert.IsTrue(diff.IsEmpty);
            Assert.AreEqual(diff.fingerprint, MapEditorAdminM6Diff.Compute(a, a).fingerprint);
        }

        [Test]
        public void Diff_UnexpectedRows_AreDetected()
        {
            var declared = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
                { new() { objectKey = "body:a", kind = WorkshopM6DiffKind.Transform, field = "f" } } };
            var observed = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "body:a", kind = WorkshopM6DiffKind.Transform, field = "f" },
                new() { objectKey = "body:neighbour", kind = WorkshopM6DiffKind.FieldValue, field = "g" },
                new() { objectKey = "body:a", kind = WorkshopM6DiffKind.ExternalReferenceAppeared, field = "h" }
            } };
            var unexpected = MapEditorAdminM6Diff.Unexpected(declared, observed);
            Assert.AreEqual(2, unexpected.Count);
        }

        static WorkshopM6AuthoringSnapshot SnapshotWith(params (string key, string fp)[] objects) => new()
        {
            sourcePath = "Assets/Maps/T.unity",
            objects = objects.Select(o => new WorkshopM6ObjectSnapshot
                { objectKey = o.key, objectKind = "body", fingerprint = o.fp }).ToList()
        };

        // ---------- lifecycle + faults ----------

        [Test]
        public void Submit_HappyPath_CompletesAndIsIdempotent()
        {
            var ports = new Ports(this);
            var request = Request("happy", HashOf("original"));
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, result.status);
            Assert.AreEqual(WorkshopM6Phase.Completed, result.phase);
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
            Assert.AreEqual(1, ports.Executor.Verifies);
            // Duplicate submission returns the stored receipt — no re-apply.
            var again = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, again.status);
            Assert.AreEqual(1, ports.Executor.Applies);
        }

        [Test]
        public void Submit_SourceConflict_PreservesSourceAndDraft()
        {
            var ports = new Ports(this);
            var result = ports.Tx.Submit(Request("conflict", "stale-hash"));
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
            Assert.AreEqual(HashOf("original"), ports.Source.HashOf("Assets/Maps/T.unity"));
        }

        [Test]
        public void Submit_LeaseHeld_IsConflictNotOverwrite()
        {
            var ports = new Ports(this);
            ports.Lease.HeldBy = "someone-else";
            var result = ports.Tx.Submit(Request("lease", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.WriterLeaseLost, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Saves);
        }

        static readonly WorkshopM6FaultPoint[] AllFaults =
        {
            WorkshopM6FaultPoint.BeforeValidation, WorkshopM6FaultPoint.AfterValidation,
            WorkshopM6FaultPoint.BeforeApply, WorkshopM6FaultPoint.DuringApply,
            WorkshopM6FaultPoint.AfterApplyBeforeSave, WorkshopM6FaultPoint.AfterSaveBeforeReopen,
            WorkshopM6FaultPoint.AfterReopenBeforeVerify, WorkshopM6FaultPoint.AfterVerifyBeforeReceipt
        };

        [Test]
        public void FaultMatrix_EveryPoint_ResumesToCompletedWithoutDoubleWrite()
        {
            foreach (var point in AllFaults)
            {
                var ports = new Ports(this);
                var request = Request("fault-" + point, HashOf("original"));
                MapEditorAdminM6Faults.Arm(point);
                var interrupted = ports.Tx.Submit(request);
                Assert.AreNotEqual(WorkshopM6Status.Completed, interrupted.status,
                    "fault " + point + " should interrupt");
                MapEditorAdminM6Faults.Disarm();
                // A fresh coordinator over the same stores simulates the process/domain boundary.
                var resumed = ports.FreshTx().Resume(request.operationId);
                Assert.AreEqual(WorkshopM6Status.Completed, resumed.status, "resume after " + point);
                Assert.IsTrue(receipts.Load(request.operationId).terminal, "receipt terminal " + point);
                // Past SourceSaved a resume must never re-apply or re-save.
                if (point is WorkshopM6FaultPoint.AfterSaveBeforeReopen
                    or WorkshopM6FaultPoint.AfterReopenBeforeVerify
                    or WorkshopM6FaultPoint.AfterVerifyBeforeReceipt)
                {
                    Assert.AreEqual(1, ports.Executor.Applies, "re-apply at " + point);
                    Assert.AreEqual(1, ports.Executor.Saves, "re-save at " + point);
                }
            }
        }

        [Test]
        public void Fault_AfterVerifyBeforeReceipt_ResumeCompletesWithoutReapply()
        {
            var ports = new Ports(this);
            var request = Request("postverify", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.AfterVerifyBeforeReceipt);
            ports.Tx.Submit(request);
            MapEditorAdminM6Faults.Disarm();
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
            var resumed = ports.Tx.Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Completed, resumed.status);
            Assert.AreEqual(1, ports.Executor.Applies, "resume must not re-apply");
            Assert.AreEqual(1, ports.Executor.Saves, "resume must not re-save");
            Assert.AreEqual(2, ports.Executor.Verifies);
        }

        [Test]
        public void Fault_AtValidation_LeavesSourceUntouched()
        {
            var ports = new Ports(this);
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.BeforeValidation);
            var result = ports.Tx.Submit(Request("preval", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Running, result.status);
            Assert.AreEqual(HashOf("original"), ports.Source.HashOf("Assets/Maps/T.unity"));
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        [Test]
        public void Fault_DuringRollback_SurfacesRollbackFailed()
        {
            var ports = new Ports(this);
            // Force a real apply failure so the rollback path runs, then fault inside it.
            ports.Scenes.Captured = null; // baseline stays empty
            var request = Request("rb-fault", HashOf("original"));
            request.changes[0] = new WorkshopM6ChangeEntry
            {
                kind = WorkshopM6ChangeKind.SetPhysics, targetId = "body:missing",
                payloadJson = JsonUtility.ToJson(new WorkshopM6PhysicsPayload
                    { physics = new WorkshopPhysicsDescriptor { mass = 1 } })
            };
            // Validation of targets happens on the baseline — give it a resolvable object
            // so the failure lands inside Apply, not earlier.
            ports.Scenes.Saved = _ => new WorkshopM6AuthoringSnapshot
            {
                sourcePath = "Assets/Maps/T.unity",
                objects = { new WorkshopM6ObjectSnapshot { objectKey = "body:missing", objectKind = "body" } }
            };
            ports.Executor.MutateSourceOnSave = true;
            // Make apply throw: fake executor does not throw on its own, so use a fault at
            // DuringApply to exit mid-apply, then resume with a failing executor path —
            // simpler: directly exercise Rollback through DuringRollback on a broken save.
            ports.Executor.BreakSave = true;
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.DuringRollback);
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Failed, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.RollbackFailed, result.errorCode);
            Assert.IsTrue(receipts.Load(request.operationId).terminal);
        }

        [Test]
        public void SaveFailure_RollsBackAndRestoresBytes()
        {
            var ports = new Ports(this);
            ports.Executor.BreakSave = true; // throws inside Save, after apply ran
            var result = ports.Tx.Submit(Request("save-fail", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.RolledBack, result.status);
            Assert.AreEqual(HashOf("original"), ports.Source.HashOf("Assets/Maps/T.unity"),
                "rollback must leave the source bytes identical");
            Assert.IsTrue(receipts.Load("save-fail").terminal);
        }

        [Test]
        public void Resume_MissingReceipt_IsTypedFailure()
        {
            var ports = new Ports(this);
            var result = ports.Tx.Resume("does-not-exist");
            Assert.AreEqual(WorkshopM6Status.Failed, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidRequest, result.errorCode);
        }

        [Test]
        public void Resume_ExternallyModifiedSource_IsConflict()
        {
            var ports = new Ports(this);
            var request = Request("race", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.BeforeApply);
            ports.Tx.Submit(request);
            MapEditorAdminM6Faults.Disarm();
            // An external writer lands between the stop and the retry.
            ports.Source.Bytes["Assets/Maps/T.unity"] =
                System.Text.Encoding.UTF8.GetBytes("external-write");
            var resumed = ports.Tx.Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Conflicted, resumed.status);
            Assert.AreEqual(0, ports.Executor.Saves, "must not overwrite an external write");
        }

        // ---------- correction regressions ----------

        [Test]
        public void InvalidOperationId_NeverCreatesReceiptPath()
        {
            var ports = new Ports(this);
            var result = ports.Tx.Submit(Request("../escape", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidIdentifier, result.errorCode);
            Assert.IsFalse(Directory.Exists(receipts.ReceiptsDir),
                "invalid operationId must be rejected before receipt path construction");
        }

        [Test]
        public void CorruptReceipt_IsTypedAndNeverOverwritten()
        {
            Directory.CreateDirectory(receipts.ReceiptsDir);
            string path = receipts.ReceiptPath("corrupt");
            const string broken = "{ definitely-not-json";
            File.WriteAllText(path, broken);
            var result = new Ports(this).Tx.Resume("corrupt");
            Assert.AreEqual(WorkshopM6Status.Failed, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.ReceiptCorrupt, result.errorCode);
            Assert.AreEqual(broken, File.ReadAllText(path));
        }

        [Test]
        public void OperationId_DifferentIntentConflictsWithoutReapply()
        {
            var ports = new Ports(this);
            var first = Request("same-op", HashOf("original"));
            Assert.AreEqual(WorkshopM6Status.Completed, ports.Tx.Submit(first).status);
            var changed = Request("same-op", HashOf("original"));
            changed.changes[0].payloadJson = JsonUtility.ToJson(
                new WorkshopM6MapPayload { spawn = new Vector2(9, 9) });
            var conflict = ports.Tx.Submit(changed);
            Assert.AreEqual(WorkshopM6Status.Conflicted, conflict.status);
            Assert.AreEqual(WorkshopM6ErrorCode.OperationConflict, conflict.errorCode);
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
        }

        [Test]
        public void SemanticNoOp_WritesNoSourceAndDeletesBackup()
        {
            var ports = new Ports(this);
            var request = Request("no-op", HashOf("original"));
            request.changes[0].payloadJson = JsonUtility.ToJson(
                new WorkshopM6MapPayload { spawn = Vector2.zero });
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.NoChanges, result.errorCode);
            Assert.AreEqual(0, ports.Source.Writes);
            Assert.IsFalse(File.Exists(receipts.BackupPath(request.operationId)));
            Assert.IsTrue(string.IsNullOrEmpty(receipts.Load(request.operationId).backupPath));
        }

        [Test]
        public void MatchingBorrowedLease_IsPreserved()
        {
            var ports = new Ports(this);
            ports.Lease.HeldBy = MapEditorAdminM1Controller.WriterOwner;
            ports.Lease.HeldScene = "Assets/Maps/T.unity";
            var result = ports.Tx.Submit(Request("borrowed", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(MapEditorAdminM1Controller.WriterOwner, ports.Lease.HeldBy);
            Assert.AreEqual("Assets/Maps/T.unity", ports.Lease.HeldScene);
        }

        [Test]
        public void MatchingOwnerDifferentSource_IsConflictAndLeaseSurvives()
        {
            var ports = new Ports(this);
            ports.Lease.HeldBy = MapEditorAdminM1Controller.WriterOwner;
            ports.Lease.HeldScene = "Assets/Maps/Other.unity";
            var result = ports.Tx.Submit(Request("wrong-source", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.WriterLeaseLost, result.errorCode);
            Assert.AreEqual(MapEditorAdminM1Controller.WriterOwner, ports.Lease.HeldBy);
            Assert.AreEqual("Assets/Maps/Other.unity", ports.Lease.HeldScene);
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        [Test]
        public void SourceChangedDuringLeaseClaim_ConflictsBeforeApply()
        {
            var ports = new Ports(this);
            ports.Lease.OnClaim = () => ports.Source.Bytes["Assets/Maps/T.unity"] =
                System.Text.Encoding.UTF8.GetBytes("external-under-lock");
            var result = ports.Tx.Submit(Request("claim-race", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
            Assert.AreEqual("external-under-lock",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read("Assets/Maps/T.unity")));
            Assert.IsFalse(File.Exists(receipts.BackupPath("claim-race")),
                "unused pre-apply backup must not leak");
        }

        [Test]
        public void DependencyChangedDuringLeaseClaim_ConflictsBeforeApply()
        {
            var ports = new Ports(this);
            const string dependency = "Assets/Data/Dep.asset";
            ports.Source.Bytes[dependency] = System.Text.Encoding.UTF8.GetBytes("dep-v1");
            var request = Request("dep-race", HashOf("original"));
            request.dependencies.Add(new WorkshopSourceStamp
                { path = dependency, hash = HashOf("dep-v1") });
            ports.Lease.OnClaim = () => ports.Source.Bytes[dependency] =
                System.Text.Encoding.UTF8.GetBytes("dep-v2");
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.DependencyConflict, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        [Test]
        public void SavedAssetChangedDuringResumeClaim_IsConflictWithoutReopen()
        {
            var ports = new Ports(this);
            var request = Request("resume-race", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.AfterSaveBeforeReopen);
            Assert.AreEqual(WorkshopM6Status.Running, ports.Tx.Submit(request).status);
            MapEditorAdminM6Faults.Disarm();
            ports.Lease.OnClaim = () => ports.Source.Bytes[request.sourcePath] =
                System.Text.Encoding.UTF8.GetBytes("external-after-save");
            var result = ports.FreshTx().Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Reopens);
            Assert.AreEqual("external-after-save",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)));
            Assert.IsTrue(File.Exists(receipts.BackupPath(request.operationId)),
                "committed-save conflict keeps recovery backup");
        }

        [Test]
        public void DirtyLoadedScene_RejectsBeforeMutation()
        {
            var ports = new Ports(this);
            ports.Scenes.DirtyPath = "Assets/Maps/UnsavedNeighbour.unity";
            var result = ports.Tx.Submit(Request("dirty-scene", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ScopeVerdict.RejectedSimulationState, result.verdict);
            Assert.AreEqual(0, ports.Executor.Applies);
            Assert.AreEqual(HashOf("original"), ports.Source.HashOf("Assets/Maps/T.unity"));
        }

        [Test]
        public void UnsafeDependencyPath_IsRejectedBeforeSceneAccess()
        {
            var ports = new Ports(this);
            var request = Request("unsafe-dependency", HashOf("original"));
            request.dependencies.Add(new WorkshopSourceStamp
                { path = "../outside.asset", hash = "x" });
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidPath, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        [Test]
        public void UnsafePrefabTargetPath_IsRejectedBeforeSceneAccess()
        {
            var ports = new Ports(this);
            ports.Inner.Executors[WorkshopM6SaveScope.Prefab] =
                new FakeExecutor(WorkshopM6SaveScope.Prefab);
            var request = Request("unsafe-prefab", HashOf("original"));
            request.scope = WorkshopM6SaveScope.Prefab;
            request.targetId = "body:x";
            request.targetIds = new List<string> { "body:x" };
            request.changes = new List<WorkshopM6ChangeEntry>
            {
                new() { kind = WorkshopM6ChangeKind.SavePrefabSource,
                    targetPath = "../outside.prefab" },
                new() { kind = WorkshopM6ChangeKind.SetInstanceTransform,
                    targetId = "body:x", payloadJson = JsonUtility.ToJson(
                        new WorkshopM6TransformPayload { position = Vector3.one }) }
            };
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidPath, result.errorCode);
        }

        [Test]
        public void FieldCoverage_PositionDoesNotAuthorizeRotation()
        {
            var declared = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "body:a", kind = WorkshopM6DiffKind.Transform,
                    field = "transform.position" }
            } };
            var position = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "body:a", kind = WorkshopM6DiffKind.Transform,
                    field = "|UnityEngine.Transform|0|m_LocalPosition" }
            } };
            var rotation = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "body:a", kind = WorkshopM6DiffKind.Transform,
                    field = "|UnityEngine.Transform|0|m_LocalRotation" }
            } };
            Assert.IsEmpty(MapEditorAdminM6Diff.Unexpected(declared, position));
            Assert.AreEqual(1, MapEditorAdminM6Diff.Unexpected(declared, rotation).Count,
                "declared position must not authorize an undeclared rotation");
        }

        [Test]
        public void MapSaveNormalization_DoesNotAuthorizeBodyNeighbour()
        {
            var declared = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "scope", kind = WorkshopM6DiffKind.SaveScope,
                    field = "saveScope", after = "Map:map" }
            } };
            var observed = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { objectKey = "session", kind = WorkshopM6DiffKind.FieldValue,
                    field = "registry" },
                new() { objectKey = "body:neighbour", kind = WorkshopM6DiffKind.Transform,
                    field = "|UnityEngine.Transform|0|m_LocalPosition" }
            } };
            Assert.AreEqual(2, MapEditorAdminM6Diff.Unexpected(declared, observed).Count);
            var normalized = MapEditorAdminM6Diff.Unexpected(declared, observed, true);
            Assert.AreEqual(1, normalized.Count);
            Assert.AreEqual("body:neighbour", normalized[0].objectKey);
        }

        [Test]
        public void Rollback_RestoresActualWrittenAsset_NotSourceScene()
        {
            var ports = new Ports(this);
            const string written = "Assets/Data/Profile.asset";
            ports.Source.Bytes[written] = System.Text.Encoding.UTF8.GetBytes("profile-v1");
            ports.Executor.OverrideWrittenPath = written;
            ports.Executor.WriteBeforeThrow = true;
            ports.Executor.BreakSave = true;
            ports.Executor.MutateSourceOnSave = false;
            var request = Request("asset-rollback", HashOf("original"));
            request.dependencies.Add(new WorkshopSourceStamp
                { path = written, hash = HashOf("profile-v1") });
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.RolledBack, result.status, result.message);
            Assert.AreEqual("profile-v1",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(written)));
            Assert.AreEqual("original",
                System.Text.Encoding.UTF8.GetString(
                    ports.Source.Read("Assets/Maps/T.unity")));
        }

        [Test]
        public void PendingDirtyScene_RemainsResumableUntilExplicitReload()
        {
            var ports = new Ports(this);
            var request = Request("pending-dirty", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.BeforeApply);
            Assert.AreEqual(WorkshopM6Status.Running, ports.Tx.Submit(request).status);
            MapEditorAdminM6Faults.Disarm();
            ports.Scenes.DirtyPath = request.sourcePath;
            var blocked = ports.FreshTx().Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Running, blocked.status);
            Assert.AreEqual(WorkshopM6ErrorCode.RecoveryRequired, blocked.errorCode);
            Assert.AreEqual(1, ports.Tx.Pending().Count);
            ports.Scenes.DirtyPath = null; // explicit ReloadSource equivalent in the fake port
            var completed = ports.FreshTx().Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Completed, completed.status, completed.message);
            Assert.AreEqual(0, ports.Tx.Pending().Count);
        }

        [Test]
        public void RecoveryProbe_LeaseRaceConflictsWithoutReopen()
        {
            var ports = new Ports(this);
            var request = Request("probe-race", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.AfterApplyBeforeSave);
            Assert.AreEqual(WorkshopM6Status.Running, ports.Tx.Submit(request).status);
            MapEditorAdminM6Faults.Disarm();
            ports.Source.Bytes[request.sourcePath] =
                System.Text.Encoding.UTF8.GetBytes("saved:probe-race");
            ports.Lease.OnClaim = () => ports.Source.Bytes[request.sourcePath] =
                System.Text.Encoding.UTF8.GetBytes("external-during-probe");
            var result = ports.FreshTx().Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Reopens);
            Assert.AreEqual("external-during-probe",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)));
        }

        [Test]
        public void LeaseLostAfterApply_DoesNotOverwriteExternalBytes()
        {
            var ports = new Ports(this);
            var request = Request("lease-lost-after-apply", HashOf("original"));
            ports.Executor.AfterApply = _ =>
            {
                ports.Lease.HeldBy = "external-writer";
                ports.Lease.HeldScene = request.sourcePath;
                ports.Source.Bytes[request.sourcePath] =
                    System.Text.Encoding.UTF8.GetBytes("external-write");
            };

            var result = ports.Tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.WriterLeaseLost, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Saves, "Save must not run after lease loss.");
            Assert.AreEqual("external-write",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)),
                "Rollback must never overwrite bytes owned by the new writer.");
        }

        [Test]
        public void ReceiptContextTamper_IsTypedCorruptionAndNeverApplies()
        {
            var ports = new Ports(this);
            var request = Request("tampered-context", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.BeforeApply);
            Assert.AreEqual(WorkshopM6Status.Running, ports.Tx.Submit(request).status);
            MapEditorAdminM6Faults.Disarm();

            var receipt = receipts.Load(request.operationId);
            var baseline = JsonUtility.FromJson<WorkshopM6AuthoringSnapshot>(receipt.baselineJson);
            baseline.map.spawn = new Vector2(999, 999);
            receipt.baselineJson = JsonUtility.ToJson(baseline); // keep the old context hash
            receipts.Save(receipt);
            string corruptEvidence = File.ReadAllText(receipts.ReceiptPath(request.operationId));

            var result = ports.FreshTx().Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Failed, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.ReceiptCorrupt, result.errorCode);
            Assert.AreEqual(0, ports.Executor.Applies);
            Assert.AreEqual("original",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)));
            Assert.AreEqual(corruptEvidence,
                File.ReadAllText(receipts.ReceiptPath(request.operationId)),
                "Typed corruption must not overwrite the original durable evidence.");
        }

        [Test]
        public void ReceiptKinds_CannotCrossSaveAndServicePipelines()
        {
            var service = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                { operationId = "kind-service", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
            Assert.AreEqual(WorkshopM6Status.Completed, service.status);
            Assert.AreEqual(WorkshopM6ReceiptKind.ServiceCommand, service.receiptKind);
            var savePorts = new Ports(this);
            var saveConflict = savePorts.Tx.Submit(Request("kind-service", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Conflicted, saveConflict.status);
            Assert.AreEqual(WorkshopM6ErrorCode.OperationConflict, saveConflict.errorCode);
            Assert.AreEqual(0, savePorts.Executor.Applies);

            var save = savePorts.Tx.Submit(Request("kind-save", HashOf("original")));
            Assert.AreEqual(WorkshopM6Status.Completed, save.status);
            Assert.AreEqual(WorkshopM6ReceiptKind.SaveTransaction, save.receiptKind);
            var serviceConflict = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                { operationId = "kind-save", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
            Assert.AreEqual(WorkshopM6Status.Conflicted, serviceConflict.status);
            Assert.AreEqual(WorkshopM6ErrorCode.OperationConflict, serviceConflict.errorCode);
        }

        [Test]
        public void ResumePending_RoutesServiceReceiptOnlyThroughServicePipeline()
        {
            var request = new WorkshopM6ServiceRequest
                { operationId = "service-pump", command = WorkshopM6ServiceCommand.ResetTest };
            Assert.AreEqual(WorkshopM6Status.Completed,
                MapEditorAdminM6Recovery.Dispatch(request, receipts).status);
            var pending = receipts.Load(request.operationId);
            pending.phase = WorkshopM6Phase.Created;
            pending.status = WorkshopM6Status.Pending;
            pending.terminal = false;
            pending.reconciled = false;
            receipts.Save(pending);

            var savePorts = new Ports(this);
            Assert.IsEmpty(savePorts.Tx.ResumePending(),
                "save coordinator must not parse a service request as WorkshopM6Request");
            Assert.IsFalse(receipts.Load(request.operationId).terminal);
            var serviceResults = MapEditorAdminM6Recovery.ResumePending(receipts);
            Assert.AreEqual(1, serviceResults.Count);
            Assert.AreEqual(WorkshopM6Status.Completed, serviceResults[0].status);
            Assert.AreEqual(2, receipts.Load(request.operationId).attempts);
            Assert.AreEqual(0, savePorts.Executor.Applies);
        }

        [Test]
        public void RecoveryProbe_PersistsVerificationAndBothAssetHashes()
        {
            var ports = new Ports(this);
            var request = Request("probe-fingerprint", HashOf("original"));
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.AfterApplyBeforeSave);
            Assert.AreEqual(WorkshopM6Status.Running, ports.Tx.Submit(request).status);
            MapEditorAdminM6Faults.Disarm();
            ports.Source.Bytes[request.sourcePath] =
                System.Text.Encoding.UTF8.GetBytes("saved:probe-fingerprint");
            ports.Scenes.Captured = Snapshot(new Vector2(1, 2));

            var result = ports.FreshTx().Resume(request.operationId);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.IsFalse(string.IsNullOrEmpty(result.verificationFingerprint));
            Assert.AreEqual(ports.Source.HashOf(request.sourcePath), result.sourceHashAfter);
            Assert.AreEqual(ports.Source.HashOf(request.sourcePath), result.savedHashAfter);
            Assert.AreEqual(1, ports.Executor.Reopens);
            Assert.AreEqual(1, ports.Executor.Verifies);
        }

        [Test]
        public void PrefabOrProfileWrite_KeepsSceneHashSeparateFromWrittenAssetHash()
        {
            var ports = new Ports(this);
            const string written = "Assets/Data/Profile.asset";
            ports.Source.Bytes[written] = System.Text.Encoding.UTF8.GetBytes("profile-v1");
            ports.Executor.OverrideWrittenPath = written;
            var request = Request("separate-hashes", HashOf("original"));
            request.dependencies.Add(new WorkshopSourceStamp
                { path = written, hash = HashOf("profile-v1") });

            var result = ports.Tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(HashOf("original"), result.sourceHashAfter);
            Assert.AreEqual(HashOf("saved:separate-hashes"), result.savedHashAfter);
            Assert.AreNotEqual(result.sourceHashAfter, result.savedHashAfter);
        }

        [Test]
        public void ReconciliationFailure_RemainsRetryableWithoutReapplyingSave()
        {
            var ports = new Ports(this);
            var reconciler = new ThrowOnceReconciler();
            ports.Inner.Reconciler = reconciler;
            var request = Request("reconcile-retry", HashOf("original"));

            var first = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, first.status);
            Assert.IsFalse(first.reconciled);
            Assert.AreEqual(1, reconciler.Calls);
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
            Assert.IsTrue(File.Exists(receipts.BackupPath(request.operationId)),
                "backup stays until projections are durably reconciled");

            var second = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, second.status);
            Assert.IsTrue(second.reconciled);
            Assert.AreEqual(2, reconciler.Calls);
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
            Assert.IsFalse(File.Exists(receipts.BackupPath(request.operationId)));
        }

        [Test]
        public void ReconciledReceiptPersistenceFailure_NeverRollsBackCompletedSource()
        {
            var ports = new Ports(this);
            var faulting = new FaultingReceipts(receipts)
                { ThrowOnReconciledSaveOnce = true };
            ports.Inner.Receipts = faulting;
            ports.Tx = new MapEditorAdminM6Transaction(ports.Inner);
            var request = Request("reconcile-store-fail", HashOf("original"));

            var first = ports.Tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, first.status, first.message);
            Assert.IsFalse(first.reconciled);
            StringAssert.Contains("persistence pending", first.message);
            Assert.AreEqual("saved:reconcile-store-fail",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)));
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);

            var retried = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, retried.status, retried.message);
            Assert.IsTrue(retried.reconciled);
            Assert.AreEqual(1, ports.Executor.Applies,
                "terminal receipt retry must not re-apply the source");
            Assert.AreEqual(1, ports.Executor.Saves,
                "terminal receipt retry must not save the source twice");
        }

        [Test]
        public void BackupCleanupFailure_NeverRollsBackCompletedSource()
        {
            var ports = new Ports(this);
            var faulting = new FaultingReceipts(receipts)
                { ThrowOnDeleteBackupOnce = true };
            ports.Inner.Receipts = faulting;
            ports.Tx = new MapEditorAdminM6Transaction(ports.Inner);
            var request = Request("backup-cleanup-fail", HashOf("original"));

            var first = ports.Tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, first.status, first.message);
            Assert.IsTrue(first.reconciled);
            StringAssert.Contains("Backup cleanup pending", first.message);
            Assert.AreEqual("saved:backup-cleanup-fail",
                System.Text.Encoding.UTF8.GetString(ports.Source.Read(request.sourcePath)));
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
            Assert.AreEqual(1, faulting.DeleteBackupCalls);

            var retried = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, retried.status, retried.message);
            Assert.AreEqual(2, faulting.DeleteBackupCalls);
            Assert.AreEqual(1, ports.Executor.Applies);
            Assert.AreEqual(1, ports.Executor.Saves);
        }

        [Test]
        public void CustomCameraFalse_DeclaresResetAndPortraitFields()
        {
            var baseline = Snapshot(Vector2.zero);
            baseline.map.customCamera = true;
            baseline.map.cameraSize = 22f;
            baseline.map.cameraAngles = new Vector3(30, 20, 0);
            baseline.map.cameraOffset = new Vector3(1, 2, 3);
            baseline.map.cameraDamping = .8f;
            var request = Request("camera-reset");
            request.changes[0].payloadJson = JsonUtility.ToJson(new WorkshopM6MapPayload
            {
                spawn = Vector2.zero,
                customCamera = false,
                cameraSize = 99f,
                cameraAngles = new Vector3(50, 50, 0),
                cameraOffset = Vector3.one * 99f,
                cameraDamping = 1f
            });
            var declared = MapEditorAdminM6Diff.Declare(request, baseline);
            var observed = new WorkshopM6Diff { rows = new List<WorkshopM6DiffRow>
            {
                new() { kind = WorkshopM6DiffKind.MapSetting, objectKey = "map",
                    field = "customCamera", before = "1", after = "0" },
                new() { kind = WorkshopM6DiffKind.FieldValue, objectKey = "camera",
                    field = "|PolarityBrawl.Runtime.ArenaFollowCamera|0|portraitOrthographicSize",
                    before = "30", after = "17.5" },
                new() { kind = WorkshopM6DiffKind.FieldValue, objectKey = "camera",
                    field = "|PolarityBrawl.Runtime.ArenaFollowCamera|0|portraitRelativeOffset",
                    before = "x", after = "y" }
            } };
            Assert.IsEmpty(MapEditorAdminM6Diff.Unexpected(declared, observed),
                "camera reset must authorize both landscape and portrait fields");
            Assert.IsTrue(declared.rows.Any(r => r.objectKey == "map" &&
                r.field == "customCamera" && r.after == "0"));
        }

        [Test]
        public void MissingPlacementPrefab_IsRejectedBeforeSceneCapture()
        {
            var ports = new Ports(this);
            var request = Request("missing-prefab", HashOf("original"));
            request.changes = new List<WorkshopM6ChangeEntry>
            {
                new()
                {
                    kind = WorkshopM6ChangeKind.PlaceObject,
                    targetId = "draft:new",
                    payloadJson = JsonUtility.ToJson(new WorkshopM6PlacePayload
                    {
                        sourceGuid = "00000000000000000000000000000000",
                        position = Vector3.zero,
                        rotation = Quaternion.identity,
                        scale = Vector3.one,
                        active = true
                    })
                }
            };
            var result = ports.Tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Rejected, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.UnresolvedReference, result.errorCode);
            Assert.AreEqual(0, ports.Scenes.SavedCaptures);
            Assert.AreEqual(0, ports.Executor.Applies);
        }

        // ---------- 20-cycle stability ----------

        [Test]
        public void TwentyCycles_NoDuplicateReceiptsOrLeaks()
        {
            var ports = new Ports(this);
            for (int i = 0; i < 20; i++)
            {
                var request = Request("cycle-" + i, HashOf("original"));
                var result = ports.Tx.Submit(request);
                Assert.AreEqual(WorkshopM6Status.Completed, result.status, "cycle " + i);
                // restore source bytes for the next cycle (fresh save target)
                ports.Source.Bytes["Assets/Maps/T.unity"] =
                    System.Text.Encoding.UTF8.GetBytes("original");
            }
            Assert.AreEqual(20, ports.Executor.Applies);
            Assert.AreEqual(0, ports.Tx.Pending().Count);
            Assert.AreEqual(20, Directory.GetFiles(receipts.ReceiptsDir, "*.json").Length);
        }

        // ---------- recovery commands ----------

        [Test]
        public void ServiceCommands_ResetDoesNotDeleteDraft_DiscardRequiresFlag()
        {
            string draftDir = WorkshopPaths.DraftRoot;
            Directory.CreateDirectory(draftDir);
            string draftPath = WorkshopDocument.DraftPath;
            bool preExisting = File.Exists(draftPath);
            if (!preExisting) File.WriteAllText(draftPath, "{}");
            try
            {
                var reset = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                    { operationId = "reset-t", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
                Assert.AreEqual(WorkshopM6Status.Completed, reset.status);
                Assert.IsTrue(File.Exists(draftPath), "ResetTest must not touch the draft");

                var noFlag = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                    { operationId = "discard-1", command = WorkshopM6ServiceCommand.DiscardDraft }, receipts);
                Assert.AreEqual(WorkshopM6Status.Failed, noFlag.status);
                Assert.IsTrue(File.Exists(draftPath), "DiscardDraft without flag must not delete");
                Assert.AreEqual(WorkshopM6ErrorCode.InvalidRequest, noFlag.errorCode);
            }
            finally
            {
                if (!preExisting && File.Exists(draftPath)) File.Delete(draftPath);
            }
        }

        [Test]
        public void ServiceCommands_IdempotentOnOperationId()
        {
            var first = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                { operationId = "svc-same", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
            var second = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                { operationId = "svc-same", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
            Assert.AreEqual(first.status, second.status);
        }

        [Test]
        public void ServiceCommand_NonTerminalReceiptResumesAfterProcessStop()
        {
            var request = new WorkshopM6ServiceRequest
                { operationId = "svc-resume", command = WorkshopM6ServiceCommand.ResetTest };
            var first = MapEditorAdminM6Recovery.Dispatch(request, receipts);
            Assert.AreEqual(WorkshopM6Status.Completed, first.status);

            var interrupted = receipts.Load(request.operationId);
            interrupted.phase = WorkshopM6Phase.Created;
            interrupted.status = WorkshopM6Status.Pending;
            interrupted.errorCode = WorkshopM6ErrorCode.None;
            interrupted.terminal = false;
            receipts.Save(interrupted);

            var resumed = MapEditorAdminM6Recovery.Dispatch(request, receipts);
            Assert.AreEqual(WorkshopM6Status.Completed, resumed.status, resumed.message);
            Assert.AreEqual(2, receipts.Load(request.operationId).attempts);
        }

        [Test]
        public void ServiceReceipt_CorruptRequestIsTypedAndEvidenceIsPreserved()
        {
            var request = new WorkshopM6ServiceRequest
                { operationId = "svc-corrupt", command = WorkshopM6ServiceCommand.ResetTest };
            Assert.AreEqual(WorkshopM6Status.Completed,
                MapEditorAdminM6Recovery.Dispatch(request, receipts).status);
            var corrupt = receipts.Load(request.operationId);
            corrupt.phase = WorkshopM6Phase.Created;
            corrupt.status = WorkshopM6Status.Pending;
            corrupt.terminal = false;
            corrupt.requestJson = "{not-json";
            receipts.Save(corrupt);
            string evidence = File.ReadAllText(receipts.ReceiptPath(request.operationId));

            var result = MapEditorAdminM6Recovery.Resume(request.operationId, receipts);

            Assert.AreEqual(WorkshopM6Status.Failed, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.ReceiptCorrupt, result.errorCode);
            Assert.AreEqual(evidence, File.ReadAllText(receipts.ReceiptPath(request.operationId)),
                "Corrupt service evidence must not be rewritten.");
        }

        [Test]
        public void ServiceReceipt_UnsupportedPendingPhaseDoesNotExecuteOrRewrite()
        {
            var request = new WorkshopM6ServiceRequest
                { operationId = "svc-bad-phase", command = WorkshopM6ServiceCommand.ResetTest };
            Assert.AreEqual(WorkshopM6Status.Completed,
                MapEditorAdminM6Recovery.Dispatch(request, receipts).status);
            var corrupt = receipts.Load(request.operationId);
            corrupt.phase = WorkshopM6Phase.Applying;
            corrupt.status = WorkshopM6Status.Running;
            corrupt.terminal = false;
            receipts.Save(corrupt);
            string evidence = File.ReadAllText(receipts.ReceiptPath(request.operationId));
            int attempts = corrupt.attempts;

            var result = MapEditorAdminM6Recovery.Dispatch(request, receipts);

            Assert.AreEqual(WorkshopM6Status.Failed, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.ReceiptCorrupt, result.errorCode);
            Assert.AreEqual(evidence, File.ReadAllText(receipts.ReceiptPath(request.operationId)));
            Assert.AreEqual(attempts, receipts.Load(request.operationId).attempts);
        }

        [Test]
        public void ServiceOperationId_DifferentIntentConflicts()
        {
            var first = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                { operationId = "svc-conflict", command = WorkshopM6ServiceCommand.ResetTest }, receipts);
            Assert.AreEqual(WorkshopM6Status.Completed, first.status);
            var second = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
            {
                operationId = "svc-conflict",
                command = WorkshopM6ServiceCommand.DiscardDraft,
                confirmRecoveryPurge = true
            }, receipts);
            Assert.AreEqual(WorkshopM6Status.Conflicted, second.status);
            Assert.AreEqual(WorkshopM6ErrorCode.OperationConflict, second.errorCode);
        }

        // ---------- release boundary ----------

        [Test]
        public void ReleaseBoundary_M6TypesLiveInEditorAssembly()
        {
            Assert.IsTrue(typeof(MapEditorAdminM6).Assembly.GetName().Name.Contains("Editor"),
                "M6A must live in an Editor-only assembly");
            Assert.IsTrue(typeof(MapEditorAdminM6Faults).Assembly == typeof(MapEditorAdminM6).Assembly,
                "fault seam must share the Editor assembly");
            var runtimeAsm = typeof(PolarityBrawl.Runtime.RuntimeCollectibleBody).Assembly;
            Assert.IsNull(runtimeAsm.GetType("PolarityBrawl.VisualMapAdminM1.Editor.MapEditorAdminM6"),
                "runtime assembly must not see M6A types");
        }

        [Test]
        public void ReleaseBoundary_ReceiptsAndBackupsLiveOutsideAssets()
        {
            Assert.IsFalse(receipts.ReceiptsDir.Replace('\\', '/').Contains("/Assets/"),
                "receipts must not live under Assets");
            Assert.IsFalse(receipts.BackupsDir.Replace('\\', '/').Contains("/Assets/"),
                "backups must not live under Assets");
            StringAssert.Contains("UserSettings", new WorkshopM6FileReceipts().ReceiptsDir);
            var error = Assert.Throws<WorkshopM6Exception>(() =>
                new WorkshopM6FileReceipts(rootOverride:
                    Path.Combine(Application.dataPath, "ForbiddenM6Receipts")));
            Assert.AreEqual(WorkshopM6ErrorCode.InvalidPath, error.Code);
        }
    }
}
