using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Scope executors: the only place where a scope actually writes bytes. Each
    /// delegates persistence to the existing single-writer APIs (WorkshopDocument,
    /// WorkshopSave) under the transaction lease — no second writer is created.
    /// </summary>
    public abstract class WorkshopM6ExecutorBase : IWorkshopM6ScopeExecutor
    {
        public abstract WorkshopM6SaveScope Scope { get; }
        public virtual string WrittenPath(WorkshopM6TxContext ctx) => ctx.Request.sourcePath;

        public virtual void Apply(WorkshopM6TxContext ctx) => MapEditorAdminM6Apply.ApplyEntries(ctx);

        public virtual void Reopen(WorkshopM6TxContext ctx)
        {
            ctx.LiveScene = EditorSceneManager.OpenScene(ctx.Request.sourcePath, OpenSceneMode.Single);
        }

        public abstract void Save(WorkshopM6TxContext ctx);
        public abstract void Verify(WorkshopM6TxContext ctx);
        public virtual void Cleanup(WorkshopM6TxContext ctx) { }

        protected GameObject RequireTarget(Scene scene, string targetId)
        {
            var target = MapEditorAdminM6Apply.FindTarget(scene, targetId);
            if (target == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Target missing after reopen: " + targetId);
            return target;
        }

        /// <summary>Semantic post-reopen verification, per change entry.</summary>
        protected void VerifyEntries(WorkshopM6TxContext ctx, Scene scene)
        {
            foreach (var entry in ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>())
                VerifyEntry(ctx, entry, scene);
            foreach (var map in ctx.IdMap)
                if (map.kind == "draft" || map.kind == "road")
                    RequireSavedMapping(ctx, map, scene);
        }

        void RequireSavedMapping(WorkshopM6TxContext ctx, WorkshopM6IdMapping map, Scene scene)
        {
            bool found = !string.IsNullOrEmpty(map.objectKey)
                ? MapEditorAdminM6Apply.FindTarget(scene, map.objectKey) != null
                : WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                      .Any(b => b.StableInstanceId == map.savedId) ||
                  WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene)
                      .Any(a => a.authoringId == map.savedId) ||
                  WorkshopWorld.InScene<WorkshopRoadSegment>(scene)
                      .Any(r => r.roadId == map.savedId);
            if (!found)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Created object did not persist after reopen: " +
                    (map.objectKey ?? map.savedId));
        }

        protected virtual void VerifyEntry(WorkshopM6TxContext ctx, WorkshopM6ChangeEntry entry,
            Scene scene, GameObject explicitTarget = null)
        {
            switch (entry.kind)
            {
                case WorkshopM6ChangeKind.SetInstanceTransform:
                {
                    var p = Payload<WorkshopM6TransformPayload>(entry);
                    var target = explicitTarget ?? RequireTarget(scene, entry.targetId);
                    RequireNear(target.transform.position, p.position, 1e-4f, "position");
                    if (p.hasRotation)
                        RequireNear(target.transform.rotation, p.rotation, 1e-4f, "rotation");
                    if (p.hasScale)
                        RequireNear(target.transform.localScale, p.scale, 1e-4f, "scale");
                    break;
                }
                case WorkshopM6ChangeKind.SetPhysics:
                {
                    var p = Payload<WorkshopM6PhysicsPayload>(entry);
                    var actual = WorkshopObjects.DescribePhysics(
                        explicitTarget ?? RequireTarget(scene, entry.targetId));
                    RequireNear(actual.mass, p.physics.mass, 1e-4f, "mass");
                    RequireNear(actual.linearDamping, p.physics.linearDamping, 1e-4f, "linearDamping");
                    RequireNear(actual.angularDamping, p.physics.angularDamping, 1e-4f, "angularDamping");
                    if (actual.useGravity != p.physics.useGravity || actual.isKinematic != p.physics.isKinematic ||
                        actual.constraints != p.physics.constraints ||
                        actual.collisionDetectionMode != p.physics.collisionDetectionMode ||
                        actual.interpolation != p.physics.interpolation ||
                        actual.automaticCenterOfMass != p.physics.automaticCenterOfMass ||
                        (!p.physics.automaticCenterOfMass &&
                         (actual.centerOfMass - p.physics.centerOfMass).sqrMagnitude > 1e-8f))
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Physics state mismatch after reopen for " + entry.targetId);
                    break;
                }
                case WorkshopM6ChangeKind.SetColliders:
                {
                    var p = Payload<WorkshopM6ColliderPayload>(entry);
                    var target = explicitTarget ?? RequireTarget(scene, entry.targetId);
                    foreach (var expected in p.colliders ?? new List<WorkshopColliderDescriptor>())
                    {
                        var collider = WorkshopObjects.ResolveCollider(target, expected);
                        if (collider == null)
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                                "Collider missing after reopen: " + expected.childPath);
                        if (collider.enabled != expected.enabled || collider.isTrigger != expected.trigger)
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                                "Collider flags mismatch after reopen: " + expected.childPath);
                        if (collider is BoxCollider box)
                        {
                            RequireNear(box.center, expected.center, 1e-4f, "collider center");
                            RequireNear(box.size, expected.size, 1e-4f, "collider size");
                        }
                        else if (collider is SphereCollider sphere)
                        {
                            RequireNear(sphere.center, expected.center, 1e-4f, "collider center");
                            RequireNear(sphere.radius, expected.radius, 1e-4f, "collider radius");
                        }
                        else if (collider is CapsuleCollider capsule)
                        {
                            RequireNear(capsule.center, expected.center, 1e-4f, "collider center");
                            RequireNear(capsule.radius, expected.radius, 1e-4f, "collider radius");
                            RequireNear(capsule.height, expected.height, 1e-4f, "collider height");
                        }
                    }
                    break;
                }
                case WorkshopM6ChangeKind.ApplyAnimation:
                {
                    var p = Payload<WorkshopM6AnimationPayload>(entry);
                    var pose = (explicitTarget ?? RequireTarget(scene, entry.targetId))
                        .GetComponent<WorkshopPoseAnimation>();
                    if (pose == null || pose.clip == null)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Animation clip missing after reopen for " + entry.targetId);
                    if (!string.Equals(WorkshopPaths.Hash(JsonUtility.ToJson(pose.clip)),
                            WorkshopPaths.Hash(JsonUtility.ToJson(p.clip)), StringComparison.Ordinal) ||
                        pose.fixedPose != p.fixedPose || pose.loop != p.loop ||
                        Mathf.Abs(pose.speed - p.speed) > 1e-4f ||
                        Mathf.Abs(pose.fixedTime - p.fixedTime) > 1e-4f)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Animation settings mismatch after reopen for " + entry.targetId);
                    break;
                }
                case WorkshopM6ChangeKind.DeleteObjects:
                {
                    if (MapEditorAdminM6Apply.FindTarget(scene, entry.targetId) != null)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Deleted object still present after reopen: " + entry.targetId);
                    break;
                }
                case WorkshopM6ChangeKind.UpsertRoad:
                {
                    var p = Payload<WorkshopM6RoadPayload>(entry);
                    string roadId = !string.IsNullOrEmpty(p?.sourceRoadId) ? p.sourceRoadId
                        : ctx.IdMap.FirstOrDefault(m => m.localId == entry.targetId && m.kind == "road")?.savedId;
                    var road = WorkshopWorld.InScene<WorkshopRoadSegment>(scene)
                        .FirstOrDefault(r => r.roadId == roadId);
                    if (entry.deleted)
                    {
                        if (road != null)
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                                "Deleted road still present: " + roadId);
                        break;
                    }
                    if (road == null)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Road missing after reopen: " + roadId);
                    if (!entry.deleted && p != null)
                    {
                        if (Mathf.Abs(road.width - p.width) > 1e-4f || road.twoWay != p.twoWay ||
                            road.majorRoad != p.majorRoad || road.points.Length != p.points.Length ||
                            (!string.IsNullOrEmpty(p.displayName) &&
                             !string.Equals(road.displayName, p.displayName, StringComparison.Ordinal)))
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                                "Road properties mismatch after reopen: " + roadId);
                        for (int i = 0; i < road.points.Length; i++)
                            RequireNear(road.transform.TransformPoint(road.points[i]), p.points[i],
                                1e-4f, "road point " + i);
                    }
                    break;
                }
                case WorkshopM6ChangeKind.SetTurnRule:
                {
                    var p = Payload<WorkshopM6TurnPayload>(entry);
                    var network = WorkshopWorld.InScene<WorkshopRoadNetwork>(scene).FirstOrDefault();
                    var rule = network?.turns?.FirstOrDefault(t =>
                        t.incoming == p.incoming && t.outgoing == p.outgoing);
                    if (entry.deleted ? rule != null : rule == null || rule.allowed != p.allowed)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Turn rule mismatch after reopen: " + p.incoming + ">" + p.outgoing);
                    break;
                }
                case WorkshopM6ChangeKind.AssignRoute:
                {
                    var p = Payload<WorkshopM6RoutePayload>(entry);
                    var root = MapEditorAdminM6Apply.FindTarget(scene, p.vehicleId);
                    var follower = root?.GetComponent<WorkshopRoadFollower>();
                    if (follower == null ||
                        !(follower.manualRoute ?? Array.Empty<string>()).SequenceEqual(
                            p.edges ?? Array.Empty<string>(), StringComparer.Ordinal) ||
                        follower.loop != p.loop)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Route mismatch after reopen for " + p.vehicleId);
                    break;
                }
                case WorkshopM6ChangeKind.SetMapSettings:
                {
                    var p = Payload<WorkshopM6MapPayload>(entry);
                    var actual = MapEditorAdminM6Snapshots.Capture(scene, scene.path, null).map;
                    RequireNear(new Vector3(actual.spawn.x, 0f, actual.spawn.y),
                        new Vector3(p.spawn.x, 0f, p.spawn.y), 1e-4f, "spawn");
                    if (actual.customCamera != p.customCamera)
                        throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                            "Custom camera flag mismatch after reopen.");
                    var defaults = new WorkshopM6MapPayload();
                    RequireNear(actual.cameraSize,
                        p.customCamera ? p.cameraSize : defaults.cameraSize,
                        1e-4f, "camera size");
                    RequireNear(actual.cameraAngles,
                        p.customCamera ? p.cameraAngles : defaults.cameraAngles,
                        1e-4f, "camera angles");
                    RequireNear(actual.cameraOffset,
                        p.customCamera ? p.cameraOffset : defaults.cameraOffset,
                        1e-4f, "camera offset");
                    RequireNear(actual.cameraDamping,
                        p.customCamera ? p.cameraDamping : defaults.cameraDamping,
                        1e-4f, "camera damping");
                    foreach (var r in p.replenishments ?? new List<WorkshopM6ReplenishmentEntry>())
                    {
                        var actualEntry = actual.replenishments.FirstOrDefault(x => x.clusterId == r.clusterId);
                        if (actualEntry == null || actualEntry.enabled != r.enabled)
                            throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                                "Replenishment mismatch for cluster " + r.clusterId);
                    }
                    break;
                }
                case WorkshopM6ChangeKind.PlaceObject:
                case WorkshopM6ChangeKind.DuplicateObjects:
                    VerifyCreatedPose(ctx, entry, scene);
                    break;
                case WorkshopM6ChangeKind.SetProfile:
                case WorkshopM6ChangeKind.SavePrefabSource:
                    break; // scope-specific verification
            }
        }

        void VerifyCreatedPose(WorkshopM6TxContext ctx, WorkshopM6ChangeEntry entry, Scene scene)
        {
            var payload = Payload<WorkshopM6PlacePayload>(entry);
            var mapping = ctx.IdMap.FirstOrDefault(m =>
                string.Equals(m.localId, entry.targetId, StringComparison.Ordinal) &&
                (m.kind == "draft" || m.kind == "deleted-draft"));
            if (mapping == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Created draft has no identity mapping: " + entry.targetId);
            string lookup = !string.IsNullOrEmpty(mapping.objectKey)
                ? mapping.objectKey : mapping.savedId;
            var target = MapEditorAdminM6Apply.FindTarget(scene, lookup);
            if (!payload.active)
            {
                if (target != null)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                        "Inactive duplicate persisted after reopen: " + entry.targetId);
                return;
            }
            if (target == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Created object is missing after reopen: " + entry.targetId);
            RequireNear(target.transform.position, payload.position, 1e-4f, "created position");
            RequireNear(target.transform.rotation, payload.rotation, 1e-4f, "created rotation");
            RequireNear(target.transform.localScale, payload.scale, 1e-4f, "created scale");
        }

        /// <summary>
        /// Neighbour-equivalence check: after reopen, objects the request never touched
        /// must be byte-equivalent to the baseline. This is the "no dirty neighbour"
        /// guarantee turned into a verification, not an assumption.
        /// </summary>
        protected void RequireCleanNeighbours(WorkshopM6TxContext ctx, WorkshopM6AuthoringSnapshot reopened)
        {
            var integrity = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(reopened, "post-save");
            if (integrity.Count > 0)
                throw new WorkshopM6Exception(integrity[0].code, integrity[0].message,
                    integrity[0].verdict);
            var observed = MapEditorAdminM6Diff.Compute(ctx.Baseline, reopened);
            var declared = MapEditorAdminM6Diff.RemapObjectKeys(ctx.Declared, ctx.IdMap);
            var unexpected = MapEditorAdminM6Diff.Unexpected(declared, observed,
                ctx.Request.scope == WorkshopM6SaveScope.Map);
            if (unexpected.Count > 0)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Unrelated content changed during save: " + unexpected[0].objectKey + " " + unexpected[0].field,
                    WorkshopM6ScopeVerdict.RejectedDirtyNeighbour);
        }

        static T Payload<T>(WorkshopM6ChangeEntry entry) where T : class =>
            string.IsNullOrEmpty(entry.payloadJson) ? null : JsonUtility.FromJson<T>(entry.payloadJson);

        static void RequireNear(Vector3 actual, Vector3 expected, float eps, string what)
        {
            if ((actual - expected).sqrMagnitude > eps * eps)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    what + " mismatch: expected " + expected + ", got " + actual);
        }

        static void RequireNear(Quaternion actual, Quaternion expected, float eps, string what)
        {
            if (Quaternion.Angle(actual, expected) > .05f)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    what + " mismatch: expected " + expected + ", got " + actual);
        }

        static void RequireNear(float actual, float expected, float eps, string what)
        {
            if (Mathf.Abs(actual - expected) > eps)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    what + " mismatch: expected " + expected + ", got " + actual);
        }
    }

    /// <summary>Whole-source map save via WorkshopDocument.SaveSceneSnapshot.</summary>
    public sealed class WorkshopM6MapExecutor : WorkshopM6ExecutorBase
    {
        public override WorkshopM6SaveScope Scope => WorkshopM6SaveScope.Map;

        public override void Save(WorkshopM6TxContext ctx)
        {
            using (ctx.Ports.Lease.AsWriter(ctx.LeaseOwner))
                WorkshopDocument.SaveSceneSnapshot(ctx.LiveScene);
            ctx.SavedAssetPath = ctx.Request.sourcePath;
        }

        public override void Verify(WorkshopM6TxContext ctx)
        {
            VerifyEntries(ctx, ctx.LiveScene);
            ctx.PostSave = ctx.Ports.Scenes.CaptureScene(ctx.LiveScene);
            RequireCleanNeighbours(ctx, ctx.PostSave);
        }
    }

    /// <summary>Selective single-instance save via WorkshopSave.SaveInstanceSnapshot.</summary>
    public sealed class WorkshopM6InstanceExecutor : WorkshopM6ExecutorBase
    {
        public override WorkshopM6SaveScope Scope => WorkshopM6SaveScope.Instance;

        public override void Save(WorkshopM6TxContext ctx)
        {
            var target = RequireTarget(ctx.LiveScene, ctx.Request.targetId);
            using (ctx.Ports.Lease.AsWriter(ctx.LeaseOwner))
                WorkshopSave.SaveInstanceSnapshot(target);
            ctx.SavedAssetPath = ctx.Request.sourcePath;
        }

        public override void Verify(WorkshopM6TxContext ctx)
        {
            VerifyEntries(ctx, ctx.LiveScene);
            ctx.PostSave = ctx.Ports.Scenes.CaptureScene(ctx.LiveScene);
            RequireCleanNeighbours(ctx, ctx.PostSave);
        }
    }

    /// <summary>Prefab source write via WorkshopSave.SavePrefabSnapshot.</summary>
    public sealed class WorkshopM6PrefabExecutor : WorkshopM6ExecutorBase
    {
        public override WorkshopM6SaveScope Scope => WorkshopM6SaveScope.Prefab;

        public override string WrittenPath(WorkshopM6TxContext ctx) => PrefabPath(ctx);

        static string PrefabPath(WorkshopM6TxContext ctx)
        {
            var entry = (ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>())
                .FirstOrDefault(c => c.kind == WorkshopM6ChangeKind.SavePrefabSource);
            if (entry == null || string.IsNullOrEmpty(entry.targetPath))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidRequest,
                    "Prefab scope requires a SavePrefabSource entry with targetPath.");
            return entry.targetPath;
        }

        public override void Save(WorkshopM6TxContext ctx)
        {
            var target = RequireTarget(ctx.LiveScene, ctx.Request.targetId);
            string path = PrefabPath(ctx);
            using (ctx.Ports.Lease.AsWriter(ctx.LeaseOwner))
                WorkshopSave.SavePrefabSnapshot(target, path);
            ctx.SavedAssetPath = path;
        }

        public override void Reopen(WorkshopM6TxContext ctx)
        {
            // Restore the containing scene from its unchanged bytes so prefab-scoped
            // staging changes cannot leak as an unsaved map edit. Verify the written
            // prefab independently in an isolated preview.
            ctx.LiveScene = EditorSceneManager.OpenScene(ctx.Request.sourcePath, OpenSceneMode.Single);
            ctx.VerificationRoot = PrefabUtility.LoadPrefabContents(PrefabPath(ctx));
        }

        public override void Verify(WorkshopM6TxContext ctx)
        {
            var root = ctx.VerificationRoot;
            if (root == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Prefab contents could not be reloaded.");
            var reopened = MapEditorAdminM6Snapshots.Capture(root.scene, PrefabPath(ctx), null);
            var integrity = MapEditorAdminM6Validation.ValidateSnapshotIntegrity(
                reopened, "prefab-post-save");
            if (integrity.Count > 0)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    integrity[0].message, integrity[0].verdict);
            foreach (var entry in ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>())
            {
                if (entry.kind == WorkshopM6ChangeKind.SavePrefabSource) continue;
                if (entry.kind != WorkshopM6ChangeKind.SetInstanceTransform &&
                    entry.kind != WorkshopM6ChangeKind.SetPhysics &&
                    entry.kind != WorkshopM6ChangeKind.SetColliders &&
                    entry.kind != WorkshopM6ChangeKind.ApplyAnimation)
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnsupportedScope,
                        "Prefab scope supports transform/physics/collider/animation changes only.");
                // request.targetId identifies the selected scene instance. The prefab
                // source deliberately owns a separate template identity, so verification
                // must inspect the already path-validated prefab root directly.
                VerifyEntry(ctx, entry, root.scene, root);
            }
            ctx.PostSave = ctx.Ports.Scenes.CaptureScene(ctx.LiveScene);
            RequireCleanNeighbours(ctx, ctx.PostSave);
        }

        public override void Cleanup(WorkshopM6TxContext ctx)
        {
            if (ctx.VerificationRoot == null) return;
            PrefabUtility.UnloadPrefabContents(ctx.VerificationRoot);
            ctx.VerificationRoot = null;
        }
    }

    /// <summary>Shared collectible profile write via WorkshopSave.SaveProfileSnapshot.</summary>
    public sealed class WorkshopM6ProfileExecutor : WorkshopM6ExecutorBase
    {
        public override WorkshopM6SaveScope Scope => WorkshopM6SaveScope.Profile;

        public override string WrittenPath(WorkshopM6TxContext ctx)
        {
            var target = MapEditorAdminM6Apply.FindTarget(ctx.LiveScene, ctx.Request.targetId);
            var definition = target?.GetComponent<CollectibleAuthoring>()?.definition;
            if (definition == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.UnresolvedReference,
                    "Profile target has no collectible definition: " + ctx.Request.targetId);
            return AssetDatabase.GetAssetPath(definition);
        }

        public override void Save(WorkshopM6TxContext ctx)
        {
            var target = RequireTarget(ctx.LiveScene, ctx.Request.targetId);
            using (ctx.Ports.Lease.AsWriter(ctx.LeaseOwner))
                WorkshopSave.SaveProfileSnapshot(target);
            ctx.SavedAssetPath = WrittenPath(ctx);
        }

        public override void Reopen(WorkshopM6TxContext ctx)
        {
            string path = ctx.SavedAssetPath ?? WrittenPath(ctx);
            // Profile scope writes only the shared definition. Reopen the unchanged
            // containing scene so the temporary WorkshopObjectAuthoring override used
            // to feed the writer does not remain as an unsaved map edit.
            ctx.LiveScene = EditorSceneManager.OpenScene(ctx.Request.sourcePath, OpenSceneMode.Single);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            ctx.VerificationAsset = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
        }

        public override void Verify(WorkshopM6TxContext ctx)
        {
            var definition = ctx.VerificationAsset as CollectibleDefinitionAsset;
            var expected = (ctx.Request.changes ?? new List<WorkshopM6ChangeEntry>())
                .Where(c => c.kind == WorkshopM6ChangeKind.SetProfile)
                .Select(c => JsonUtility.FromJson<WorkshopM6ProfilePayload>(c.payloadJson))
                .LastOrDefault();
            if (definition == null || expected == null)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Profile asset or expectation missing after reopen.");
            if (Mathf.Abs(definition.mass - expected.mass) > 1e-4f ||
                Mathf.Abs(definition.value - expected.valueHalfUnits) > 1e-4f)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.VerificationFailed,
                    "Profile asset values mismatch after reopen.");
            ctx.PostSave = ctx.Ports.Scenes.CaptureScene(ctx.LiveScene);
            RequireCleanNeighbours(ctx, ctx.PostSave);
        }
    }
}
