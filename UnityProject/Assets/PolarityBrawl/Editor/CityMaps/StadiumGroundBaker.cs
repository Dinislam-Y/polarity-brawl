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
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class StadiumGroundBaker
    {
        public const string GroundName = "Stadium_Pitch_Ground";
        public const string Assets = StadiumPartsBaker.AssetRoot + "/PermanentPitch";
        public static string Evidence => Path.GetFullPath(Path.Combine(Application.dataPath, "../../_agent/stadium-field-ground/evidence"));
        public static bool IsPitch(Vector3 a, Vector3 b, Vector3 c, Vector2 uv, Transform owner)
        {
            // Original stadium atlas: football pitch (including painted markings)
            // occupies the lower-right island. Height excludes raised goals/signs.
            return uv.x > .625f && uv.y < .64f &&
                Mathf.Max(owner.TransformPoint(a).y, Mathf.Max(owner.TransformPoint(b).y, owner.TransformPoint(c).y)) < .4f;
        }
        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        public static void Bake()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Edit Mode required.");
            var scene = EditorSceneManager.GetActiveScene();
            Require(scene.path == CityMapSceneCatalog.GrandDistrictsScenePath && !scene.isDirty, "Open clean Grand Districts scene.");
            if (GameObject.Find(GroundName) != null) { ValidateCurrent(); return; }
            Require(!AssetDatabase.IsValidFolder(Assets), "Permanent pitch assets already exist; refusing overwrite.");
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var oldParts = bindings.collectibleBodies.Where(b => b.IsIndependentStadiumSection).OrderBy(b => b.StableInstanceId).ToArray();
            Require(oldParts.Length == 16, "Expected sixteen original sections.");
            var layout = Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            var removed = new HashSet<RuntimeCollectibleBody>();
            var temporaryGround = new List<Mesh>(); var combine = new List<CombineInstance>();
            AssetDatabase.CreateFolder(StadiumPartsBaker.AssetRoot, "PermanentPitch");
            AssetDatabase.CreateFolder(Assets, "Meshes"); AssetDatabase.CreateFolder(Assets, "Definitions");
            AssetDatabase.CreateFolder(Assets, "Collision"); Directory.CreateDirectory(Evidence);
            var groundMaterial = new Material(oldParts[0].GetComponent<MeshRenderer>().sharedMaterial);
            groundMaterial.name = "Stadium Permanent Pitch";
            groundMaterial.shader = Shader.Find("PolarityBrawl/Aperture Masked Lit");
            Require(groundMaterial.shader != null, "Existing ground mask shader missing.");
            groundMaterial.renderQueue = 2000;
            AssetDatabase.CreateAsset(groundMaterial, Assets + "/Pitch.mat");
            var library = ScriptableObject.CreateInstance<CaptureGeometryLibrary>();
            var entries = new List<CaptureGeometryLibrary.Entry>();
            var rows = new List<string> { "id,terrainTriangles,objectTriangles,reward" };
            foreach (var body in oldParts)
            {
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, body.Collectible, body.Collectible.definition.requiredCaptureDiameter);
                var filter = body.GetComponent<MeshFilter>(); var mesh = filter.sharedMesh;
                var turf = new List<int>(); var props = new List<int>();
                var vertices = mesh.vertices; var uv = mesh.uv; var triangles = mesh.triangles;
                for (var i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i], b = triangles[i+1], c = triangles[i+2];
                    var target = IsPitch(vertices[a], vertices[b], vertices[c], (uv[a]+uv[b]+uv[c])/3, body.transform) ? turf : props;
                    target.Add(a); target.Add(b); target.Add(c);
                }
                Require(turf.Count > 0, "No terrain triangles in " + body.StableInstanceId);
                var terrain = Extract(mesh, turf, body.name + "_Ground"); temporaryGround.Add(terrain);
                combine.Add(new CombineInstance { mesh = terrain, transform = body.transform.localToWorldMatrix });
                rows.Add($"{body.StableInstanceId},{turf.Count/3},{props.Count/3},{(props.Count == 0 ? 0 : body.ValueHalfUnits)}");
                if (props.Count == 0) { removed.Add(body); continue; }
                var remainder = Extract(mesh, props, body.name + "_Objects");
                AssetDatabase.CreateAsset(remainder, Assets + "/Meshes/" + body.StableInstanceId + ".asset");
                filter.sharedMesh = remainder;
                var definition = Object.Instantiate(body.Collectible.definition);
                definition.name = remainder.name; definition.normalizedDimensions = remainder.bounds.size;
                definition.effectiveSize = new Vector2(remainder.bounds.size.x, remainder.bounds.size.z).magnitude;
                definition.requiredCaptureDiameter = definition.effectiveSize + .12f;
                definition.placementClearanceRadius = definition.effectiveSize * .5f + .05f;
                definition.balanceRationale = "Retained object reward; permanent pitch geometry excluded.";
                AssetDatabase.CreateAsset(definition, Assets + "/Definitions/" + body.StableInstanceId + ".asset");
                body.Collectible.definition = definition;
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, body.Collectible, definition.requiredCaptureDiameter);
                body.ConfigureAuthoredWorldCullingExtent(remainder.bounds.size.magnitude);
                StadiumColliderBaker.RebuildBody(body, Assets + "/Collision");
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, body.Collectible, definition.requiredCaptureDiameter);
                entries.Add(new CaptureGeometryLibrary.Entry { source = remainder, vertices = remainder.vertices, triangles = remainder.triangles });
            }
            Require(removed.Count == 2 && removed.All(b => b.StableInstanceId.EndsWith("-07") || b.StableInstanceId.EndsWith("-11")), "Unexpected terrain-only sections.");
            library.entries = entries.ToArray(); AssetDatabase.CreateAsset(library, Assets + "/CaptureGeometry.asset");
            foreach (var body in oldParts.Where(b => !removed.Contains(b))) body.ConfigureCaptureGeometry(library);
            var combined = new Mesh { name = GroundName, indexFormat = IndexFormat.UInt32 };
            combined.CombineMeshes(combine.ToArray(), true, true); combined.RecalculateBounds();
            AssetDatabase.CreateAsset(combined, Assets + "/Pitch.asset");
            foreach (var mesh in temporaryGround) Object.DestroyImmediate(mesh);
            var ground = new GameObject(GroundName);
            ground.AddComponent<MeshFilter>().sharedMesh = combined;
            var renderer = ground.AddComponent<MeshRenderer>(); renderer.sharedMaterial = groundMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = true;
            // The existing aperture-aware world floor is the sole physical support.
            // No extra collider here: a fixed pitch collider would seal the hole.
            var bodies = bindings.collectibleBodies.Where(b => !removed.Contains(b)).ToList();
            bindings.collectibleBodies = bodies; bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            foreach (var section in recovery.Slots.Where(s => oldParts.Contains(s.body)).Select(s => s.section).Distinct())
                section.Configure(section.ClusterId, section.Story, section.SurfacePatch, bodies.Where(b => b.transform.IsChildOf(section.transform)));
            var instances = layout.Instances.Where(i => !removed.Contains(i.body)).ToArray();
            layout.Configure(layout.SourceManifestSha256, layout.SpawnAnchors.ToArray(), instances, layout.PortalAnchors.ToArray());
            var slots = recovery.Slots.Where(s => !removed.Contains(s.body)).ToArray();
            foreach (var slot in slots.Where(s => oldParts.Contains(s.body))) slot.authoredVisualBounds = slot.body.GetComponent<MeshRenderer>().bounds;
            ReplaceRecovery(recovery, bindings, slots);
            foreach (var body in removed) Object.DestroyImmediate(body.gameObject);
            EditorUtility.SetDirty(bindings); EditorUtility.SetDirty(bindings.session);
            EditorUtility.SetDirty(layout); EditorUtility.SetDirty(recovery);
            Physics.SyncTransforms(); AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save permanent pitch.");
            File.WriteAllLines(Path.Combine(Evidence, "bake.csv"), rows);
            EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            ValidateCurrent();
        }
        public static Mesh Extract(Mesh source, List<int> triangles, string name)
        {
            Require(source.subMeshCount == 1, "Stadium single atlas submesh required.");
            var used = triangles.Distinct().OrderBy(i => i).ToArray();
            var remap = new Dictionary<int, int>();
            for (var i = 0; i < used.Length; i++) remap.Add(used[i], i);
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            var vertices = source.vertices; mesh.vertices = used.Select(i => vertices[i]).ToArray();
            var normals = source.normals; if (normals.Length == source.vertexCount) mesh.normals = used.Select(i => normals[i]).ToArray();
            var tangents = source.tangents; if (tangents.Length == source.vertexCount) mesh.tangents = used.Select(i => tangents[i]).ToArray();
            var colors = source.colors; if (colors.Length == source.vertexCount) mesh.colors = used.Select(i => colors[i]).ToArray();
            for (var channel = 0; channel < 8; channel++)
            {
                var uv = new List<Vector4>(); source.GetUVs(channel, uv);
                if (uv.Count == source.vertexCount) mesh.SetUVs(channel, used.Select(i => uv[i]).ToList());
            }
            mesh.triangles = triangles.Select(i => remap[i]).ToArray(); mesh.RecalculateBounds();
            return mesh;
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
        public static void Capture(string filename)
        {
            var parts = Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsSortMode.None).Where(b => b.IsIndependentStadiumSection).ToArray();
            var bounds = parts[0].GetComponent<MeshRenderer>().bounds;
            foreach (var part in parts) bounds.Encapsulate(part.GetComponent<MeshRenderer>().bounds);
            var root = new GameObject("StadiumGroundEvidenceCamera");
            try
            {
                var camera = root.AddComponent<Camera>(); camera.CopyFrom(Object.FindFirstObjectByType<ArenaSceneBindings>().gameplayCamera);
                camera.orthographic = true; camera.orthographicSize = 29; camera.nearClipPlane = .1f; camera.farClipPlane = 400;
                camera.transform.position = bounds.center + new Vector3(-36, 52, -42); camera.transform.LookAt(bounds.center);
                camera.enabled = false; CityMapEvidenceCapture.Warm(camera);
                CityMapEvidenceCapture.Capture(camera, 1440, 900, Path.Combine(Evidence, filename));
            }
            finally { Object.DestroyImmediate(root); }
        }
        public static void ValidateCurrent()
        {
            var ground = GameObject.Find(GroundName); Require(ground != null, "Permanent pitch missing.");
            Require(ground.GetComponentInParent<RuntimeCollectibleBody>() == null && ground.GetComponentsInChildren<Rigidbody>().Length == 0 &&
                ground.GetComponentsInChildren<Collider>().Length == 0, "Pitch must not be a collectible or fixed collider lid.");
            var renderer = ground.GetComponent<MeshRenderer>();
            Require(renderer.sharedMaterial.shader.name == "PolarityBrawl/Aperture Masked Lit", "Pitch must use world aperture mask.");
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var parts = bindings.collectibleBodies.Where(b => b.IsIndependentStadiumSection).ToArray();
            Require(parts.Length == 14, "Expected fourteen real stadium objects after removing terrain-only sections.");
            foreach (var body in parts)
            {
                var mesh = body.GetComponent<MeshFilter>().sharedMesh; var v = mesh.vertices; var uv = mesh.uv; var t = mesh.triangles;
                for (var i = 0; i < t.Length; i += 3)
                    Require(!IsPitch(v[t[i]], v[t[i+1]], v[t[i+2]], (uv[t[i]]+uv[t[i+1]]+uv[t[i+2]])/3, body.transform), "Edible grass remains in " + body.StableInstanceId);
                Require(t.Distinct().Count() == v.Length, "Unused vertices would inflate capture bounds.");
                Require(body.MapCaptureGeometry.TryGetEntry(mesh, out var entry) && entry.vertices.Length == v.Length && entry.triangles.SequenceEqual(t), "Capture geometry mismatch.");
                Require(body.GetComponents<Collider>().All(c => c is MeshCollider mc && mc.convex && c.attachedRigidbody == body.Body), "Invalid object collision shapes.");
                body.ValidateOrThrow();
            }
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            Object.FindFirstObjectByType<GrandDistrictsWorldLayout>().ValidateOrThrow();
            bindings.session.GetComponent<GrandDistrictsRecovery>().ValidateOrThrow();
            Debug.Log($"STADIUM_GROUND_VALIDATION objects={parts.Length} reward={parts.Sum(b=>b.ValueHalfUnits)} groundTriangles={ground.GetComponent<MeshFilter>().sharedMesh.triangles.Length/3}");
        }
    }
}
