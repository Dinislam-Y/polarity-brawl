using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Dependency ports for the M6A transaction coordinator. The coordinator owns the
    /// phase machine and never touches Unity/IO directly — every side effect goes
    /// through one of these interfaces, so EditMode tests can substitute fakes and
    /// the release assembly contains no test seams.
    /// </summary>
    public interface IWorkshopM6Clock
    {
        string UtcNow();
    }

    /// <summary>Durable receipt store. One record per operationId, atomic writes.</summary>
    public interface IWorkshopM6Receipts
    {
        WorkshopM6Receipt Load(string operationId);
        void Save(WorkshopM6Receipt receipt);
        bool Exists(string operationId);
        List<WorkshopM6Receipt> Pending();
        void DeleteBackup(string operationId);
    }

    /// <summary>Single-writer lease over a source asset.</summary>
    public interface IWorkshopM6Lease
    {
        bool Claim(string owner, string scenePath, out string reason);
        void RequireOwned(string owner, string scenePath);
        IDisposable AsWriter(string owner);
        void Release(string owner);
        string ActiveOwner { get; }
        string ActiveScenePath { get; }
    }

    /// <summary>Raw source asset bytes — read, atomic write (rollback only), hash.</summary>
    public interface IWorkshopM6SourceStore
    {
        bool Exists(string path);
        byte[] Read(string path);
        void WriteAtomic(string path, byte[] bytes);
        string HashOf(string path);
        void Reimport(string path);
    }

    /// <summary>
    /// Scene access for capture/find. CaptureSaved opens the saved source scene and
    /// returns it as the transaction's live scene so baseline and apply share content.
    /// </summary>
    public interface IWorkshopM6SceneAccess
    {
        bool TryGetDirtyLoadedScene(out string scenePath);
        WorkshopM6AuthoringSnapshot CaptureSaved(string sourcePath, string sourceHash, out Scene opened);
        WorkshopM6AuthoringSnapshot CaptureScene(Scene scene);
        GameObject FindIn(Scene scene, string objectKey);
    }

    /// <summary>
    /// Per-scope write executor. Apply mutates the (executor-opened) live scene;
    /// Save persists the source asset; Reopen reloads the saved source; Verify
    /// performs semantic post-reopen checks and throws WorkshopM6Exception on mismatch.
    /// </summary>
    public interface IWorkshopM6ScopeExecutor
    {
        WorkshopM6SaveScope Scope { get; }
        /// <summary>Asset path this scope will write — resolved before the durable backup.</summary>
        string WrittenPath(WorkshopM6TxContext ctx);
        void Apply(WorkshopM6TxContext ctx);
        void Save(WorkshopM6TxContext ctx);
        void Reopen(WorkshopM6TxContext ctx);
        void Verify(WorkshopM6TxContext ctx);
        void Cleanup(WorkshopM6TxContext ctx);
    }

    /// <summary>Test-only fault seam. Production wiring uses the null implementation.</summary>
    public interface IWorkshopM6Faults
    {
        void Hit(WorkshopM6FaultPoint point, WorkshopM6Receipt receipt);
    }

    /// <summary>Reconciles M1–M5 state projections after a terminal transaction.</summary>
    public interface IWorkshopM6Reconciler
    {
        void Reconcile(WorkshopM6Receipt receipt);
    }

    /// <summary>Everything the coordinator needs. Construct once per pipeline.</summary>
    public sealed class WorkshopM6Ports
    {
        public IWorkshopM6Clock Clock;
        public IWorkshopM6Receipts Receipts;
        public IWorkshopM6Lease Lease;
        public IWorkshopM6SourceStore Source;
        public IWorkshopM6SceneAccess Scenes;
        public IWorkshopM6Faults Faults;
        public IWorkshopM6Reconciler Reconciler;
        public readonly Dictionary<WorkshopM6SaveScope, IWorkshopM6ScopeExecutor> Executors =
            new();
    }

    /// <summary>Mutable per-run context shared between coordinator and executors.</summary>
    public sealed class WorkshopM6TxContext
    {
        public WorkshopM6Ports Ports;
        public WorkshopM6Request Request;
        public WorkshopM6Receipt Receipt;
        public WorkshopM6AuthoringSnapshot Baseline;
        public WorkshopM6Diff Declared;
        public WorkshopM6AuthoringSnapshot PostApply;
        public WorkshopM6AuthoringSnapshot PostSave;
        public Scene LiveScene;
        public GameObject VerificationRoot;
        public UnityEngine.Object VerificationAsset;
        public byte[] SourceBackup;
        public string BackupPath;
        public string SavedAssetPath;                // asset the scope executor will write
        public readonly List<WorkshopM6IdMapping> IdMap = new();
        public string LeaseOwner;
        public bool LeaseAcquired;
        public bool Resumed;
    }

    /// <summary>Default no-op fault port used in production wiring.</summary>
    public sealed class WorkshopM6NoFaults : IWorkshopM6Faults
    {
        public static readonly WorkshopM6NoFaults Instance = new();
        public void Hit(WorkshopM6FaultPoint point, WorkshopM6Receipt receipt) { }
    }
}
