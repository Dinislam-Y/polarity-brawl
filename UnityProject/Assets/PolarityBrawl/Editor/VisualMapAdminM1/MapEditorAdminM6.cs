using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Public typed facade for the M6A lifecycle. UI and bridge adapters call Submit /
    /// Resume / Pending / Status; they never touch the writer APIs directly. The facade
    /// wires the real adapters once; tests construct MapEditorAdminM6Transaction with
    /// fake ports instead.
    /// </summary>
    public static class MapEditorAdminM6
    {
        const string StatusKey = "PolarityBrawl.VisualAdminM6.Status";
        static MapEditorAdminM6Transaction current;

        public static MapEditorAdminM6Transaction Current => current ??= new MapEditorAdminM6Transaction(BuildPorts());

        /// <summary>Real production wiring: file receipts, WorkshopWriteLease, live scenes.</summary>
        public static WorkshopM6Ports BuildPorts()
        {
            var ports = new WorkshopM6Ports
            {
                Clock = new WorkshopM6UtcClock(),
                Receipts = new WorkshopM6FileReceipts(),
                Lease = new WorkshopM6WriteLease(),
                Source = new WorkshopM6AssetStore(),
                Scenes = new WorkshopM6SceneAccess(),
                Faults = new MapEditorAdminM6Faults.Hook(),
                Reconciler = new MapEditorAdminM6Reconciler()
            };
            ports.Executors[WorkshopM6SaveScope.Map] = new WorkshopM6MapExecutor();
            ports.Executors[WorkshopM6SaveScope.Instance] = new WorkshopM6InstanceExecutor();
            ports.Executors[WorkshopM6SaveScope.Prefab] = new WorkshopM6PrefabExecutor();
            ports.Executors[WorkshopM6SaveScope.Profile] = new WorkshopM6ProfileExecutor();
            return ports;
        }

        /// <summary>Submit a typed save request. Idempotent on operationId.</summary>
        public static WorkshopM6Result Submit(WorkshopM6Request request)
        {
            var result = Current.Submit(request);
            SaveStatus(result);
            return result;
        }

        /// <summary>Resume one unfinished operation after a stop/reload.</summary>
        public static WorkshopM6Result Resume(string operationId)
        {
            var store = new WorkshopM6FileReceipts();
            WorkshopM6Receipt receipt;
            try { receipt = store.Load(operationId); }
            catch (WorkshopM6Exception e)
            {
                var failed = new WorkshopM6Result
                {
                    operationId = operationId ?? "",
                    phase = WorkshopM6Phase.Failed,
                    status = WorkshopM6Status.Failed,
                    errorCode = e.Code,
                    message = e.Message
                };
                SaveStatus(failed);
                return failed;
            }
            var result = receipt != null &&
                         receipt.receiptKind == WorkshopM6ReceiptKind.ServiceCommand
                ? MapEditorAdminM6Recovery.Resume(operationId, store)
                : Current.Resume(operationId);
            SaveStatus(result);
            return result;
        }

        /// <summary>All non-terminal save and service receipts, oldest first.</summary>
        public static List<WorkshopM6Receipt> Pending() =>
            new WorkshopM6FileReceipts().Pending().Where(r => r != null && !r.terminal).ToList();

        /// <summary>Resume every unfinished save/service operation; returns each outcome.</summary>
        public static List<WorkshopM6Result> ResumePending()
        {
            var results = Current.ResumePending();
            results.AddRange(MapEditorAdminM6Recovery.ResumePending());
            foreach (var r in results) SaveStatus(r);
            return results;
        }

        /// <summary>Typed status snapshot for a known operation — the UI progress contract.</summary>
        public static WorkshopM6Result StatusOf(string operationId)
        {
            try
            {
                var receipt = new WorkshopM6FileReceipts().Load(operationId);
                return receipt == null ? null : MapEditorAdminM6Transaction.ToResult(receipt);
            }
            catch (WorkshopM6Exception e)
            {
                return new WorkshopM6Result
                {
                    operationId = operationId ?? "",
                    phase = WorkshopM6Phase.Failed,
                    status = WorkshopM6Status.Failed,
                    errorCode = e.Code,
                    message = e.Message
                };
            }
        }

        /// <summary>Service commands: ResetTest / ReloadSource / DiscardDraft / Recover.</summary>
        public static WorkshopM6Result Dispatch(WorkshopM6ServiceRequest request)
        {
            var result = MapEditorAdminM6Recovery.Dispatch(request);
            SaveStatus(result);
            return result;
        }

        /// <summary>Typed scope availability for UI — why a scope is unavailable, not just that it is.</summary>
        public static WorkshopM6ScopeVerdict ScopeAvailability(WorkshopM6Request request, out string reason) =>
            MapEditorAdminM6Scopes.Check(request, out reason);

        static void SaveStatus(WorkshopM6Result result)
        {
            if (result != null)
                SessionState.SetString(StatusKey, JsonUtility.ToJson(result));
        }

        public static WorkshopM6Result LoadStatus()
        {
            var json = SessionState.GetString(StatusKey, "");
            return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<WorkshopM6Result>(json);
        }
    }

    /// <summary>
    /// Editor pump: after a domain reload or editor restart, resume every unfinished
    /// receipt once. Runs only in Edit Mode and only when Unity is idle — the actual
    /// phase machine stays in the coordinator, this is just the wakeup.
    /// </summary>
    [InitializeOnLoad]
    static class MapEditorAdminM6Pump
    {
        static bool queued;

        static MapEditorAdminM6Pump() => EditorApplication.delayCall += Queue;

        static void Queue()
        {
            if (queued) return;
            queued = true;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            // Never inside batch/test runs — resume is driven explicitly there; the pump
            // exists for interactive editor sessions where a crash left pending receipts.
            if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            MapEditorAdminM6BCoordinator.EnsureInitialized();
            if (MapEditorAdminM6BCoordinator.IsHandoffActive) return;
            EditorApplication.update -= Tick;
            try { MapEditorAdminM6.ResumePending(); }
            catch (System.Exception e) { Debug.LogWarning("[M6A] pending resume failed: " + e.Message); }
        }
    }
}
