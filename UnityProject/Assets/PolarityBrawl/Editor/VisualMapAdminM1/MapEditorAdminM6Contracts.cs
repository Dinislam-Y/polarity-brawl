using System;
using System.Collections.Generic;
using PolarityBrawl.Workshop.Editor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// M6A typed contracts: the single save/restore vocabulary shared by the Visual Admin
    /// save path. Values are JsonUtility-serializable so receipts, diffs and pending state
    /// survive domain reload and process stop. No magic strings are used as machine state.
    /// </summary>
    public enum WorkshopM6SaveScope
    {
        Map,
        Instance,
        Prefab,
        Profile
    }

    public enum WorkshopM6Phase
    {
        None = 0,
        Created = 10,
        Diffed = 20,
        Validated = 30,
        Prepared = 40,
        Applying = 50,
        SourceSaved = 60,
        Reopened = 70,
        Verified = 80,
        Completed = 90,
        Rejected = 100,
        Conflicted = 110,
        RolledBack = 120,
        Failed = 130
    }

    public enum WorkshopM6Status
    {
        Pending,
        Running,
        Completed,
        Rejected,
        Conflicted,
        RolledBack,
        Failed
    }

    public enum WorkshopM6ErrorCode
    {
        None = 0,
        InvalidRequest,
        NonFiniteValue,
        InvalidIdentifier,
        InvalidPath,
        OperationConflict,
        ReceiptCorrupt,
        DuplicateStableId,
        UnresolvedReference,
        UnsupportedScope,
        ScopeRejected,
        NoChanges,
        SourceConflict,
        DependencyConflict,
        WriterLeaseLost,
        RuntimeContamination,
        VerificationFailed,
        ApplyFailed,
        SaveFailed,
        RollbackFailed,
        FaultInjected,
        InternalError,
        RecoveryRequired,
        ResumeApprovalRequired
    }

    public enum WorkshopM6ScopeVerdict
    {
        Allowed,
        RejectedInvalidTarget,
        RejectedUnsupportedSource,
        RejectedDirtyNeighbour,
        RejectedExternalReference,
        RejectedSourceConflict,
        RejectedSimulationState,
        RejectedNoChanges,
        RejectedLeaseLost
    }

    public enum WorkshopM6ChangeKind
    {
        SetInstanceTransform,
        SetPhysics,
        SetColliders,
        ApplyAnimation,
        PlaceObject,
        DuplicateObjects,
        DeleteObjects,
        UpsertRoad,
        SetTurnRule,
        AssignRoute,
        SetMapSettings,
        SetProfile,
        SavePrefabSource
    }

    public enum WorkshopM6DiffKind
    {
        FieldValue,
        Transform,
        ObjectAdded,
        ObjectRemoved,
        ChildReordered,
        ComponentAdded,
        ComponentRemoved,
        InternalReferenceChanged,
        ExternalReferenceAppeared,
        PrefabOverride,
        Physics,
        Collider,
        Animation,
        RoadRoute,
        MapSetting,
        SaveScope
    }

    public enum WorkshopM6ReferenceKind
    {
        None,
        InternalToTarget,
        InternalToMap,
        PersistentProjectAsset,
        ExternalSceneObject,
        Missing,
        UnsupportedTemporary
    }

    public enum WorkshopM6FaultPoint
    {
        None = 0,
        BeforeValidation,
        AfterValidation,
        BeforeApply,
        DuringApply,
        AfterApplyBeforeSave,
        AfterSaveBeforeReopen,
        AfterReopenBeforeVerify,
        AfterVerifyBeforeReceipt,
        DuringRollback
    }

    public enum WorkshopM6ServiceCommand
    {
        None = 0,
        ResetTest,
        ReloadSource,
        DiscardDraft,
        Recover
    }

    public enum WorkshopM6ReceiptKind
    {
        SaveTransaction = 0,
        ServiceCommand = 1
    }

    [Serializable]
    public sealed class WorkshopM6ChangeEntry
    {
        public WorkshopM6ChangeKind kind;
        public string targetId;      // stable ID, road token or draft token
        public string targetPath;    // explicit asset path for prefab/profile scope
        public bool deleted;         // delete semantics for object/road/rule entries
        public string payloadJson;   // kind-specific payload DTO, JsonUtility-serialized
    }

    [Serializable]
    public sealed class WorkshopM6TransformPayload
    {
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 scale = Vector3.one;
        public bool hasRotation;
        public bool hasScale;
    }

    [Serializable]
    public sealed class WorkshopM6PhysicsPayload
    {
        public WorkshopPhysicsDescriptor physics;
    }

    [Serializable]
    public sealed class WorkshopM6ColliderPayload
    {
        public bool autofit;
        public bool confirmManualReplacement;
        public Vector3 proposalCenter;
        public Vector3 proposalSize = Vector3.one;
        public List<WorkshopColliderDescriptor> colliders = new();
    }

    [Serializable]
    public sealed class WorkshopM6AnimationPayload
    {
        public WorkshopClipData clip;
        public bool fixedPose;
        public float fixedTime;
        public bool loop = true;
        public float speed = 1f;
    }

    [Serializable]
    public sealed class WorkshopM6PlacePayload
    {
        public string sourceGuid;
        public string sourceId;
        public string duplicateGroupId;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 scale = Vector3.one;
        public bool allowOverlap;
        public bool active = true;
    }

    [Serializable]
    public sealed class WorkshopM6RoadPayload
    {
        public string sourceRoadId;
        public string displayName = "Улица";
        public Vector3[] points = Array.Empty<Vector3>();
        public float width = 6f;
        public bool twoWay = true;
        public bool majorRoad;
    }

    [Serializable]
    public sealed class WorkshopM6TurnPayload
    {
        public string incoming;
        public string outgoing;
        public bool allowed = true;
    }

    [Serializable]
    public sealed class WorkshopM6RoutePayload
    {
        public string vehicleId;
        public string[] edges = Array.Empty<string>();
        public bool loop;
    }

    [Serializable]
    public sealed class WorkshopM6ReplenishmentEntry
    {
        public string clusterId;
        public bool enabled;
    }

    [Serializable]
    public sealed class WorkshopM6MapPayload
    {
        public Vector2 spawn;
        public bool customCamera = true;
        public float cameraSize = 15f;
        public Vector3 cameraAngles = new Vector3(40f, 60f, 0f);
        public Vector3 cameraOffset = new Vector3(-30f, 29.862f, -18f);
        public float cameraDamping = .2f;
        public List<WorkshopM6ReplenishmentEntry> replenishments = new();
    }

    [Serializable]
    public sealed class WorkshopM6ProfilePayload
    {
        public float mass = 1f;
        public int valueHalfUnits = 1;
    }

    /// <summary>Typed save request. The same shape backs every scope and every origin.</summary>
    [Serializable]
    public sealed class WorkshopM6Request
    {
        public int schemaVersion = 1;
        public string operationId;
        public WorkshopM6SaveScope scope;
        public string sourcePath;                    // scene path (Map/Instance) or scene containing the instance (Prefab/Profile)
        public string sourceHash;                    // expected source hash before write
        public string targetId;                      // primary target stable ID
        public List<string> targetIds = new();
        public List<WorkshopM6ChangeEntry> changes = new();
        public List<WorkshopSourceStamp> dependencies = new();
        public string origin;                        // m1/m3/m4/m5/service — diagnostics only
        public string requestFingerprint;            // filled by the coordinator when absent
    }

    [Serializable]
    public sealed class WorkshopM6IdMapping
    {
        public string localId;   // draft token / draftId / road token
        public string savedId;   // raw saved stable ID / roadId for legacy M1–M5 projections
        public string objectKey; // canonical snapshot key (body:<id>, authoring:<id>, road:<id>)
        public string kind;      // "draft" | "road" | ...
    }

    /// <summary>Typed terminal/current result. The UI contract — never raw exceptions.</summary>
    [Serializable]
    public sealed class WorkshopM6Result
    {
        public string operationId;
        public WorkshopM6Phase phase;
        public WorkshopM6Status status;
        public WorkshopM6ErrorCode errorCode;
        public WorkshopM6ScopeVerdict verdict;
        public string message;
        public WorkshopM6ReceiptKind receiptKind;
        public string sourcePath;
        public string sourceHashBefore;
        public string sourceHashAfter;
        public string writtenHashBefore;
        public string savedHashAfter;
        public string requestFingerprint;
        public string diffFingerprint;
        public string verificationFingerprint;
        public string targetId;
        public List<WorkshopM6IdMapping> idMap = new();
        public string createdUtc;
        public string updatedUtc;
        public bool undoRestored;                    // recovery: Unity Undo stack restored? (always false — honest)
        public string recoveredPath;                 // recovery: path of the separate recovered copy
        public string writerOwner;
        public bool reconciled;
    }

    /// <summary>Durable per-operation record. One file per operationId, written atomically.</summary>
    [Serializable]
    public sealed class WorkshopM6Receipt
    {
        public int schemaVersion = 1;
        public string operationId;
        public WorkshopM6Phase phase;
        public bool terminal;
        public WorkshopM6Status status;
        public WorkshopM6ErrorCode errorCode;
        public WorkshopM6ScopeVerdict verdict;
        public string message;
        public WorkshopM6ReceiptKind receiptKind;
        public WorkshopM6SaveScope scope;
        public string sourcePath;
        public string sourceHashBefore;
        public string sourceHashAfter;
        public string writtenHashBefore;
        public string savedHashAfter;
        public string requestFingerprint;
        public string diffFingerprint;
        public string verificationFingerprint;
        public string baselineJson;                  // durable baseline snapshot for crash-safe verification
        public string declaredDiffJson;              // durable declared intent for crash-safe verification
        public string baselineContextHash;           // SHA-256 of baselineJson; detects corruption/tampering
        public string declaredContextHash;           // SHA-256 of declaredDiffJson, including coverage allowances
        public string targetId;
        public string requestJson;                   // full request payload for resume
        public string backupPath;                    // durable pre-write source backup file
        public string backupAssetPath;               // asset covered by the backup (scene or prefab/profile)
        public string writerOwner;
        public List<WorkshopM6IdMapping> idMap = new();
        public string createdUtc;
        public string updatedUtc;
        public bool reconciled;
        public int attempts;
        public string recoveredPath;                 // service recovery: separate copy path
        public bool undoRestored;                    // always false — Unity Undo is unrestorable
    }

    [Serializable]
    public sealed class WorkshopM6Issue
    {
        public WorkshopM6ErrorCode code;
        public WorkshopM6ScopeVerdict verdict;
        public string field;
        public string message;
    }

    [Serializable]
    public sealed class WorkshopM6ServiceRequest
    {
        public string operationId;
        public WorkshopM6ServiceCommand command;
        public string scenePath;                     // explicit source override; empty = active authoring source
        public bool confirmRecoveryPurge;            // DiscardDraft only: required to delete the recovery point
        public string recoveredName;                 // Recover only: optional explicit copy name
    }

    /// <summary>
    /// What the registered resume guard evaluates: defensive snapshots of the
    /// exact durable receipt, its validated stored service request, and the
    /// completed receipt-inventory scan. Mutating the context or its fields
    /// cannot affect the live receipt, the dispatched request, or persistence.
    /// </summary>
    public sealed class WorkshopM6ResumeGuardContext
    {
        public WorkshopM6Receipt receipt;
        public WorkshopM6ServiceRequest request;
        public WorkshopM6ReceiptInventory inventory;
    }

    /// <summary>
    /// Typed guard verdict. Only an explicit Approve() allows the replay; a null,
    /// denying, or throwing callback is a denial — never an approval.
    /// </summary>
    public sealed class WorkshopM6ResumeGuardDecision
    {
        public bool approved;
        public string message;
        public static WorkshopM6ResumeGuardDecision Approve() => new() { approved = true };
        public static WorkshopM6ResumeGuardDecision Deny(string message) =>
            new() { approved = false, message = message };
    }

    public delegate WorkshopM6ResumeGuardDecision WorkshopM6ResumeGuardCallback(
        WorkshopM6ResumeGuardContext context);

    /// <summary>
    /// Safe typed summary of one classified direct receipt-store entry, produced
    /// only inside the shared read-only classifier. It carries display-safe
    /// fields — identity, kind/command, phase/status, terminal/reconciled, the
    /// request fingerprint and the stored verification/source hashes or
    /// recovery path — never the raw request payload, so M6B can render every
    /// enumerated receipt without parsing receipts itself.
    /// </summary>
    [Serializable]
    public sealed class WorkshopM6ReceiptSummary
    {
        public string operationId;
        public WorkshopM6ReceiptKind kind;
        public WorkshopM6ServiceCommand command;   // meaningful only when hasCommand
        public bool hasCommand;                    // service receipt carries a typed command
        public WorkshopM6Phase phase;
        public WorkshopM6Status status;
        public bool terminal;
        public bool reconciled;
        public string requestFingerprint;
        public string sourcePath;
        public string sourceHashBefore;
        public string sourceHashAfter;
        public string writtenHashBefore;
        public string savedHashAfter;
        public string diffFingerprint;
        public string verificationFingerprint;
        public string recoveredPath;
        public bool approvedNonterminal;           // entry proved to be the approved nonterminal receipt
    }

    /// <summary>
    /// Result of the shared read-only receipt-directory classification. allowed is true
    /// only when every direct entry in the receipts directory was classified as either
    /// the approved nonterminal service receipt or a valid terminal Completed receipt —
    /// and, for a guarded replay, exactly one entry proved to be the approved receipt.
    /// entries holds one safe typed summary per successfully classified direct entry.
    /// </summary>
    public sealed class WorkshopM6ReceiptInventory
    {
        public bool allowed;
        public string operationId;      // approved operation echoed back
        public int scanned;             // direct entries examined
        public int terminalCompleted;   // valid terminal Completed/reconciled receipts seen
        public int approvedNonterminal; // entries proven to be the approved nonterminal receipt
        public string blockedBy;        // entry name or operationId that failed classification
        public string reason;           // safe block detail when allowed == false
        public List<WorkshopM6ReceiptSummary> entries = new(); // safe per-entry summaries
    }

    /// <summary>Typed M6A failure. UI consumes Code/Verdict; Message is safe human text.</summary>
    public sealed class WorkshopM6Exception : Exception
    {
        public WorkshopM6ErrorCode Code { get; }
        public WorkshopM6ScopeVerdict Verdict { get; }

        public WorkshopM6Exception(WorkshopM6ErrorCode code, string message,
            WorkshopM6ScopeVerdict verdict = WorkshopM6ScopeVerdict.Allowed, Exception inner = null)
            : base(message, inner)
        {
            Code = code;
            Verdict = verdict;
        }
    }

    /// <summary>Thrown by the test-only fault injector; never part of production semantics.</summary>
    public sealed class WorkshopM6FaultException : Exception
    {
        public WorkshopM6FaultPoint Point { get; }

        public WorkshopM6FaultException(WorkshopM6FaultPoint point)
            : base("M6A fault injected at " + point)
        {
            Point = point;
        }
    }
}
