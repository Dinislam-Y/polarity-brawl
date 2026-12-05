using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// Supporting static evidence from saved City objects. Preview scenes, temporary
    /// copies and SRP render requests only: no runtime initialization or scene saving.
    /// Atlas framing varies per subject; only the labelled lineups prove relative scale.
    /// </summary>
    public static class CityObjectScaleEvidence
    {
        private const string TaskDirectory = "docs/tasks/city-object-balance";
        private const string CatalogPath = TaskDirectory + "/OBJECT_CATALOG.json";
        private const string SceneDirectory = "Assets/PolarityBrawl/Scenes/CityMaps";
        private const int EvidenceLayer = 31;
        private const string PersonKey = "5b47e8ac1ce6c5c479313da4094e8caf";
        private static readonly string[] MapIds = { "downtown", "harbor", "gardens" };
        private static readonly string[] SceneNames = { "CityDowntown", "CityHarbor", "CityGardens" };
        private static readonly string[] StreetKeys =
        {
            PersonKey, "f4e73d783d681e04ca355f6c8a50af8e", "de535534204e83f4e84497ac553192eb",
            "2857b989c828950448ead142ca28e4a3", "d4cfcf659200d7548b90a5580c3ab18f"
        };
        private static readonly string[] LandmarkKeys =
        {
            PersonKey, "d4cfcf659200d7548b90a5580c3ab18f",
            "66131d8838f42f545a30ce8606ce5365", "b0a35e6e1fcc9410b815c5c89b6bde64"
        };
        private static readonly string[] FixtureKeys =
        {
            PersonKey, "386b98560473b4d4295e50e39d324ff7",
            "97229e82747352a43b48688ec573f8e4", "51037e8ebcbe7934e9fd19d0bb3f9763"
        };

        [MenuItem("Polarity Brawl/City Maps/Capture Complete Object Scale Evidence")]
        public static void CaptureAll()
        {
            RequireEditMode();
            var catalog = ReadFrozenCatalog();
            var output = OutputDirectory();
            var receipt = NewReceipt("full-atlas-and-lineups");
            var rowsById = ByInstanceId(catalog);
            var included = catalog.objects.Where(IsIncluded).ToArray();
            var pictured = new HashSet<string>(StringComparer.Ordinal);
            var union = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using (var studio = new Studio())
                {
                    for (var mapIndex = 0; mapIndex < MapIds.Length; mapIndex++)
                    {
                        var map = MapIds[mapIndex];
                        var path = SceneDirectory + "/" + SceneNames[mapIndex] + ".unity";
                        using (var source = new SavedScene(path))
                        {
                            receipt.scenes.Add(source.Describe(map));
                            var bodies = SavedBodies(source.Scene);
                            var expected = included.Where(row => row.maps.Contains(map))
                                .SelectMany(row => row.instanceIds).ToArray();
                            Require(bodies.Count == expected.Length && expected.All(bodies.ContainsKey),
                                "Saved " + map + " membership differs from the frozen catalog.");
                            foreach (var pair in bodies.OrderBy(item => item.Key, StringComparer.Ordinal))
                            {
                                Require(rowsById.TryGetValue(pair.Key, out var row) && IsIncluded(row) && row.maps.Contains(map),
                                    "Unexpected or excluded saved City object: " + pair.Key);
                                var observation = Observe(pair.Value, row, map, path);
                                union.Add(pair.Key);
                                receipt.observations.Add(observation);
                                if (!pictured.Add(row.catalogKey)) continue;

                                var file = "atlas/" + row.catalogKey + ".png";
                                var clone = studio.CopyVisual(pair.Value.transform, 0f);
                                try
                                {
                                    var bounds = MoveToGround(clone, Vector3.zero);
                                    studio.SetGround(bounds, true);
                                    studio.Frame(bounds, new Vector3(1f, .68f, -1f), 1f, 1.18f);
                                    var image = studio.Capture(output, file, 640, 640);
                                    image.catalogKeys = new[] { row.catalogKey };
                                    image.instanceIds = row.instanceIds;
                                    image.subjects.Add(DescribePose(row, clone, observation.stableInstanceId));
                                    image.method = "Static saved geometry; uniform world scale preserved; individual orthographic camera fit. Atlas pixels are NOT a common scale comparison.";
                                    receipt.images.Add(image);
                                }
                                finally { Object.DestroyImmediate(clone.gameObject); }
                            }
                            WriteReceipt(output, "scale-evidence-receipt.json", receipt);
                        }
                    }
                }
                Require(union.Count == 410 && pictured.Count == included.Length && included.Length == 381,
                    "Scale atlas must cover 410 source instances and 381 included catalog entries.");
                receipt.coveredInstanceIds = union.OrderBy(id => id, StringComparer.Ordinal).ToArray();
                receipt.atlasEntryCount = pictured.Count;
                CaptureLineups(catalog, output, receipt);
                receipt.complete = true;
                WriteReceipt(output, "scale-evidence-receipt.json", receipt);
                Debug.Log("PB CITY SCALE EVIDENCE COMPLETE: 381 atlas entries, 410 source instances, three common-scale lineups. " + output);
            }
            catch (Exception error)
            {
                receipt.failure = error.ToString();
                WriteReceipt(output, "scale-evidence-receipt.json", receipt);
                throw;
            }
        }

        [MenuItem("Polarity Brawl/City Maps/Capture Common Scale Lineups")]
        public static void CaptureLineup()
        {
            RequireEditMode();
            var catalog = ReadFrozenCatalog();
            var output = OutputDirectory();
            var receipt = NewReceipt("early-gate-lineups-only");
            try
            {
                CaptureLineups(catalog, output, receipt);
                receipt.complete = true;
                WriteReceipt(output, "lineup-receipt.json", receipt);
                Debug.Log("PB CITY SCALE LINEUPS COMPLETE: saved Downtown geometry, no simulation. " + output);
            }
            catch (Exception error)
            {
                receipt.failure = error.ToString();
                WriteReceipt(output, "lineup-receipt.json", receipt);
                throw;
            }
        }

        private static void CaptureLineups(Catalog catalog, string output, Receipt receipt)
        {
            var path = SceneDirectory + "/CityDowntown.unity";
            using (var source = new SavedScene(path))
            using (var studio = new Studio())
            {
                if (!receipt.scenes.Any(item => item.path == path)) receipt.scenes.Add(source.Describe("downtown"));
                var bodies = SavedBodies(source.Scene);
                var byKey = catalog.objects.ToDictionary(row => row.catalogKey, StringComparer.Ordinal);
                for (var group = 0; group < 3; group++)
                {
                    var keys = group == 0 ? StreetKeys : group == 1 ? LandmarkKeys : FixtureKeys;
                    var groupName = group == 0 ? "street" : group == 1 ? "landmarks" : "fixtures";
                    var clones = new List<Transform>();
                    var poses = new List<SubjectPose>();
                    var x = 0f;
                    var combined = new Bounds();
                    var first = true;
                    try
                    {
                        foreach (var key in keys)
                        {
                            Require(byKey.TryGetValue(key, out var row), "Frozen lineup object missing: " + key);
                            var id = row.instanceIds.FirstOrDefault(bodies.ContainsKey);
                            Require(id != null, "Saved Downtown lacks lineup subject " + row.modelName);
                            var body = bodies[id];
                            receipt.observations.Add(Observe(body, row, "downtown", path));
                            // Cars and buses turn sideways to expose their real length.
                            // Turning changes presentation only; each copied scale stays
                            // exactly equal to the saved source world scale.
                            var yaw = row.semanticClass == "car" || row.semanticClass == "bus" ? 90f : 0f;
                            var clone = studio.CopyVisual(body.transform, yaw);
                            clones.Add(clone);
                            var bounds = RenderBounds(clone);
                            clone.position += new Vector3(x - bounds.min.x, -bounds.min.y, -bounds.center.z);
                            bounds = RenderBounds(clone);
                            x = bounds.max.x + (group == 0 ? 1.1f : 1.6f);
                            if (first) { combined = bounds; first = false; }
                            else combined.Encapsulate(bounds);
                            poses.Add(DescribePose(row, clone, id));
                        }
                        studio.SetGround(combined, false);
                        studio.Frame(combined, new Vector3(0f, .16f, -1f), 1440f / 900f, 1.14f);
                        var image = studio.Capture(output,
                            "lineup/" + groupName + "-1440x900.png", 1440, 900);
                        image.catalogKeys = keys;
                        image.instanceIds = poses.Select(item => item.stableInstanceId).ToArray();
                        image.subjects = poses;
                        image.method = "One orthographic camera for the entire lineup; all objects on the same y=0 ground; saved world scales unchanged. Subject order is left-to-right. Person anchor is identical in all lineups. Cameras differ between images; compare ratios within each image, not pixels across images.";
                        receipt.images.Add(image);
                    }
                    finally
                    {
                        foreach (var clone in clones) if (clone != null) Object.DestroyImmediate(clone.gameObject);
                    }
                }
            }
        }

        private static BodyObservation Observe(RuntimeCollectibleBody body, CatalogRow row, string map, string path)
        {
            // Do not call WorldBounds, RequiredCaptureDiameter, SpawnPosition, ValueHalfUnits,
            // InitializeIfNeeded, or any session/rig method: those may initialize runtime.
            var authoring = body.Collectible;
            Require(authoring != null && authoring.definition != null, "Missing saved definition for " + body.StableInstanceId);
            var definition = authoring.definition;
            var definitionPath = AssetDatabase.GetAssetPath(definition);
            Require(definitionPath == "Assets/PolarityBrawl/Settings/CityMaps/Definitions/PB_CITY_DEF_" + row.catalogKey + ".asset",
                "Saved object still uses a definition outside the frozen City balance catalog: " + body.StableInstanceId);
            var rigidbody = body.GetComponent<Rigidbody>();
            Require(rigidbody != null, "Missing saved Rigidbody for " + body.StableInstanceId);
            var renderer = RenderBounds(body.transform);
            var geometry = MeasureColliders(body.transform);
            var size = renderer.size;
            var metric = row.sizeMetric == "H" ? size.y : row.sizeMetric == "L" ? Mathf.Max(size.x, size.z) : Mathf.Max(size.x, size.y, size.z);
            return new BodyObservation
            {
                catalogKey = row.catalogKey, stableInstanceId = body.StableInstanceId,
                modelName = row.modelName, mapId = map, scenePath = path,
                sourcePath = row.sourcePath, representedInstanceIds = row.instanceIds,
                definitionPath = definitionPath, definitionSha256 = HashFile(UnityPath(definitionPath)),
                definitionDimensions = definition.normalizedDimensions,
                rendererBounds = new BoundsData(renderer), colliderBounds = new BoundsData(geometry.bounds),
                enabledRendererCount = EvidenceRenderers(body.transform).Length,
                enabledColliderCount = geometry.colliderCount, colliderGeometrySamples = geometry.pointCount,
                colliderTypes = geometry.types, measuredCaptureDiameter = geometry.fitDiameter,
                definitionCaptureDiameter = definition.requiredCaptureDiameter,
                captureDiameterOverride = body.RequiredCaptureDiameterOverride,
                mass = rigidbody.mass, definitionMass = definition.mass,
                valueHalfUnits = definition.value, tier = definition.tier,
                mobility = body.Mobility.ToString(), worldScale = body.transform.lossyScale,
                sourcePosition = body.transform.position, sourceRotation = body.transform.rotation,
                expectedMetric = row.sizeMetric, targetMetres = row.targetMetres,
                measuredMetricMetres = metric, metricDifferenceMetres = metric - row.targetMetres,
                atlasFile = "atlas/" + row.catalogKey + ".png"
            };
        }

        private static ColliderMeasurement MeasureColliders(Transform root)
        {
            var result = new ColliderMeasurement();
            var types = new HashSet<string>(StringComparer.Ordinal);
            var first = true;
            Action<Vector3> add = point =>
            {
                if (first) { result.bounds = new Bounds(point, Vector3.zero); first = false; }
                else result.bounds.Encapsulate(point);
                var delta = point - root.position;
                result.fitDiameter = Mathf.Max(result.fitDiameter, 2f * new Vector2(delta.x, delta.z).magnitude);
                result.pointCount++;
            };
            Action<Vector3, float> addSphere = (center, radius) =>
            {
                add(center + Vector3.right * radius); add(center - Vector3.right * radius);
                add(center + Vector3.up * radius); add(center - Vector3.up * radius);
                add(center + Vector3.forward * radius); add(center - Vector3.forward * radius);
                var delta = center - root.position;
                result.fitDiameter = Mathf.Max(result.fitDiameter, 2f * (new Vector2(delta.x, delta.z).magnitude + radius));
            };
            foreach (var collider in root.GetComponentsInChildren<Collider>(true)
                         .Where(item => item.enabled && item.gameObject.activeInHierarchy && !item.isTrigger))
            {
                result.colliderCount++;
                types.Add(collider.GetType().Name);
                if (collider is BoxCollider box)
                {
                    foreach (var corner in Corners(new Bounds(box.center, box.size))) add(box.transform.TransformPoint(corner));
                }
                else if (collider is MeshCollider mesh)
                {
                    Require(mesh.sharedMesh != null, "Missing collider mesh on " + collider.name);
                    foreach (var vertex in mesh.sharedMesh.vertices) add(mesh.transform.TransformPoint(vertex));
                }
                else if (collider is SphereCollider sphere)
                {
                    var scale = Abs(sphere.transform.lossyScale);
                    addSphere(sphere.transform.TransformPoint(sphere.center), sphere.radius * Mathf.Max(scale.x, scale.y, scale.z));
                }
                else if (collider is CapsuleCollider capsule)
                {
                    var scale = Abs(capsule.transform.lossyScale);
                    var axis = capsule.direction == 0 ? Vector3.right : capsule.direction == 1 ? Vector3.up : Vector3.forward;
                    var axialScale = capsule.direction == 0 ? scale.x : capsule.direction == 1 ? scale.y : scale.z;
                    var radialScale = capsule.direction == 0 ? Mathf.Max(scale.y, scale.z) : capsule.direction == 1 ? Mathf.Max(scale.x, scale.z) : Mathf.Max(scale.x, scale.y);
                    var radius = capsule.radius * radialScale;
                    var halfSegment = Mathf.Max(0f, capsule.height * axialScale * .5f - radius);
                    var center = capsule.transform.TransformPoint(capsule.center);
                    var direction = capsule.transform.TransformDirection(axis).normalized;
                    addSphere(center + direction * halfSegment, radius);
                    addSphere(center - direction * halfSegment, radius);
                }
                else throw new InvalidOperationException("Evidence does not silently approximate collider type " + collider.GetType().Name);
            }
            Require(!first && result.colliderCount > 0, "No enabled physical colliders on " + root.name);
            result.types = types.OrderBy(item => item, StringComparer.Ordinal).ToArray();
            return result;
        }

        private static SubjectPose DescribePose(CatalogRow row, Transform clone, string id) => new SubjectPose
        {
            catalogKey = row.catalogKey, stableInstanceId = id, modelName = row.modelName,
            position = clone.position, rotation = clone.rotation, worldScale = clone.lossyScale,
            rendererBounds = new BoundsData(RenderBounds(clone))
        };

        private static Bounds MoveToGround(Transform subject, Vector3 groundCenter)
        {
            var bounds = RenderBounds(subject);
            subject.position += groundCenter - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            return RenderBounds(subject);
        }

        private static Renderer[] EvidenceRenderers(Transform root) => root.GetComponentsInChildren<Renderer>(true)
            .Where(item => item.enabled && item.gameObject.activeInHierarchy && !(item is ParticleSystemRenderer)).ToArray();

        private static Bounds RenderBounds(Transform root)
        {
            var renderers = EvidenceRenderers(root);
            Require(renderers.Length > 0, "No enabled geometry renderer on " + root.name);
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            Require(IsFinite(bounds.size) && bounds.size.sqrMagnitude > 0f, "Invalid renderer bounds on " + root.name);
            return bounds;
        }

        private static Dictionary<string, RuntimeCollectibleBody> SavedBodies(Scene scene)
        {
            var result = new Dictionary<string, RuntimeCollectibleBody>(StringComparer.Ordinal);
            foreach (var body in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true)))
            {
                Require(!string.IsNullOrWhiteSpace(body.StableInstanceId) && !result.ContainsKey(body.StableInstanceId), "Missing or duplicate saved body identity.");
                result.Add(body.StableInstanceId, body);
            }
            return result;
        }

        private static Catalog ReadFrozenCatalog()
        {
            var freeze = File.ReadAllText(RepoPath(TaskDirectory + "/OWNER_FREEZE.md"));
            Require(freeze.Contains("Status: OWNER_FROZEN"), "Object scale evidence requires the external frozen target.");
            foreach (var file in new[] { "SPEC.md", "BALANCE_MODEL.md", "OBJECT_CATALOG.json" })
                Require(Regex.IsMatch(freeze, Regex.Escape(file) + @" SHA-256:\s*" + HashFile(RepoPath(TaskDirectory + "/" + file))), "Frozen companion hash mismatch: " + file);
            var catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(RepoPath(CatalogPath)));
            Require(catalog != null && catalog.objects != null && catalog.objects.Length == 450, "The complete frozen 450-entry catalog is required.");
            Require(catalog.objects.Select(row => row.catalogKey).Distinct(StringComparer.Ordinal).Count() == 450, "Duplicate frozen catalog key.");
            ByInstanceId(catalog);
            return catalog;
        }

        private static Dictionary<string, CatalogRow> ByInstanceId(Catalog catalog)
        {
            var result = new Dictionary<string, CatalogRow>(StringComparer.Ordinal);
            foreach (var row in catalog.objects)
            {
                Require(row.instanceIds != null && row.maps != null, "Catalog row lacks explicit instance or map membership.");
                foreach (var id in row.instanceIds)
                {
                    Require(!result.ContainsKey(id), "Duplicate catalog instance " + id);
                    result.Add(id, row);
                }
            }
            Require(result.Count == 479, "Catalog must account for all 479 original source instances.");
            return result;
        }

        private static bool IsIncluded(CatalogRow row) => row.rosterDisposition == "keep-and-normalize";
        private static bool IsFinite(Vector3 value) => !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
        private static Vector3 Abs(Vector3 value) => new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        private static void RequireEditMode() => Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Object-scale evidence is Edit Mode only.");
        private static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "../..", relative));
        private static string UnityPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));
        private static string OutputDirectory()
        {
            var output = Environment.GetEnvironmentVariable("PB_CITY_BALANCE_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(output)) output = RepoPath("artifacts/city-object-balance/editor");
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(output);
            return output;
        }
        private static string HashFile(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        private static Receipt NewReceipt(string scope) => new Receipt
        {
            scope = scope, unityVersion = Application.unityVersion, createdUtc = DateTime.UtcNow.ToString("O"),
            candidate = Environment.GetEnvironmentVariable("PB_CITY_CANDIDATE") ?? "not-provided",
            catalogSha256 = HashFile(RepoPath(CatalogPath)),
            specSha256 = HashFile(RepoPath(TaskDirectory + "/SPEC.md")),
            limitations = "Editor-only static saved poses. No Play Mode, physics, ingestion, scoring, movement, timing, browser or Player evidence. Atlas cameras auto-fit; only each lineup shares one scale. Collider fit uses box corners, mesh vertices and analytic sphere/capsule extents; it does not call runtime initialization."
        };
        private static void WriteReceipt(string output, string name, Receipt receipt) => File.WriteAllText(Path.Combine(output, name), JsonUtility.ToJson(receipt, true));
        private static IEnumerable<Vector3> Corners(Bounds bounds)
        {
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
                yield return bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
        }

        private sealed class SavedScene : IDisposable
        {
            public readonly Scene Scene;
            private readonly string path;
            private readonly string hash;
            public SavedScene(string path)
            {
                this.path = path;
                Require(File.Exists(UnityPath(path)), "Saved City scene missing: " + path);
                hash = HashFile(UnityPath(path));
                Scene = EditorSceneManager.OpenPreviewScene(path);
                if (!Scene.IsValid() || !Scene.isLoaded)
                {
                    if (Scene.IsValid()) EditorSceneManager.ClosePreviewScene(Scene);
                    throw new InvalidOperationException("Could not open saved preview scene " + path);
                }
            }
            public SceneEvidence Describe(string map) => new SceneEvidence { mapId = map, path = path, sha256 = hash };
            public void Dispose()
            {
                if (Scene.IsValid()) EditorSceneManager.ClosePreviewScene(Scene);
                Require(HashFile(UnityPath(path)) == hash, "Evidence changed a saved source scene: " + path);
            }
        }

        private sealed class Studio : IDisposable
        {
            private readonly Scene scene;
            private readonly Transform holding;
            private readonly Camera camera;
            private readonly GameObject ground;
            private readonly Material groundMaterial;
            private bool warmed;
            public Studio()
            {
                scene = EditorSceneManager.NewPreviewScene();
                try
                {
                holding = NewObject("ScaleEvidence_HoldingInactive").transform;
                holding.gameObject.SetActive(false);
                camera = NewObject("ScaleEvidence_Camera").AddComponent<Camera>();
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.24f, .29f, .33f, 1f);
                camera.cullingMask = 1 << EvidenceLayer;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.useOcclusionCulling = false;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 500f;
                Light("ScaleEvidence_Key", new Vector3(43f, -32f, 0f), 1.1f, new Color(1f, .97f, .92f));
                Light("ScaleEvidence_Fill", new Vector3(28f, 145f, 0f), .38f, new Color(.88f, .94f, 1f));
                ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                SceneManager.MoveGameObjectToScene(ground, scene);
                ground.name = "ScaleEvidence_Ground";
                ground.layer = EvidenceLayer;
                Object.DestroyImmediate(ground.GetComponent<Collider>());
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                Require(shader != null, "URP Lit shader is required for the temporary evidence ground.");
                groundMaterial = new Material(shader) { name = "ScaleEvidence_Ground_NotSaved", hideFlags = HideFlags.HideAndDontSave };
                groundMaterial.SetColor("_BaseColor", new Color(.54f, .59f, .61f, 1f));
                groundMaterial.SetFloat("_Smoothness", .03f);
                ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;
                }
                catch { Dispose(); throw; }
            }

            public Transform CopyVisual(Transform source, float yaw)
            {
                // The inactive parent suppresses activation callbacks while behaviours
                // are disabled. Source objects and their shared assets are never edited.
                var clone = Object.Instantiate(source.gameObject, holding, false);
                clone.name = source.name + "_StaticScaleEvidence";
                foreach (var behaviour in clone.GetComponentsInChildren<Behaviour>(true)) behaviour.enabled = false;
                foreach (var collider in clone.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                foreach (var body in clone.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
                foreach (var particle in clone.GetComponentsInChildren<ParticleSystemRenderer>(true)) particle.enabled = false;
                foreach (var transform in clone.GetComponentsInChildren<Transform>(true)) transform.gameObject.layer = EvidenceLayer;
                foreach (var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    skin.forceMatrixRecalculationPerRender = true;
                    skin.updateWhenOffscreen = true;
                }
                var worldScale = source.lossyScale;
                Require(IsFinite(worldScale) && worldScale.x > 0f && worldScale.y > 0f && worldScale.z > 0f, "Invalid saved world scale on " + source.name);
                clone.transform.SetParent(null, false);
                SceneManager.MoveGameObjectToScene(clone, scene);
                clone.transform.localScale = worldScale;
                // Preserve authored tilt while replacing only the street heading.
                var rotation = Quaternion.AngleAxis(yaw - source.eulerAngles.y, Vector3.up) * source.rotation;
                clone.transform.SetPositionAndRotation(Vector3.zero, rotation);
                Require((clone.transform.lossyScale - worldScale).sqrMagnitude < .00000001f, "Evidence copy changed the saved subject scale.");
                return clone.transform;
            }

            public void SetGround(Bounds bounds, bool atlas)
            {
                var width = Mathf.Max(atlas ? 3f : 8f, bounds.size.x + (atlas ? 5f : 8f));
                var depth = Mathf.Max(atlas ? 3f : 10f, bounds.size.z + (atlas ? 5f : 10f));
                ground.transform.position = new Vector3(bounds.center.x, -.025f, bounds.center.z);
                ground.transform.localScale = new Vector3(width, .05f, depth);
            }

            public void Frame(Bounds bounds, Vector3 direction, float aspect, float padding)
            {
                camera.aspect = aspect;
                camera.transform.position = bounds.center + direction.normalized * 100f;
                camera.transform.LookAt(bounds.center);
                var projected = Corners(bounds).Select(point => camera.transform.InverseTransformPoint(point)).ToArray();
                var width = projected.Max(point => point.x) - projected.Min(point => point.x);
                var height = projected.Max(point => point.y) - projected.Min(point => point.y);
                camera.orthographicSize = Mathf.Max(.12f, Mathf.Max(height * .5f, width * .5f / aspect) * padding);
            }

            public ImageEvidence Capture(string output, string relative, int width, int height)
            {
                // A tiny warm request handles first-use URP/Metal shader state. Both
                // global batching mode and all RenderTextures are restored immediately.
                if (!warmed)
                {
                    var batching = GraphicsSettings.useScriptableRenderPipelineBatching;
                    try
                    {
                        GraphicsSettings.useScriptableRenderPipelineBatching = false;
                        Object.DestroyImmediate(Render(128, 128));
                        GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                        Object.DestroyImmediate(Render(128, 128));
                    }
                    finally { GraphicsSettings.useScriptableRenderPipelineBatching = batching; }
                    warmed = true;
                }
                var path = Path.Combine(output, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var texture = Render(width, height);
                try { File.WriteAllBytes(path, texture.EncodeToPNG()); }
                finally { Object.DestroyImmediate(texture); }
                return new ImageEvidence
                {
                    file = relative, sha256 = HashFile(path), width = width, height = height,
                    orthographicSize = camera.orthographicSize, cameraPosition = camera.transform.position,
                    cameraRotation = camera.transform.rotation, background = camera.backgroundColor,
                    savedObjectScalesPreserved = true
                };
            }

            private Texture2D Render(int width, int height)
            {
                var previousActive = RenderTexture.active;
                var previousTarget = camera.targetTexture;
                var previousAspect = camera.aspect;
                var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                try
                {
                    rt.Create();
                    camera.aspect = (float)width / height;
                    camera.targetTexture = rt;
                    RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = rt });
                    RenderTexture.active = rt;
                    texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                    texture.Apply(false, false);
                    return texture;
                }
                catch { Object.DestroyImmediate(texture); throw; }
                finally
                {
                    camera.targetTexture = previousTarget;
                    camera.aspect = previousAspect;
                    RenderTexture.active = previousActive;
                    rt.Release();
                    Object.DestroyImmediate(rt);
                }
            }

            private GameObject NewObject(string name)
            {
                var result = new GameObject(name);
                SceneManager.MoveGameObjectToScene(result, scene);
                result.layer = EvidenceLayer;
                return result;
            }
            private void Light(string name, Vector3 rotation, float intensity, Color color)
            {
                var light = NewObject(name).AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = intensity;
                light.color = color;
                light.shadows = LightShadows.Soft;
                light.cullingMask = 1 << EvidenceLayer;
                light.transform.rotation = Quaternion.Euler(rotation);
            }
            public void Dispose()
            {
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                if (groundMaterial != null) Object.DestroyImmediate(groundMaterial);
            }
        }

        [Serializable] private sealed class Catalog { public CatalogRow[] objects; }
        [Serializable] private sealed class CatalogRow
        {
            public string catalogKey, sourcePath, modelName, semanticClass, rosterDisposition, sizeMetric;
            public string[] instanceIds, maps;
            public float targetMetres;
        }
        private sealed class ColliderMeasurement
        {
            public Bounds bounds;
            public float fitDiameter;
            public int pointCount, colliderCount;
            public string[] types;
        }
        [Serializable] private sealed class BoundsData
        {
            public Vector3 center, size;
            public BoundsData(Bounds bounds) { center = bounds.center; size = bounds.size; }
        }
        [Serializable] private sealed class Receipt
        {
            public string schema = "pb-city-scale-editor-evidence-v1";
            public string scope, unityVersion, createdUtc, candidate, catalogSha256, specSha256, limitations, failure;
            public bool complete;
            public int atlasEntryCount;
            public string[] coveredInstanceIds;
            public List<SceneEvidence> scenes = new List<SceneEvidence>();
            public List<BodyObservation> observations = new List<BodyObservation>();
            public List<ImageEvidence> images = new List<ImageEvidence>();
        }
        [Serializable] private sealed class SceneEvidence { public string mapId, path, sha256; }
        [Serializable] private sealed class BodyObservation
        {
            public string catalogKey, stableInstanceId, modelName, mapId, scenePath, sourcePath, definitionPath, definitionSha256, expectedMetric, mobility, atlasFile;
            public string[] representedInstanceIds, colliderTypes;
            public BoundsData rendererBounds, colliderBounds;
            public Vector3 definitionDimensions, worldScale, sourcePosition;
            public Quaternion sourceRotation;
            public int enabledRendererCount, enabledColliderCount, colliderGeometrySamples, valueHalfUnits, tier;
            public float mass, definitionMass, measuredCaptureDiameter, definitionCaptureDiameter, captureDiameterOverride, targetMetres, measuredMetricMetres, metricDifferenceMetres;
        }
        [Serializable] private sealed class SubjectPose
        {
            public string catalogKey, stableInstanceId, modelName;
            public Vector3 position, worldScale;
            public Quaternion rotation;
            public BoundsData rendererBounds;
        }
        [Serializable] private sealed class ImageEvidence
        {
            public string file, sha256, method;
            public string[] catalogKeys, instanceIds;
            public int width, height;
            public float orthographicSize;
            public Vector3 cameraPosition;
            public Quaternion cameraRotation;
            public Color background;
            public bool savedObjectScalesPreserved;
            public List<SubjectPose> subjects = new List<SubjectPose>();
        }
    }
}
