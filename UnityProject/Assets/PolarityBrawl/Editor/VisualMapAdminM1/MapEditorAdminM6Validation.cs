using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PolarityBrawl.Workshop.Editor;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Runtime;
using PolarityBrawl.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Typed validation. Splits into request-shape checks (no scene needed) and
    /// baseline-aware checks (target resolution, duplicate IDs, diff semantics).
    /// Every failure is a typed issue, never a raw exception.
    /// </summary>
    public static class MapEditorAdminM6Validation
    {
        static readonly Regex OperationId = new("^[A-Za-z0-9._-]{1,96}$", RegexOptions.Compiled);

        public static bool IsValidOperationId(string value) =>
            !string.IsNullOrEmpty(value) && OperationId.IsMatch(value);

        public static void RequireOperationId(string value)
        {
            if (!IsValidOperationId(value))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidIdentifier,
                    "operationId must match ^[A-Za-z0-9._-]{1,96}$.");
        }

        /// <summary>Phase 1: request shape, source, dependencies, lease — before any scene IO.</summary>
        public static List<WorkshopM6Issue> ValidateRequest(WorkshopM6Request request, WorkshopM6Ports ports)
        {
            var issues = new List<WorkshopM6Issue>();
            if (request == null)
            {
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "request", "Empty request."));
                return issues;
            }
            if (string.IsNullOrEmpty(request.operationId) || !OperationId.IsMatch(request.operationId))
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidIdentifier, "operationId",
                    "operationId must match ^[A-Za-z0-9._-]{1,96}$."));
            if (request.schemaVersion != 1)
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "schemaVersion",
                    "Unsupported schema version " + request.schemaVersion + "."));
            if (!Enum.IsDefined(typeof(WorkshopM6SaveScope), request.scope))
                issues.Add(Issue(WorkshopM6ErrorCode.UnsupportedScope, "scope",
                    "Unknown scope " + (int)request.scope + "."));
            else if (!ports.Executors.ContainsKey(request.scope))
                issues.Add(Issue(WorkshopM6ErrorCode.UnsupportedScope, "scope",
                    "No executor registered for scope " + request.scope + ".",
                    WorkshopM6ScopeVerdict.RejectedInvalidTarget));
            if (string.IsNullOrEmpty(request.sourcePath))
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "sourcePath", "Source path is empty."));
            else
            {
                try { WorkshopPaths.RequireAssetPath(request.sourcePath); }
                catch (Exception e)
                {
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "sourcePath", e.Message));
                }
                if (!request.sourcePath.EndsWith(".unity", StringComparison.Ordinal))
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidPath, "sourcePath",
                        "Every M6A scope requires the authoritative containing scene as Assets/*.unity.",
                        WorkshopM6ScopeVerdict.RejectedUnsupportedSource));
                if (!ports.Source.Exists(request.sourcePath))
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "sourcePath",
                        "Source asset does not exist: " + request.sourcePath,
                        WorkshopM6ScopeVerdict.RejectedUnsupportedSource));
            }
            if (!string.IsNullOrEmpty(request.sourceHash) && !string.IsNullOrEmpty(request.sourcePath) &&
                ports.Source.Exists(request.sourcePath) &&
                !string.Equals(ports.Source.HashOf(request.sourcePath), request.sourceHash, StringComparison.Ordinal))
                issues.Add(Issue(WorkshopM6ErrorCode.SourceConflict, "sourceHash",
                    "Source hash changed since the request was drafted.",
                    WorkshopM6ScopeVerdict.RejectedSourceConflict));
            foreach (var dependency in request.dependencies ?? new List<WorkshopSourceStamp>())
            {
                if (dependency == null || string.IsNullOrEmpty(dependency.path) ||
                    string.IsNullOrEmpty(dependency.hash))
                {
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "dependencies",
                        "Every dependency needs a non-empty asset path and hash."));
                    continue;
                }
                try { WorkshopPaths.RequireAssetPath(dependency.path); }
                catch (Exception e)
                {
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidPath, "dependencies", e.Message));
                    continue;
                }
                if (!ports.Source.Exists(dependency.path) ||
                    !string.Equals(ports.Source.HashOf(dependency.path), dependency.hash, StringComparison.Ordinal))
                    issues.Add(Issue(WorkshopM6ErrorCode.DependencyConflict, "dependencies",
                        "Dependency changed: " + dependency.path,
                        WorkshopM6ScopeVerdict.RejectedSourceConflict));
            }
            var dependencyPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dependency in request.dependencies ?? new List<WorkshopSourceStamp>())
                if (dependency != null && !string.IsNullOrEmpty(dependency.path) &&
                    !dependencyPaths.Add(dependency.path))
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "dependencies",
                        "Dependency path is listed more than once: " + dependency.path));
            int index = 0;
            foreach (var change in request.changes ?? new List<WorkshopM6ChangeEntry>())
                ValidateChange(change, "changes[" + index++ + "]", issues);
            ValidateScopeCompatibility(request, issues);
            return issues;
        }

        static void ValidateScopeCompatibility(WorkshopM6Request request, List<WorkshopM6Issue> issues)
        {
            var changes = request.changes ?? new List<WorkshopM6ChangeEntry>();
            bool Allowed(WorkshopM6ChangeKind kind) => request.scope switch
            {
                WorkshopM6SaveScope.Map => kind is WorkshopM6ChangeKind.SetInstanceTransform
                    or WorkshopM6ChangeKind.SetPhysics or WorkshopM6ChangeKind.SetColliders
                    or WorkshopM6ChangeKind.ApplyAnimation or WorkshopM6ChangeKind.PlaceObject
                    or WorkshopM6ChangeKind.DuplicateObjects or WorkshopM6ChangeKind.DeleteObjects
                    or WorkshopM6ChangeKind.UpsertRoad or WorkshopM6ChangeKind.SetTurnRule
                    or WorkshopM6ChangeKind.AssignRoute or WorkshopM6ChangeKind.SetMapSettings,
                WorkshopM6SaveScope.Instance => kind is WorkshopM6ChangeKind.SetInstanceTransform
                    or WorkshopM6ChangeKind.SetPhysics or WorkshopM6ChangeKind.SetColliders
                    or WorkshopM6ChangeKind.ApplyAnimation,
                WorkshopM6SaveScope.Prefab => kind is WorkshopM6ChangeKind.SetInstanceTransform
                    or WorkshopM6ChangeKind.SetPhysics or WorkshopM6ChangeKind.SetColliders
                    or WorkshopM6ChangeKind.ApplyAnimation or WorkshopM6ChangeKind.SavePrefabSource,
                WorkshopM6SaveScope.Profile => kind == WorkshopM6ChangeKind.SetProfile,
                _ => false
            };
            foreach (var change in changes.Where(c => c != null && !Allowed(c.kind)))
                issues.Add(Issue(WorkshopM6ErrorCode.UnsupportedScope, "changes",
                    change.kind + " is not supported by " + request.scope + " scope.",
                    WorkshopM6ScopeVerdict.RejectedInvalidTarget));

            if (request.scope is WorkshopM6SaveScope.Instance or WorkshopM6SaveScope.Prefab
                or WorkshopM6SaveScope.Profile)
            {
                if (string.IsNullOrEmpty(request.targetId))
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidIdentifier, "targetId",
                        "Targeted scope needs one primary target."));
                foreach (var change in changes.Where(c => c != null &&
                             c.kind != WorkshopM6ChangeKind.SavePrefabSource))
                    if (!string.Equals(change.targetId, request.targetId, StringComparison.Ordinal))
                        issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "changes",
                            "Targeted scope cannot mutate another target: " + change.targetId,
                            WorkshopM6ScopeVerdict.RejectedDirtyNeighbour));
                foreach (var id in request.targetIds ?? new List<string>())
                    if (!string.IsNullOrEmpty(id) &&
                        !string.Equals(id, request.targetId, StringComparison.Ordinal))
                        issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "targetIds",
                            "Targeted scope contains an unrelated target: " + id,
                            WorkshopM6ScopeVerdict.RejectedDirtyNeighbour));
            }

            int prefabMarkers = changes.Count(c => c?.kind == WorkshopM6ChangeKind.SavePrefabSource);
            if (request.scope == WorkshopM6SaveScope.Prefab && prefabMarkers != 1)
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "changes",
                    "Prefab scope requires exactly one SavePrefabSource entry."));
            if (request.scope == WorkshopM6SaveScope.Profile &&
                changes.Count(c => c?.kind == WorkshopM6ChangeKind.SetProfile) != 1)
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "changes",
                    "Profile scope requires exactly one SetProfile entry."));
        }

        static void ValidateChange(WorkshopM6ChangeEntry entry, string field, List<WorkshopM6Issue> issues)
        {
            if (entry == null)
            {
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field, "Null change entry."));
                return;
            }
            if (!Enum.IsDefined(typeof(WorkshopM6ChangeKind), entry.kind))
            {
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".kind",
                    "Unknown change kind " + (int)entry.kind + "."));
                return;
            }
            if (entry.kind != WorkshopM6ChangeKind.SavePrefabSource && string.IsNullOrEmpty(entry.targetId))
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidIdentifier, field + ".targetId",
                    "Change target is empty."));
            switch (entry.kind)
            {
                case WorkshopM6ChangeKind.SetInstanceTransform:
                {
                    var p = Payload<WorkshopM6TransformPayload>(entry);
                    if (p == null) { BadPayload(entry, field, issues); break; }
                    if (!Finite(p.position) || !Finite(p.rotation) || !Finite(p.scale))
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Transform contains a non-finite value."));
                    else if (p.hasScale && (p.scale.x <= 0 || p.scale.y <= 0 || p.scale.z <= 0))
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payload",
                            "Scale must be positive."));
                    break;
                }
                case WorkshopM6ChangeKind.SetPhysics:
                {
                    var p = Payload<WorkshopM6PhysicsPayload>(entry);
                    var d = p?.physics;
                    if (d == null) { BadPayload(entry, field, issues); break; }
                    if (!float.IsFinite(d.mass) || d.mass <= 0 ||
                        !float.IsFinite(d.linearDamping) || d.linearDamping < 0 ||
                        !float.IsFinite(d.angularDamping) || d.angularDamping < 0 ||
                        !float.IsFinite(d.centerOfMass.sqrMagnitude))
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Physics payload requires positive mass and finite damping/COM."));
                    break;
                }
                case WorkshopM6ChangeKind.SetColliders:
                {
                    var p = Payload<WorkshopM6ColliderPayload>(entry);
                    if (p == null) { BadPayload(entry, field, issues); break; }
                    int i = 0;
                    foreach (var c in p.colliders ?? new List<WorkshopColliderDescriptor>())
                    {
                        string at = field + ".colliders[" + i++ + "]";
                        if (!Finite(c.center) || !Finite(c.size) || !float.IsFinite(c.radius) || !float.IsFinite(c.height))
                            issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, at, "Collider has non-finite values."));
                        else if (c.size.x <= 0 || c.size.y <= 0 || c.size.z <= 0 || c.radius < 0 || c.height < 0)
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, at, "Collider dimensions must be positive."));
                    }
                    break;
                }
                case WorkshopM6ChangeKind.ApplyAnimation:
                {
                    var p = Payload<WorkshopM6AnimationPayload>(entry);
                    if (p == null || p.clip == null) { BadPayload(entry, field, issues); break; }
                    if (!float.IsFinite(p.fixedTime) || !float.IsFinite(p.speed) || p.speed <= 0)
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Animation time/speed must be finite and speed positive."));
                    break;
                }
                case WorkshopM6ChangeKind.PlaceObject:
                case WorkshopM6ChangeKind.DuplicateObjects:
                {
                    var p = Payload<WorkshopM6PlacePayload>(entry);
                    if (p == null) { BadPayload(entry, field, issues); break; }
                    if (entry.kind == WorkshopM6ChangeKind.PlaceObject)
                    {
                        if (string.IsNullOrEmpty(p.sourceGuid))
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payload",
                                "Placement needs a source prefab GUID."));
                        else
                        {
                            string sourcePath = AssetDatabase.GUIDToAssetPath(p.sourceGuid);
                            if (string.IsNullOrEmpty(sourcePath) ||
                                AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath) == null)
                                issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference,
                                    field + ".payload.sourceGuid",
                                    "Placement source prefab does not exist: " + p.sourceGuid));
                        }
                        if (!p.active)
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest,
                                field + ".payload.active",
                                "PlaceObject cannot create an inactive/deleted draft; omit it instead."));
                    }
                    else if (string.IsNullOrEmpty(p.sourceId))
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidIdentifier,
                            field + ".payload.sourceId",
                            "DuplicateObjects needs one existing sourceId."));
                    if (!Finite(p.position) || !Finite(p.rotation) || !Finite(p.scale) ||
                        p.scale.x <= 0 || p.scale.y <= 0 || p.scale.z <= 0)
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Placement transform must be finite with positive scale."));
                    break;
                }
                case WorkshopM6ChangeKind.UpsertRoad:
                {
                    var p = Payload<WorkshopM6RoadPayload>(entry);
                    if (p == null) { BadPayload(entry, field, issues); break; }
                    if (!entry.deleted)
                    {
                        if ((p.points?.Length ?? 0) < 2 || !float.IsFinite(p.width) || p.width < .25f)
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payload",
                                "Road needs ≥2 points and width ≥ 0.25."));
                        else if (p.points.Any(v => !Finite(v)))
                            issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                                "Road points must be finite."));
                    }
                    break;
                }
                case WorkshopM6ChangeKind.SetTurnRule:
                {
                    var p = Payload<WorkshopM6TurnPayload>(entry);
                    if (p == null || string.IsNullOrEmpty(p.incoming) || string.IsNullOrEmpty(p.outgoing))
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payload",
                            "Turn rule needs incoming and outgoing edge IDs."));
                    break;
                }
                case WorkshopM6ChangeKind.AssignRoute:
                {
                    var p = Payload<WorkshopM6RoutePayload>(entry);
                    if (p == null || string.IsNullOrEmpty(p.vehicleId))
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payload",
                            "Route assignment needs a vehicle ID."));
                    break;
                }
                case WorkshopM6ChangeKind.SetMapSettings:
                {
                    var p = Payload<WorkshopM6MapPayload>(entry);
                    if (p == null) { BadPayload(entry, field, issues); break; }
                    if (!float.IsFinite(p.spawn.x) || !float.IsFinite(p.spawn.y) ||
                        !Finite(p.cameraAngles) || !Finite(p.cameraOffset) ||
                        !float.IsFinite(p.cameraSize) || p.cameraSize <= 0 ||
                        !float.IsFinite(p.cameraDamping) || p.cameraDamping < .01f ||
                        p.cameraDamping > 2f || p.cameraAngles.x < 5f || p.cameraAngles.x > 85f)
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Map settings require finite values, positive size, camera tilt 5-85° and damping 0.01-2 s."));
                    var clusterIds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var replenishment in p.replenishments ?? new List<WorkshopM6ReplenishmentEntry>())
                        if (replenishment == null || string.IsNullOrEmpty(replenishment.clusterId) ||
                            !clusterIds.Add(replenishment.clusterId))
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidIdentifier,
                                field + ".payload.replenishments",
                                "Replenishment cluster IDs must be non-empty and unique."));
                    break;
                }
                case WorkshopM6ChangeKind.SetProfile:
                {
                    var p = Payload<WorkshopM6ProfilePayload>(entry);
                    if (p == null || !float.IsFinite(p.mass) || p.mass <= 0 || !float.IsFinite(p.valueHalfUnits) || p.valueHalfUnits <= 0)
                        issues.Add(Issue(WorkshopM6ErrorCode.NonFiniteValue, field + ".payload",
                            "Profile needs positive finite mass and value."));
                    break;
                }
                case WorkshopM6ChangeKind.SavePrefabSource:
                    if (string.IsNullOrEmpty(entry.targetPath) ||
                        !entry.targetPath.EndsWith(".prefab", StringComparison.Ordinal))
                    {
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".targetPath",
                            "Prefab scope needs a .prefab target path."));
                        break;
                    }
                    try { WorkshopPaths.RequireAssetPath(entry.targetPath, ".prefab"); }
                    catch (Exception e)
                    {
                        issues.Add(Issue(WorkshopM6ErrorCode.InvalidPath,
                            field + ".targetPath", e.Message));
                    }
                    break;
            }
        }

        public static List<WorkshopM6Issue> ValidateSceneScope(WorkshopM6Request request, Scene scene)
        {
            var issues = new List<WorkshopM6Issue>();
            // Pure port tests intentionally use no Scene. Real map saves validate every
            // scene-owned MapSettings target before the first mutation.
            if (request.scope == WorkshopM6SaveScope.Map)
            {
                if (!scene.IsValid()) return issues;
                if (!scene.isLoaded ||
                    !string.Equals(scene.path, request.sourcePath, StringComparison.Ordinal))
                    issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "sourcePath",
                        "Authoritative source scene is not loaded.",
                        WorkshopM6ScopeVerdict.RejectedUnsupportedSource));
                else
                    issues.AddRange(ValidateMapSettingsTargets(request, scene));
                return issues;
            }
            if (!scene.IsValid() || !scene.isLoaded ||
                !string.Equals(scene.path, request.sourcePath, StringComparison.Ordinal))
            {
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "sourcePath",
                    "Authoritative source scene is not loaded.",
                    WorkshopM6ScopeVerdict.RejectedUnsupportedSource));
                return issues;
            }
            var target = MapEditorAdminM6Apply.FindTarget(scene, request.targetId);
            if (target == null)
            {
                issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, "targetId",
                    "Target not found in authoritative source: " + request.targetId,
                    WorkshopM6ScopeVerdict.RejectedInvalidTarget));
                return issues;
            }
            if (EditorApplication.isPlaying)
            {
                issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "scope",
                    "Stop the trial before saving authoring sources.",
                    WorkshopM6ScopeVerdict.RejectedSimulationState));
            }
            else if (request.scope == WorkshopM6SaveScope.Profile)
            {
                // The request payload is the new override. Requiring a pre-existing
                // hasBalanceOverride flag here would reject the first legitimate profile edit
                // before Apply has a chance to stage it.
                var definition = target.GetComponent<CollectibleAuthoring>()?.definition;
                var authoring = target.GetComponent<WorkshopObjectAuthoring>();
                string definitionPath = definition == null ? null : AssetDatabase.GetAssetPath(definition);
                if (definition == null || authoring == null || string.IsNullOrEmpty(definitionPath) ||
                    definitionPath.EndsWith(".unity", StringComparison.Ordinal))
                    issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "scope",
                        "Profile scope requires one scene instance with Workshop authoring and a separate definition asset.",
                        WorkshopM6ScopeVerdict.RejectedInvalidTarget));
            }
            else
            {
                int legacyScope = request.scope == WorkshopM6SaveScope.Instance ? 0 : 1;
                string reason = WorkshopSave.ScopeReason(target, legacyScope);
                if (!string.IsNullOrEmpty(reason))
                    issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "scope", reason,
                        request.scope == WorkshopM6SaveScope.Prefab
                            ? WorkshopM6ScopeVerdict.RejectedExternalReference
                            : WorkshopM6ScopeVerdict.RejectedInvalidTarget));
            }
            if (request.scope == WorkshopM6SaveScope.Prefab)
            {
                var marker = (request.changes ?? new List<WorkshopM6ChangeEntry>())
                    .SingleOrDefault(c => c?.kind == WorkshopM6ChangeKind.SavePrefabSource);
                var source = PrefabUtility.GetCorrespondingObjectFromSource(target);
                string actualPath = source == null ? null : AssetDatabase.GetAssetPath(source);
                if (marker == null || string.IsNullOrEmpty(actualPath) ||
                    !string.Equals(marker.targetPath, actualPath, StringComparison.Ordinal))
                    issues.Add(Issue(WorkshopM6ErrorCode.ScopeRejected, "changes.SavePrefabSource",
                        "Prefab targetPath does not match the selected object's own prefab source.",
                        WorkshopM6ScopeVerdict.RejectedExternalReference));
                foreach (var authoring in target.GetComponentsInChildren<WorkshopObjectAuthoring>(true))
                {
                    if (authoring == null || string.IsNullOrEmpty(authoring.authoringId)) continue;
                    using var data = new SerializedObject(authoring);
                    data.Update();
                    var id = data.FindProperty("authoringId");
                    bool safeInstanceIdentity = id != null &&
                        PrefabUtility.IsPartOfPrefabInstance(authoring) &&
                        !PrefabUtility.IsAddedComponentOverride(authoring) &&
                        id.prefabOverride;
                    if (safeInstanceIdentity) continue;
                    issues.Add(Issue(WorkshopM6ErrorCode.UnsupportedScope,
                        "targetId.authoringId",
                        "Prefab save would erase an inherited scene-instance authoringId. " +
                        "Assign and save a unique authoringId override on the map instance first.",
                        WorkshopM6ScopeVerdict.RejectedUnsupportedSource));
                }
            }
            return issues;
        }

        static List<WorkshopM6Issue> ValidateMapSettingsTargets(
            WorkshopM6Request request, Scene scene)
        {
            var issues = new List<WorkshopM6Issue>();
            foreach (var change in request.changes ?? new List<WorkshopM6ChangeEntry>())
            {
                if (change?.kind != WorkshopM6ChangeKind.SetMapSettings) continue;
                var payload = Payload<WorkshopM6MapPayload>(change);
                if (payload == null) continue; // shape validation already reports it
                var sessions = WorkshopWorld.InScene<PolarityArenaSession>(scene).ToArray();
                var cameras = WorkshopWorld.InScene<ArenaFollowCamera>(scene).ToArray();
                if (sessions.Length != 1)
                {
                    issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, "map.session",
                        "MapSettings requires exactly one arena session."));
                    continue;
                }
                if (cameras.Length != 1)
                    issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, "map.camera",
                        "MapSettings requires exactly one gameplay camera."));

                var serialized = new SerializedObject(sessions[0]);
                var boundary = serialized.FindProperty("boundaryVertices");
                if (boundary == null || boundary.arraySize < 3)
                    issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, "map.boundary",
                        "Map boundary is missing or invalid."));
                else
                {
                    float sign = 0f;
                    float inset = GrowthCurve.BaseDiameter * .5f + .08f;
                    for (int i = 0; i < boundary.arraySize; i++)
                    {
                        var a = boundary.GetArrayElementAtIndex(i).vector2Value;
                        var b = boundary.GetArrayElementAtIndex((i + 1) % boundary.arraySize).vector2Value;
                        var d = b - a;
                        var point = payload.spawn - a;
                        float cross = d.x * point.y - d.y * point.x;
                        if (d.magnitude < .001f || Mathf.Abs(cross) / d.magnitude < inset ||
                            sign != 0f && Mathf.Sign(cross) != sign)
                        {
                            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "map.spawn",
                                "Spawn must stay inside the authored boundary with aperture clearance."));
                            break;
                        }
                        sign = Mathf.Sign(cross);
                    }
                }

                var clusters = WorkshopWorld.InScene<ArenaMicroScene>(scene)
                    .GroupBy(x => x.ClusterId ?? "", StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                foreach (var item in payload.replenishments ??
                             new List<WorkshopM6ReplenishmentEntry>())
                    if (item == null || string.IsNullOrEmpty(item.clusterId) ||
                        !clusters.TryGetValue(item.clusterId, out int count) || count != 1)
                        issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference,
                            "map.replenishments",
                            "Replenishment cluster must resolve exactly once: " +
                            (item?.clusterId ?? "<empty>")));
            }
            return issues;
        }

        public static List<WorkshopM6Issue> ValidateSnapshotIntegrity(
            WorkshopM6AuthoringSnapshot snapshot, string phase)
        {
            var issues = new List<WorkshopM6Issue>();
            if (snapshot == null)
            {
                issues.Add(Issue(WorkshopM6ErrorCode.InternalError, phase,
                    "Authoring snapshot is missing."));
                return issues;
            }
            var objects = snapshot.objects ?? new List<WorkshopM6ObjectSnapshot>();
            foreach (var empty in objects.Where(o => o != null && string.IsNullOrEmpty(o.objectKey)))
                issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                    "Snapshot object has no identity: " + (empty.displayName ?? "<unnamed>")));
            foreach (var group in objects.Where(o => o != null && !string.IsNullOrEmpty(o.objectKey))
                         .GroupBy(o => o.objectKey, StringComparer.Ordinal).Where(g => g.Count() > 1))
                issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                    "Duplicate snapshot identity: " + group.Key));
            foreach (var item in objects.Where(o => o != null))
            {
                foreach (var group in (item.fields ?? new List<WorkshopM6FieldValue>())
                             .Where(x => x != null).GroupBy(x => x.Key, StringComparer.Ordinal)
                             .Where(g => g.Count() > 1))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                        "Duplicate field identity on " + item.objectKey + ": " + group.Key));
                foreach (var group in (item.components ?? new List<WorkshopM6ComponentEntry>())
                             .Where(x => x != null).GroupBy(x => x.Key, StringComparer.Ordinal)
                             .Where(g => g.Count() > 1))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                        "Duplicate component identity on " + item.objectKey + ": " + group.Key));
            }
            if (snapshot.map != null)
            {
                foreach (var group in (snapshot.map.replenishments ?? new List<WorkshopM6ReplenishmentEntry>())
                             .Where(x => x != null).GroupBy(x => x.clusterId ?? "", StringComparer.Ordinal)
                             .Where(g => string.IsNullOrEmpty(g.Key) || g.Count() > 1))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                        "Duplicate/empty replenishment cluster identity: " + group.Key));
                foreach (var group in (snapshot.map.routes ?? new List<WorkshopM6RouteSnapshot>())
                             .Where(x => x != null).GroupBy(x => x.vehicleId ?? "", StringComparer.Ordinal)
                             .Where(g => string.IsNullOrEmpty(g.Key) || g.Count() > 1))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                        "Duplicate/empty route owner identity: " + group.Key));
                foreach (var group in (snapshot.map.turns ?? new List<WorkshopM6TurnSnapshot>())
                             .Where(x => x != null)
                             .GroupBy(x => (x.incoming ?? "") + ">" + (x.outgoing ?? ""),
                                 StringComparer.Ordinal)
                             .Where(g => g.Key == ">" || g.Count() > 1))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, phase,
                        "Duplicate/empty turn identity: " + group.Key));
            }
            return issues;
        }

        /// <summary>Phase 2: baseline-aware — targets resolve, no duplicate identities, meaningful diff.</summary>
        public static List<WorkshopM6Issue> ValidateTargets(WorkshopM6Request request,
            WorkshopM6AuthoringSnapshot baseline, WorkshopM6Diff declared)
        {
            var issues = new List<WorkshopM6Issue>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in baseline?.objects ?? new List<WorkshopM6ObjectSnapshot>())
            {
                if (o.objectKey.StartsWith("transient:", StringComparison.Ordinal)) continue;
                if (!keys.Add(o.objectKey))
                    issues.Add(Issue(WorkshopM6ErrorCode.DuplicateStableId, o.objectKey,
                        "Duplicate stable identity in source: " + o.objectKey));
            }
            foreach (var change in request.changes ?? new List<WorkshopM6ChangeEntry>())
            {
                switch (change.kind)
                {
                    case WorkshopM6ChangeKind.PlaceObject:
                    case WorkshopM6ChangeKind.UpsertRoad when change.deleted == false &&
                        string.IsNullOrEmpty(Payload<WorkshopM6RoadPayload>(change)?.sourceRoadId):
                        continue; // creation targets do not exist in the baseline by definition
                    case WorkshopM6ChangeKind.DuplicateObjects:
                    {
                        // targetId is the new draft identity. sourceId is the exact existing
                        // object to clone; duplicateGroupId only groups entries for one atomic copy.
                        var dup = Payload<WorkshopM6PlacePayload>(change);
                        if (string.IsNullOrEmpty(dup?.sourceId) || !Resolvable(baseline, dup.sourceId))
                            issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference,
                                dup?.sourceId ?? change.targetId,
                                "Duplicate source does not exist in the saved source: " +
                                (dup?.sourceId ?? "<empty>")));
                        break;
                    }
                    case WorkshopM6ChangeKind.UpsertRoad:
                    {
                        var p = Payload<WorkshopM6RoadPayload>(change);
                        string roadId = !string.IsNullOrEmpty(p?.sourceRoadId) ? p.sourceRoadId : change.targetId;
                        if (!string.IsNullOrEmpty(roadId) && baseline != null &&
                            baseline.Find("road:" + roadId) == null && baseline.Find(roadId) == null)
                            issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, roadId,
                                "Road does not exist in the saved source: " + roadId));
                        break;
                    }
                    case WorkshopM6ChangeKind.DeleteObjects:
                        if (!Resolvable(baseline, change.targetId))
                            issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, change.targetId,
                                "Delete target does not exist in the saved source: " + change.targetId));
                        break;
                    case WorkshopM6ChangeKind.SetInstanceTransform:
                    case WorkshopM6ChangeKind.SetPhysics:
                    case WorkshopM6ChangeKind.SetColliders:
                    case WorkshopM6ChangeKind.ApplyAnimation:
                    case WorkshopM6ChangeKind.SetProfile:
                        if (!Resolvable(baseline, change.targetId))
                            issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, change.targetId,
                                "Change target does not exist in the saved source: " + change.targetId));
                        break;
                    case WorkshopM6ChangeKind.SavePrefabSource:
                        if (!string.IsNullOrEmpty(change.targetId) && !Resolvable(baseline, change.targetId))
                            issues.Add(Issue(WorkshopM6ErrorCode.UnresolvedReference, change.targetId,
                                "Prefab source target does not exist in the saved source: " + change.targetId));
                        break;
                }
            }
            if (declared != null && declared.rows.Count <= 1) // only the SaveScope marker row
                issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, "changes",
                    "Request contains no effective changes.",
                    WorkshopM6ScopeVerdict.RejectedNoChanges));
            return issues;
        }

        static bool Resolvable(WorkshopM6AuthoringSnapshot baseline, string targetId)
        {
            if (baseline == null || string.IsNullOrEmpty(targetId)) return false;
            return baseline.Find(targetId) != null || baseline.Find("body:" + targetId) != null ||
                   baseline.Find("authoring:" + targetId) != null ||
                   baseline.Find("road:" + targetId) != null ||
                   baseline.Find("mapObject:" + targetId) != null;
        }

        public static WorkshopM6Issue Issue(WorkshopM6ErrorCode code, string field, string message,
            WorkshopM6ScopeVerdict verdict = WorkshopM6ScopeVerdict.Allowed) =>
            new() { code = code, verdict = verdict, field = field, message = message };

        static void BadPayload(WorkshopM6ChangeEntry entry, string field, List<WorkshopM6Issue> issues) =>
            issues.Add(Issue(WorkshopM6ErrorCode.InvalidRequest, field + ".payloadJson",
                "Payload is missing or malformed for " + entry.kind + "."));

        static T Payload<T>(WorkshopM6ChangeEntry entry) where T : class
        {
            try
            {
                return string.IsNullOrEmpty(entry.payloadJson) ? null : JsonUtility.FromJson<T>(entry.payloadJson);
            }
            catch { return null; }
        }

        static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        static bool Finite(Quaternion q) =>
            float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w);
    }
}
