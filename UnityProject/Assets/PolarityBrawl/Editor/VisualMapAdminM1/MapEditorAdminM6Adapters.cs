using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Translates the existing M1/M3/M4/M5 pending plans into typed M6A requests.
    /// This is the seam that lets a later slice route the bridges through the unified
    /// transaction without rewriting them — and proves the contract actually covers
    /// their payloads.
    /// </summary>
    public static class MapEditorAdminM6Adapters
    {
        /// <summary>M1 single-object move → Instance scope transform.</summary>
        public static WorkshopM6Request FromM1(MapAdminPendingCommit commit)
        {
            if (commit == null) return null;
            return new WorkshopM6Request
            {
                operationId = commit.operationId,
                scope = WorkshopM6SaveScope.Instance,
                sourcePath = commit.scenePath,
                sourceHash = commit.sourceHash,
                targetId = commit.targetId,
                targetIds = new List<string> { commit.targetId },
                origin = "m1",
                changes = new List<WorkshopM6ChangeEntry>
                {
                    Entry(WorkshopM6ChangeKind.SetInstanceTransform, commit.targetId,
                        new WorkshopM6TransformPayload { position = commit.desiredPosition })
                }
            };
        }

        /// <summary>M3 plan → Instance/Map scope with transform/place/duplicate/delete entries.</summary>
        public static WorkshopM6Request FromM3(MapAdminM3Plan plan, WorkshopM6SaveScope scope)
        {
            if (plan == null) return null;
            var request = new WorkshopM6Request
            {
                operationId = plan.operationId,
                scope = scope,
                sourcePath = plan.scenePath,
                sourceHash = plan.sourceHash,
                targetId = plan.selectedIds?.FirstOrDefault(),
                targetIds = plan.selectedIds != null ? new List<string>(plan.selectedIds) : new List<string>(),
                origin = "m3"
            };
            foreach (var existing in plan.existing ?? new List<MapAdminM3ExistingState>())
                request.changes.Add(existing.deleted
                    ? new WorkshopM6ChangeEntry
                        { kind = WorkshopM6ChangeKind.DeleteObjects, targetId = existing.id, deleted = true }
                    : Entry(WorkshopM6ChangeKind.SetInstanceTransform, existing.id,
                        new WorkshopM6TransformPayload
                        {
                            position = existing.position, rotation = existing.rotation,
                            scale = existing.scale, hasRotation = true, hasScale = true
                        }));
            foreach (var draft in plan.drafts ?? new List<MapAdminM3DraftItem>())
            {
                if (draft.kind == "duplicate" || !string.IsNullOrEmpty(draft.duplicateGroupId))
                    request.changes.Add(Entry(WorkshopM6ChangeKind.DuplicateObjects, draft.draftId,
                        new WorkshopM6PlacePayload
                        {
                            sourceId = draft.sourceId,
                            duplicateGroupId = draft.duplicateGroupId ?? draft.sourceId,
                            position = draft.position, rotation = draft.rotation, scale = draft.scale,
                            active = draft.active
                        }));
                else if (draft.active)
                    request.changes.Add(Entry(WorkshopM6ChangeKind.PlaceObject, draft.draftId,
                        new WorkshopM6PlacePayload
                        {
                            sourceGuid = draft.sourceGuid, sourceId = draft.sourceId,
                            position = draft.position, rotation = draft.rotation,
                            scale = draft.scale, allowOverlap = draft.allowOverlap,
                            active = true
                        }));
            }
            return request;
        }

        /// <summary>M4 plan → Map scope: roads, turn rules, routes, map settings.</summary>
        public static WorkshopM6Request FromM4(MapAdminM4Plan plan)
        {
            if (plan == null) return null;
            var request = new WorkshopM6Request
            {
                operationId = plan.operationId,
                scope = WorkshopM6SaveScope.Map,
                sourcePath = plan.sourceScenePath,
                sourceHash = plan.sourceHash,
                origin = "m4",
                targetIds = new List<string>()
            };
            foreach (var road in plan.roads ?? new List<MapAdminM4RoadDraft>())
                request.changes.Add(new WorkshopM6ChangeEntry
                {
                    kind = WorkshopM6ChangeKind.UpsertRoad,
                    targetId = road.token,
                    deleted = road.deleted,
                    payloadJson = JsonUtility.ToJson(new WorkshopM6RoadPayload
                    {
                        sourceRoadId = road.sourceRoadId,
                        displayName = road.displayName,
                        points = road.points,
                        width = road.width,
                        twoWay = road.twoWay,
                        majorRoad = road.majorRoad
                    })
                });
            foreach (var turn in plan.turns ?? new List<MapAdminM4TurnDraft>())
                request.changes.Add(new WorkshopM6ChangeEntry
                {
                    kind = WorkshopM6ChangeKind.SetTurnRule,
                    targetId = turn.incoming + ">" + turn.outgoing,
                    deleted = turn.deleted,
                    payloadJson = JsonUtility.ToJson(new WorkshopM6TurnPayload
                        { incoming = turn.incoming, outgoing = turn.outgoing, allowed = turn.allowed })
                });
            foreach (var route in (plan.routes ?? new List<MapAdminM4RouteDraft>()).Where(r => r.assigned))
                request.changes.Add(new WorkshopM6ChangeEntry
                {
                    kind = WorkshopM6ChangeKind.AssignRoute,
                    targetId = route.vehicleId,
                    payloadJson = JsonUtility.ToJson(new WorkshopM6RoutePayload
                        { vehicleId = route.vehicleId, edges = route.edges, loop = route.loop })
                });
            var map = plan.map;
            if (map != null && map.changed)
                request.changes.Add(Entry(WorkshopM6ChangeKind.SetMapSettings, "map",
                    new WorkshopM6MapPayload
                    {
                        spawn = map.spawn, customCamera = map.customCamera,
                        cameraSize = map.cameraSize, cameraAngles = map.cameraAngles,
                        cameraOffset = map.cameraOffset, cameraDamping = map.cameraDamping,
                        replenishments = (map.replenishments ?? new List<MapAdminM4ReplenishmentDraft>())
                            .Select(r => new WorkshopM6ReplenishmentEntry
                                { clusterId = r.clusterId, enabled = r.enabled }).ToList()
                    }));
            return request;
        }

        /// <summary>M5 plan → Instance scope: physics/collider/animation drafts.</summary>
        public static WorkshopM6Request FromM5(MapAdminM5Plan plan)
        {
            if (plan == null) return null;
            var request = new WorkshopM6Request
            {
                operationId = plan.operationId,
                scope = WorkshopM6SaveScope.Instance,
                sourcePath = plan.sourceScenePath,
                sourceHash = plan.sourceHash,
                targetId = plan.targetId,
                targetIds = new List<string> { plan.targetId },
                origin = "m5"
            };
            if (!string.IsNullOrEmpty(plan.sourceClipPath))
                request.dependencies.Add(new PolarityBrawl.Workshop.Editor.WorkshopSourceStamp
                    { path = plan.sourceClipPath, hash = plan.sourceClipHash });
            if (plan.physicsDirty && plan.physicsDraft != null)
                request.changes.Add(Entry(WorkshopM6ChangeKind.SetPhysics, plan.targetId,
                    new WorkshopM6PhysicsPayload { physics = plan.physicsDraft }));
            if (plan.colliderDirty)
                request.changes.Add(Entry(WorkshopM6ChangeKind.SetColliders, plan.targetId,
                    new WorkshopM6ColliderPayload
                    {
                        autofit = plan.colliderAutofit,
                        confirmManualReplacement = plan.confirmManualReplacement,
                        colliders = plan.colliderDraft != null
                            ? new List<PolarityBrawl.Workshop.Editor.WorkshopColliderDescriptor> { plan.colliderDraft }
                            : new List<PolarityBrawl.Workshop.Editor.WorkshopColliderDescriptor>()
                    }));
            if (plan.animationDirty && plan.animationClip != null)
                request.changes.Add(Entry(WorkshopM6ChangeKind.ApplyAnimation, plan.targetId,
                    new WorkshopM6AnimationPayload
                    {
                        clip = plan.animationClip,
                        fixedPose = plan.fixedPose,
                        fixedTime = plan.fixedTime,
                        loop = plan.loop,
                        speed = plan.speed
                    }));
            return request;
        }

        static WorkshopM6ChangeEntry Entry(WorkshopM6ChangeKind kind, string targetId, object payload) =>
            new()
            {
                kind = kind,
                targetId = targetId,
                payloadJson = payload == null ? "" : JsonUtility.ToJson(payload)
            };
    }
}
