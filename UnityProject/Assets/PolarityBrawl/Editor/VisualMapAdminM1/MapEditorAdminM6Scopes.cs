using System;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Typed scope availability — the M6B-facing "can this scope run and why not" API.
    /// Delegates to the same rules the writers enforce (WorkshopSave.ScopeReason for
    /// prefab/profile legality) and adds lease/source/simulation checks.
    /// </summary>
    public static class MapEditorAdminM6Scopes
    {
        public static WorkshopM6ScopeVerdict Check(WorkshopM6Request request, out string reason)
        {
            reason = null;
            if (request == null)
            {
                reason = "Empty request.";
                return WorkshopM6ScopeVerdict.RejectedInvalidTarget;
            }
            if (EditorApplication.isPlaying)
            {
                reason = "Play Mode is active; source writes are blocked.";
                return WorkshopM6ScopeVerdict.RejectedSimulationState;
            }
            string activeOwner = WorkshopWriteLease.ActiveOwner;
            string activeSource = WorkshopWriteLease.ActiveScenePath;
            if (activeOwner != null &&
                (!string.Equals(activeOwner, MapEditorAdminM1Controller.WriterOwner,
                     StringComparison.Ordinal) ||
                 !string.Equals(activeSource, request.sourcePath, StringComparison.Ordinal)))
            {
                reason = "Writer lease is held by " + activeOwner + " @ " + activeSource + ".";
                return WorkshopM6ScopeVerdict.RejectedLeaseLost;
            }
            if (!string.IsNullOrEmpty(request.sourceHash) && !string.IsNullOrEmpty(request.sourcePath) &&
                System.IO.File.Exists(request.sourcePath) &&
                !string.Equals(WorkshopPaths.FileHash(request.sourcePath), request.sourceHash, StringComparison.Ordinal))
            {
                reason = "Source hash changed since the request was drafted.";
                return WorkshopM6ScopeVerdict.RejectedSourceConflict;
            }
            switch (request.scope)
            {
                case WorkshopM6SaveScope.Map:
                    if (string.IsNullOrEmpty(request.sourcePath))
                    {
                        reason = "Map scope needs a saved source scene.";
                        return WorkshopM6ScopeVerdict.RejectedUnsupportedSource;
                    }
                    return WorkshopM6ScopeVerdict.Allowed;
                case WorkshopM6SaveScope.Instance:
                    return CheckTargeted(request, 0, out reason);
                case WorkshopM6SaveScope.Prefab:
                    return CheckTargeted(request, 1, out reason);
                case WorkshopM6SaveScope.Profile:
                    return CheckTargeted(request, 2, out reason);
                default:
                    reason = "Unknown scope.";
                    return WorkshopM6ScopeVerdict.RejectedInvalidTarget;
            }
        }

        static WorkshopM6ScopeVerdict CheckTargeted(WorkshopM6Request request, int legacyScope, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(request.targetId))
            {
                reason = "Targeted scope needs a stable target ID.";
                return WorkshopM6ScopeVerdict.RejectedInvalidTarget;
            }
            // The authoritative legality rules live in WorkshopSave.ScopeReason — reuse them
            // on the live target when the scene is already open; otherwise defer to the
            // transaction's own validation (which re-checks everything against the baseline).
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (active.IsValid() && active.path == request.sourcePath)
            {
                var target = MapEditorAdminM6Apply.FindTarget(active, request.targetId);
                if (target == null)
                {
                    reason = "Target not found: " + request.targetId;
                    return WorkshopM6ScopeVerdict.RejectedInvalidTarget;
                }
                reason = WorkshopSave.ScopeReason(target, legacyScope);
                if (reason != null)
                    return legacyScope == 1
                        ? WorkshopM6ScopeVerdict.RejectedExternalReference
                        : WorkshopM6ScopeVerdict.RejectedInvalidTarget;
            }
            return WorkshopM6ScopeVerdict.Allowed;
        }
    }
}
