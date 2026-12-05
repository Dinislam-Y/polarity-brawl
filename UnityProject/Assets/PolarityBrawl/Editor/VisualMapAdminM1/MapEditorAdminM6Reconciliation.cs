using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Reconciles the M1–M5 SessionState projections after a terminal M6A receipt.
    /// Idempotent (receipt.reconciled), origin-agnostic, and deliberately narrow:
    /// it updates hashes, ID mappings and staleness flags — it never rewrites plans.
    /// A failed reconciliation must not resurrect or re-run the transaction.
    /// </summary>
    public sealed class MapEditorAdminM6Reconciler : IWorkshopM6Reconciler
    {
        public void Reconcile(WorkshopM6Receipt receipt)
        {
            if (receipt == null || receipt.reconciled || !receipt.terminal) return;
            bool completed = receipt.status == WorkshopM6Status.Completed;
            string sourceHash = !string.IsNullOrEmpty(receipt.sourceHashAfter)
                ? receipt.sourceHashAfter : receipt.sourceHashBefore;

            var m1Pending = MapEditorAdminM1State.LoadPending();
            if (m1Pending != null &&
                string.Equals(m1Pending.scenePath, receipt.sourcePath, StringComparison.Ordinal))
            {
                var m1Result = MapEditorAdminM1State.LoadResult() ?? new MapAdminSaveResult();
                m1Result.operationId = receipt.operationId;
                m1Result.status = completed ? "SAVED" : "STALE";
                m1Result.message = completed ? "Saved through M6A." :
                    "Superseded by M6A receipt " + receipt.operationId;
                m1Result.savedHash = sourceHash;
                m1Result.targetId = receipt.targetId;
                MapEditorAdminM1State.SaveResult(m1Result);
                if (completed) MapEditorAdminM1State.ClearPending();
            }

            var m3 = MapEditorAdminM3State.LoadPending() ?? MapEditorAdminM3State.LoadDraft();
            if (m3 != null && string.Equals(m3.scenePath, receipt.sourcePath,
                    StringComparison.Ordinal))
            {
                if (completed)
                {
                    var result = MapEditorAdminM3State.LoadResult() ?? new MapAdminM3SaveResult();
                    result.operationId = receipt.operationId;
                    result.status = "SAVED";
                    result.message = "Saved and verified through M6A.";
                    result.savedHash = sourceHash;
                    result.created ??= new List<MapAdminM3Created>();
                    foreach (var map in receipt.idMap ?? new List<WorkshopM6IdMapping>())
                    {
                        if (map.kind != "draft") continue;
                        var existing = result.created.FirstOrDefault(x =>
                            x.draftId == map.localId);
                        if (existing == null)
                            result.created.Add(new MapAdminM3Created
                            {
                                draftId = map.localId,
                                savedId = map.savedId,
                                sourceId = m3.drafts?.FirstOrDefault(d =>
                                    d.draftId == map.localId)?.sourceId
                            });
                        else
                        {
                            existing.savedId = map.savedId;
                            existing.sourceId = m3.drafts?.FirstOrDefault(d =>
                                d.draftId == map.localId)?.sourceId;
                        }
                    }
                    var idMap = (receipt.idMap ?? new List<WorkshopM6IdMapping>())
                        .Where(x => x != null && !string.IsNullOrEmpty(x.localId))
                        .ToDictionary(x => x.localId, x => x.savedId ?? "",
                            StringComparer.Ordinal);
                    result.selectedIds = (m3.selectedIds ?? new List<string>())
                        .Select(id => idMap.TryGetValue(id, out var saved) &&
                                      !string.IsNullOrEmpty(saved) ? saved : id)
                        .Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList();
                    MapEditorAdminM3State.SaveResult(result);
                    MapEditorAdminM3State.ClearPending();
                    MapEditorAdminM3State.ClearDraft();
                }
                else MarkM3Stale(receipt);
            }

            var m4 = MapEditorAdminM4State.LoadPending() ?? MapEditorAdminM4State.LoadDraft();
            if (m4 != null && string.Equals(m4.sourceScenePath, receipt.sourcePath,
                    StringComparison.Ordinal))
            {
                if (completed)
                {
                    var result = MapEditorAdminM4State.LoadResult() ?? new MapAdminM4SaveResult();
                    result.operationId = receipt.operationId;
                    result.status = "SAVED";
                    result.message = "Saved and verified through M6A.";
                    result.savedHash = sourceHash;
                    result.roads ??= new List<MapAdminM4RoadMapping>();
                    foreach (var map in receipt.idMap ?? new List<WorkshopM6IdMapping>())
                    {
                        if (map.kind != "road") continue;
                        var existing = result.roads.FirstOrDefault(x => x.token == map.localId);
                        if (existing == null)
                            result.roads.Add(new MapAdminM4RoadMapping
                                { token = map.localId, roadId = map.savedId });
                        else existing.roadId = map.savedId;
                    }
                    if (!string.IsNullOrEmpty(m4.selectedRoadToken))
                    {
                        var selected = result.roads.FirstOrDefault(x =>
                            x.token == m4.selectedRoadToken)?.roadId;
                        if (string.IsNullOrEmpty(selected))
                            selected = m4.roads?.FirstOrDefault(x =>
                                x.token == m4.selectedRoadToken)?.sourceRoadId;
                        result.selectedRoadId = selected;
                    }
                    MapEditorAdminM4State.SaveResult(result);
                    MapEditorAdminM4State.ClearPending();
                    MapEditorAdminM4State.ClearDraft();
                }
                else
                {
                    var result = MapEditorAdminM4State.LoadResult();
                    if (result != null && result.status == "SAVED")
                    {
                        result.status = "STALE";
                        result.message = "Superseded by M6A receipt " + receipt.operationId;
                        MapEditorAdminM4State.SaveResult(result);
                    }
                }
            }

            var m5Pending = MapEditorAdminM5State.LoadPending();
            var m5 = m5Pending ?? MapEditorAdminM5State.LoadPlan();
            if (m5 != null && string.Equals(m5.sourceScenePath, receipt.sourcePath,
                    StringComparison.Ordinal))
            {
                if (completed)
                {
                    m5.sourceHash = sourceHash ?? m5.sourceHash;
                    MapEditorAdminM5State.SavePlan(m5);
                    var catalogue = MapEditorAdminM5State.LoadCatalogue();
                    if (catalogue != null &&
                        catalogue.sourceScenePath == receipt.sourcePath)
                    {
                        catalogue.sourceSceneHash = sourceHash ?? catalogue.sourceSceneHash;
                        var deleted = (receipt.idMap ?? new List<WorkshopM6IdMapping>())
                            .Where(m => m.kind == "deleted").Select(m => m.localId)
                            .ToHashSet();
                        if (deleted.Count > 0)
                            catalogue.objects?.RemoveAll(o => deleted.Contains(o.id));
                        MapEditorAdminM5State.SaveCatalogue(catalogue);
                    }
                    MapEditorAdminM5State.ClearPending();
                }
                else
                {
                    var result = MapEditorAdminM5State.LoadResult();
                    if (result != null && result.status == "SAVED")
                    {
                        result.status = "STALE";
                        result.message = "Superseded by M6A receipt " + receipt.operationId;
                        MapEditorAdminM5State.SaveResult(result);
                    }
                }
            }

            receipt.reconciled = true;
        }

        static void MarkM3Stale(WorkshopM6Receipt receipt)
        {
            var result = MapEditorAdminM3State.LoadResult();
            if (result != null && result.status == "SAVED")
            {
                result.status = "STALE";
                result.message = "Superseded by M6A receipt " + receipt.operationId;
                MapEditorAdminM3State.SaveResult(result);
            }
        }
    }
}
