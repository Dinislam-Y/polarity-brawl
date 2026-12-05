using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Unity.Collections;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Authors only the isolated fourth-map pilot and its own derived assets.</summary>
    public static class GrandDistrictsPilotBaker
    {
        private const string AssetRoot = "Assets/PolarityBrawl/Art/Project/GrandDistricts";
        private const string Palmov = "Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/";
        private const float GroundY = .12f;
        private static readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();

        [MenuItem("Polarity Brawl/Fourth Map/Bake isolated pilot")]
        public static void Bake()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before authoring the pilot.");
            var active = SceneManager.GetActiveScene();
            if (active.isDirty) throw new InvalidOperationException("Save the current scene before creating the pilot.");
            Materials.Clear();
            Directory.CreateDirectory(AssetRoot + "/Definitions");
            Directory.CreateDirectory(AssetRoot + "/Materials");
            AssetDatabase.Refresh();
            var source = EditorSceneManager.OpenScene(CityMapSceneCatalog.DowntownScenePath, OpenSceneMode.Single);
            if (!EditorSceneManager.SaveScene(source, CityMapSceneCatalog.GrandDistrictsScenePath, true))
                throw new InvalidOperationException("Could not copy the saved source scene.");
            var scene = EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath, OpenSceneMode.Single);
            var bindings = InScene<ArenaSceneBindings>(scene).Single();
            var fixturePrefab = PrefabUtility.GetOutermostPrefabInstanceRoot(bindings.arenaSupport.gameObject);
            if (fixturePrefab != null)
                PrefabUtility.UnpackPrefabInstance(fixturePrefab, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            var oldBodies = bindings.collectibleBodies.ToArray();
            var oldTraffic = InScene<LivingTrafficCoordinator>(scene).Single();
            var truck = InScene<CargoTruck>(scene).Single(x => x.Carrier.StableInstanceId == "dapa-city-107-fc2b2b65");
            var car = oldTraffic.Agents.Single(x => x.name == "DAPA_AWBM_002_classic-car-9");
            var person = oldTraffic.Agents.Single(x => x.StableInstanceId == "dapa-floreswa-003-5b47e8ac");
            var crate = oldBodies.Single(x => x.name == "DX_market-crate-123" && x.CargoCarrier == null);
            var root = new GameObject("GrandDistricts_Pilot_120m");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<CityMapIdentity>().Configure("grand-districts");
            var bodiesRoot = Child(root.transform, "IndependentObjects");
            var saved = new List<RuntimeCollectibleBody> { car.CollectibleBody, person.CollectibleBody, truck.Carrier.CollectibleBody, crate };
            saved.AddRange(truck.Cargo);
            foreach (var body in saved) body.transform.SetParent(bodiesRoot, true);
            foreach (var body in oldBodies)
                if (!saved.Contains(body)) Object.DestroyImmediate(body.gameObject);

            // Preserve the physical support and the saved gameplay/UI bindings.
            // Every deleted object below belongs to the newly copied scene.
            bindings.arenaSupport.SetParent(root.transform, true);
            bindings.curb.SetParent(root.transform, true);
            bindings.lagoonApron.SetParent(root.transform, true);
            foreach (var renderer in bindings.arenaSupport.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            bindings.curb.gameObject.SetActive(false);
            bindings.lagoonApron.gameObject.SetActive(false);
            var world = bindings.transform.Find("World_Editable");
            if (world != null) Object.DestroyImmediate(world.gameObject);
            foreach (var other in scene.GetRootGameObjects())
                if (other != root && other != bindings.gameObject && other.name != "PB_GHOST_RuntimeActors") Object.DestroyImmediate(other);
            foreach (var oldSection in InScene<ArenaMicroScene>(scene)) Object.DestroyImmediate(oldSection);
            bindings.arenaSupport.localScale = Vector3.one;
            bindings.arenaSupport.position = new Vector3(0, GroundY, 0);
            var support = (BoxCollider)bindings.supportCollider;
            support.center = new Vector3(0, -20, 0);
            support.size = new Vector3(120, 40, 120);

            // Move the saved, animated traffic rigs with their measured cargo.
            var oldTruckPose = truck.transform.localToWorldMatrix;
            var cargoLocal = truck.Cargo.Select(x => oldTruckPose.inverse.MultiplyPoint3x4(x.transform.position)).ToArray();
            var cargoRotations = truck.Cargo.Select(x => Quaternion.Inverse(truck.transform.rotation) * x.transform.rotation).ToArray();
            Position(truck.Carrier.CollectibleBody, new Vector3(5.5f, GroundY, -31), 0);
            for (var i = 0; i < truck.Cargo.Count; i++)
            {
                truck.Cargo[i].transform.SetPositionAndRotation(truck.transform.TransformPoint(cargoLocal[i]), truck.transform.rotation * cargoRotations[i]);
                truck.Cargo[i].Body.position = truck.Cargo[i].transform.position;
                truck.Cargo[i].Body.rotation = truck.Cargo[i].transform.rotation;
            }
            Position(car.CollectibleBody, new Vector3(-5.5f, GroundY, 15), 180);
            Position(person.CollectibleBody, new Vector3(12.5f, GroundY, -18), 0);
            Position(crate, new Vector3(-23, GroundY, -19), 0);
            for (var i = 0; i < saved.Count; i++) Rebind(saved[i], "gd-pilot-saved-" + i.ToString("00"));

            var physicsMaterial = support.sharedMaterial;
            saved.Add(CreateBody(scene, bodiesRoot, "house", "Assets/SimplePoly City - Low Poly Assets/Prefab/Buildings/Building_House_01_color01.prefab", new Vector2(-35, 10), 0, 65, physicsMaterial));
            saved.Add(CreateBody(scene, bodiesRoot, "tower", Palmov + "Houses/Buildings/building 2.prefab", new Vector2(35, -25), 0, 100, physicsMaterial));
            saved.Add(CreateBody(scene, bodiesRoot, "tree", Palmov + "Trees/Fir trees/fir tree medium.prefab", new Vector2(-30, -34), 0, 12, physicsMaterial));
            saved.Add(CreateBody(scene, bodiesRoot, "lamp", Palmov + "Environment/lamppost.prefab", new Vector2(-16, -18), 0, 6, physicsMaterial));
            saved.Add(CreateBody(scene, bodiesRoot, "bench", Palmov + "Environment/Benchs/bench.prefab", new Vector2(-22, -27), 90, 8, physicsMaterial));
            saved.Add(CreateBody(scene, bodiesRoot, "boat", Palmov + "Vehicles/boat.prefab", new Vector2(34, 28), 90, 18, physicsMaterial));
            for (var i = 0; i < 7; i++)
            {
                const string fence = "Assets/PolarityBrawl/Art/ThirdParty/VNB/Original/Prefabs/Park/Fence.prefab";
                saved.Add(CreateBody(scene, bodiesRoot, "crossing-west-" + i, fence, new Vector2(-14.2f, 22 + i * 2), 90, 5, physicsMaterial));
                saved.Add(CreateBody(scene, bodiesRoot, "crossing-east-" + i, fence, new Vector2(14.2f, 22 + i * 2), 90, 5, physicsMaterial));
            }

            var sectionRoot = Child(root.transform, "PilotSection");
            var surfaces = Child(sectionRoot, "SurfacePatch_VisualOnly");
            BuildSurfaces(surfaces);
            var section = sectionRoot.gameObject.AddComponent<ArenaMicroScene>();
            section.Configure("gd-pilot", "Full-scale city targets, dry crossing, loaded vehicle and water", surfaces, saved);
            section.ConfigureReplenishment(false);
            bindings.collectibleBodies = saved;
            bindings.scenicClusters = new List<Transform> { sectionRoot };
            bindings.ferrisWheel = null;
            bindings.session.ConfigureGrandDistrictsGameplay(saved);
            var sessionSerialized = new SerializedObject(bindings.session);
            SetPolygon(sessionSerialized.FindProperty("boundaryVertices"), Rectangle(-60, -60, 60, 60));
            sessionSerialized.FindProperty("spawnXZ").vector2Value = new Vector2(-22, -22);
            sessionSerialized.ApplyModifiedPropertiesWithoutUndo();
            bindings.aperture.position = new Vector3(-22, bindings.aperture.position.y, -22);
            bindings.gameplayCamera.farClipPlane = 1200f;
            bindings.gameplayCamera.backgroundColor = new Color(.10f, .18f, .27f);
            bindings.gameplayCamera.GetComponent<CityMapCameraProfile>().Configure(bindings.session);
            bindings.followCamera.Snap();

            var traffic = root.AddComponent<LivingTrafficCoordinator>();
            var agents = new[] { car, truck.Carrier, person };
            for (var i = 0; i < agents.Length; i++)
            {
                var agent = agents[i];
                agent.Configure(i, agent.Role, agent.CollectibleBody, agent.Body, agent.transform.Find("VisualPivot"));
                agent.ConfigureAuthoredBalance();
                var zone = agent.gameObject.AddComponent<GrandDistrictsTrafficZone>();
                zone.Configure(agent.Role == LivingTrafficRole.Person
                    ? Rectangle(11.1f, -55, 13.9f, 55) : Rectangle(-10.8f, -55, 10.8f, 55));
                if (agent.Role == LivingTrafficRole.Person)
                    zone.ConfigurePedestrianRoute(new[] { new Vector2(12.5f, 45), new Vector2(12.5f, -45) });
            }
            traffic.Configure(agents, ~0);
            traffic.ConfigureGrandDistrictsRoster(2, 1);
            var geometry = BakeCaptureGeometry(saved);
            foreach (var body in saved) body.ConfigureCaptureGeometry(geometry);
            var recovery = bindings.session.gameObject.AddComponent<GrandDistrictsRecovery>();
            Physics.SyncTransforms();
            recovery.Configure(bindings.session, saved.Select(body => new GrandDistrictsRecovery.Slot
            {
                body = body, section = section, authoredVisualBounds = RenderedBounds(body.gameObject),
                requiredSupports = new[] { bindings.supportCollider }
            }).ToArray(), new[] { bindings.gameplayCamera });
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.46f, .51f, .57f);
            bindings.sun.intensity = 1.05f;
            Canvas.ForceUpdateCanvases();
            bindings.ValidateOrThrow();
            root.GetComponent<CityMapIdentity>().ValidateOrThrow();
            traffic.ValidateOrThrow();
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene) || scene.isDirty) throw new InvalidOperationException("Pilot scene was not saved.");
            var receipt = "id\tname\tx\ty\tz\twidth\theight\tdepth\tvalueHalfUnits\n" + string.Join("\n", saved.Select(body =>
            {
                var b = RenderedBounds(body.gameObject);
                var p = body.transform.position;
                return string.Join("\t", new[] {body.StableInstanceId, body.name, F(p.x), F(p.y), F(p.z), F(b.size.x), F(b.size.y), F(b.size.z), body.Collectible.definition.value.ToString()});
            }));
            var output = Path.GetFullPath("../artifacts/fourth-map/pilot");
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "saved-body-roster.tsv"), receipt + "\n");
            Debug.Log("Fourth-map pilot saved: " + saved.Count + " independent physical identities; three traffic agents.");
        }

        private static CaptureGeometryLibrary BakeCaptureGeometry(IEnumerable<RuntimeCollectibleBody> bodies)
        {
            var meshes = bodies.SelectMany(body => body.GetComponentsInChildren<MeshFilter>(true).Select(x => x.sharedMesh)
                .Concat(body.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(x => x.sharedMesh)))
                .Where(x => x != null).Distinct().OrderBy(AssetDatabase.GetAssetPath).ThenBy(x => x.name);
            var entries = new List<CaptureGeometryLibrary.Entry>();
            foreach (var mesh in meshes)
            {
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var data = snapshot[0];
                using var vertices = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
                data.GetVertices(vertices);
                var triangles = new List<int>();
                for (var sub = 0; sub < data.subMeshCount; sub++)
                {
                    var descriptor = data.GetSubMesh(sub);
                    if (descriptor.topology != MeshTopology.Triangles) throw new InvalidOperationException("Unsupported capture topology: " + mesh.name);
                    using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                    data.GetIndices(indices, sub, true);
                    triangles.AddRange(indices.ToArray());
                }
                entries.Add(new CaptureGeometryLibrary.Entry {source=mesh, vertices=vertices.ToArray(), triangles=triangles.ToArray()});
            }
            var path = AssetRoot + "/CaptureGeometry.asset";
            var library = AssetDatabase.LoadAssetAtPath<CaptureGeometryLibrary>(path);
            if (library == null) { library=ScriptableObject.CreateInstance<CaptureGeometryLibrary>(); AssetDatabase.CreateAsset(library,path); }
            library.entries = entries.ToArray();
            EditorUtility.SetDirty(library);
            return library;
        }

        private static void Rebind(RuntimeCollectibleBody body, string id)
        {
            var definition = Object.Instantiate(body.Collectible.definition);
            definition.name = id;
            definition.stableId = id + "-definition";
            definition = SaveDefinition(definition, id);
            body.Collectible.definition = definition;
            body.Configure(id, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (marker != null) Object.DestroyImmediate(marker);
        }

        private static RuntimeCollectibleBody CreateBody(Scene scene, Transform parent, string id, string path, Vector2 position, float yaw, int reward, PhysicsMaterial physics)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new InvalidOperationException("Missing measured source " + path);
            var wrapper = Child(parent, "Pilot_" + id);
            var pivot = Child(wrapper, "VisualPivot");
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            visual.transform.SetParent(pivot, false);
            visual.transform.localPosition = Vector3.zero;
            foreach (var behaviour in visual.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var rigidbody in visual.GetComponentsInChildren<Rigidbody>(true)) { rigidbody.isKinematic = true; rigidbody.detectCollisions = false; }
            foreach (var t in visual.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>(true)) renderer.sharedMaterials = renderer.sharedMaterials.Select(AdaptMaterial).ToArray();
            var sourceBounds = RenderedBounds(visual);
            pivot.localPosition = new Vector3(-sourceBounds.center.x, -sourceBounds.min.y, -sourceBounds.center.z);
            var dimensions = sourceBounds.size;
            var box = wrapper.gameObject.AddComponent<BoxCollider>();
            box.size = dimensions;
            box.center = new Vector3(0, dimensions.y * .5f, 0);
            box.sharedMaterial = physics;
            var rb = wrapper.gameObject.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(dimensions.x * dimensions.y * dimensions.z * .12f, 1, 160);
            rb.linearDamping = .18f;
            rb.angularDamping = .48f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.stableId = "gd-pilot-" + id + "-definition";
            definition.tier = 1;
            definition.collectibleClass = dimensions.y > 8 ? CollectibleClass.Huge : CollectibleClass.Structural;
            definition.normalizedDimensions = dimensions;
            definition.mass = rb.mass;
            definition.value = reward;
            definition.semanticRole = id;
            definition.semanticClass = id;
            definition.effectiveSize = new Vector2(dimensions.x, dimensions.z).magnitude;
            definition.requiredCaptureDiameter = definition.effectiveSize + .12f;
            definition.placementClearanceRadius = definition.effectiveSize * .5f + .05f;
            definition.balanceRationale = "Fourth-map pilot, measured source scale 1:1, one full object per physical/reward identity: " + path;
            definition = SaveDefinition(definition, "gd-pilot-" + id);
            var authoring = wrapper.gameObject.AddComponent<CollectibleAuthoring>();
            authoring.definition = definition;
            var body = wrapper.gameObject.AddComponent<RuntimeCollectibleBody>();
            wrapper.SetPositionAndRotation(new Vector3(position.x, GroundY, position.y), Quaternion.Euler(0, yaw, 0));
            rb.position = wrapper.position;
            rb.rotation = wrapper.rotation;
            body.Configure("gd-pilot-" + id, CapturePolicy.PhysicalAperture, rb, authoring);
            body.ConfigureAuthoredWorldCullingExtent(dimensions.magnitude);
            PrefabUtility.RecordPrefabInstancePropertyModifications(visual.transform);
            return body;
        }

        private static void BuildSurfaces(Transform root)
        {
            var grass = SurfaceMaterial("Grass", new Color32(111, 155, 66, 255));
            var road = SurfaceMaterial("Road", new Color32(72, 86, 97, 255));
            var walk = SurfaceMaterial("Sidewalk", new Color32(189, 195, 170, 255));
            var water = SurfaceMaterial("Water", new Color32(34, 175, 213, 255));
            var paint = SurfaceMaterial("Paint", new Color32(231, 228, 196, 255));
            Surface(root, "Ground", Vector2.zero, new Vector2(120, 120), GroundY + .001f, grass);
            Surface(root, "ShallowWater", new Vector2(0, 28), new Vector2(120, 14), GroundY + .007f, water);
            Surface(root, "ArterialSidewalksAndDryCrossing", Vector2.zero, new Vector2(28, 120), GroundY + .012f, walk);
            Surface(root, "ArterialFourLanes", Vector2.zero, new Vector2(22, 120), GroundY + .014f, road);
            Surface(root, "LocalSidewalks", Vector2.zero, new Vector2(120, 17), GroundY + .016f, walk);
            Surface(root, "LocalTwoLanes", Vector2.zero, new Vector2(120, 11), GroundY + .018f, road);
            for (var z = -55f; z < 60; z += 6)
                if (Mathf.Abs(z) > 7)
                    foreach (var x in new[] {-5.5f, 0f, 5.5f}) Surface(root, "ArterialLanePaint", new Vector2(x, z), new Vector2(.12f, 3), GroundY + .022f, paint);
            for (var x = -55f; x < 60; x += 6)
                if (Mathf.Abs(x) > 14) Surface(root, "LocalLanePaint", new Vector2(x, 0), new Vector2(3, .12f), GroundY + .023f, paint);
        }

        private static void Surface(Transform root, string name, Vector2 position, Vector2 size, float y, Material material)
        {
            var plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            plane.name = name;
            Object.DestroyImmediate(plane.GetComponent<Collider>());
            plane.transform.SetParent(root, false);
            plane.transform.SetPositionAndRotation(new Vector3(position.x, y, position.y), Quaternion.Euler(90, 0, 0));
            plane.transform.localScale = new Vector3(size.x, size.y, 1);
            plane.GetComponent<Renderer>().sharedMaterial = material;
            plane.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }

        private static Material SurfaceMaterial(string name, Color color)
        {
            var path = AssetRoot + "/Materials/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) { material = new Material(Shader.Find("PolarityBrawl/Aperture Masked Lit")); AssetDatabase.CreateAsset(material, path); }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material AdaptMaterial(Material source)
        {
            if (source == null) throw new InvalidOperationException("Imported model has a missing material.");
            if (source.shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal)) return source;
            if (Materials.TryGetValue(source, out var cached)) return cached;
            var path = AssetRoot + "/Materials/Source_" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)) + ".mat";
            var adapted = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (adapted == null) { adapted = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(adapted, path); }
            adapted.SetColor("_BaseColor", source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white);
            if (source.HasProperty("_MainTex")) adapted.SetTexture("_BaseMap", source.GetTexture("_MainTex"));
            adapted.SetFloat("_Smoothness", 0);
            EditorUtility.SetDirty(adapted);
            Materials[source] = adapted;
            return adapted;
        }

        private static CollectibleDefinitionAsset SaveDefinition(CollectibleDefinitionAsset definition, string id)
        {
            var path = AssetRoot + "/Definitions/" + id + ".asset";
            var old = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
            if (old == null) AssetDatabase.CreateAsset(definition, path);
            else { EditorUtility.CopySerialized(definition, old); Object.DestroyImmediate(definition); return old; }
            return definition;
        }
        private static void Position(RuntimeCollectibleBody body, Vector3 position, float yaw)
        {
            body.transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
            body.Body.position = position;
            body.Body.rotation = body.transform.rotation;
        }
        private static Bounds RenderedBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
            if (renderers.Length == 0) throw new InvalidOperationException("No visible geometry: " + root.name);
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }
        private static Transform Child(Transform parent, string name) { var t = new GameObject(name).transform; t.SetParent(parent, false); return t; }
        private static T[] InScene<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();
        private static Vector2[] Rectangle(float x0, float z0, float x1, float z1) => new[] { new Vector2(x0,z0), new Vector2(x1,z0), new Vector2(x1,z1), new Vector2(x0,z1) };
        private static void SetPolygon(SerializedProperty field, Vector2[] points) { field.arraySize = points.Length; for(var i=0;i<points.Length;i++) field.GetArrayElementAtIndex(i).vector2Value=points[i]; }
        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
