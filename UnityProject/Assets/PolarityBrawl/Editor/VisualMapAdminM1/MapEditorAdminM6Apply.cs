using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Applies typed change entries to the live source scene by delegating to the same
    /// writer APIs the M1–M5 bridges already use (WorkshopObjects, WorkshopRoadEditor,
    /// WorkshopWorld, WorkshopAnimation). One dispatcher — no per-bridge duplication.
    /// Records draft→saved ID mappings on the context for receipts and reconciliation.
    /// </summary>
    public static class MapEditorAdminM6Apply
    {
        public static void ApplyEntries(WorkshopM6TxContext ctx)
        {
            var entries = ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>();
            var processedGroups = new HashSet<string>(StringComparer.Ordinal);
            var deferredDeletes = new List<WorkshopM6ChangeEntry>();
            var applied = 0;
            void AppliedOne()
            {
                if (applied++ == 0)
                    ctx.Ports.Faults.Hit(WorkshopM6FaultPoint.DuringApply, ctx.Receipt);
            }

            foreach (var entry in entries)
            {
                if (entry == null || entry.kind == WorkshopM6ChangeKind.SavePrefabSource) continue;
                if (ctx.Request.origin == "m3" && entry.kind == WorkshopM6ChangeKind.DeleteObjects)
                {
                    deferredDeletes.Add(entry);
                    continue;
                }
                if (entry.kind == WorkshopM6ChangeKind.DuplicateObjects)
                {
                    var payload = Payload<WorkshopM6PlacePayload>(entry);
                    string group = string.IsNullOrEmpty(payload.duplicateGroupId)
                        ? entry.targetId : payload.duplicateGroupId;
                    if (!processedGroups.Add(group)) continue;
                    var grouped = entries.Where(candidate => candidate != null &&
                        candidate.kind == WorkshopM6ChangeKind.DuplicateObjects &&
                        string.Equals((Payload<WorkshopM6PlacePayload>(candidate).duplicateGroupId ??
                                      candidate.targetId), group, StringComparison.Ordinal)).ToArray();
                    ApplyDuplicateGroup(ctx, grouped);
                    AppliedOne();
                    continue;
                }
                ApplyEntry(ctx, entry);
                AppliedOne();
            }
            foreach (var entry in deferredDeletes)
            {
                ApplyEntry(ctx, entry);
                AppliedOne();
            }
        }

        static void ApplyEntry(WorkshopM6TxContext ctx, WorkshopM6ChangeEntry entry)
        {
            switch (entry.kind)
            {
                case WorkshopM6ChangeKind.SetInstanceTransform:
                {
                    var p = Payload<WorkshopM6TransformPayload>(entry);
                    var root = RequireTarget(ctx, entry.targetId);
                    if ((root.transform.position - p.position).sqrMagnitude > 1e-12f)
                        WorkshopObjects.MoveSelection(new[] { root }, p.position - root.transform.position);
                    if (p.hasRotation)
                        WorkshopObjects.RotateSelection(new[] { root }, root.transform.position,
                            p.rotation * Quaternion.Inverse(root.transform.rotation));
                    if (p.hasScale)
                        WorkshopObjects.SetScale(root, p.scale);
                    break;
                }
                case WorkshopM6ChangeKind.SetPhysics:
                    WorkshopObjects.SetPhysics(RequireTarget(ctx, entry.targetId),
                        Payload<WorkshopM6PhysicsPayload>(entry).physics);
                    break;
                case WorkshopM6ChangeKind.SetColliders:
                {
                    var p = Payload<WorkshopM6ColliderPayload>(entry);
                    var root = RequireTarget(ctx, entry.targetId);
                    if (p.autofit)
                        WorkshopObjects.ApplyColliderProposalProtected(root,
                            new Bounds(p.proposalCenter, p.proposalSize), p.confirmManualReplacement);
                    foreach (var descriptor in p.colliders ?? new List<WorkshopColliderDescriptor>())
                        WorkshopObjects.ConfigureCollider(root, descriptor);
                    break;
                }
                case WorkshopM6ChangeKind.ApplyAnimation:
                {
                    var p = Payload<WorkshopM6AnimationPayload>(entry);
                    var root = RequireTarget(ctx, entry.targetId);
                    WorkshopAnimation.ApplyVisualAdminClip(root, p.clip, p.fixedPose, p.fixedTime,
                        p.loop, p.speed, root.name + "_VisualAdminM6");
                    WorkshopAnimation.ConfigureVisualAdminPoseMode(root, p.fixedPose, p.fixedTime);
                    break;
                }
                case WorkshopM6ChangeKind.PlaceObject:
                {
                    var p = Payload<WorkshopM6PlacePayload>(entry);
                    string assetPath = AssetDatabase.GUIDToAssetPath(p.sourceGuid ?? "");
                    var prefab = !string.IsNullOrEmpty(assetPath)
                        ? AssetDatabase.LoadAssetAtPath<GameObject>(assetPath) : null;
                    if (prefab == null)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                            "Placement source prefab is missing: " + p.sourceGuid);
                    var contract = WorkshopWorld.Contract(ctx.LiveScene);
                    var created = (GameObject)PrefabUtility.InstantiatePrefab(prefab, ctx.LiveScene);
                    if (contract?.contentRoot != null) created.transform.SetParent(contract.contentRoot, true);
                    created.transform.SetPositionAndRotation(p.position, p.rotation);
                    created.transform.localScale = p.scale;
                    Undo.RegisterCreatedObjectUndo(created, "M6 place");
                    if (!p.allowOverlap) RequireNoOverlap(created);
                    ctx.IdMap.Add(new WorkshopM6IdMapping
                    {
                        localId = entry.targetId,
                        savedId = StableIdOf(created),
                        objectKey = MapEditorAdminM6Snapshots.IdentityKey(created),
                        kind = "draft"
                    });
                    break;
                }
                case WorkshopM6ChangeKind.DuplicateObjects:
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.InternalError,
                        "DuplicateObjects must be applied as one group.");
                case WorkshopM6ChangeKind.DeleteObjects:
                {
                    var root = FindTarget(ctx.LiveScene, entry.targetId);
                    if (root == null)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                            "Delete target is missing: " + entry.targetId);
                    string objectKey = MapEditorAdminM6Snapshots.IdentityKey(root);
                    WorkshopWorld.DeleteObjects(new[] { root }, confirmedRoadImpact: true);
                    ctx.IdMap.Add(new WorkshopM6IdMapping
                    {
                        localId = entry.targetId, savedId = "", objectKey = objectKey, kind = "deleted"
                    });
                    break;
                }
                case WorkshopM6ChangeKind.UpsertRoad:
                {
                    var p = Payload<WorkshopM6RoadPayload>(entry);
                    if (entry.deleted)
                    {
                        var road = RequireRoad(ctx, p.sourceRoadId ?? entry.targetId);
                        WorkshopWorld.DeleteObjects(new[] { road.gameObject }, confirmedRoadImpact: true);
                        break;
                    }
                    if (string.IsNullOrEmpty(p.sourceRoadId))
                    {
                        var created = WorkshopRoadEditor.Create(p.points, p.width, p.twoWay, p.majorRoad);
                        if (!string.IsNullOrEmpty(p.displayName))
                            WorkshopRoadEditor.EditRoad(created, "M6 дорога", () => created.displayName = p.displayName);
                        ctx.IdMap.Add(new WorkshopM6IdMapping
                        {
                            localId = entry.targetId,
                            savedId = created.roadId,
                            objectKey = "road:" + created.roadId,
                            kind = "road"
                        });
                    }
                    else
                    {
                        var road = RequireRoad(ctx, p.sourceRoadId);
                        WorkshopRoadEditor.EditRoad(road, "M6 дорога", () =>
                        {
                            road.points = p.points.Select(road.transform.InverseTransformPoint).ToArray();
                            road.width = p.width; road.twoWay = p.twoWay; road.majorRoad = p.majorRoad;
                            if (!string.IsNullOrEmpty(p.displayName)) road.displayName = p.displayName;
                            road.revision++;
                        });
                    }
                    break;
                }
                case WorkshopM6ChangeKind.SetTurnRule:
                {
                    var p = Payload<WorkshopM6TurnPayload>(entry);
                    ApplyTurnRule(ctx.LiveScene, p.incoming, p.outgoing, p.allowed, entry.deleted);
                    break;
                }
                case WorkshopM6ChangeKind.AssignRoute:
                {
                    var p = Payload<WorkshopM6RoutePayload>(entry);
                    var root = RequireTarget(ctx, p.vehicleId);
                    var follower = root.GetComponent<WorkshopRoadFollower>();
                    if (follower == null || follower.network == null)
                    {
                        WorkshopRoadEditor.AssignVehicle(root);
                        follower = root.GetComponent<WorkshopRoadFollower>();
                    }
                    WorkshopRoadEditor.SetRoute(follower, p.edges ?? Array.Empty<string>(), p.loop);
                    break;
                }
                case WorkshopM6ChangeKind.SetMapSettings:
                    ApplyMapSettings(ctx.LiveScene, Payload<WorkshopM6MapPayload>(entry));
                    break;
                case WorkshopM6ChangeKind.SetProfile:
                {
                    var p = Payload<WorkshopM6ProfilePayload>(entry);
                    var root = RequireTarget(ctx, entry.targetId);
                    var author = root.GetComponent<WorkshopObjectAuthoring>() ??
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                            "Profile target has no WorkshopObjectAuthoring: " + entry.targetId);
                    WorkshopJournal.Edit("Общий профиль", author, () =>
                    {
                        author.mass = p.mass;
                        author.valueHalfUnits = p.valueHalfUnits;
                        author.hasBalanceOverride = true;
                        author.revision++;
                    });
                    break;
                }
                default:
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                        "Unsupported change kind: " + entry.kind);
            }
        }

        static void ApplyDuplicateGroup(WorkshopM6TxContext ctx,
            IReadOnlyList<WorkshopM6ChangeEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            var payloads = entries.Select(Payload<WorkshopM6PlacePayload>).ToArray();
            var sources = payloads.Select(p => FindTarget(ctx.LiveScene, p.sourceId) ??
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "Duplicate source is missing: " + p.sourceId)).ToArray();
            var copies = WorkshopWorld.DuplicateObjects(sources);
            if (copies == null || copies.Length != entries.Count)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ApplyFailed,
                    "Duplicate group result count does not match its draft entries.");
            for (int i = 0; i < copies.Length; i++)
            {
                ApplyPose(copies[i], payloads[i].position, payloads[i].rotation, payloads[i].scale);
                string savedId = StableIdOf(copies[i]);
                string objectKey = MapEditorAdminM6Snapshots.IdentityKey(copies[i]);
                ctx.IdMap.Add(new WorkshopM6IdMapping
                {
                    localId = entries[i].targetId,
                    savedId = savedId,
                    objectKey = objectKey,
                    kind = payloads[i].active ? "draft" : "deleted-draft"
                });
                if (!payloads[i].active)
                    WorkshopWorld.DeleteObjects(new[] { copies[i] }, confirmedRoadImpact: true);
            }
        }

        static void ApplyPose(GameObject root, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var delta = position - root.transform.position;
            if (delta.sqrMagnitude > 0.0000001f)
                WorkshopObjects.MoveSelection(new[] { root }, delta);
            var turn = rotation * Quaternion.Inverse(root.transform.rotation);
            if (Quaternion.Angle(Quaternion.identity, turn) > 0.0001f)
                WorkshopObjects.RotateSelection(new[] { root }, root.transform.position, turn);
            if ((root.transform.localScale - scale).sqrMagnitude > 0.0000001f)
                WorkshopObjects.SetScale(root, scale);
        }

        static void ApplyTurnRule(Scene scene, string incoming, string outgoing, bool allowed, bool deleted)
        {
            var network = WorkshopRoadEditor.Network(scene, false) ??
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "No road network for turn rule.");
            Undo.RecordObject(network, "M6 turn rule");
            var list = (network.turns ?? Array.Empty<WorkshopTurnRule>()).ToList();
            if (deleted)
            {
                list.RemoveAll(x => x.incoming == incoming && x.outgoing == outgoing);
                StripInternalRule(scene, incoming, outgoing, null);
            }
            else
            {
                var inEdge = network.Edge(incoming);
                var outEdge = network.Edge(outgoing);
                if (inEdge == null || outEdge == null || inEdge.to != outEdge.from)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                        "Turn rule edges are no longer connected: " + incoming + " > " + outgoing);
                var old = list.FirstOrDefault(x => x.incoming == incoming && x.outgoing == outgoing);
                if (old == null)
                    list.Add(new WorkshopTurnRule { incoming = incoming, outgoing = outgoing, allowed = allowed });
                else old.allowed = allowed;
                StripInternalRule(scene, incoming, outgoing, allowed);
            }
            network.turns = list.ToArray();
            network.revision++;
            network.ResetReservations();
            network.ValidateOrThrow();
            PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        }

        static void StripInternalRule(Scene scene, string incoming, string outgoing, bool? allowed)
        {
            foreach (var block in WorkshopWorld.InScene<WorkshopBlock>(scene))
            {
                var inner = block.internalTurns?.FirstOrDefault(
                    x => x.incoming == incoming && x.outgoing == outgoing);
                if (inner == null) continue;
                Undo.RecordObject(block, "M6 turn rule (block)");
                if (allowed.HasValue) inner.allowed = allowed.Value;
                else block.internalTurns = block.internalTurns
                    .Where(x => !(x.incoming == incoming && x.outgoing == outgoing)).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(block);
            }
        }

        static void ApplyMapSettings(Scene scene, WorkshopM6MapPayload p)
        {
            var session = WorkshopWorld.InScene<PolarityArenaSession>(scene).FirstOrDefault() ??
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "No arena session in map.");
            var camera = WorkshopWorld.InScene<ArenaFollowCamera>(scene).SingleOrDefault() ??
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "No unique gameplay camera in map.");
            WorkshopMapSettings.SetSpawn(session, p.spawn);
            WorkshopMapSettings.SetCamera(camera, p.customCamera, p.cameraSize,
                p.cameraAngles, p.cameraOffset, p.cameraDamping);
            foreach (var entry in p.replenishments ?? new List<WorkshopM6ReplenishmentEntry>())
            {
                var micro = WorkshopWorld.InScene<ArenaMicroScene>(scene)
                    .FirstOrDefault(m => m.ClusterId == entry.clusterId);
                if (micro == null)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                        "No replenishment cluster: " + entry.clusterId);
                Undo.RecordObject(micro, "M6 replenishment");
                micro.ConfigureReplenishment(entry.enabled);
                micro.ValidateOrThrow();
                PrefabUtility.RecordPrefabInstancePropertyModifications(micro);
            }
            session.ValidateOrThrow();
        }

        static GameObject RequireTarget(WorkshopM6TxContext ctx, string targetId)
        {
            var target = FindTarget(ctx.LiveScene, targetId);
            if (target == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "Target not found in source scene: " + targetId);
            return target;
        }

        public static GameObject FindTarget(Scene scene, string targetId)
        {
            if (!scene.IsValid() || string.IsNullOrEmpty(targetId)) return null;
            foreach (var root in scene.GetRootGameObjects())
            {
                var key = MapEditorAdminM6Snapshots.IdentityKey(root);
                if (key == targetId || key == "body:" + targetId || key == "authoring:" + targetId ||
                    key == "road:" + targetId || key == "mapObject:" + targetId) return root;
            }
            return null;
        }

        static WorkshopRoadSegment RequireRoad(WorkshopM6TxContext ctx, string roadId)
        {
            var road = WorkshopWorld.InScene<WorkshopRoadSegment>(ctx.LiveScene)
                .FirstOrDefault(r => r.roadId == roadId);
            if (road == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "Road not found: " + roadId);
            return road;
        }

        static List<string> ResolveTargetIds(WorkshopM6TxContext ctx, WorkshopM6ChangeEntry entry,
            WorkshopM6PlacePayload payload)
        {
            var ids = new List<string>();
            if (!string.IsNullOrEmpty(entry.targetId)) ids.Add(entry.targetId);
            if (entry.kind is WorkshopM6ChangeKind.DeleteObjects or WorkshopM6ChangeKind.DuplicateObjects)
                foreach (var extra in ctx.Request.targetIds ?? new List<string>())
                    if (!string.IsNullOrEmpty(extra) && !ids.Contains(extra)) ids.Add(extra);
            if (payload != null && !string.IsNullOrEmpty(payload.duplicateGroupId))
                foreach (var id in payload.duplicateGroupId.Split(','))
                    if (!string.IsNullOrEmpty(id) && !ids.Contains(id)) ids.Add(id);
            return ids;
        }

        static GameObject[] ResolveTargets(WorkshopM6TxContext ctx, WorkshopM6ChangeEntry entry,
            WorkshopM6PlacePayload payload)
        {
            var roots = ResolveTargetIds(ctx, entry, payload)
                .Select(id => FindTarget(ctx.LiveScene, id)).Where(r => r != null).ToArray();
            if (roots.Length == 0)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "No resolvable targets for " + entry.kind + ".");
            return roots;
        }

        static void RequireNoOverlap(GameObject created)
        {
            var body = created.GetComponent<RuntimeCollectibleBody>();
            var bounds = body != null ? body.WorldBounds :
                WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(created));
            foreach (var other in WorkshopWorld.InScene<RuntimeCollectibleBody>(created.scene))
            {
                if (other.gameObject == created || created.transform.IsChildOf(other.transform)) continue;
                if (other.WorldBounds.Intersects(bounds))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.ApplyFailed,
                        "Placement overlaps an existing body: " + other.StableInstanceId);
            }
        }

        static string StableIdOf(GameObject go)
        {
            var body = go.GetComponent<RuntimeCollectibleBody>();
            if (body != null) return body.StableInstanceId;
            var author = go.GetComponent<WorkshopObjectAuthoring>();
            if (author != null) return author.authoringId;
            var road = go.GetComponent<WorkshopRoadSegment>();
            if (road != null) return road.roadId;
            return go.name;
        }

        static T Payload<T>(WorkshopM6ChangeEntry entry) where T : class
        {
            var payload = string.IsNullOrEmpty(entry.payloadJson) ? null : JsonUtility.FromJson<T>(entry.payloadJson);
            if (payload == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                    "Missing payload for " + entry.kind + ".");
            return payload;
        }
    }
}
