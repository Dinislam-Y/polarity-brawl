using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class StadiumPartsBaker
    {
        public const string OriginalDefinitionId = "gd-00b78b03851c-00";
        public const string PartPrefix = OriginalDefinitionId + "-section-";
        public const string AssetRoot = "Assets/PolarityBrawl/Art/Project/GrandDistricts/StadiumParts";
        private static string Evidence => Path.GetFullPath(Path.Combine(Application.dataPath, "../../docs/tasks/stadium-independent-parts/evidence"));
        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        public static void Bake()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty, "Clean Edit Mode required.");
            var scene = EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var originals = bindings.collectibleBodies.Where(b => b.Collectible.definition.stableId == OriginalDefinitionId).ToArray();
            if (originals.Length == 0) { ValidateSaved(); return; }
            Require(originals.Length == 1, "Expected exactly one monolithic stadium.");
            Require(!AssetDatabase.IsValidFolder(AssetRoot), "Stadium output already exists; refusing to overwrite assets.");
            var original = originals[0]; var originalBounds = original.VisibleWorldBounds;
            var filters = original.GetComponentsInChildren<MeshFilter>(true);
            Require(filters.Length == 1 && original.GetComponentsInChildren<SkinnedMeshRenderer>().Length == 0, "Unexpected stadium geometry.");
            var source = filters[0]; var sourceRenderer = source.GetComponent<MeshRenderer>();
            var layout = Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            var entry = layout.Instances.Single(i => i.body == original);
            var oldSlot = recovery.Slots.Single(s => s.body == original);
            var parts = StadiumMeshPartitioner.Split(source.sharedMesh, source.transform.localToWorldMatrix);
            Require(parts.Length == 16, "Expected sixteen stadium sections.");
            var sourceArea = StadiumMeshPartitioner.SurfaceArea(source.sharedMesh, source.transform.localToWorldMatrix);
            var splitArea = parts.Sum(p => StadiumMeshPartitioner.SurfaceArea(p.Mesh, Matrix4x4.identity));
            Require(Math.Abs(splitArea - sourceArea) <= sourceArea * .0001, "Partition lost or duplicated source surface.");
            foreach (var part in parts)
                Require(part.Mesh.bounds.size.y > .001f && new Vector2(part.Mesh.bounds.size.x, part.Mesh.bounds.size.z).magnitude + .12f < original.RequiredCaptureDiameter * .6f, "Invalid or oversized section.");
            Directory.CreateDirectory(Evidence);
            CaptureView(bindings, originalBounds, "stadium-before.png");
            Directory.CreateDirectory(AssetRoot + "/Meshes"); Directory.CreateDirectory(AssetRoot + "/Definitions");
            AssetDatabase.Refresh();
            var weights = parts.Select(p => p.Mesh.bounds.size.x * p.Mesh.bounds.size.y * p.Mesh.bounds.size.z).ToArray();
            var totalWeight = weights.Sum(); var totalReward = original.ValueHalfUnits; var totalMass = original.Body.mass;
            Require(totalReward >= parts.Length, "Not enough reward units for independent sections.");
            var rewards = weights.Select(w => 1 + Mathf.FloorToInt((totalReward - parts.Length) * w / totalWeight)).ToArray();
            var remainder = totalReward - rewards.Sum();
            for (var i = 0; i < remainder; i++) rewards[i % rewards.Length]++;
            var created = new List<RuntimeCollectibleBody>(); float assignedMass = 0;
            for (var i = 0; i < parts.Length; i++)
            {
                var mass = i == parts.Length - 1 ? totalMass - assignedMass : totalMass * weights[i] / totalWeight;
                assignedMass += mass;
                created.Add(CreatePart(original, sourceRenderer, parts[i], i, rewards[i], mass));
            }
            var library = ScriptableObject.CreateInstance<CaptureGeometryLibrary>();
            library.entries = parts.Select(p => new CaptureGeometryLibrary.Entry { source = p.Mesh, vertices = p.Mesh.vertices, triangles = p.Mesh.triangles }).ToArray();
            AssetDatabase.CreateAsset(library, AssetRoot + "/CaptureGeometry.asset");
            foreach (var body in created) body.ConfigureCaptureGeometry(library);
            var bodies = bindings.collectibleBodies.ToList(); var index = bodies.IndexOf(original);
            bodies.RemoveAt(index); bodies.InsertRange(index, created);
            bindings.collectibleBodies = bodies; bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            var section = oldSlot.section;
            section.Configure(section.ClusterId, section.Story, section.SurfacePatch, bodies.Where(b => b.transform.IsChildOf(section.transform)));
            var instances = layout.Instances.Where(i => i.body != original).ToList();
            instances.AddRange(created.Select(b => new GrandDistrictsWorldLayout.Instance { body = b, sourceGuid = entry.sourceGuid, district = entry.district, colorVariant = entry.colorVariant }));
            layout.Configure(layout.SourceManifestSha256, layout.SpawnAnchors.ToArray(), instances.ToArray(), layout.PortalAnchors.ToArray());
            var slots = recovery.Slots.Where(s => s.body != original).ToList();
            slots.AddRange(created.Select(b => new GrandDistrictsRecovery.Slot { body = b, section = section, authoredVisualBounds = b.GetComponent<MeshRenderer>().bounds, requiredSupports = oldSlot.requiredSupports.ToArray() }));
            ReplaceRecovery(recovery, bindings, slots.ToArray());
            Object.DestroyImmediate(original.gameObject);
            Physics.SyncTransforms();
            EditorUtility.SetDirty(bindings); EditorUtility.SetDirty(bindings.session);
            EditorUtility.SetDirty(section); EditorUtility.SetDirty(layout); EditorUtility.SetDirty(recovery);
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save stadium sections.");
            var report = new Report { originalCenter = originalBounds.center, originalSize = originalBounds.size,
                originalMass = totalMass, originalReward = totalReward, originalArea = sourceArea, splitArea = splitArea,
                bodyCount = bodies.Count, partCount = created.Count };
            File.WriteAllText(Path.Combine(Evidence, "bake.json"), JsonUtility.ToJson(report, true));
            Debug.Log($"STADIUM_BAKE sections={created.Count} reward={created.Sum(b => b.ValueHalfUnits)} mass={created.Sum(b => b.Body.mass)} areaBefore={sourceArea} areaAfter={splitArea}");
            StadiumColliderBaker.RebuildSaved();
            StadiumGroundBaker.Bake();
            ValidateSaved();
            CaptureView(Object.FindFirstObjectByType<ArenaSceneBindings>(), originalBounds, "stadium-after.png");
        }
        private static RuntimeCollectibleBody CreatePart(RuntimeCollectibleBody original, MeshRenderer sourceRenderer,
            StadiumMeshPartitioner.Part part, int ordinal, int reward, float mass)
        {
            Require(mass >= .01f, "Section mass is too small.");
            Require(Vector3.Distance(original.transform.parent.lossyScale, Vector3.one) < .0001f, "Scaled stadium parent is unsupported.");
            var id = PartPrefix + (ordinal + 1).ToString("00");
            AssetDatabase.CreateAsset(part.Mesh, AssetRoot + "/Meshes/" + id + ".asset");
            var root = new GameObject("Stadium_Section_" + (ordinal + 1).ToString("00"));
            root.layer = original.gameObject.layer; root.transform.SetParent(original.transform.parent, false);
            root.transform.SetPositionAndRotation(part.Origin, Quaternion.identity);
            root.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
            var renderer = root.AddComponent<MeshRenderer>(); renderer.sharedMaterials = sourceRenderer.sharedMaterials;
            renderer.shadowCastingMode = sourceRenderer.shadowCastingMode; renderer.receiveShadows = sourceRenderer.receiveShadows;
            renderer.renderingLayerMask = sourceRenderer.renderingLayerMask;
            var box = root.AddComponent<BoxCollider>(); box.center = part.Mesh.bounds.center; box.size = part.Mesh.bounds.size;
            var rigidbody = root.AddComponent<Rigidbody>(); rigidbody.mass = mass;
            rigidbody.useGravity = true; rigidbody.isKinematic = false; rigidbody.constraints = RigidbodyConstraints.None;
            var definition = Object.Instantiate(original.Collectible.definition);
            definition.name = root.name; definition.stableId = id; definition.mass = mass; definition.value = reward;
            definition.normalizedDimensions = part.Mesh.bounds.size;
            definition.effectiveSize = new Vector2(box.size.x, box.size.z).magnitude;
            definition.requiredCaptureDiameter = definition.effectiveSize + .12f;
            definition.placementClearanceRadius = definition.effectiveSize * .5f + .05f;
            definition.semanticRole = "stadium-independent-section"; definition.semanticClass = "stadium-section";
            definition.balanceRationale = "Source section; original stadium reward and relative mass are conserved across sixteen sections.";
            AssetDatabase.CreateAsset(definition, AssetRoot + "/Definitions/" + id + ".asset");
            var authoring = root.AddComponent<CollectibleAuthoring>(); authoring.definition = definition;
            var body = root.AddComponent<RuntimeCollectibleBody>();
            body.Configure(id, CapturePolicy.PhysicalAperture, rigidbody, authoring, definition.requiredCaptureDiameter);
            body.ConfigureGroundedMobility(original.Mobility);
            body.ConfigureAuthoredWorldCullingExtent(box.size.magnitude);
            return body;
        }
        private static void ReplaceRecovery(GrandDistrictsRecovery recovery, ArenaSceneBindings bindings, GrandDistrictsRecovery.Slot[] slots)
        {
            var serialized = new SerializedObject(recovery); var observers = serialized.FindProperty("observers");
            var cameras = Enumerable.Range(0, observers.arraySize).Select(i => (Camera)observers.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
            var external = serialized.FindProperty("requiresExternalObserverAuthority").boolValue;
            recovery.Configure(bindings.session, slots, cameras);
            serialized.Update(); serialized.FindProperty("requiresExternalObserverAuthority").boolValue = external;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        [Serializable] private sealed class Report
        {
            public Vector3 originalCenter, originalSize;
            public float originalMass;
            public int originalReward, bodyCount, partCount;
            public double originalArea, splitArea;
        }
        public static void ValidateSaved()
        {
            EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            if (GameObject.Find(StadiumGroundBaker.GroundName) != null) { StadiumGroundBaker.ValidateCurrent(); return; }
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var parts = bindings.collectibleBodies.Where(b => b.StableInstanceId.StartsWith(PartPrefix, StringComparison.Ordinal)).ToArray();
            Require(parts.Length == 16 && parts.Select(b => b.StableInstanceId).Distinct().Count() == 16, "Sixteen unique saved sections required.");
            Require(!Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any(b => b.StableInstanceId == OriginalDefinitionId), "Monolithic stadium still exists.");
            var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(Evidence, "bake.json")));
            Require(bindings.collectibleBodies.Count == report.bodyCount, "Saved body count changed.");
            Require(parts.Sum(b => b.ValueHalfUnits) == report.originalReward, "Stadium reward changed.");
            Require(Mathf.Abs(parts.Sum(b => b.Body.mass) - report.originalMass) < .01f, "Stadium mass changed.");
            var union = parts[0].VisibleWorldBounds;
            foreach (var part in parts)
            {
                union.Encapsulate(part.VisibleWorldBounds);
                var shapes = part.GetComponentsInChildren<Collider>();
                Require(shapes.Length > 0 && shapes.Length <= 12, "Independent section collision shapes missing or excessive.");
                Require(shapes.All(c => c is MeshCollider mesh && mesh.convex && mesh.sharedMesh != null && !c.isTrigger && c.attachedRigidbody == part.Body), "Convex shapes must belong to the same independent body.");
                Require(part.RequiredCaptureDiameter < 57.2205f * .6f, "Section is still too large.");
                Require(part.MapCaptureGeometry != null && part.MapCaptureGeometry.TryGetEntry(part.GetComponent<MeshFilter>().sharedMesh, out _), "CPU capture geometry is missing.");
                part.ValidateOrThrow();
            }
            Require(Vector3.Distance(union.center, report.originalCenter) < .002f && Vector3.Distance(union.size, report.originalSize) < .002f, "Stadium world placement or envelope changed.");
            var area = parts.Sum(b => StadiumMeshPartitioner.SurfaceArea(b.GetComponent<MeshFilter>().sharedMesh, b.transform.localToWorldMatrix));
            Require(Math.Abs(area - report.originalArea) < report.originalArea * .0001, "Saved section surfaces changed.");
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            Object.FindFirstObjectByType<GrandDistrictsWorldLayout>().ValidateOrThrow();
            bindings.session.GetComponent<GrandDistrictsRecovery>().ValidateOrThrow();
            Debug.Log($"STADIUM_SAVED_VALIDATION_PASS parts={parts.Length} bodies={report.bodyCount} maxDiameter={parts.Max(b => b.RequiredCaptureDiameter)} reward={report.originalReward} mass={report.originalMass} surfaceArea={area}");
        }
        private static void CaptureView(ArenaSceneBindings bindings, Bounds bounds, string filename)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            { Debug.Log("STADIUM_CAPTURE_NOT_RUN graphics device unavailable: " + filename); return; }
            var root = new GameObject("StadiumEvidenceCamera");
            try
            {
                var camera = root.AddComponent<Camera>(); camera.CopyFrom(bindings.gameplayCamera);
                camera.orthographic = true; camera.orthographicSize = 35f;
                camera.nearClipPlane = .1f; camera.farClipPlane = 400f;
                camera.transform.position = bounds.center + new Vector3(-48, 64, -55);
                camera.transform.LookAt(bounds.center); camera.enabled = false;
                CityMapEvidenceCapture.Warm(camera);
                CityMapEvidenceCapture.Capture(camera, 1440, 900, Path.Combine(Evidence, filename));
                Debug.Log("STADIUM_STATIC_CAPTURE " + filename);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
