using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class CargoTruckAuthoring
    {
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        private const string FoodFolder = "Assets/PolarityBrawl/Art/Imported/CargoFood";
        private const string OutputFolder = "Assets/PolarityBrawl/Prefabs/CargoFood";
        private static readonly string[] CarrierIds =
        {
            "dapa-city-107-fc2b2b65", "dapa-city-108-b1969db9", "dapa-city-109-675baac8",
            "dapa-city-115-636cb627", "dapa-city-116-f119644f", "dapa-city-117-1508f459",
            "dapa-city-136-cffe1734", "dapa-city-138-993432d7"
        };
        private static readonly string[] MeatFoods = { "ChickenLeg", "Steak", "Sausage_Cooked" };
        private static readonly string[] VegetableFoods = { "Lettuce_Whole", "Carrot", "Tomato" };

        public static void ValidateSaved(Scene scene)
        {
            var binding = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            binding.ValidateOrThrow();

            var trucks = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<CargoTruck>(true))
                .ToArray();
            if (trucks.Length != CarrierIds.Length)
                throw new InvalidOperationException("Downtown cargo carrier roster differs from the frozen eight-truck contract.");
            foreach (var truck in trucks) truck.ValidateOrThrow();
            if (
                !trucks.Select(truck => truck.Carrier.StableInstanceId).OrderBy(id => id, StringComparer.Ordinal)
                    .SequenceEqual(CarrierIds.OrderBy(id => id, StringComparer.Ordinal), StringComparer.Ordinal))
                throw new InvalidOperationException("Downtown cargo carrier roster differs from the frozen eight-truck contract.");

            var cargo = trucks.SelectMany(truck => truck.Cargo).ToArray();
            if (cargo.Length != 804 || cargo.Distinct().Count() != cargo.Length ||
                cargo.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count() != cargo.Length)
                throw new InvalidOperationException("Downtown requires exactly 804 uniquely owned saved cargo bodies.");
            if (trucks.Sum(truck => truck.LoadCapacity) != 292 ||
                cargo.Count(body => body.gameObject.activeSelf) != 292 ||
                cargo.Count(body => !body.gameObject.activeSelf) != 512)
                throw new InvalidOperationException("Downtown cargo load/reserve split must remain 292 active and 512 inactive.");
            if (cargo.Any(body => !binding.collectibleBodies.Contains(body) ||
                                  body.Collectible.definition.semanticRole != "Finite spillable carrier cargo"))
                throw new InvalidOperationException("Downtown cargo is missing from bindings or has drifted semantics.");

            var agents = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<LivingTrafficAgent>(true)).ToArray();
            if (binding.collectibleBodies.Count != 1579 || agents.Length != 105 ||
                agents.Count(agent => agent.Role == LivingTrafficRole.Vehicle) != 75 ||
                agents.Count(agent => agent.Role == LivingTrafficRole.Person) != 30)
                throw new InvalidOperationException("Downtown saved body or living-traffic roster differs from the frozen contract.");
        }

        [MenuItem("Polarity Brawl/City Maps/Bake Vegetable Trucks And Meat Pickups")]
        public static void Bake()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Saved authoring requires Edit Mode.");
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var binding = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            if (scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CargoTruck>(true)).Any())
                throw new InvalidOperationException("Cargo is already baked; refusing to duplicate the finite roster.");
            Directory.CreateDirectory(OutputFolder);
            AssetDatabase.Refresh();
            var prefabs = MeatFoods.Concat(VegetableFoods).Concat(new[] { "SingleCrate" }).Select(CreateFoodPrefab).ToArray();
            var groups = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            var loadRoot = new GameObject("CargoLoads").transform;
            for (var truckIndex = 0; truckIndex < CarrierIds.Length; truckIndex++)
            {
                var truckBody = binding.collectibleBodies.Single(b => b.StableInstanceId == CarrierIds[truckIndex]);
                var truck = truckBody.gameObject.AddComponent<CargoTruck>();
                var isPickup = truckIndex < 3;
                var isBox = truckIndex >= 6;
                var mesh = truckBody.GetComponentsInChildren<MeshFilter>().Single(m => m.name == (isPickup ? "Car Body" : isBox ? "SourceVisual" : "Body"));
                var capacity = isPickup ? 12 : isBox ? 32 : 64;
                var members = new RuntimeCollectibleBody[capacity * (isPickup ? 1 : 3)];
                var floor = TopSurface(mesh.sharedMesh, 0f, -2f);
                var supports = CreateBedSupports(truckBody, mesh, floor, out var bedSpace, out var containment);
                for (var bodyIndex = 0; bodyIndex < members.Length; bodyIndex++)
                {
                    var slot = bodyIndex % capacity;
                    var foodIndex = isBox ? 6 : isPickup ? (slot + truckIndex) % 3 :
                        slot >= 47 ? 4 : ((slot + slot / 4 + truckIndex) % 2 == 0 ? 3 : 5);
                    var food = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[foodIndex], scene);
                    food.name = "cargo-" + (truckIndex + 1) + "-" + (bodyIndex + 1).ToString("00");
                    food.transform.SetParent(loadRoot, true);
                    float x, z, stack;
                    if (isBox)
                    {
                        var upper = slot >= 24;
                        var localSlot = upper ? slot - 24 : slot;
                        var columns = upper ? 2 : 4;
                        x = (localSlot % columns - (columns - 1) * .5f) * .73f;
                        z = (upper ? -.42f : .38f) - localSlot / columns * .8f;
                        stack = upper ? .455f : 0f;
                    }
                    else if (!isPickup)
                    {
                        // Close-set broad vegetables form the volume; carrots nest on its surface.
                        // Successively narrower, offset layers make a mound instead of spaced display rows.
                        var layer = slot < 24 ? 0 : slot < 39 ? 1 : 2;
                        var layerSlot = slot - (layer == 0 ? 0 : layer == 1 ? 24 : 39);
                        var columns = 4 - layer;
                        x = (layerSlot % columns - (columns - 1) * .5f) * .715f;
                        z = .38f - layer * .38f - layerSlot / columns * .76f;
                        stack = layer * .37f;
                        if (slot >= 47)
                        {
                            var carrotSlot = slot - 47;
                            x = (carrotSlot % 4 - 1.5f) * .65f;
                            z = .03f - carrotSlot / 4 * .97f;
                            stack = Mathf.Abs(x) < .55f && z < -.2f && z > -2.8f ? 1.1f : .74f;
                            if (carrotSlot == 16) { x = 0f; z = -1.52f; stack = 1.1f; }
                        }
                        x += Mathf.Sin(slot * 2.4f + truckIndex) * .015f;
                        z += Mathf.Cos(slot * 1.7f + truckIndex) * .015f;
                    }
                    else
                    {
                        // Flat meat pieces need a compact layered pile to remain visible above the pickup's sides.
                        x = slot % 2 == 0 ? -.39f : .39f;
                        z = -2.05f + (slot / 2 % 2 == 0 ? .05f : -.05f);
                        stack = 0f;
                        for (var lower = slot % 2; lower < slot; lower += 2)
                            stack += members[lower].Collectible.definition.normalizedDimensions.y + .005f;
                    }
                    var deck = mesh.transform.TransformPoint(new Vector3(x, floor, z));
                    var dims = food.GetComponent<CollectibleAuthoring>().definition.normalizedDimensions;
                    var isCarrot = food.GetComponent<CollectibleAuthoring>().definition.stableId == "cargo-carrot";
                    var worldHeight = isCarrot ? dims.z : dims.y;
                    food.transform.position = deck + Vector3.up * (worldHeight * .5f + .025f + stack);
                    food.transform.rotation = Quaternion.Euler(isCarrot ? 90f : 0f,
                        (slot % 4) * 90 + (!isPickup && isCarrot ? 27f : 0f), 0f);
                    var body = food.GetComponent<RuntimeCollectibleBody>();
                    body.Configure(food.name, CapturePolicy.PhysicalAperture, food.GetComponent<Rigidbody>(), food.GetComponent<CollectibleAuthoring>());
                    if (bodyIndex < capacity) ResolvePacking(body, members.Take(bodyIndex), supports);
                    else
                    {
                        food.transform.SetPositionAndRotation(members[slot].transform.position, members[slot].transform.rotation);
                    }
                    members[bodyIndex] = body;
                    if (bodyIndex >= capacity) food.SetActive(false);
                    binding.collectibleBodies.Add(body);
                }
                truck.Configure(truckBody.GetComponent<LivingTrafficAgent>(), members, capacity, !isPickup, bedSpace, supports, containment);
                truck.ValidateOrThrow();
                var group = groups.Single(g => g.Bodies.Contains(truckBody));
                group.Configure(group.ClusterId, group.Story, group.SurfacePatch, group.Bodies.Concat(members));
                EditorUtility.SetDirty(group);
            }
            binding.session.ConfigureCityGameplay(binding.collectibleBodies.Count, binding.collectibleBodies);
            EditorUtility.SetDirty(binding);
            EditorUtility.SetDirty(binding.session);
            Physics.SyncTransforms();
            binding.ValidateOrThrow();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("CARGO_BAKE: trucks=5 pickups=3 loaded=292 reserve=512 savedBodies=" + binding.collectibleBodies.Count);
        }

        private static GameObject CreateFoodPrefab(string foodName)
        {
            var isBox = foodName == "SingleCrate";
            var assetPath = isBox ? "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/Crate.fbx" : FoodFolder + "/" + foodName + ".fbx";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (source == null) throw new InvalidOperationException("Missing owner food model " + assetPath);
            var root = new GameObject("Cargo_" + foodName);
            try
            {
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(source);
                visual.transform.SetParent(root.transform, false);
                var renderers = visual.GetComponentsInChildren<Renderer>();
                var bounds = RenderBounds(renderers);
                var maximumDimension = isBox ? .5f : .54f;
                visual.transform.localScale *= maximumDimension / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                bounds = RenderBounds(renderers);
                visual.transform.localPosition -= bounds.center;
                bounds = RenderBounds(renderers);
                var remapped = new Dictionary<Material, Material>();
                if (isBox)
                    foreach (var renderer in renderers)
                        renderer.sharedMaterials = new[] {
                            AssetDatabase.LoadAssetAtPath<Material>("Assets/PolarityBrawl/Art/Project/DowntownExpansion/Materials/SingleCrate_0.mat"),
                            AssetDatabase.LoadAssetAtPath<Material>("Assets/PolarityBrawl/Art/Project/DowntownExpansion/Materials/SingleCrate_1.mat") };
                foreach (var renderer in renderers)
                {
                    if (isBox) continue;
                    var materials = renderer.sharedMaterials;
                    for (var i = 0; i < materials.Length; i++)
                    {
                        var original = materials[i];
                        if (original == null) throw new InvalidOperationException("Missing food source material.");
                        if (!remapped.TryGetValue(original, out var replacement))
                        {
                            var color = original.HasProperty("_BaseColor") ? original.GetColor("_BaseColor") : original.color;
                            replacement = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = foodName + "_" + remapped.Count };
                            replacement.SetColor("_BaseColor", color);
                            replacement.SetFloat("_Smoothness", .18f);
                            AssetDatabase.CreateAsset(replacement, OutputFolder + "/" + replacement.name + ".mat");
                            remapped.Add(original, replacement);
                        }
                        materials[i] = replacement;
                    }
                    renderer.sharedMaterials = materials;
                }
                var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
                definition.stableId = "cargo-" + foodName.ToLowerInvariant().Replace('_', '-');
                definition.collectibleClass = CollectibleClass.Micro;
                definition.tier = 1;
                definition.mass = isBox ? .8f : .4f;
                definition.value = 2;
                definition.normalizedDimensions = bounds.size;
                definition.requiredCaptureDiameter = Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z);
                definition.placementClearanceRadius = definition.requiredCaptureDiameter * .5f;
                definition.effectiveSize = maximumDimension;
                definition.semanticClass = isBox ? "crate" : "food";
                definition.semanticRole = "Finite spillable carrier cargo";
                definition.balanceRationale = isBox ? "Existing SingleCrate source, mass 0.8, value 2 half-units; proportions and materials preserved." : "Owner-approved food source; ordinary L1 reward (2 half-units), existing food reference mass 0.4; source silhouette preserved.";
                AssetDatabase.CreateAsset(definition, OutputFolder + "/" + foodName + ".asset");
                var authoring = root.AddComponent<CollectibleAuthoring>();
                authoring.definition = definition;
                foreach (var mesh in visual.GetComponentsInChildren<MeshFilter>())
                {
                    var collider = mesh.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = mesh.sharedMesh;
                    collider.convex = true;
                    collider.contactOffset = .003f;
                    collider.hasModifiableContacts = true;
                }
                var rb = root.AddComponent<Rigidbody>();
                rb.mass = definition.mass;
                rb.linearDamping = .7f;
                rb.angularDamping = 1.2f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.maxDepenetrationVelocity = 2.5f;
                var body = root.AddComponent<RuntimeCollectibleBody>();
                body.Configure(definition.stableId, CapturePolicy.PhysicalAperture, rb, authoring);
                body.ConfigureAuthoredWorldCullingExtent(bounds.size.magnitude * .5f);
                body.ValidateOrThrow();
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, OutputFolder + "/" + foodName + ".prefab");
                definition.wrapperPrefab = prefab;
                EditorUtility.SetDirty(definition);
                return prefab;
            }
            finally { Object.DestroyImmediate(root); }
        }

        internal static BoxCollider[] CreateBedSupports(RuntimeCollectibleBody body, MeshFilter mesh, float floor,
            out Transform space, out Bounds containment)
        {
            var rb = body.GetComponent<Rigidbody>();
            var center = rb.centerOfMass;
            var inertia = rb.inertiaTensor;
            var inertiaRotation = rb.inertiaTensorRotation;
            space = new GameObject("CargoBedSupport").transform;
            space.SetPositionAndRotation(mesh.transform.position, mesh.transform.rotation);
            space.localScale = mesh.transform.lossyScale;
            space.SetParent(body.transform, true);
            // Trace the actual horizontal bed until its raised sides/end/cab begin.
            float Edge(float x, float z, float dx, float dz)
            {
                for (var step = 0; step < 350; step++)
                {
                    var nextX = x + dx; var nextZ = z + dz;
                    if (TopSurface(mesh.sharedMesh, nextX, nextZ) > floor + .08f)
                        return dx != 0f ? nextX : nextZ;
                    x = nextX; z = nextZ;
                }
                throw new InvalidOperationException("Could not trace bed boundary: " + body.name);
            }
            var left = Edge(0f, -2f, -.02f, 0f);
            var right = Edge(0f, -2f, .02f, 0f);
            var rear = Edge(0f, -2f, 0f, -.02f);
            var front = Edge(0f, -2f, 0f, .02f);
            var sideTop = Mathf.Min(TopSurface(mesh.sharedMesh, left - .04f, -2f), TopSurface(mesh.sharedMesh, right + .04f, -2f));
            var rearTop = TopSurface(mesh.sharedMesh, 0f, rear - .04f);
            var frontTop = TopSurface(mesh.sharedMesh, 0f, front + .04f);
            var list = new List<BoxCollider>();
            var bedTransform = space;
            void Support(string label, Vector3 position, Vector3 size)
            {
                var go = new GameObject(label);
                go.transform.SetParent(bedTransform, false);
                var shape = go.AddComponent<BoxCollider>();
                shape.center = position; shape.size = size;
                shape.contactOffset = .003f;
                shape.hasModifiableContacts = true;
                list.Add(shape);
            }
            var midX = (left + right) * .5f; var midZ = (front + rear) * .5f;
            var width = right - left; var length = front - rear;
            Support("Deck", new Vector3(midX, floor - .05f, midZ), new Vector3(width, .1f, length));
            Support("Left", new Vector3(left - .035f, (floor + sideTop) * .5f, midZ), new Vector3(.07f, sideTop - floor, length));
            Support("Right", new Vector3(right + .035f, (floor + sideTop) * .5f, midZ), new Vector3(.07f, sideTop - floor, length));
            Support("Rear", new Vector3(midX, (floor + rearTop) * .5f, rear - .035f), new Vector3(width, rearTop - floor, .07f));
            Support("Cab", new Vector3(midX, (floor + frontTop) * .5f, front + .035f), new Vector3(width, frontTop - floor, .07f));
            containment = new Bounds(new Vector3(midX, floor + 1.35f, midZ), new Vector3(width, 2.8f, length));
            rb.centerOfMass = center;
            rb.inertiaTensor = inertia;
            rb.inertiaTensorRotation = inertiaRotation;
            Debug.Log($"CARGO_BED {body.name}: floor={floor} left={left} right={right} rear={rear} front={front} side={sideTop} rearTop={rearTop} frontTop={frontTop}");
            return list.ToArray();
        }

        internal static void ResolvePacking(RuntimeCollectibleBody item, IEnumerable<RuntimeCollectibleBody> previous, BoxCollider[] supports)
        {
            var shapes = item.GetComponentsInChildren<Collider>();
            var obstacles = previous.SelectMany(b => b.GetComponentsInChildren<Collider>()).Concat(supports).ToArray();
            var initialY = item.transform.position.y;
            for (var attempt = 0; attempt < 120; attempt++)
            {
                var penetration = 0f;
                foreach (var a in shapes)
                foreach (var b in obstacles)
                    if (Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                        b, b.transform.position, b.transform.rotation, out _, out var depth))
                        penetration = Mathf.Max(penetration, depth);
                if (penetration <= .001f) return;
                item.transform.position += Vector3.up * .01f;
            }
            throw new InvalidOperationException($"Cannot pack {item.name}; lifted {item.transform.position.y - initialY}m.");
        }

        private static Bounds RenderBounds(Renderer[] renderers)
        {
            if (renderers.Length == 0) throw new InvalidOperationException("Food has no source renderer.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        internal static float TopSurface(Mesh mesh, float x, float z)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var result = float.NegativeInfinity;
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var a = vertices[triangles[i]]; var b = vertices[triangles[i + 1]]; var c = vertices[triangles[i + 2]];
                var denominator = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(denominator) < .00001f) continue;
                var u = ((b.z - c.z) * (x - c.x) + (c.x - b.x) * (z - c.z)) / denominator;
                var v = ((c.z - a.z) * (x - c.x) + (a.x - c.x) * (z - c.z)) / denominator;
                if (u < 0f || v < 0f || u + v > 1f) continue;
                result = Mathf.Max(result, u * a.y + v * b.y + (1f - u - v) * c.y);
            }
            if (!float.IsFinite(result)) throw new InvalidOperationException("Could not measure the actual pickup bed surface.");
            return result;
        }
    }
}
