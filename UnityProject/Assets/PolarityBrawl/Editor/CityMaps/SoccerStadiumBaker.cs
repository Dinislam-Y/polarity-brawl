using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Explicit, saved Downtown authoring from the licensed soccer ensemble.</summary>
    public static class SoccerStadiumBaker
    {
        public const string ScenePath = DowntownExpansionBaker.ScenePath;
        public const string TaskRoot = "Assets/PolarityBrawl/Art/Project/SoccerStadium";
        public const string ReceiptPath = TaskRoot + "/StadiumReceipt.json";
        private const string Baseline = "0ce0fcf1983bd00c915da463ee8cf50d6144e8b0";
        private const string Donor = "Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/Location with environment/soccer field with environment.prefab";
        private static readonly Vector3 Center = new Vector3(-49f, 0f, -49f);
        private static readonly int[] Rewards = { 2, 4, 6, 10, 16, 24, 34, 46, 64, 88, 118, 160 };
        private static readonly Dictionary<string, CollectibleDefinitionAsset> Definitions = new Dictionary<string, CollectibleDefinitionAsset>();

        [Serializable] public sealed class Receipt
        {
            public string baseline, sceneSha256, createdUtc;
            public string scope = "Saved Downtown stadium; relative game mass, not kilograms.";
            public int originalCount, finalCount, addedPeople, vehicleCount, personCount;
            public string[] removedIds;
            public Row[] added, moved;
        }
        [Serializable] public sealed class Row
        {
            public string id, name, source, definition;
            public Vector3 position, rotation, scale, dimensions;
            public float mass, footprint;
            public int tier, rewardHalfUnits;
            public bool anchored, living;
        }

        [MenuItem("Polarity Brawl/City Maps/Bake Soccer Stadium")]
        public static void Bake()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Bake requires Edit Mode.");
            Require(Git("branch --show-current").Trim() == "codex/city-soccer-stadium", "Use the stadium task branch.");
            var protectedPaths = new[] { CityMapCollectionBaker.SceneFolder + "/CityHarbor.unity", CityMapCollectionBaker.SceneFolder + "/CityGardens.unity", "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity" };
            var hashes = protectedPaths.ToDictionary(p => p, CityMapCollectionBaker.HashFile);
            // This explicit task recipe is repeatable from its immutable baseline, never from another task's scene.
            File.WriteAllText(ScenePath, Git("show " + Baseline + ":UnityProject/" + ScenePath));
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
            var old = bindings.collectibleBodies.ToArray();
            var groups = bindings.scenicClusters.Select(t => t.GetComponent<ArenaMicroScene>()).ToArray();
            var memberships = groups.ToDictionary(g => g, g => g.Bodies.ToList());
            var candidates = old.Where(b => { var box = CityObjectBalanceAuthoring.RenderBounds(b); return box.min.x < -25f && box.min.z < -25f; }).ToArray();
            var removed = candidates.Where(b => b.GetComponent<LivingTrafficAgent>() == null).ToArray();
            var moved = candidates.Except(removed).ToArray();
            var removedIds = removed.Select(b => b.StableInstanceId).OrderBy(x => x).ToArray();
            foreach (var body in removed)
            {
                foreach (var list in memberships.Values) list.Remove(body);
                Object.DestroyImmediate(body.gameObject);
            }
            var retained = old.Where(b => b != null).ToList();
            CityMapCollectionBaker.EnsureFolder(TaskRoot + "/Meshes");
            CityMapCollectionBaker.EnsureFolder(TaskRoot + "/Materials");
            CityMapCollectionBaker.EnsureFolder(TaskRoot + "/Definitions");
            Definitions.Clear();
            var stadium = new GameObject("SoccerStadium_Downtown");
            SceneManager.MoveGameObjectToScene(stadium, scene);
            CutOldSurfaces(scene);
            MakeSurroundingStreets(scene, stadium.transform);

            var source = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Donor), scene);
            var added = new List<RuntimeCollectibleBody>();
            var ordinal = 0;
            foreach (Transform child in source.transform)
            {
                if (child.name == "land soccer field") { MakeGround(child, stadium.transform); continue; }
                added.Add(MakeBody(child, stadium.transform, ordinal++));
            }
            Object.DestroyImmediate(source);
            Require(added.Count == 42, "Soccer donor changed its 42 independent props.");
            var fixedBodies = retained.Except(moved).Concat(added).ToList();
            var placementSlots = ApproachSlots().ToList();
            foreach (var body in moved.OrderByDescending(b => CityObjectBalanceAuthoring.RenderBounds(b).size.sqrMagnitude))
            {
                var vehicle = body.GetComponent<LivingTrafficAgent>().Role == LivingTrafficRole.Vehicle;
                PlaceLiving(body, fixedBodies, vehicle ? RoadSlots() : placementSlots);
                fixedBodies.Add(body);
                UpdateMarker(body);
            }
            var people = retained.Where(b => b.GetComponent<LivingTrafficAgent>()?.Role == LivingTrafficRole.Person)
                .OrderBy(b => b.StableInstanceId, StringComparer.Ordinal).ToArray();
            for (var n = 0; n < 12; n++)
            {
                var body = Object.Instantiate(people[n % people.Length].gameObject, stadium.transform).GetComponent<RuntimeCollectibleBody>();
                body.name = "ST_Spectator_" + (n + 1).ToString("00");
                body.Configure("st-person-" + (n + 1).ToString("00"), body.CapturePolicy, body.GetComponent<Rigidbody>(), body.Collectible, body.RequiredCaptureDiameterOverride);
                PlaceLiving(body, fixedBodies, placementSlots);
                UpdateMarker(body);
                added.Add(body); fixedBodies.Add(body);
            }
            // Keep old group memberships intact; assign only additions, filling any emptied groups first.
            foreach (var body in added)
            {
                var group = groups.FirstOrDefault(g => memberships[g].Count == 0) ?? groups.OrderBy(g => memberships[g]
                    .Average(b => (b.transform.position - body.transform.position).sqrMagnitude)).First();
                memberships[group].Add(body);
            }
            foreach (var group in groups)
            {
                group.Configure(group.ClusterId, group.Story, group.SurfacePatch, memberships[group]);
                EditorUtility.SetDirty(group);
            }
            bindings.collectibleBodies = retained.Concat(added).ToList();
            bindings.session.ConfigureCityGameplay(bindings.collectibleBodies.Count, bindings.collectibleBodies);
            var agents = bindings.collectibleBodies.Select(b => b.GetComponent<LivingTrafficAgent>()).Where(a => a != null)
                .OrderBy(a => a.GetComponent<RuntimeCollectibleBody>().StableInstanceId, StringComparer.Ordinal).ToArray();
            for (var n = 0; n < agents.Length; n++)
            {
                var a = agents[n];
                a.Configure(n, a.Role, a.GetComponent<RuntimeCollectibleBody>(), a.GetComponent<Rigidbody>(), a.VisualPivot, a.MotionRig);
                a.ConfigureAuthoredBalance(); EditorUtility.SetDirty(a);
            }
            var coordinator = CityMapCollectionBaker.Roots<LivingTrafficCoordinator>(scene).Single();
            coordinator.ConfigureDowntownRoster(agents.Count(a => a.Role == LivingTrafficRole.Vehicle), agents.Count(a => a.Role == LivingTrafficRole.Person));
            coordinator.Configure(agents, coordinator.ObstacleMask); EditorUtility.SetDirty(coordinator);
            EditorUtility.SetDirty(bindings); EditorUtility.SetDirty(bindings.session);
            ValidateScene(scene);
            AssetDatabase.SaveAssets();
            Require(EditorSceneManager.SaveScene(scene, ScenePath), "Could not save stadium scene.");
            var receipt = new Receipt { baseline = Baseline, sceneSha256 = CityMapCollectionBaker.HashFile(ScenePath), createdUtc = DateTime.UtcNow.ToString("O"), originalCount = old.Length,
                finalCount = bindings.collectibleBodies.Count, addedPeople = 12, vehicleCount = agents.Count(a => a.Role == LivingTrafficRole.Vehicle), personCount = agents.Count(a => a.Role == LivingTrafficRole.Person),
                removedIds = removedIds, added = added.Select(Describe).ToArray(), moved = moved.Select(Describe).ToArray() };
            File.WriteAllText(ReceiptPath, JsonUtility.ToJson(receipt, true) + "\n");
            AssetDatabase.ImportAsset(ReceiptPath);
            foreach (var p in protectedPaths) Require(hashes[p] == CityMapCollectionBaker.HashFile(p), "Changed another scene: " + p);
            Debug.Log($"STADIUM SAVED: {added.Count} new bodies, {removed.Length} replaced, {moved.Length} relocated; {receipt.finalCount} total; {receipt.personCount} people.");
        }

        private static RuntimeCollectibleBody MakeBody(Transform donor, Transform parent, int ordinal)
        {
            var sourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(donor.gameObject);
            var sourceBounds = donor.GetComponent<Renderer>().bounds;
            var root = new GameObject("ST_" + donor.name); root.transform.SetParent(parent, false);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath), root.transform);
            visual.transform.localPosition = Vector3.zero; visual.transform.localRotation = Quaternion.identity; visual.transform.localScale = donor.localScale;
            foreach (var c in visual.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true)) r.sharedMaterials = r.sharedMaterials.Select(Compatible).ToArray();
            var render = visual.GetComponent<Renderer>(); var box = render.bounds;
            visual.transform.position -= new Vector3(box.center.x, box.min.y, box.center.z);
            box = render.bounds;
            var collider = root.AddComponent<BoxCollider>(); collider.center = box.center; collider.size = box.size;
            var rigidbody = root.AddComponent<Rigidbody>(); rigidbody.useGravity = true; rigidbody.isKinematic = false; rigidbody.constraints = RigidbodyConstraints.None;
            var body = root.AddComponent<RuntimeCollectibleBody>(); var authoring = root.AddComponent<CollectibleAuthoring>();
            body.Configure("st-prop-" + ordinal.ToString("00"), CapturePolicy.PhysicalAperture, rigidbody, authoring);
            var kind = donor.name.StartsWith("soccer grandstand 2") ? "large-stand" : donor.name.StartsWith("soccer grandstand") ? "stand" :
                donor.name.StartsWith("soccer goal") ? "goal" : donor.name.StartsWith("stadium lighting") ? "mast" : donor.name.StartsWith("mesh fence") ? "fence" : donor.name.StartsWith("tree 2") ? "tree" : throw new InvalidOperationException("Unclassified soccer source: " + donor.name);
            var mass = kind == "large-stand" ? 20f : kind == "stand" ? 14f : kind == "mast" ? 8f : kind == "fence" ? 1.5f : kind == "goal" ? 3f : Mathf.Round(Mathf.Max(3f, 8f * Mathf.Pow(box.size.y / 8.03f, 2f)) * 100f) / 100f;
            var key = kind + (kind == "tree" ? "-" + Mathf.RoundToInt(box.size.y * 100) : "");
            Physics.SyncTransforms(); var footprint = CityObjectBalanceAuthoring.FootprintDiameter(body); var tier = CityObjectBalanceAuthoring.TierFor(footprint);
            if (!Definitions.TryGetValue(key, out var definition))
            {
                var path = TaskRoot + "/Definitions/ST_" + key + ".asset";
                definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
                if (definition == null) { definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>(); AssetDatabase.CreateAsset(definition, path); }
                definition.stableId = "st-def-" + key; definition.semanticClass = "stadium-" + kind; definition.semanticRole = "stadium-independent-object";
                definition.tier = tier; definition.hierarchyRank = tier; definition.mass = mass; definition.value = Rewards[tier - 1];
                definition.normalizedDimensions = box.size; definition.effectiveSize = footprint; definition.requiredCaptureDiameter = footprint; definition.placementClearanceRadius = footprint * .5f + .08f;
                definition.balanceRationale = "Existing licensed soccer element at source proportions; relative City mass (not kg), full conservative envelope, one physical reward.";
                EditorUtility.SetDirty(definition); Definitions.Add(key, definition);
            }
            rigidbody.mass = mass; authoring.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, rigidbody, authoring, footprint);
            body.ConfigureGroundedMobility(kind == "goal" || kind == "tree" ? GroundedMobility.Movable : GroundedMobility.AnchoredWhileGrounded);
            body.ConfigureAuthoredWorldCullingExtent(box.size.magnitude);
            root.transform.SetPositionAndRotation(Center + new Vector3(sourceBounds.center.x, .12f, sourceBounds.center.z), donor.rotation);
            // The source mast's conservative envelope intersects the adjacent stand.
            if (ordinal == 27) root.transform.position += Vector3.back * .6f;
            return body;
        }

        private static Material Compatible(Material source)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long id);
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/PolarityBrawl/Art/Project/DownloadedAssetsProductionArena/Materials/PB_DAPA_MAT_" + guid + "_" + id + ".mat");
            Require(mat != null, "No approved URP equivalent for " + source.name); return mat;
        }

        private static void MakeGround(Transform donor, Transform parent)
        {
            var input = donor.GetComponent<MeshFilter>().sharedMesh; var v = input.vertices; var triangles = new List<int>();
            var output = Object.Instantiate(input); output.name = "ST_FieldUpperSurface";
            for (var i = 0; i < input.triangles.Length; i += 3)
            {
                var a = input.triangles[i]; var b = input.triangles[i + 1]; var c = input.triangles[i + 2];
                if (Mathf.Min(v[a].y, v[b].y, v[c].y) < 4f || Vector3.Cross(v[b] - v[a], v[c] - v[a]).normalized.y < .5f) continue;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
            }
            Require(triangles.Count > 0, "Source field has no upper faces.");
            for (var i = 0; i < v.Length; i++) v[i].y = .17f + (v[i].y - 4.3f) * .02f;
            output.vertices = v; output.triangles = triangles.ToArray(); output.RecalculateBounds(); output.RecalculateNormals();
            output = SaveMesh(output, "FieldUpperSurface");
            var source = Compatible(donor.GetComponent<Renderer>().sharedMaterial);
            var matPath = TaskRoot + "/Materials/ST_Field.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(source); AssetDatabase.CreateAsset(mat, matPath); }
            mat.shader = Shader.Find("PolarityBrawl/Aperture Masked Lit"); EditorUtility.SetDirty(mat);
            MeshObject("ST_Field", output, mat, parent, Center);
        }

        // Clip the old city decoration only inside the replaced quarter. Other triangles keep their exact world pose.
        private static void CutOldSurfaces(Scene scene)
        {
            var surfaces = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Single(t => t.name == "CitySurfaces_Downtown");
            foreach (var filter in surfaces.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = filter.sharedMesh; var vertices = mesh.vertices; var uv = mesh.uv; var kept = new List<Vertex>();
                var input = mesh.triangles; var changed = false;
                for (var i = 0; i < input.Length; i += 3)
                {
                    var polygon = new List<Vertex>(); for (var n = 0; n < 3; n++) { var k = input[i + n]; polygon.Add(new Vertex(filter.transform.TransformPoint(vertices[k]), uv.Length > k ? uv[k] : Vector2.zero)); }
                    var outsideX = Clip(polygon, p => p.x + 25f, true); AddPolygon(kept, outsideX);
                    var insideX = Clip(polygon, p => p.x + 25f, false);
                    AddPolygon(kept, Clip(insideX, p => p.z + 25f, true));
                    if (Clip(insideX, p => p.z + 25f, false).Count >= 3) changed = true;
                }
                if (!changed) continue;
                var result = MeshFrom(kept.Select(x => new Vertex(filter.transform.InverseTransformPoint(x.p), x.uv)).ToList(), "ST_" + filter.name);
                result = SaveMesh(result, "City_" + filter.name); filter.sharedMesh = result; EditorUtility.SetDirty(filter);
            }
        }

        private readonly struct Vertex
        {
            public readonly Vector3 p; public readonly Vector2 uv;
            public Vertex(Vector3 position, Vector2 texcoord) { p = position; uv = texcoord; }
        }
        private static List<Vertex> Clip(List<Vertex> polygon, Func<Vector3, float> distance, bool positive)
        {
            var result = new List<Vertex>(); if (polygon.Count == 0) return result;
            var a = polygon[polygon.Count - 1]; var da = distance(a.p) * (positive ? 1 : -1);
            foreach (var b in polygon)
            {
                var db = distance(b.p) * (positive ? 1 : -1);
                if ((da >= 0) != (db >= 0)) { var t = da / (da - db); result.Add(new Vertex(Vector3.Lerp(a.p, b.p, t), Vector2.Lerp(a.uv, b.uv, t))); }
                if (db >= 0) result.Add(b); a = b; da = db;
            }
            return result;
        }
        private static void AddPolygon(List<Vertex> list, List<Vertex> polygon)
        { for (var i = 1; i + 1 < polygon.Count; i++) { list.Add(polygon[0]); list.Add(polygon[i]); list.Add(polygon[i + 1]); } }
        private static Mesh MeshFrom(List<Vertex> vertices, string name)
        {
            var mesh = new Mesh { name = name, indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(vertices.Select(x => x.p).ToList()); mesh.SetUVs(0, vertices.Select(x => x.uv).ToList()); mesh.SetTriangles(Enumerable.Range(0, vertices.Count).ToArray(), 0);
            mesh.RecalculateBounds(); mesh.RecalculateNormals(); return mesh;
        }
        private static Mesh SaveMesh(Mesh mesh, string name)
        {
            var path = TaskRoot + "/Meshes/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) AssetDatabase.CreateAsset(mesh, path);
            else { EditorUtility.CopySerialized(mesh, existing); Object.DestroyImmediate(mesh); }
            return existing != null ? existing : mesh;
        }
        private static void MeshObject(string name, Mesh mesh, Material mat, Transform parent, Vector3 position)
        {
            Require(mesh != null, "Missing saved mesh for " + name);
            var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.localPosition = position;
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
        private static void MakeSurroundingStreets(Scene scene, Transform parent)
        {
            var renderers = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)).ToArray();
            Material Existing(string name) => renderers.First(r => r.name == name && r.sharedMaterial != null).sharedMaterial;
            void Rect(string name, float x, float z, float w, float d, float y, Material mat)
            {
                var poly = new List<Vertex> { new Vertex(new Vector3(x-w/2,y,z-d/2),Vector2.zero),new Vertex(new Vector3(x-w/2,y,z+d/2),Vector2.up),new Vertex(new Vector3(x+w/2,y,z+d/2),Vector2.one),new Vertex(new Vector3(x+w/2,y,z-d/2),Vector2.right) };
                poly = Clip(poly, p => 108f * Mathf.Sqrt(2f) + p.x + p.z, true);
                var list = new List<Vertex>(); AddPolygon(list, poly); var mesh = MeshFrom(list, name);
                SaveMesh(mesh, name); mesh = AssetDatabase.LoadAssetAtPath<Mesh>(TaskRoot + "/Meshes/" + name + ".asset");
                MeshObject(name, mesh, mat, parent, Vector3.zero);
            }
            var pavement = Existing("Sidewalk"); var road = Existing("Road"); var paint = Existing("RoadPaint");
            Rect("ST_Promenade", -52.098f, -52.098f, 54.196f, 54.196f, .15f, pavement);
            Rect("ST_WestStreet", -75f, -45.25f, 5f, 59.5f, .155f, road);
            Rect("ST_SouthStreet", -45.25f, -75f, 59.5f, 5f, .155f, road);
            // The city-facing avenue stubs meet the entrance promenades; the outside streets
            // reconnect to the existing avenues without paving over untouched street furniture.
            for (var n = 0; n < 8; n++)
            {
                Rect("ST_WestDash_" + n, -75f, -69f + n * 6f, .16f, 2.1f, .161f, paint);
                Rect("ST_SouthDash_" + n, -69f + n * 6f, -75f, 2.1f, .16f, .161f, paint);
            }
        }

        private static IEnumerable<Vector2> ApproachSlots()
        {
            // Four open entrances plus the city-facing promenade, never the pitch or roads.
            foreach (var p in new[] { new Vector2(-49,-27.5f),new Vector2(-27.5f,-49),new Vector2(-69.5f,-49),new Vector2(-49,-69.5f) })
                for (var n = 0; n < 6; n++) yield return p + new Vector2((n % 3 - 1) * 1.6f, (n / 3 - .5f) * 1.6f);
            for (var n = 0; n < 10; n++) { yield return new Vector2(-26f,-34f-n*3.5f); yield return new Vector2(-34f-n*3.5f,-26f); }
        }
        private static IEnumerable<Vector2> RoadSlots()
        {
            for (var n = 0; n < 10; n++) { yield return new Vector2(-12f, -70f + n * 5f); yield return new Vector2(-70f + n * 5f, -12f); }
        }
        private static void PlaceLiving(RuntimeCollectibleBody body, List<RuntimeCollectibleBody> occupied, IEnumerable<Vector2> slots)
        {
            var own = CityObjectBalanceAuthoring.RenderBounds(body);
            foreach (var p in slots)
            {
                var proposed = new Bounds(new Vector3(p.x, own.center.y, p.y), own.size + new Vector3(.8f,0,.8f));
                if (occupied.Any(b => { var bounds = CityObjectBalanceAuthoring.RenderBounds(b); return Mathf.Abs(bounds.center.x-proposed.center.x)<(bounds.size.x+proposed.size.x)*.5f && Mathf.Abs(bounds.center.z-proposed.center.z)<(bounds.size.z+proposed.size.z)*.5f; })) continue;
                body.transform.position += new Vector3(p.x-own.center.x, .12f-own.min.y, p.y-own.center.z);
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.GetComponent<Rigidbody>(), body.Collectible, body.RequiredCaptureDiameterOverride);
                EditorUtility.SetDirty(body); EditorUtility.SetDirty(body.transform); return;
            }
            throw new InvalidOperationException("No clear stadium approach for " + body.StableInstanceId);
        }
        private static void UpdateMarker(RuntimeCollectibleBody body)
        {
            var m = body.GetComponent<DownloadedAssetPlacementMarker>(); if (m == null) return;
            m.Configure(m.Ordinal,m.PackageId,m.SourceGuid,m.SourceAssetPath,m.SourcePrefab,m.RouteMicroScene,m.ArtZone,m.PlacementRole,m.SemanticCluster,m.CompositionLayer,
                body.transform.position,body.transform.eulerAngles.y,body.transform.position,m.SourceVisualLocalEuler,m.VisualLift,m.UniformScale,m.TargetCaptureDiameter,m.NormalizedRendererDimensions,m.MaterialMappings);
            EditorUtility.SetDirty(m);
        }
        private static string SourcePath(RuntimeCollectibleBody body)
        {
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (marker != null) return marker.SourceAssetPath;
            var prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject);
            if (!string.IsNullOrEmpty(prefab)) return prefab;
            foreach (var child in body.GetComponentsInChildren<Transform>(true))
            {
                prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(child.gameObject);
                if (!string.IsNullOrEmpty(prefab)) return prefab;
            }
            foreach (var filter in body.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = AssetDatabase.GetAssetPath(filter.sharedMesh);
                if (!string.IsNullOrEmpty(mesh)) return mesh;
            }
            return ScenePath + "#" + body.StableInstanceId;
        }
        private static Row Describe(RuntimeCollectibleBody b)
        {
            var d = b.Collectible.definition;
            return new Row { id=b.StableInstanceId,name=b.name,source=SourcePath(b),definition=d.stableId,
                position=b.transform.position,rotation=b.transform.eulerAngles,scale=b.transform.localScale,dimensions=CityObjectBalanceAuthoring.RenderBounds(b).size,
                mass=b.GetComponent<Rigidbody>().mass,footprint=CityObjectBalanceAuthoring.FootprintDiameter(b),tier=d.tier,rewardHalfUnits=d.value,
                anchored=b.IsAnchoredWhileGrounded,living=b.GetComponent<LivingTrafficAgent>()!=null };
        }
        public static void ValidateScene(Scene scene)
        {
            var b = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
            Require(b.collectibleBodies.Count == b.collectibleBodies.Select(x=>x.StableInstanceId).Distinct().Count(),"Duplicate body IDs.");
            var groups=b.scenicClusters.Select(x=>x.GetComponent<ArenaMicroScene>()).ToArray();
            Require(groups.Length==26 && groups.All(g=>g.Bodies.Count>0),"Empty/missing group.");
            var memberships=groups.SelectMany(g=>g.Bodies).ToArray();
            Require(memberships.Length==b.collectibleBodies.Count && memberships.Distinct().Count()==memberships.Length && memberships.All(x=>b.collectibleBodies.Contains(x)),"Invalid group ownership.");
            var props=b.collectibleBodies.Where(x=>x.StableInstanceId.StartsWith("st-prop-")).ToArray(); Require(props.Length==42,"Expected42 stadium parts.");
            Require(b.collectibleBodies.Count(x=>x.StableInstanceId.StartsWith("st-person-"))==12,"Expected12 spectators.");
            var expectedFamilies=new Dictionary<string,int>{{"stadium-goal",2},{"stadium-stand",4},{"stadium-large-stand",4},{"stadium-fence",16},{"stadium-mast",4},{"stadium-tree",12}};
            foreach(var pair in expectedFamilies) Require(props.Count(p=>p.Collectible.definition.semanticClass==pair.Key)==pair.Value,"Wrong stadium family count: "+pair.Key);
            foreach(var part in props)
            {
                var rb=part.GetComponent<Rigidbody>();var def=part.Collectible.definition;var bounds=CityObjectBalanceAuthoring.RenderBounds(part);var footprint=CityObjectBalanceAuthoring.FootprintDiameter(part);
                Require(Mathf.Abs(rb.mass-def.mass)<.001f && rb.mass>0 && !rb.isKinematic && rb.useGravity && rb.constraints==RigidbodyConstraints.None,"Invalid mass/physics "+part.name);
                Require(Mathf.Abs(bounds.min.y-.12f)<.005f,"Ungrounded stadium part "+part.name+" "+bounds.min.y);
                Require(footprint<=19.21715f && def.value>=2 && def.tier==CityObjectBalanceAuthoring.TierFor(footprint),"Invalid fit/reward "+part.name);
                Require(Mathf.Abs(footprint-def.requiredCaptureDiameter)<.01f,"Different family footprint "+part.name);
                foreach(var r in part.GetComponentsInChildren<Renderer>()) Require(r.sharedMaterials.All(m=>m!=null && m.shader.isSupported),"Invalid materials "+part.name);
            }
            var field=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Single(x=>x.name=="ST_Field");
            Require(field.GetComponent<Collider>()==null && field.GetComponent<RuntimeCollectibleBody>()==null && field.GetComponent<Rigidbody>()==null && field.GetComponent<CollectibleAuthoring>()==null && field.GetComponent<Renderer>().sharedMaterial.shader.name=="PolarityBrawl/Aperture Masked Lit","Invalid field support/masking.");
            b.ValidateOrThrow();
        }
        [MenuItem("Polarity Brawl/City Maps/Validate Soccer Stadium")]
        public static void ValidateSaved()
        {
            var scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);ValidateScene(scene);
            var receipt=JsonUtility.FromJson<Receipt>(File.ReadAllText(ReceiptPath));
            Require(receipt.sceneSha256==CityMapCollectionBaker.HashFile(ScenePath),"Stadium receipt is stale.");Debug.Log("STADIUM SAVED VALIDATION PASS");
        }
        [MenuItem("Polarity Brawl/City Maps/Capture Soccer Stadium")]
        public static void Capture()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Static capture requires Edit Mode.");
            Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "Static capture requires graphics; omit -nographics.");
            var output=Environment.GetEnvironmentVariable("PB_STADIUM_EVIDENCE_DIR");Require(!string.IsNullOrEmpty(output),"Set PB_STADIUM_EVIDENCE_DIR.");Directory.CreateDirectory(output);
            var scene=EditorSceneManager.OpenPreviewScene(ScenePath);
            try
            {
                ValidateScene(scene);var b=CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();CityMapEvidenceCapture.PreparePreviewScene(scene,b);
                foreach(var s in new[]{new Vector2Int(1440,900),new Vector2Int(1024,1366),new Vector2Int(390,844)})
                {
                    CityMapEvidenceCapture.FrameOverview(b.gameplayCamera,new Bounds(Vector3.zero,new Vector3(160,20,160)),s);
                    CityMapEvidenceCapture.Warm(b.gameplayCamera);CityMapEvidenceCapture.Capture(b.gameplayCamera,s.x,s.y,Path.Combine(output,"overview-"+s.x+".png"));
                    b.gameplayCamera.transform.position=Center+new Vector3(-38,52,-38);b.gameplayCamera.transform.LookAt(Center);b.gameplayCamera.orthographicSize=s.x>s.y?29f:48f;b.gameplayCamera.aspect=(float)s.x/s.y;
                    CityMapEvidenceCapture.Warm(b.gameplayCamera);CityMapEvidenceCapture.Capture(b.gameplayCamera,s.x,s.y,Path.Combine(output,"stadium-"+s.x+".png"));
                    CityMapEvidenceCapture.FrameGameplayStatic(b.followCamera,b.gameplayCamera,new Vector3(-49,.138f,-27),GrowthCurve.BaseDiameter,s);
                    CityMapEvidenceCapture.Warm(b.gameplayCamera);CityMapEvidenceCapture.Capture(b.gameplayCamera,s.x,s.y,Path.Combine(output,"entrance-camera-"+s.x+".png"));
                }
                File.WriteAllText(Path.Combine(output,"inventory.json"),JsonUtility.ToJson(new Inventory{rows=b.collectibleBodies.Select(Describe).ToArray()},true));
                File.WriteAllText(Path.Combine(output,"capture.json"),JsonUtility.ToJson(new CaptureRecord{candidate=Environment.GetEnvironmentVariable("PB_STADIUM_CANDIDATE")??"uncommitted",sceneSha256=CityMapCollectionBaker.HashFile(ScenePath),createdUtc=DateTime.UtcNow.ToString("O")},true));
            }
            finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
        [Serializable] private sealed class Inventory {public Row[] rows;}
        [Serializable] private sealed class CaptureRecord {public string candidate,sceneSha256,createdUtc;public string environment="Unity Editor static preview; no runtime/browser/device proof; HUD hidden.";}
        private static string Git(string args)
        {
            using(var process=Process.Start(new ProcessStartInfo("git",args){WorkingDirectory=Path.GetFullPath(".."),RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false}))
            { var value=process.StandardOutput.ReadToEnd();var error=process.StandardError.ReadToEnd();process.WaitForExit();Require(process.ExitCode==0,error);return value; }
        }
        private static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    }
}
