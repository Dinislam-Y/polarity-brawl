using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Canonical field value captured through the existing authoring whitelist
    /// (WorkshopJournal.Paths). Runtime-only state never enters this model by
    /// construction: only whitelisted serialized properties are read.
    /// </summary>
    [Serializable]
    public sealed class WorkshopM6FieldValue
    {
        public string nodePath;        // path relative to the object root; "" for the root
        public string componentType;   // full type name
        public int componentIndex;     // ordinal among same-type components on the node
        public string property;        // serialized property path
        public string value;           // canonical WorkshopPropertyValue.Read text

        public string Key => nodePath + "|" + componentType + "|" + componentIndex + "|" + property;
    }

    [Serializable]
    public sealed class WorkshopM6ComponentEntry
    {
        public string nodePath;
        public string componentType;
        public int componentIndex;
        public string Key => nodePath + "|" + componentType + "|" + componentIndex;
    }

    /// <summary>One identified authoring root (body, road, block, session, camera, ...).</summary>
    [Serializable]
    public sealed class WorkshopM6ObjectSnapshot
    {
        public string objectKey;       // stable identity; "transient:<name>:<sibling>" when none exists
        public string objectKind;      // body | road | block | network | session | camera | contract | mapObject | transient
        public string displayName;
        public string prefabGuid;      // source prefab GUID for prefab instances; "" otherwise
        public bool prefabInstance;
        public List<WorkshopM6FieldValue> fields = new();
        public List<WorkshopM6ComponentEntry> components = new();
        public List<string> childOrder = new();   // "<parentPath>/<childName>" in sibling order
        public string fingerprint;                // WorkshopFingerprint.ForObject
    }

    [Serializable]
    public sealed class WorkshopM6TurnSnapshot
    {
        public string incoming;
        public string outgoing;
        public bool allowed;
    }

    [Serializable]
    public sealed class WorkshopM6RouteSnapshot
    {
        public string vehicleId;
        public string startEdgeId;
        public string[] edges = Array.Empty<string>();
        public bool loop;
    }

    [Serializable]
    public sealed class WorkshopM6MapSnapshot
    {
        public string mapId;
        public string displayName;
        public Vector2 spawn;
        public bool customCamera;
        public float cameraSize;
        public Vector3 cameraAngles;
        public Vector3 cameraOffset;
        public float cameraDamping;
        public List<WorkshopM6ReplenishmentEntry> replenishments = new();
        public List<WorkshopM6TurnSnapshot> turns = new();
        public List<WorkshopM6RouteSnapshot> routes = new();
    }

    /// <summary>
    /// Deterministic snapshot of everything M6A may diff: whitelisted object fields,
    /// structure, road topology, routes, map settings. Sorted collections, canonical
    /// value encoding, stable fingerprint.
    /// </summary>
    [Serializable]
    public sealed class WorkshopM6AuthoringSnapshot
    {
        public string sourcePath;
        public string sourceHash;                  // hash of the asset bytes at capture time ("" for unsaved/live)
        public List<WorkshopM6ObjectSnapshot> objects = new();
        public WorkshopM6MapSnapshot map = new();
        public string fingerprint;

        public WorkshopM6ObjectSnapshot Find(string objectKey) =>
            objects.FirstOrDefault(o => string.Equals(o.objectKey, objectKey, StringComparison.Ordinal));
    }

    /// <summary>
    /// Unity-side snapshot capture. The only place that touches scenes/components;
    /// the produced model is then processed by pure deterministic code.
    /// </summary>
    public static class MapEditorAdminM6Snapshots
    {
        public static WorkshopM6AuthoringSnapshot Capture(Scene scene, string sourcePath, string sourceHash)
        {
            if (!scene.IsValid()) throw new ArgumentException("Snapshot capture needs a valid scene.");
            var snapshot = new WorkshopM6AuthoringSnapshot { sourcePath = sourcePath, sourceHash = sourceHash };
            var roots = scene.GetRootGameObjects();
            var transientSeen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var root in roots.OrderBy(StableOrderKey, StringComparer.Ordinal))
                snapshot.objects.Add(CaptureObject(root, transientSeen));
            snapshot.objects.Sort((a, b) => string.CompareOrdinal(a.objectKey, b.objectKey));
            CaptureMap(scene, snapshot);
            var text = new System.Text.StringBuilder();
            foreach (var o in snapshot.objects)
            {
                text.Append(o.objectKey).Append('|').Append(o.fingerprint);
                foreach (var f in o.fields) text.Append(f.Key).Append('=').Append(f.value).Append(';');
                foreach (var c in o.components) text.Append('#').Append(c.Key).Append(';');
                foreach (var ch in o.childOrder) text.Append('>').Append(ch).Append(';');
            }
            text.Append(JsonUtility.ToJson(snapshot.map));
            snapshot.fingerprint = WorkshopPaths.Hash(text.ToString());
            return snapshot;
        }

        static string StableOrderKey(GameObject root)
        {
            return (IdentityKey(root) ?? "transient") + "|" + root.name + "|" + root.transform.GetSiblingIndex();
        }

        /// <summary>Stable identity used as the primary join key — never names or indices alone.</summary>
        public static string IdentityKey(GameObject root)
        {
            if (root == null) return null;
            var body = root.GetComponent<RuntimeCollectibleBody>();
            if (body != null && !string.IsNullOrEmpty(body.StableInstanceId)) return "body:" + body.StableInstanceId;
            var road = root.GetComponent<WorkshopRoadSegment>();
            if (road != null && !string.IsNullOrEmpty(road.roadId)) return "road:" + road.roadId;
            var network = root.GetComponent<WorkshopRoadNetwork>();
            if (network != null && !string.IsNullOrEmpty(network.networkId)) return "network:" + network.networkId;
            var block = root.GetComponent<WorkshopBlock>();
            if (block != null && !string.IsNullOrEmpty(block.blockId)) return "block:" + block.blockId;
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            if (author != null && !string.IsNullOrEmpty(author.authoringId)) return "authoring:" + author.authoringId;
            if (root.GetComponent<PolarityArenaSession>() != null) return "session";
            if (root.GetComponent<ArenaFollowCamera>() != null) return "camera";
            if (root.GetComponent<WorkshopMapContract>() != null) return "contract:" + root.name;
            if (root.GetComponent<ArenaMicroScene>() != null)
                return "micro:" + (root.GetComponent<ArenaMicroScene>().ClusterId ?? root.name);
            return null;
        }

        static string KindOf(GameObject root)
        {
            if (root.GetComponent<RuntimeCollectibleBody>() != null) return "body";
            if (root.GetComponent<WorkshopRoadSegment>() != null) return "road";
            if (root.GetComponent<WorkshopRoadNetwork>() != null) return "network";
            if (root.GetComponent<WorkshopBlock>() != null) return "block";
            if (root.GetComponent<WorkshopObjectAuthoring>() != null) return "mapObject";
            if (root.GetComponent<PolarityArenaSession>() != null) return "session";
            if (root.GetComponent<ArenaFollowCamera>() != null) return "camera";
            if (root.GetComponent<WorkshopMapContract>() != null) return "contract";
            if (root.GetComponent<ArenaMicroScene>() != null) return "micro";
            return "transient";
        }

        static WorkshopM6ObjectSnapshot CaptureObject(GameObject root,
            Dictionary<string, int> transientSeen)
        {
            string identity = IdentityKey(root);
            if (identity == null)
            {
                // Sibling index is intentionally absent: apply may add objects and shift
                // indices, which must not manufacture phantom diffs. The occurrence ordinal
                // keeps same-named transient roots distinct and stable across saves.
                transientSeen = transientSeen ?? new Dictionary<string, int>(StringComparer.Ordinal);
                transientSeen.TryGetValue(root.name, out int occurrence);
                transientSeen[root.name] = occurrence + 1;
                identity = "transient:" + root.name + ":" + occurrence;
            }
            var snapshot = new WorkshopM6ObjectSnapshot
            {
                objectKey = identity,
                objectKind = KindOf(root),
                displayName = root.name,
                fingerprint = WorkshopFingerprint.ForObject(root)
            };
            if (PrefabUtility.IsAnyPrefabInstanceRoot(root))
            {
                snapshot.prefabInstance = true;
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(root);
                snapshot.prefabGuid = source != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)) : "";
            }
            foreach (var node in root.GetComponentsInChildren<Transform>(true)
                         .OrderBy(t => WorkshopJournal.PathFrom(root.transform, t), StringComparer.Ordinal))
            {
                string nodePath = WorkshopJournal.PathFrom(root.transform, node);
                var components = node.GetComponents<Component>();
                foreach (var component in components)
                {
                    string typeName = component == null ? "<missing>" : component.GetType().FullName;
                    int index = component == null ? 0 : Array.IndexOf(
                        components.Where(c => c != null && c.GetType() == component.GetType()).ToArray(), component);
                    snapshot.components.Add(new WorkshopM6ComponentEntry
                        { nodePath = nodePath, componentType = typeName, componentIndex = index });
                    if (component == null) continue;
                    var paths = WorkshopJournal.Paths(component);
                    if (paths.Length == 0) continue;
                    var serialized = new SerializedObject(component);
                    serialized.Update();
                    foreach (var property in paths.OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var found = serialized.FindProperty(property);
                        if (found == null) continue;
                        snapshot.fields.Add(new WorkshopM6FieldValue
                        {
                            nodePath = nodePath,
                            componentType = typeName,
                            componentIndex = index,
                            property = property,
                            value = WorkshopPropertyValue.Read(found)
                        });
                    }
                }
                for (int i = 0; i < node.childCount; i++)
                    snapshot.childOrder.Add(nodePath + "/" + node.GetChild(i).name);
            }
            CaptureRoadFields(root, snapshot);
            snapshot.fields.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            snapshot.components.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return snapshot;
        }

        /// <summary>
        /// Road segments are not in the generic field whitelist, so their authoring
        /// content is captured explicitly — otherwise road edits would be invisible
        /// to the observed diff and the contamination guard.
        /// </summary>
        static void CaptureRoadFields(GameObject root, WorkshopM6ObjectSnapshot snapshot)
        {
            var road = root.GetComponent<WorkshopRoadSegment>();
            if (road == null) return;
            void Add(string property, string value) => snapshot.fields.Add(new WorkshopM6FieldValue
            {
                nodePath = "", componentType = typeof(WorkshopRoadSegment).FullName,
                componentIndex = 0, property = property, value = value
            });
            Add("displayName", road.displayName ?? "");
            Add("width", road.width.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            Add("twoWay", road.twoWay ? "1" : "0");
            Add("majorRoad", road.majorRoad ? "1" : "0");
            Add("modular", road.modular ? "1" : "0");
            Add("revision", road.revision.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Add("points", string.Join(";", (road.points ?? Array.Empty<Vector3>()).Select(p =>
                p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                p.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                p.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        }

        static void CaptureMap(Scene scene, WorkshopM6AuthoringSnapshot snapshot)
        {
            var session = WorkshopWorld.InScene<PolarityArenaSession>(scene).FirstOrDefault();
            if (session != null) snapshot.map.spawn = session.SpawnXZ;
            var camera = WorkshopWorld.InScene<ArenaFollowCamera>(scene).FirstOrDefault();
            if (camera != null)
            {
                var serialized = new SerializedObject(camera);
                snapshot.map.customCamera =
                    serialized.FindProperty("workshopCustomFraming")?.boolValue ?? false;
                snapshot.map.cameraSize = camera.LandscapeOrthographicSize;
                snapshot.map.cameraAngles = camera.FixedEulerAngles;
                snapshot.map.cameraOffset = camera.LandscapeRelativeOffset;
                snapshot.map.cameraDamping = camera.DampingSeconds;
            }
            var contract = WorkshopWorld.InScene<WorkshopMapContract>(scene).FirstOrDefault();
            if (contract != null)
            {
                snapshot.map.mapId = contract.mapId;
                snapshot.map.displayName = contract.displayName;
            }
            foreach (var micro in WorkshopWorld.InScene<ArenaMicroScene>(scene)
                         .OrderBy(m => m.ClusterId ?? "", StringComparer.Ordinal))
                snapshot.map.replenishments.Add(new WorkshopM6ReplenishmentEntry
                    { clusterId = micro.ClusterId, enabled = micro.ReplenishmentEnabled });
            var network = WorkshopWorld.InScene<WorkshopRoadNetwork>(scene).FirstOrDefault();
            if (network != null)
            {
                foreach (var turn in (network.turns ?? Array.Empty<WorkshopTurnRule>())
                             .OrderBy(t => t.incoming + ">" + t.outgoing, StringComparer.Ordinal))
                    snapshot.map.turns.Add(new WorkshopM6TurnSnapshot
                        { incoming = turn.incoming, outgoing = turn.outgoing, allowed = turn.allowed });
            }
            foreach (var follower in WorkshopWorld.InScene<WorkshopRoadFollower>(scene))
            {
                string vehicleId = IdentityKey(follower.gameObject) ?? follower.name;
                snapshot.map.routes.Add(new WorkshopM6RouteSnapshot
                {
                    vehicleId = vehicleId,
                    startEdgeId = follower.startEdgeId,
                    edges = follower.manualRoute?.ToArray() ?? Array.Empty<string>(),
                    loop = follower.loop
                });
            }
            snapshot.map.routes.Sort((a, b) => string.CompareOrdinal(a.vehicleId, b.vehicleId));
        }
    }
}
