using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PolarityBrawl.Workshop.Editor;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>One canonical diff row. Key is globally unique and ordinal-sorted.</summary>
    [Serializable]
    public sealed class WorkshopM6DiffRow
    {
        public string key;                  // kind|objectKey|field|ordinal — canonical identity
        public WorkshopM6DiffKind kind;
        public string objectKey;            // stable object identity or logical scope ("map","network:<id>",...)
        public string field;                // canonical field/property identity
        public string before;               // canonical before value; "" when not resolvable
        public string after;                // canonical after value
        public WorkshopM6ReferenceKind referenceKind;
    }

    [Serializable]
    public sealed class WorkshopM6Diff
    {
        public List<WorkshopM6DiffRow> rows = new();
        /// <summary>Object-kind prefixes ("road", "micro") the request may touch in any way.</summary>
        public List<string> allowedKinds = new();
        /// <summary>Object-kind prefixes ("body") permitted only for ObjectAdded rows.</summary>
        public List<string> allowedAddKinds = new();
        public string fingerprint;

        public bool IsEmpty => rows.Count == 0;
    }

    /// <summary>
    /// Pure deterministic diff engine. No Unity side effects — both input models are
    /// already canonical. Two entry points: snapshot-vs-snapshot (observed truth) and
    /// request-vs-baseline (declared intent). The fingerprint is stable across
    /// identical inputs, process restarts and domain reloads.
    /// </summary>
    public static class MapEditorAdminM6Diff
    {
        /// <summary>Observed diff: everything that actually changed between two snapshots.</summary>
        public static WorkshopM6Diff Compute(WorkshopM6AuthoringSnapshot before, WorkshopM6AuthoringSnapshot after)
        {
            var diff = new WorkshopM6Diff();
            if (before == null || after == null)
            {
                Finish(diff);
                return diff;
            }
            var beforeObjects = Keyed(before.objects);
            var afterObjects = Keyed(after.objects);
            foreach (var key in beforeObjects.Keys.Union(afterObjects.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                bool hasBefore = beforeObjects.TryGetValue(key, out var b);
                bool hasAfter = afterObjects.TryGetValue(key, out var a);
                if (!hasBefore)
                {
                    AddRow(diff, WorkshopM6DiffKind.ObjectAdded, key, "object", "", CanonicalObject(a),
                        a.objectKind == "transient" ? WorkshopM6ReferenceKind.UnsupportedTemporary : WorkshopM6ReferenceKind.None);
                    continue;
                }
                if (!hasAfter)
                {
                    AddRow(diff, WorkshopM6DiffKind.ObjectRemoved, key, "object", CanonicalObject(b), "");
                    continue;
                }
                if (string.Equals(a.fingerprint, b.fingerprint, StringComparison.Ordinal)) continue;
                DiffObject(b, a, diff);
            }
            DiffMap(before.map, after.map, diff);
            Finish(diff);
            return diff;
        }

        /// <summary>Stable identities are unique. A duplicate can never be reduced to last-wins.</summary>
        static Dictionary<string, WorkshopM6ObjectSnapshot> Keyed(List<WorkshopM6ObjectSnapshot> objects)
        {
            var map = new Dictionary<string, WorkshopM6ObjectSnapshot>(StringComparer.Ordinal);
            foreach (var o in objects ?? new List<WorkshopM6ObjectSnapshot>())
            {
                if (o == null) continue;
                if (string.IsNullOrEmpty(o.objectKey) || !map.TryAdd(o.objectKey, o))
                    throw new WorkshopM6Exception(WorkshopM6ErrorCode.DuplicateStableId,
                        "Snapshot contains a duplicate/empty identity: " + (o.objectKey ?? "<null>"));
            }
            return map;
        }

        static void DiffObject(WorkshopM6ObjectSnapshot before, WorkshopM6ObjectSnapshot after, WorkshopM6Diff diff)
        {
            var beforeFields = before.fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
            var afterFields = after.fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
            foreach (var key in beforeFields.Keys.Union(afterFields.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                beforeFields.TryGetValue(key, out var b);
                afterFields.TryGetValue(key, out var a);
                string bv = b?.value ?? "", av = a?.value ?? "";
                if (string.Equals(bv, av, StringComparison.Ordinal)) continue;
                AddRow(diff, KindForField(a ?? b), before.objectKey, FieldName(a ?? b), bv, av,
                    ReferenceKindFor(bv, av));
            }
            var beforeComponents = before.components.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
            var afterComponents = after.components.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var key in afterComponents.Except(beforeComponents).OrderBy(k => k, StringComparer.Ordinal))
                AddRow(diff, WorkshopM6DiffKind.ComponentAdded, before.objectKey, key, "", "present");
            foreach (var key in beforeComponents.Except(afterComponents).OrderBy(k => k, StringComparer.Ordinal))
                AddRow(diff, WorkshopM6DiffKind.ComponentRemoved, before.objectKey, key, "present", "");
            if (!before.childOrder.SequenceEqual(after.childOrder, StringComparer.Ordinal))
                AddRow(diff, WorkshopM6DiffKind.ChildReordered, before.objectKey, "childOrder",
                    string.Join(";", before.childOrder), string.Join(";", after.childOrder));
        }

        static void DiffMap(WorkshopM6MapSnapshot before, WorkshopM6MapSnapshot after, WorkshopM6Diff diff)
        {
            if (before == null || after == null) return;
            CompareMapField(diff, "mapId", before.mapId, after.mapId);
            CompareMapField(diff, "displayName", before.displayName, after.displayName);
            CompareMapField(diff, "spawn", V2(before.spawn), V2(after.spawn));
            CompareMapField(diff, "customCamera", B(before.customCamera), B(after.customCamera));
            CompareMapField(diff, "cameraSize", F(before.cameraSize), F(after.cameraSize));
            CompareMapField(diff, "cameraAngles", V3(before.cameraAngles), V3(after.cameraAngles));
            CompareMapField(diff, "cameraOffset", V3(before.cameraOffset), V3(after.cameraOffset));
            CompareMapField(diff, "cameraDamping", F(before.cameraDamping), F(after.cameraDamping));
            var beforeRep = before.replenishments.ToDictionary(r => r.clusterId ?? "", StringComparer.Ordinal);
            var afterRep = after.replenishments.ToDictionary(r => r.clusterId ?? "", StringComparer.Ordinal);
            foreach (var key in beforeRep.Keys.Union(afterRep.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                beforeRep.TryGetValue(key, out var b); afterRep.TryGetValue(key, out var a);
                if (b?.enabled == a?.enabled) continue;
                AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "replenishment:" + key,
                    B(b?.enabled ?? false), B(a?.enabled ?? false));
            }
            var beforeTurns = before.turns.ToDictionary(t => t.incoming + ">" + t.outgoing, StringComparer.Ordinal);
            var afterTurns = after.turns.ToDictionary(t => t.incoming + ">" + t.outgoing, StringComparer.Ordinal);
            foreach (var key in beforeTurns.Keys.Union(afterTurns.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                beforeTurns.TryGetValue(key, out var b); afterTurns.TryGetValue(key, out var a);
                if (b?.allowed == a?.allowed) continue;
                AddRow(diff, WorkshopM6DiffKind.RoadRoute, "map", "turn:" + key,
                    b == null ? "" : B(b.allowed), a == null ? "" : B(a.allowed));
            }
            var beforeRoutes = before.routes.ToDictionary(r => r.vehicleId, StringComparer.Ordinal);
            var afterRoutes = after.routes.ToDictionary(r => r.vehicleId, StringComparer.Ordinal);
            foreach (var key in beforeRoutes.Keys.Union(afterRoutes.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                beforeRoutes.TryGetValue(key, out var b); afterRoutes.TryGetValue(key, out var a);
                string bv = RouteCanonical(b), av = RouteCanonical(a);
                if (bv == av) continue;
                AddRow(diff, WorkshopM6DiffKind.RoadRoute, "map", "route:" + key, bv, av);
            }
        }

        static void CompareMapField(WorkshopM6Diff diff, string field, string before, string after)
        {
            before ??= "";
            after ??= "";
            if (!string.Equals(before, after, StringComparison.Ordinal))
                AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", field, before, after);
        }

        static string RouteCanonical(WorkshopM6RouteSnapshot route) => route == null ? "" :
            route.startEdgeId + "|" + string.Join(",", route.edges ?? Array.Empty<string>()) + "|" + B(route.loop);

        /// <summary>
        /// Declared diff: rows implied by the request payload, with before-values resolved
        /// from the baseline snapshot when possible. Used for receipt binding and for the
        /// contamination coverage check (which live objects the request is allowed to touch).
        /// </summary>
        public static WorkshopM6Diff Declare(WorkshopM6Request request, WorkshopM6AuthoringSnapshot baseline)
        {
            var diff = new WorkshopM6Diff();
            AddRow(diff, WorkshopM6DiffKind.SaveScope, "scope", "saveScope", "",
                request.scope + ":" + (request.targetId ?? ""));
            foreach (var entry in request.changes ?? new List<WorkshopM6ChangeEntry>())
                DeclareEntry(diff, entry, baseline);
            Finish(diff);
            return diff;
        }

        static void DeclareEntry(WorkshopM6Diff diff, WorkshopM6ChangeEntry entry, WorkshopM6AuthoringSnapshot baseline)
        {
            string target = entry.targetId ?? "";
            var beforeObject = baseline?.Find(target) ?? baseline?.Find("body:" + target)
                ?? baseline?.Find("road:" + target) ?? baseline?.Find("authoring:" + target)
                ?? baseline?.Find("mapObject:" + target);
            switch (entry.kind)
            {
                case WorkshopM6ChangeKind.SetInstanceTransform:
                {
                    var p = Payload<WorkshopM6TransformPayload>(entry);
                    if (p == null) break;
                    AddRow(diff, WorkshopM6DiffKind.Transform, ObjectKey(beforeObject, target), "transform.position",
                        FieldValue(beforeObject, "m_LocalPosition"), Vec(p.position));
                    if (p.hasRotation)
                        AddRow(diff, WorkshopM6DiffKind.Transform, ObjectKey(beforeObject, target), "transform.rotation",
                            FieldValue(beforeObject, "m_LocalRotation"), Quat(p.rotation));
                    if (p.hasScale)
                        AddRow(diff, WorkshopM6DiffKind.Transform, ObjectKey(beforeObject, target), "transform.scale",
                            FieldValue(beforeObject, "m_LocalScale"), Vec(p.scale));
                    break;
                }
                case WorkshopM6ChangeKind.SetPhysics:
                    AddRow(diff, WorkshopM6DiffKind.Physics, ObjectKey(beforeObject, target), "rigidbody",
                        "", CanonicalJson(entry.payloadJson));
                    // The canonical Workshop physics command routes mass through
                    // WorkshopObjectAuthoring as well as Rigidbody. Declare only those
                    // precise ownership fields; unrelated balance fields remain contamination.
                    AddRow(diff, WorkshopM6DiffKind.FieldValue, ObjectKey(beforeObject, target),
                        "authoring.mass", "", CanonicalJson(entry.payloadJson));
                    break;
                case WorkshopM6ChangeKind.SetColliders:
                {
                    var p = Payload<WorkshopM6ColliderPayload>(entry);
                    int i = 0;
                    foreach (var collider in p?.colliders ?? new List<WorkshopColliderDescriptor>())
                        AddRow(diff, WorkshopM6DiffKind.Collider, ObjectKey(beforeObject, target),
                            "collider:" + (collider.childPath ?? "") + ":" + i++, "", CanonicalJson(JsonUtility.ToJson(collider)));
                    if (p != null && p.autofit)
                        AddRow(diff, WorkshopM6DiffKind.Collider, ObjectKey(beforeObject, target), "collider:autofit", "", "true");
                    break;
                }
                case WorkshopM6ChangeKind.ApplyAnimation:
                {
                    var p = Payload<WorkshopM6AnimationPayload>(entry);
                    AddRow(diff, WorkshopM6DiffKind.Animation, ObjectKey(beforeObject, target), "clip",
                        FieldValue(beforeObject, "clip"),
                        p?.clip == null ? "" : p.clip.name + "|" + ClipFingerprint(p.clip));
                    break;
                }
                case WorkshopM6ChangeKind.PlaceObject:
                {
                    AddRow(diff, WorkshopM6DiffKind.ObjectAdded, "draft:" + target, "object", "",
                        CanonicalJson(entry.payloadJson));
                    // Catalog prefabs may resolve to a body or authoring-only map object.
                    diff.allowedAddKinds.Add("body");
                    diff.allowedAddKinds.Add("authoring");
                    diff.allowedKinds.Add("micro");
                    break;
                }
                case WorkshopM6ChangeKind.DuplicateObjects:
                {
                    var p = Payload<WorkshopM6PlacePayload>(entry);
                    if (p?.active == true)
                        AddRow(diff, WorkshopM6DiffKind.ObjectAdded, "draft:" + target, "object", "",
                            CanonicalJson(entry.payloadJson));
                    var source = baseline?.Find(p?.sourceId) ?? baseline?.Find("body:" + p?.sourceId)
                        ?? baseline?.Find("authoring:" + p?.sourceId);
                    if (source != null) diff.allowedAddKinds.Add(KeyKind(source.objectKey));
                    else
                    {
                        diff.allowedAddKinds.Add("body");
                        diff.allowedAddKinds.Add("authoring");
                    }
                    diff.allowedKinds.Add("micro");
                    break;
                }
                case WorkshopM6ChangeKind.DeleteObjects:
                    AddRow(diff, WorkshopM6DiffKind.ObjectRemoved, ObjectKey(beforeObject, target), "object",
                        beforeObject == null ? "" : CanonicalObject(beforeObject), "");
                    diff.allowedKinds.Add("micro");
                    break;
                case WorkshopM6ChangeKind.UpsertRoad:
                {
                    var p = Payload<WorkshopM6RoadPayload>(entry);
                    string roadKey = "road:" + (!string.IsNullOrEmpty(p?.sourceRoadId) ? p.sourceRoadId : target);
                    AddRow(diff, entry.deleted ? WorkshopM6DiffKind.ObjectRemoved : WorkshopM6DiffKind.FieldValue,
                        roadKey, "road", "", CanonicalJson(entry.payloadJson));
                    // ApplyPlan rebuilds the whole road family (meshes, junction state), so
                    // all road objects are legitimately touched by any road change.
                    diff.allowedKinds.Add("road");
                    if (entry.deleted)
                        AddRow(diff, WorkshopM6DiffKind.RoadRoute, "map", "turns", "", "cascade");
                    break;
                }
                case WorkshopM6ChangeKind.SetTurnRule:
                {
                    var p = Payload<WorkshopM6TurnPayload>(entry);
                    if (p == null) break;
                    var beforeTurn = baseline?.map?.turns?.FirstOrDefault(t =>
                        t.incoming == p.incoming && t.outgoing == p.outgoing);
                    AddRow(diff, WorkshopM6DiffKind.RoadRoute, "map", "turn:" + p.incoming + ">" + p.outgoing,
                        beforeTurn == null ? "" : B(beforeTurn.allowed), entry.deleted ? "" : B(p.allowed));
                    break;
                }
                case WorkshopM6ChangeKind.AssignRoute:
                {
                    var p = Payload<WorkshopM6RoutePayload>(entry);
                    if (p == null) break;
                    var beforeRoute = baseline?.map?.routes?.FirstOrDefault(r => r.vehicleId == p.vehicleId);
                    string before = beforeRoute == null ? "" :
                        beforeRoute.startEdgeId + "|" + string.Join(",", beforeRoute.edges) + "|" + B(beforeRoute.loop);
                    AddRow(diff, WorkshopM6DiffKind.RoadRoute, "map", "route:" + p.vehicleId,
                        before, (p.edges != null && p.edges.Length > 0 ? p.edges[0] : "") + "|" +
                        string.Join(",", p.edges ?? Array.Empty<string>()) + "|" + B(p.loop));
                    break;
                }
                case WorkshopM6ChangeKind.SetMapSettings:
                {
                    var p = Payload<WorkshopM6MapPayload>(entry);
                    if (p == null) break;
                    var beforeMap = baseline?.map ?? new WorkshopM6MapSnapshot();
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "spawn",
                        V2(beforeMap.spawn), V2(p.spawn));
                    AddRow(diff, WorkshopM6DiffKind.FieldValue, "session", "session.spawn",
                        "", V2(p.spawn));
                    var defaults = new WorkshopM6MapPayload();
                    float expectedSize = p.customCamera ? p.cameraSize : defaults.cameraSize;
                    Vector3 expectedAngles = p.customCamera ? p.cameraAngles : defaults.cameraAngles;
                    Vector3 expectedOffset = p.customCamera ? p.cameraOffset : defaults.cameraOffset;
                    float expectedDamping = p.customCamera ? p.cameraDamping : defaults.cameraDamping;
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "customCamera",
                        B(beforeMap.customCamera), B(p.customCamera));
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "cameraSize",
                        F(beforeMap.cameraSize), F(expectedSize));
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "cameraAngles",
                        V3(beforeMap.cameraAngles), V3(expectedAngles));
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "cameraOffset",
                        V3(beforeMap.cameraOffset), V3(expectedOffset));
                    AddRow(diff, WorkshopM6DiffKind.MapSetting, "map", "cameraDamping",
                        F(beforeMap.cameraDamping), F(expectedDamping));
                    string cameraKey = baseline?.objects?.FirstOrDefault(o =>
                        (o.components ?? new List<WorkshopM6ComponentEntry>()).Any(c =>
                            c.componentType == typeof(ArenaFollowCamera).FullName))?.objectKey ?? "camera";
                    AddRow(diff, WorkshopM6DiffKind.FieldValue, cameraKey, "camera.settings",
                        "", B(p.customCamera) + "|" + F(expectedSize) + "|" +
                        V3(expectedAngles) + "|" + V3(expectedOffset) + "|" +
                        F(expectedDamping));
                    foreach (var item in p.replenishments ?? new List<WorkshopM6ReplenishmentEntry>())
                    {
                        var prior = beforeMap.replenishments?.FirstOrDefault(r => r.clusterId == item.clusterId);
                        AddRow(diff, WorkshopM6DiffKind.MapSetting, "map",
                            "replenishment:" + (item.clusterId ?? ""),
                            B(prior?.enabled ?? false), B(item.enabled));
                    }
                    if (p.replenishments != null && p.replenishments.Count > 0)
                        diff.allowedKinds.Add("micro");
                    break;
                }
                case WorkshopM6ChangeKind.SetProfile:
                    AddRow(diff, WorkshopM6DiffKind.FieldValue, ObjectKey(beforeObject, target), "authoring.balance",
                        "", CanonicalJson(entry.payloadJson));
                    break;
                case WorkshopM6ChangeKind.SavePrefabSource:
                    AddRow(diff, WorkshopM6DiffKind.PrefabOverride, entry.targetPath ?? target, "prefabSource", "", "write");
                    break;
            }
        }

        /// <summary>
        /// Coverage check: observed rows whose objectKey the request never touched.
        /// Returns the unexpected rows — these are neighbour writes or runtime contamination.
        /// </summary>
        public static List<WorkshopM6DiffRow> Unexpected(WorkshopM6Diff declared,
            WorkshopM6Diff observed, bool includeMapSaveNormalization = false)
        {
            var declaredRows = declared?.rows ?? new List<WorkshopM6DiffRow>();
            var allowedKinds = new HashSet<string>(declared?.allowedKinds ?? new List<string>(),
                StringComparer.Ordinal);
            var allowedAddKinds = new HashSet<string>(declared?.allowedAddKinds ?? new List<string>(),
                StringComparer.Ordinal);
            bool mapScope = declaredRows.Any(r => r.kind == WorkshopM6DiffKind.SaveScope &&
                (r.after ?? "").StartsWith(WorkshopM6SaveScope.Map + ":", StringComparison.Ordinal));
            var unexpected = new List<WorkshopM6DiffRow>();
            foreach (var row in observed?.rows ?? new List<WorkshopM6DiffRow>())
            {
                string objectKind = KeyKind(row.objectKey);
                bool covered = declaredRows.Any(candidate => Covers(candidate, row)) ||
                    allowedKinds.Contains(objectKind) ||
                    (row.kind == WorkshopM6DiffKind.ObjectAdded && allowedAddKinds.Contains(objectKind));
                if (!covered && includeMapSaveNormalization && mapScope)
                    covered = IsMapSaveNormalization(row, objectKind);
                if (!covered || row.kind == WorkshopM6DiffKind.ExternalReferenceAppeared ||
                    row.referenceKind != WorkshopM6ReferenceKind.None)
                    unexpected.Add(row);
            }
            return unexpected;
        }

        static bool Covers(WorkshopM6DiffRow declared, WorkshopM6DiffRow observed)
        {
            if (!string.Equals(declared.objectKey, observed.objectKey, StringComparison.Ordinal))
                return false;
            if (observed.kind is WorkshopM6DiffKind.ComponentAdded or WorkshopM6DiffKind.ComponentRemoved)
            {
                if (declared.kind == WorkshopM6DiffKind.Physics &&
                    (observed.field ?? "").Contains(typeof(Rigidbody).FullName)) return true;
                if (declared.kind == WorkshopM6DiffKind.Collider &&
                    (observed.field ?? "").Contains("Collider")) return true;
                if (declared.kind == WorkshopM6DiffKind.Animation &&
                    (observed.field ?? "").Contains("WorkshopPoseAnimation")) return true;
                return false;
            }
            if (declared.kind != observed.kind) return false;
            if (string.Equals(declared.field, observed.field, StringComparison.Ordinal)) return true;
            string field = observed.field ?? "";
            return declared.field switch
            {
                "transform.position" => field.EndsWith("|m_LocalPosition", StringComparison.Ordinal),
                "transform.rotation" => field.EndsWith("|m_LocalRotation", StringComparison.Ordinal),
                "transform.scale" => field.EndsWith("|m_LocalScale", StringComparison.Ordinal),
                "rigidbody" => observed.kind == WorkshopM6DiffKind.Physics,
                "clip" => observed.kind == WorkshopM6DiffKind.Animation,
                "authoring.mass" => IsMassOwnershipField(field),
                "authoring.balance" => IsBalanceField(field),
                "session.spawn" => field.EndsWith("|spawnXZ", StringComparison.Ordinal),
                "camera.settings" => IsCameraField(field),
                _ => declared.kind == WorkshopM6DiffKind.Collider &&
                     (declared.field ?? "").StartsWith("collider:", StringComparison.Ordinal)
            };
        }

        static bool IsMassOwnershipField(string field) =>
            field.EndsWith("|mass", StringComparison.Ordinal) ||
            field.EndsWith("|referenceMass", StringComparison.Ordinal) ||
            field.EndsWith("|hasBalanceOverride", StringComparison.Ordinal) ||
            field.EndsWith("|revision", StringComparison.Ordinal);


        static bool IsBalanceField(string field) =>
            field.EndsWith("|mass", StringComparison.Ordinal) ||
            field.EndsWith("|valueHalfUnits", StringComparison.Ordinal) ||
            field.EndsWith("|hasBalanceOverride", StringComparison.Ordinal) ||
            field.EndsWith("|revision", StringComparison.Ordinal);

        static bool IsCameraField(string field) =>
            field.EndsWith("|workshopCustomFraming", StringComparison.Ordinal) ||
            field.EndsWith("|landscapeOrthographicSize", StringComparison.Ordinal) ||
            field.EndsWith("|portraitOrthographicSize", StringComparison.Ordinal) ||
            field.EndsWith("|fixedEulerAngles", StringComparison.Ordinal) ||
            field.EndsWith("|landscapeRelativeOffset", StringComparison.Ordinal) ||
            field.EndsWith("|portraitRelativeOffset", StringComparison.Ordinal) ||
            field.EndsWith("|dampingSeconds", StringComparison.Ordinal);

        static bool IsMapSaveNormalization(WorkshopM6DiffRow row, string objectKind)
        {
            if (objectKind is "session" or "contract" or "network" or "block" or "micro")
                return true;
            return (row.objectKey ?? "").StartsWith("transient:Workshop Content:",
                StringComparison.Ordinal);
        }

        /// <summary>The object-kind prefix of a stable key ("body:x" → "body").</summary>
        static string KeyKind(string objectKey)
        {
            int colon = objectKey?.IndexOf(':') ?? -1;
            return colon < 0 ? objectKey ?? "" : objectKey.Substring(0, colon);
        }

        /// <summary>
        /// Rewrites declared draft object keys ("draft:&lt;token&gt;") to the saved identities
        /// recorded during apply. Must run before the coverage check so newly created
        /// objects count as declared.
        /// </summary>
        public static WorkshopM6Diff RemapObjectKeys(WorkshopM6Diff diff,
            IReadOnlyList<WorkshopM6IdMapping> idMap)
        {
            if (diff == null) return null;
            var remapped = JsonUtility.FromJson<WorkshopM6Diff>(JsonUtility.ToJson(diff));
            if (idMap == null || idMap.Count == 0) return remapped;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var m in idMap)
            {
                if (string.IsNullOrEmpty(m?.localId)) continue;
                string objectKey = m.objectKey;
                if (string.IsNullOrEmpty(objectKey) && !string.IsNullOrEmpty(m.savedId))
                    objectKey = m.kind == "road" ? "road:" + m.savedId : "body:" + m.savedId;
                if (!string.IsNullOrEmpty(objectKey)) map["draft:" + m.localId] = objectKey;
            }
            foreach (var row in remapped.rows)
                if (map.TryGetValue(row.objectKey, out var saved)) row.objectKey = saved;
            Finish(remapped);
            return remapped;
        }

        /// <summary>Stable fingerprint: identical input ⇒ identical fingerprint, restart-proof.</summary>
        public static string Fingerprint(WorkshopM6Diff diff)
        {
            var text = new StringBuilder();
            foreach (var row in diff.rows.OrderBy(r => r.key, StringComparer.Ordinal))
                text.Append(row.key).Append('|').Append(row.before).Append("->").Append(row.after)
                    .Append('|').Append((int)row.referenceKind).Append(';');
            return WorkshopPaths.Hash(text.ToString());
        }

        static void Finish(WorkshopM6Diff diff)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in diff.rows)
            {
                string stem = (int)row.kind + "|" + row.objectKey + "|" + row.field;
                int ordinal = 0;
                while (!used.Add(stem + "|" + ordinal)) ordinal++;
                row.key = stem + "|" + ordinal;
            }
            diff.rows.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            diff.allowedKinds = diff.allowedKinds.Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.Ordinal).ToList();
            diff.allowedAddKinds = diff.allowedAddKinds.Distinct(StringComparer.Ordinal)
                .OrderBy(k => k, StringComparer.Ordinal).ToList();
            diff.fingerprint = Fingerprint(diff);
        }

        static void AddRow(WorkshopM6Diff diff, WorkshopM6DiffKind kind, string objectKey, string field,
            string before, string after, WorkshopM6ReferenceKind referenceKind = WorkshopM6ReferenceKind.None)
        {
            diff.rows.Add(new WorkshopM6DiffRow
            {
                kind = kind, objectKey = objectKey ?? "", field = field ?? "",
                before = before ?? "", after = after ?? "", referenceKind = referenceKind
            });
        }

        static WorkshopM6DiffKind KindForField(WorkshopM6FieldValue field)
        {
            if (field.componentType == typeof(Rigidbody).FullName) return WorkshopM6DiffKind.Physics;
            if (typeof(Collider).FullName == field.componentType || field.componentType != null &&
                (field.componentType.EndsWith("Collider") || field.componentType.Contains("Collider")))
                return WorkshopM6DiffKind.Collider;
            if (field.componentType == typeof(Transform).FullName) return WorkshopM6DiffKind.Transform;
            if (field.componentType == typeof(PolarityBrawl.Runtime.Workshop.WorkshopPoseAnimation).FullName)
                return WorkshopM6DiffKind.Animation;
            return WorkshopM6DiffKind.FieldValue;
        }

        static WorkshopM6ReferenceKind ReferenceKindFor(string before, string after)
        {
            // Object references serialize as {instanceID:...} JSON in canonical values.
            if (after.Contains("\"instanceID\"") && !after.Contains("\"instanceID\":0") &&
                !before.Contains("\"instanceID\""))
                return WorkshopM6ReferenceKind.ExternalSceneObject;
            return WorkshopM6ReferenceKind.None;
        }

        static string FieldName(WorkshopM6FieldValue field) => field.nodePath + "|" + field.property;
        static string FieldValue(WorkshopM6ObjectSnapshot o, string property)
        {
            if (o == null) return "";
            var f = o.fields.FirstOrDefault(x => x.nodePath == "" && x.property == property);
            return f?.value ?? "";
        }

        static string ObjectKey(WorkshopM6ObjectSnapshot o, string fallback) => o?.objectKey ?? ("unresolved:" + fallback);
        static string CanonicalObject(WorkshopM6ObjectSnapshot o) => o == null ? "" : o.objectKind + "|" + o.fingerprint;
        static string CanonicalJson(string payloadJson) => payloadJson ?? "";
        static string ClipFingerprint(WorkshopClipData clip) => WorkshopPaths.Hash(JsonUtility.ToJson(clip));
        static T Payload<T>(WorkshopM6ChangeEntry entry) where T : class =>
            string.IsNullOrEmpty(entry.payloadJson) ? null : JsonUtility.FromJson<T>(entry.payloadJson);
        static string B(bool v) => v ? "1" : "0";
        static string F(float v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static string V2(Vector2 v) => F(v.x) + "," + F(v.y);
        static string V3(Vector3 v) => F(v.x) + "," + F(v.y) + "," + F(v.z);
        static string Vec(Vector3 v) => V3(v);
        static string Quat(Quaternion q) =>
            F(q.x) + "," + F(q.y) + "," + F(q.z) + "," + F(q.w);
    }
}
