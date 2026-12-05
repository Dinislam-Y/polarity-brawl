using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Editor.DownloadedAssets;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Applies the explicit frozen catalog to saved city copies, without entering gameplay.</summary>
    public static class CityObjectBalanceAuthoring
    {
        public const string CatalogDigest = "5f01ff5aebfcebf264d0c13258cd9a0501e8d86bb26b1bfbadf6705dcb4a6295";
        public const string DefinitionFolder = "Assets/PolarityBrawl/Settings/CityMaps/Definitions";
        private static readonly int[] RewardHalfUnits = { 2, 4, 6, 10, 16, 24, 34, 46, 64, 88, 118, 160 };
        private const float OpeningRatio = 1.18f / 1.4f;
        private static Catalog cachedCatalog;
        private static Dictionary<string, Entry> byInstance;
        private static readonly Dictionary<string, Vector3> sourceColliderSizes = new Dictionary<string, Vector3>();
        private const string ContactEnvelopeName = "PB_CityContactEnvelope";

        [Serializable] public sealed class Catalog
        {
            public string schema;
            public int sourceBodyCount, catalogEntryCount;
            public Entry[] objects;
        }
        [Serializable] public sealed class Entry
        {
            public string catalogKey, identityKind, sourceGuid, gameplayPrefabGuid, sourcePath, modelName;
            public string semanticClass, sizeMetric, materialClass, mobilityClass, rosterDisposition, reason, mapReason;
            public string[] instanceIds, maps;
            public float targetMetres, referenceSize, referenceMass, rewardFactor;
            public float[] rangeMetres;
            public bool InMap(string map) => maps != null && maps.Contains(map, StringComparer.Ordinal);
            public bool Anchored => mobilityClass == "anchored-structure" ||
                                    mobilityClass == "anchored-fixture" || mobilityClass == "vegetation";
        }
        [Serializable] public sealed class BalanceReceipt
        {
            public string stableId, catalogKey, sourcePath, semanticClass, materialClass, mobilityClass;
            public Vector3 rendererSize, colliderSize, sourceColliderSizeAtTargetScale, rootScale;
            public float targetSize, measuredSize, mass, requiredDiameter, clearance;
            public int rewardHalfUnits, tier;
            public bool living, anchored, collisionEnvelopeCorrected;
        }

        public static Catalog ReadCatalog()
        {
            if (cachedCatalog != null) return cachedCatalog;
            var path = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../docs/tasks/city-object-balance/OBJECT_CATALOG.json"));
            Require(File.Exists(path) && CityMapCollectionBaker.HashFile(path) == CatalogDigest,
                "City object catalog does not match the frozen source.");
            cachedCatalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(path));
            Require(cachedCatalog.schema == "pb-city-object-balance-v1" &&
                    cachedCatalog.sourceBodyCount == 479 && cachedCatalog.catalogEntryCount == 450 &&
                    cachedCatalog.objects.Length == 450, "Unexpected city object catalog schema or identity count.");
            byInstance = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var row in cachedCatalog.objects)
            {
                Require(row.instanceIds != null && row.instanceIds.Length > 0 &&
                        !string.IsNullOrWhiteSpace(row.catalogKey), "Catalog identity missing.");
                foreach (var id in row.instanceIds) Require(byInstance.TryAdd(id, row), "Duplicate catalog ID: " + id);
                if (row.rosterDisposition != "keep-and-normalize")
                {
                    Require(row.maps.Length == 0 && row.referenceMass == 0f && row.rewardFactor == 0f,
                        "Excluded row has gameplay settings: " + row.modelName);
                    continue;
                }
                Require(row.maps.Length > 0 && row.maps.All(m => CityMapCollectionBaker.MapIds.Contains(m)) &&
                        row.maps.Distinct().Count() == row.maps.Length, "Invalid map assignment: " + row.modelName);
                Require(row.targetMetres > 0 && row.referenceSize > 0 && row.referenceMass >= .35f &&
                        row.referenceMass <= 40 && row.rewardFactor >= .75f && row.rewardFactor <= 1.25f &&
                        row.rangeMetres.Length == 2 && row.targetMetres >= row.rangeMetres[0] &&
                        row.targetMetres <= row.rangeMetres[1], "Invalid semantic settings: " + row.modelName);
            }
            Require(byInstance.Count == 479 && cachedCatalog.objects.Where(r => r.maps.Length > 0)
                .Sum(r => r.instanceIds.Length) == 410, "City catalog union mismatch.");
            return cachedCatalog;
        }

        public static Entry For(RuntimeCollectibleBody body)
        {
            ReadCatalog();
            Require(byInstance.TryGetValue(body.StableInstanceId, out var row),
                "Uncatalogued body: " + body.StableInstanceId);
            return row;
        }

        public static int ExpectedCount(string map) => ReadCatalog().objects.Where(r => r.InMap(map))
            .Sum(r => r.instanceIds.Length);

        public static List<RuntimeCollectibleBody> Apply(Scene scene, string map)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Balance authoring requires Edit Mode.");
            ReadCatalog();
            CityMapCollectionBaker.EnsureFolder(DefinitionFolder);
            var sourceBodies = CityMapCollectionBaker.Roots<RuntimeCollectibleBody>(scene);
            Require(sourceBodies.Length == 479 && sourceBodies.Select(b => b.StableInstanceId)
                .OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(byInstance.Keys.OrderBy(x => x, StringComparer.Ordinal)),
                "Source roster no longer matches the frozen balance catalog.");
            var result = new List<RuntimeCollectibleBody>();
            foreach (var body in sourceBodies.OrderBy(b => b.StableInstanceId, StringComparer.Ordinal))
            {
                var row = For(body);
                VerifySourceIdentity(body, row);
                if (!row.InMap(map))
                {
                    Require(body.GetComponent<LivingTrafficAgent>() == null, "Catalog attempted to remove a living agent.");
                    Object.DestroyImmediate(body.gameObject);
                    continue;
                }
                Normalize(body, row);
                result.Add(body);
            }
            Require(result.Count == ExpectedCount(map), "City map balance roster count mismatch.");
            return result;
        }

        private static void VerifySourceIdentity(RuntimeCollectibleBody body, Entry row)
        {
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (marker != null)
                Require(marker.SourceGuid == row.sourceGuid && marker.SourceAssetPath == row.sourcePath,
                    "Imported model identity drift: " + body.StableInstanceId);
            else
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(body.gameObject);
                Require(source != null && AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)) == row.gameplayPrefabGuid,
                    "Legacy gameplay prefab identity drift: " + body.StableInstanceId);
            }
        }

        private static void Normalize(RuntimeCollectibleBody body, Entry row)
        {
            // Measure at a cardinal heading. Otherwise an old arbitrary yaw inflates an AABB,
            // and later street alignment would change the target dimension after normalization.
            body.transform.rotation = Quaternion.AngleAxis(-body.transform.eulerAngles.y, Vector3.up) * body.transform.rotation;
            Physics.SyncTransforms();
            var before = RenderBounds(body);
            var metricBefore = Measure(before.size, row.sizeMetric);
            Require(metricBefore > .0001f && float.IsFinite(metricBefore), "Unmeasurable model: " + row.modelName);
            var multiplier = row.targetMetres / metricBefore;
            body.transform.localScale *= multiplier;
            Physics.SyncTransforms();
            var visual = RenderBounds(body);
            var metric = Measure(visual.size, row.sizeMetric);
            Require(Mathf.Abs(metric - row.targetMetres) <= .005f, "Scale target mismatch: " + row.modelName);
            CorrectContactEnvelope(body, visual);
            var footprint = FootprintDiameter(body);
            var tier = TierFor(footprint);
            var mass = Round(Mathf.Clamp(row.referenceMass * Mathf.Pow(metric / row.referenceSize, 2f), .35f, 40f), 100f);
            var living = body.GetComponent<LivingTrafficAgent>();
            var value = Mathf.Max(1, Mathf.FloorToInt(RewardHalfUnits[tier - 1] * row.rewardFactor + .5f));
            if (living != null) value = living.Role == LivingTrafficRole.Person ? Mathf.Max(8, value) :
                Mathf.Max(16, Mathf.FloorToInt(value * 1.25f + .5f));

            var authoring = body.GetComponent<CollectibleAuthoring>();
            var path = DefinitionFolder + "/PB_CITY_DEF_" + row.catalogKey + ".asset";
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
            if (definition == null)
            {
                definition = Object.Instantiate(authoring.definition);
                AssetDatabase.CreateAsset(definition, path);
            }
            else EditorUtility.CopySerialized(authoring.definition, definition);
            definition.name = "PB_CITY_DEF_" + row.catalogKey;
            definition.stableId = "city-object-" + row.catalogKey;
            definition.normalizedDimensions = Round(visual.size);
            definition.mass = mass;
            definition.value = value;
            definition.tier = tier;
            definition.semanticClass = row.semanticClass;
            definition.semanticRole = row.mobilityClass;
            definition.hierarchyRank = tier;
            definition.effectiveSize = Round(footprint, 10000f);
            definition.requiredCaptureDiameter = Round(footprint, 10000f);
            definition.placementClearanceRadius = Round(footprint * .5f + .08f, 10000f);
            definition.balanceRationale = "Frozen city catalog " + row.catalogKey + "; " + row.reason +
                " Relative mass is independent of reward. " + row.materialClass + "; final reward stored in half-units.";
            authoring.definition = definition;
            body.Body.mass = mass;
            // Grounded locks belong to the lifecycle composer, never permanent authoring locks.
            if (living == null) body.Body.constraints = RigidbodyConstraints.None;
            body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, authoring, definition.requiredCaptureDiameter);
            body.ConfigureGroundedMobility(row.Anchored ? GroundedMobility.AnchoredWhileGrounded : GroundedMobility.Movable);
            body.ConfigureAuthoredWorldCullingExtent(visual.size.magnitude);
            if (living != null)
            {
                living.ConfigureAuthoredBalance();
                var rig = new SerializedObject(living.MotionRig);
                var wheels = rig.FindProperty("wheelBindings");
                for (var index = 0; index < wheels.arraySize; index++)
                    wheels.GetArrayElementAtIndex(index).FindPropertyRelative("radiusMetres").floatValue *= multiplier;
                rig.ApplyModifiedPropertiesWithoutUndo();
            }
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (marker != null)
                marker.Configure(marker.Ordinal, marker.PackageId, marker.SourceGuid, marker.SourceAssetPath, marker.SourcePrefab,
                    marker.RouteMicroScene, marker.ArtZone, marker.PlacementRole, marker.SemanticCluster, marker.CompositionLayer,
                    marker.ManifestPosition, marker.ManifestYaw, marker.ResolvedPosition, marker.SourceVisualLocalEuler,
                    marker.VisualLift * multiplier, marker.UniformScale * multiplier, definition.requiredCaptureDiameter,
                    definition.normalizedDimensions, marker.MaterialMappings);
            foreach (var target in new Object[] { definition, authoring, body, body.Body, body.transform, living, marker })
                if (target != null) EditorUtility.SetDirty(target);
        }

        public static Bounds RenderBounds(RuntimeCollectibleBody body)
        {
            var renderers = body.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && r.gameObject.activeInHierarchy &&
                (r is MeshRenderer || r is SkinnedMeshRenderer)).ToArray();
            Require(renderers.Length > 0, "No enabled model renderer: " + body.StableInstanceId);
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }

        private static void CorrectContactEnvelope(RuntimeCollectibleBody body, Bounds visual)
        {
            var colliders = body.GetComponentsInChildren<Collider>(true)
                .Where(c => c.enabled && c.gameObject.activeInHierarchy).ToArray();
            Require(colliders.Length > 0 && colliders.All(c => !c.isTrigger),
                "City contact geometry must be solid: " + body.StableInstanceId);
            var physical = colliders[0].bounds;
            foreach (var collider in colliders.Skip(1)) physical.Encapsulate(collider.bounds);
            sourceColliderSizes[body.StableInstanceId] = physical.size;
            if (EnvelopesMatch(visual, physical)) return;

            // Source wrappers occasionally retained a tier-sized proxy after their visual
            // changed. Fit in root space, without moving visual children or rig rest poses.
            var points = new List<Vector3>();
            foreach (var renderer in body.GetComponentsInChildren<Renderer>(true)
                         .Where(r => r.enabled && r.gameObject.activeInHierarchy))
            {
                Bounds local;
                if (renderer is SkinnedMeshRenderer skin) local = skin.localBounds;
                else if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                    local = filter.sharedMesh.bounds;
                else continue;
                for (var i = 0; i < 8; i++)
                {
                    var e = local.extents;
                    var point = local.center + new Vector3((i & 1) == 0 ? -e.x : e.x,
                        (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                    points.Add(body.transform.InverseTransformPoint(renderer.transform.TransformPoint(point)));
                }
            }
            Require(points.Count > 0, "City hull has no visual bounds: " + body.StableInstanceId);
            var localBounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points.Skip(1)) localBounds.Encapsulate(point);
            var first = colliders[0];
            Require(colliders.All(c => c.sharedMaterial == first.sharedMaterial &&
                c.gameObject.layer == first.gameObject.layer && c.includeLayers == first.includeLayers &&
                c.excludeLayers == first.excludeLayers && c.layerOverridePriority == first.layerOverridePriority),
                "A mixed contact policy needs explicit hull authoring: " + body.StableInstanceId);
            var envelope = new GameObject(ContactEnvelopeName) { layer = first.gameObject.layer };
            envelope.transform.SetParent(body.transform, false);
            var box = envelope.AddComponent<BoxCollider>();
            box.center = localBounds.center;
            box.size = localBounds.size;
            box.sharedMaterial = first.sharedMaterial;
            box.includeLayers = first.includeLayers;
            box.excludeLayers = first.excludeLayers;
            box.layerOverridePriority = first.layerOverridePriority;
            foreach (var collider in colliders)
            {
                collider.enabled = false;
                EditorUtility.SetDirty(collider);
            }
            Physics.SyncTransforms();
            Require(EnvelopesMatch(visual, box.bounds), "Fitted city envelope drift: " + body.StableInstanceId);
            if (body.GetComponent<LivingTrafficAgent>() == null)
            {
                body.Body.ResetCenterOfMass();
                body.Body.ResetInertiaTensor();
            }
            Debug.Log("PB CITY ENVELOPE CORRECTION " + body.StableInstanceId +
                      " old=" + physical.size + " visible=" + visual.size + " fitted=" + box.bounds.size);
        }

        private static bool EnvelopesMatch(Bounds visual, Bounds physical)
        {
            for (var axis = 0; axis < 3; axis++)
            {
                var tolerance = Mathf.Max(.01f, visual.size[axis] * .01f);
                if (Mathf.Abs(visual.min[axis] - physical.min[axis]) > tolerance ||
                    Mathf.Abs(visual.max[axis] - physical.max[axis]) > tolerance) return false;
            }
            return true;
        }

        public static float FootprintDiameter(RuntimeCollectibleBody body)
        {
            var root = body.transform.position;
            var radius = 0f;
            void Point(Vector3 p, float padding = 0f) => radius = Mathf.Max(radius,
                new Vector2(p.x - root.x, p.z - root.z).magnitude + padding);
            foreach (var collider in body.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && c.gameObject.activeInHierarchy))
            {
                if (collider is BoxCollider box)
                {
                    var h = box.size * .5f;
                    for (var i = 0; i < 8; i++) Point(box.transform.TransformPoint(box.center +
                        new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z)));
                }
                else if (collider is SphereCollider sphere)
                {
                    var s = sphere.transform.lossyScale;
                    Point(sphere.transform.TransformPoint(sphere.center), sphere.radius *
                        Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                }
                else if (collider is CapsuleCollider capsule)
                {
                    var s = capsule.transform.lossyScale;
                    var a = capsule.direction;
                    var r = capsule.radius * Mathf.Max(Mathf.Abs(s[(a + 1) % 3]), Mathf.Abs(s[(a + 2) % 3]));
                    var half = Mathf.Max(0f, capsule.height * Mathf.Abs(s[a]) * .5f - r);
                    var localAxis = a == 0 ? Vector3.right : a == 1 ? Vector3.up : Vector3.forward;
                    var axis = capsule.transform.TransformDirection(localAxis).normalized;
                    var center = capsule.transform.TransformPoint(capsule.center);
                    Point(center + axis * half, r); Point(center - axis * half, r);
                }
                else if (collider is MeshCollider mesh && mesh.sharedMesh != null && mesh.sharedMesh.isReadable)
                    foreach (var vertex in mesh.sharedMesh.vertices) Point(mesh.transform.TransformPoint(vertex));
                else throw new InvalidOperationException("Unsupported collider for exact city authoring: " + body.StableInstanceId);
            }
            Require(float.IsFinite(radius) && radius > 0f, "Invalid collider footprint: " + body.StableInstanceId);
            return radius * 2f;
        }

        public static int TierFor(float diameter)
        {
            for (var tier = 1; tier <= RewardHalfUnits.Length; tier++)
                if (diameter <= GrowthCurve.DiameterForAuthoredTier(tier, GrowthProfileId.City) * OpeningRatio * .95f) return tier;
            throw new InvalidOperationException("Object exceeds the final city aperture: " + diameter);
        }

        public static BalanceReceipt Inspect(RuntimeCollectibleBody body)
        {
            var row = For(body);
            var definition = body.GetComponent<CollectibleAuthoring>().definition;
            var visual = RenderBounds(body);
            return new BalanceReceipt
            {
                stableId = body.StableInstanceId, catalogKey = row.catalogKey, sourcePath = row.sourcePath,
                semanticClass = row.semanticClass, materialClass = row.materialClass, mobilityClass = row.mobilityClass,
                rendererSize = visual.size, colliderSize = body.WorldBounds.size, rootScale = body.transform.localScale,
                sourceColliderSizeAtTargetScale = sourceColliderSizes.TryGetValue(body.StableInstanceId, out var sourceSize) ? sourceSize : Vector3.zero,
                collisionEnvelopeCorrected = body.transform.Find(ContactEnvelopeName) != null,
                targetSize = row.targetMetres, measuredSize = Measure(visual.size, row.sizeMetric),
                mass = body.Body.mass, requiredDiameter = FootprintDiameter(body),
                clearance = definition.placementClearanceRadius, rewardHalfUnits = definition.value, tier = definition.tier,
                living = body.GetComponent<LivingTrafficAgent>() != null, anchored = body.IsAnchoredWhileGrounded
            };
        }

        public static void Validate(Scene scene, string map, bool validateCurrentMotion = true)
        {
            var bodies = CityMapCollectionBaker.Roots<RuntimeCollectibleBody>(scene);
            var expected = ReadCatalog().objects.Where(r => r.InMap(map)).SelectMany(r => r.instanceIds)
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Require(bodies.Select(b => b.StableInstanceId).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(expected),
                "City scene differs from explicit catalog membership: " + map);
            foreach (var body in bodies)
            {
                var row = For(body);
                var definition = body.GetComponent<CollectibleAuthoring>().definition;
                var measurement = Inspect(body);
                var visualEnvelope = RenderBounds(body);
                var humanRig = body.GetComponent<LivingTrafficMotionRig>();
                if (humanRig != null && humanRig.Kind == LivingTrafficMotionRigKind.PersonHumanoid &&
                    humanRig.ReactionSkinSupportPointCount > 0)
                {
                    var sourceVisual = humanRig.VisualsRoot.Find("SourceVisual");
                    Require(sourceVisual != null && Mathf.Abs(
                        LivingTrafficMotionRigBaker.MeasureHumanoidSoleWorldY(sourceVisual) - body.WorldBounds.min.y) <= .001f,
                        "Migrated human skin is not on its authored support: " + body.StableInstanceId);
                    // Compare the historical capture envelope before the measured visual-only
                    // grounding translation. Original collider size and fit remain authoritative.
                    visualEnvelope.center += Vector3.up * humanRig.GroundSupportCorrectionMetres;
                }
                Require(EnvelopesMatch(visualEnvelope, body.WorldBounds),
                    "Saved visual/contact envelope mismatch: " + body.StableInstanceId);
                var expectedMass = Round(Mathf.Clamp(row.referenceMass *
                    Mathf.Pow(measurement.measuredSize / row.referenceSize, 2f), .35f, 40f), 100f);
                Require(Mathf.Abs(measurement.measuredSize - row.targetMetres) <= .01f,
                    "Saved semantic scale mismatch: " + body.StableInstanceId + " measured=" +
                    measurement.measuredSize + " target=" + row.targetMetres);
                Require(Mathf.Approximately(body.Body.mass, definition.mass) && Mathf.Approximately(body.Body.mass, expectedMass),
                    "Saved mass mismatch: " + body.StableInstanceId);
                Require(TierFor(measurement.requiredDiameter) == definition.tier &&
                        Mathf.Abs(definition.requiredCaptureDiameter - measurement.requiredDiameter) <= .001f &&
                        Mathf.Abs(body.RequiredCaptureDiameterOverride - definition.requiredCaptureDiameter) <= .001f &&
                        Mathf.Abs(definition.placementClearanceRadius - (measurement.requiredDiameter * .5f + .08f)) <= .001f,
                    "Saved fit metadata mismatch: " + body.StableInstanceId);
                var value = Mathf.Max(1, Mathf.FloorToInt(RewardHalfUnits[definition.tier - 1] * row.rewardFactor + .5f));
                var agent = body.GetComponent<LivingTrafficAgent>();
                if (agent != null)
                {
                    value = agent.Role == LivingTrafficRole.Person ? Mathf.Max(8, value) : Mathf.Max(16, Mathf.FloorToInt(value * 1.25f + .5f));
                    Require(agent.UsesAuthoredBalance && agent.ResolveCaptureValueHalfUnits(definition.value) == value,
                        "Living actor ignores city balance: " + body.StableInstanceId);
                    if (validateCurrentMotion) agent.ValidateOrThrow();
                }
                Require(definition.value == value && body.IsAnchoredWhileGrounded == row.Anchored &&
                        !body.Body.isKinematic && body.Body.useGravity,
                    "Saved value/mobility mismatch: " + body.StableInstanceId);
            }
            var thresholds = GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.City);
            for (var level = 1; level < thresholds.Count; level++)
            {
                var eligible = bodies.Where(b => b.GetComponent<CollectibleAuthoring>().definition.tier <= level + 1)
                    .Sum(b => b.GetComponent<CollectibleAuthoring>().definition.value);
                var next = thresholds[level];
                Require(eligible >= next, "City progression deadlock at level " + level + ": " + eligible + " < " + next);
                Debug.Log("PB CITY BALANCE REACHABILITY " + map + " level=" + level + " firstGenerationHalfUnits=" + eligible + " next=" + next);
            }
        }

        private static float Measure(Vector3 size, string metric) => metric switch
        {
            "H" => size.y, "L" => Mathf.Max(size.x, size.z), "E" => Mathf.Max(size.x, size.y, size.z),
            _ => throw new InvalidOperationException("Unknown city scale metric: " + metric)
        };
        private static float Round(float value, float precision) => Mathf.Floor(value * precision + .5f) / precision;
        private static Vector3 Round(Vector3 value) => new Vector3(Round(value.x, 10000f), Round(value.y, 10000f), Round(value.z, 10000f));
        private static void Require(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    }
}
