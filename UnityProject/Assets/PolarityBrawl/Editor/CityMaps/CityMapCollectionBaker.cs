using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Authors independent saved worlds. Never runs during product startup.</summary>
    public static class CityMapCollectionBaker
    {
        public const string SourceScene = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string SceneFolder = "Assets/PolarityBrawl/Scenes/CityMaps";
        public const string ReceiptFolder = "Assets/PolarityBrawl/Settings/CityMaps";
        public const string Recipe = "city-districts-balanced-2";
        public static readonly string[] SceneNames = { "CityDowntown", "CityHarbor", "CityGardens" };
        public static readonly string[] MapIds = { "downtown", "harbor", "gardens" };
        private static readonly Vector2 Spawn = new Vector2(0f, 2f);
        private const float SupportY = 0.12f;

        private sealed class Item
        {
            public RuntimeCollectibleBody Body;
            public DownloadedAssetPlacementMarker Marker;
            public string Kind;
            public float Radius;
            public float Height;
            public float Yaw;
            public Vector2 Position;
            public Vector2 HalfSize;
            public bool KeepRoadClear;
        }

        [MenuItem("Polarity Brawl/City Maps/Bake All Saved Districts")]
        public static void BakeAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("City authoring requires Edit Mode.");
            EnsureFolder(SceneFolder);
            EnsureFolder(ReceiptFolder);
            var sourceHash = HashFile(SourceScene);
            for (var map = 0; map < SceneNames.Length; map++) Bake(map, sourceHash);
            var bakedScenePaths = new HashSet<string>(SceneNames.Select(name =>
                SceneFolder + "/" + name + ".unity"), StringComparer.Ordinal);
            var existing = EditorBuildSettings.scenes.Where(s =>
                s.path != SourceScene && !bakedScenePaths.Contains(s.path)).ToList();
            existing.InsertRange(0, new[] { new EditorBuildSettingsScene(SourceScene, true) }
                .Concat(SceneNames.Select(name => new EditorBuildSettingsScene(SceneFolder + "/" + name + ".unity", true))));
            EditorBuildSettings.scenes = existing.ToArray();
            AssetDatabase.SaveAssets();
            Require(sourceHash == HashFile(SourceScene), "Source RC scene changed during city bake.");
            Debug.Log("PB CITY BAKE OK: 3 saved districts; source=" + sourceHash);
        }

        [MenuItem("Polarity Brawl/City Maps/Bake First Balanced District")]
        public static void BakeDowntown()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("City authoring requires Edit Mode.");
            EnsureFolder(SceneFolder);
            EnsureFolder(ReceiptFolder);
            var hash = HashFile(SourceScene);
            Bake(0, hash);
            AssetDatabase.SaveAssets();
            Require(hash == HashFile(SourceScene), "Source RC changed during city authoring.");
        }

        [MenuItem("Polarity Brawl/City Maps/Refine Saved Downtown Start")]
        public static void RefineDowntownStart()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("City authoring requires Edit Mode.");
            const string recipe = "city-districts-balanced-2-downtown-start-1";
            var path = SceneFolder + "/CityDowntown.unity";
            var receiptPath = ReceiptFolder + "/CityDowntown.json";
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var receipt = JsonUtility.FromJson<MapReceipt>(File.ReadAllText(receiptPath));
            if (receipt.recipe == recipe)
            {
                Validate(scene);
                return;
            }
            Require(receipt.recipe == Recipe, "Downtown start refinement requires the saved balanced recipe.");
            var bodies = Roots<RuntimeCollectibleBody>(scene);
            var physicsBefore = PhysicsAuthoring(scene);
            var originalHashes = new[] { SourceScene, SceneFolder + "/CityHarbor.unity", SceneFolder + "/CityGardens.unity" }
                .ToDictionary(file => file, HashFile);
            var starters = new RuntimeCollectibleBody[16];
            for (var n = 0; n < starters.Length; n++)
            {
                var oldCenter = Spawn + new Vector2((n % 4 - 1.5f) * 1.75f, 3.2f + n / 4 * 1.8f);
                starters[n] = bodies.Single(body => CaptureDiameter(body) <= 1.05f &&
                    body.GetComponent<LivingTrafficAgent>() == null &&
                    Vector2.Distance(new Vector2(body.WorldBounds.center.x, body.WorldBounds.center.z), oldCenter) < .015f);
            }
            Require(starters.Distinct().Count() == 16, "Starter identity is ambiguous.");
            var occupied = bodies.Except(starters).Select(body => body.WorldBounds).ToList();
            for (var n = 0; n < starters.Length; n++)
            {
                var body = starters[n];
                var bounds = body.WorldBounds;
                var radius = n < 8 ? 2.2f : 4.2f;
                var angle = (n % 8 * 45f + (n < 8 ? 22.5f : 0f)) * Mathf.Deg2Rad;
                var center = Spawn + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                var delta = new Vector3(center.x - bounds.center.x, 0, center.y - bounds.center.z);
                var nextBounds = bounds;
                nextBounds.center += delta;
                // This is a saved pose refinement, never a repack of the rest of the city.
                Require(!occupied.Any(other =>
                        Mathf.Abs(other.center.x - nextBounds.center.x) < other.extents.x + nextBounds.extents.x + .12f &&
                        Mathf.Abs(other.center.z - nextBounds.center.z) < other.extents.z + nextBounds.extents.z + .12f),
                    "Starter refinement overlaps an existing object: " + body.StableInstanceId);
                body.transform.position += delta;
                EditorUtility.SetDirty(body.transform);
                occupied.Add(nextBounds);
                var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
                if (marker != null)
                {
                    marker.Configure(marker.Ordinal, marker.PackageId, marker.SourceGuid, marker.SourceAssetPath,
                        marker.SourcePrefab, marker.RouteMicroScene, marker.ArtZone, marker.PlacementRole,
                        marker.SemanticCluster, marker.CompositionLayer, body.transform.position,
                        marker.ManifestYaw, body.transform.position, marker.SourceVisualLocalEuler,
                        marker.VisualLift, marker.UniformScale, marker.TargetCaptureDiameter,
                        marker.NormalizedRendererDimensions, marker.MaterialMappings);
                    EditorUtility.SetDirty(marker);
                }
            }
            Physics.SyncTransforms();
            Validate(scene);
            Require(physicsBefore.SequenceEqual(PhysicsAuthoring(scene)), "Start refinement changed physics settings.");
            foreach (var body in starters)
            {
                var row = receipt.bodies.Single(item => item.stableId == body.StableInstanceId);
                row.position = body.transform.position;
                row.colliderCenter = body.WorldBounds.center;
            }
            receipt.recipe = recipe;
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene, path), "Could not save refined Downtown.");
            File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true) + "\n");
            AssetDatabase.ImportAsset(receiptPath);
            foreach (var original in originalHashes)
                Require(HashFile(original.Key) == original.Value, "Start refinement changed another scene.");
            Debug.Log("PB DOWNTOWN START REFINED: 16 existing starters; all other poses, groups and balance preserved.");
        }

        private static void Bake(int map, string sourceHash)
        {
            var path = SceneFolder + "/" + SceneNames[map] + ".unity";
            // Only task-owned scene bytes are replaced. Existing .meta GUIDs stay stable.
            File.Copy(SourceScene, path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var bindings = Roots<ArenaSceneBindings>(scene).Single();
            // Quiet neutral fill keeps the licensed colors saturated instead of the legacy HDR wash.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.46f, .51f, .57f);
            RenderSettings.ambientIntensity = 1f;
            bindings.sun.color = new Color(1f, .97f, .91f);
            bindings.sun.intensity = 1.05f;
            var groups = Roots<ArenaMicroScene>(scene).OrderBy(x => x.ClusterId, StringComparer.Ordinal).ToArray();
            Require(bindings.collectibleBodies.Count == 479 && groups.Length == 26, "Source scene roster differs from frozen 479/26 contract.");
            var bodies = CityObjectBalanceAuthoring.Apply(scene, MapIds[map]).ToArray();
            bindings.collectibleBodies = bodies.ToList();
            bindings.session.ConfigureCityGameplay(bodies.Length, bodies.ToList());
            var authoredPhysics = PhysicsAuthoring(scene);
            foreach (var group in groups)
                foreach (var renderer in group.SurfacePatch.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == "ArenaPanelSeams_Editable_14m")
                        foreach (var renderer in t.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;

            var mapRoot = new GameObject("CityDistrict_" + MapIds[map]);
            SceneManager.MoveGameObjectToScene(mapRoot, scene);
            mapRoot.AddComponent<CityMapIdentity>().Configure(MapIds[map]);
            bindings.gameplayCamera.gameObject.AddComponent<CityMapCameraProfile>().Configure(bindings.session);
            CityMapSurfaceBuilder.Build(map, mapRoot.transform);

            var items = bodies.Select(body => PrepareItem(body, map)).ToList();
            Place(items, map);
            var districts = Partition(items, 26);
            for (var index = 0; index < districts.Count; index++)
            {
                var members = districts[index].OrderBy(i => CaptureDiameter(i.Body))
                    .ThenBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).ToArray();
                var id = "CITY-" + MapIds[map] + "-" + (index + 1).ToString("00");
                groups[index].Configure(id, "A local city collection route with small targets and future goals.",
                    groups[index].SurfacePatch, members.Select(i => i.Body));
                foreach (var item in members) UpdateMarker(item, id, map);
            }
            Physics.SyncTransforms();
            Validate(scene);
            var receipt = new MapReceipt
            {
                schema = "pb-city-map-v2", recipe = Recipe, mapId = MapIds[map], scene = path,
                balanceCatalogSha256 = CityObjectBalanceAuthoring.CatalogDigest,
                sourceSceneSha256 = sourceHash, supportTopY = SupportY,
                bodyCount = bodies.Length, groupCount = groups.Length,
                livingAgentCount = Roots<LivingTrafficAgent>(scene).Length,
                bodies = items.OrderBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).Select(i => new BodyReceipt
                {
                    stableId = i.Body.StableInstanceId, sourceGuid = i.Marker == null ? CityObjectBalanceAuthoring.For(i.Body).gameplayPrefabGuid : i.Marker.SourceGuid,
                    kind = i.Kind, position = i.Body.transform.position, rotation = i.Body.transform.eulerAngles,
                    colliderCenter = i.Body.WorldBounds.center, colliderSize = i.Body.WorldBounds.size,
                    requiredDiameter = CaptureDiameter(i.Body),
                    group = groups.Single(g => g.Bodies.Contains(i.Body)).ClusterId,
                    living = i.Body.GetComponent<LivingTrafficAgent>() != null
                }).ToArray(),
                balance = bodies.OrderBy(b => b.StableInstanceId, StringComparer.Ordinal)
                    .Select(CityObjectBalanceAuthoring.Inspect).ToArray()
            };
            Require(authoredPhysics.SequenceEqual(PhysicsAuthoring(scene)), "Editor authoring changed source Rigidbody settings.");
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene, path), "Could not save " + path);
            var receiptPath = ReceiptFolder + "/" + SceneNames[map] + ".json";
            File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true) + "\n");
            AssetDatabase.ImportAsset(receiptPath);
            Debug.Log("PB CITY SAVED " + MapIds[map] + ": " + bodies.Length + " bodies; " + receipt.livingAgentCount + " living; " + HashFile(path));
        }

        private static Item PrepareItem(RuntimeCollectibleBody body, int map)
        {
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            var source = (marker == null ? body.StableInstanceId : marker.SourceAssetPath).ToLowerInvariant();
            var row = CityObjectBalanceAuthoring.For(body);
            var kind = row.semanticClass == "ferris-wheel" ? "ferris" :
                row.mobilityClass == "anchored-structure" ? "building" : Classify(source, body);
            var yaw = ((StableHash(body.StableInstanceId) + map) % 4) * 90f;
            // Preserve authored X/Z tilt, changing only the heading around the world support normal.
            var delta = yaw - body.transform.eulerAngles.y;
            body.transform.rotation = Quaternion.AngleAxis(delta, Vector3.up) * body.transform.rotation;
            Physics.SyncTransforms();
            var bounds = body.WorldBounds;
            return new Item
            {
                Body = body, Marker = marker, Kind = kind, Yaw = yaw,
                Radius = Mathf.Sqrt(bounds.extents.x * bounds.extents.x + bounds.extents.z * bounds.extents.z) + 0.12f,
                Height = bounds.size.y, HalfSize = new Vector2(bounds.extents.x, bounds.extents.z),
                KeepRoadClear = row.Anchored
            };
        }

        private static string Classify(string source, RuntimeCollectibleBody body)
        {
            var living = body.GetComponent<LivingTrafficAgent>();
            if (living != null)
                return living.Role == LivingTrafficRole.Person ? "person" : "traffic";
            if (source.Contains("ferris")) return "ferris";
            if (source.Contains("location with environment")) return "exhibit";
            if (source.Contains("mountain")) return "rock-landmark";
            if (source.Contains("building") || source.Contains("house") || source.Contains("warehouse") ||
                source.Contains("factory") || source.Contains("tower") || source.Contains("station")) return "building";
            if (source.Contains("tree") || source.Contains("bush") || source.Contains("flower") ||
                source.Contains("grass") || source.Contains("forest")) return "garden";
            if (source.Contains("boat") || source.Contains("ship") || source.Contains("pier")) return "waterfront";
            if (source.Contains("container") || source.Contains("barrel") || source.Contains("box") ||
                source.Contains("crate") || source.Contains("coal") || source.Contains("rail")) return "cargo";
            if (source.Contains("bench") || source.Contains("chair") || source.Contains("table") ||
                source.Contains("food") || source.Contains("cart") || source.Contains("basket")) return "market";
            return "street-clutter";
        }

        private static void Place(List<Item> items, int map)
        {
            var placed = new List<Item>();
            // A short visible appetite trail starts beside the player in every district.
            var starters = items.Where(i => !i.KeepRoadClear && CaptureDiameter(i.Body) <= 1.05f &&
                    i.Kind != "traffic" && i.Kind != "person")
                .OrderBy(i => StarterPriority(i))
                .ThenBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).Take(16).ToArray();
            Require(starters.Length == 16, "Source has too few immediate edible targets.");
            for (var n = 0; n < starters.Length; n++)
            {
                var row = n / 4;
                var p = Spawn + new Vector2((n % 4 - 1.5f) * 1.75f, 3.2f + row * 1.8f);
                Put(starters[n], p);
                placed.Add(starters[n]);
            }

            var candidates = CandidatePositions(map).ToArray();
            foreach (var item in items.Except(starters).OrderByDescending(i => i.KeepRoadClear)
                         .ThenByDescending(i => i.HalfSize.x * i.HalfSize.y)
                         .ThenBy(i => i.Body.StableInstanceId, StringComparer.Ordinal))
            {
                var best = Vector2.zero;
                var bestScore = float.PositiveInfinity;
                var found = false;
                var rotate = false;
                var preferred = PreferredCenter(item, map);
                foreach (var p in candidates)
                for (var orientation = 0; orientation < 2; orientation++)
                {
                    var half = orientation == 0 ? item.HalfSize : new Vector2(item.HalfSize.y, item.HalfSize.x);
                    if (!WithinBoundaryRect(p, half + Vector2.one * .35f)) continue;
                    if (Vector2.Distance(p, Spawn) < item.Radius + 2.4f) continue;
                    if (item.Height > 3.2f && Vector2.Distance(p, Spawn) < 12f) continue;
                    if (item.KeepRoadClear && !ClearsRoad(map, p, half, .25f)) continue;
                    if (placed.Any(other => Mathf.Abs(p.x - other.Position.x) < half.x + other.HalfSize.x + .2f &&
                            Mathf.Abs(p.y - other.Position.y) < half.y + other.HalfSize.y + .2f)) continue;
                    var score = PlacementScore(item, p, preferred, map);
                    if (item.Kind == "traffic")
                    {
                        var alongX = RoadTangentAlongX(map, p);
                        if (alongX != (half.x >= half.y)) score += 150f;
                    }
                    if (score >= bestScore) continue;
                    bestScore = score;
                    best = p;
                    found = true;
                    rotate = orientation == 1;
                }
                Require(found, "No safe city slot for " + item.Body.StableInstanceId);
                if (rotate)
                {
                    item.Body.transform.rotation = Quaternion.AngleAxis(90, Vector3.up) * item.Body.transform.rotation;
                    Physics.SyncTransforms();
                    item.Yaw = item.Body.transform.eulerAngles.y;
                    item.HalfSize = new Vector2(item.HalfSize.y, item.HalfSize.x);
                }
                Put(item, best);
                placed.Add(item);
            }
        }

        private static IEnumerable<Vector2> CandidatePositions(int map)
        {
            for (var z = -25; z <= 25; z++)
            for (var x = -25; x <= 25; x++)
            {
                var seed = StableHash(map + ":" + x + ":" + z);
                yield return new Vector2(x * 2f + ((seed % 101) / 100f - .5f) * .65f,
                    z * 2f + (((seed / 101) % 101) / 100f - .5f) * .65f);
            }
        }

        private static int StarterPriority(Item item)
        {
            var source = item.Marker == null ? item.Body.StableInstanceId : item.Marker.SourceAssetPath.ToLowerInvariant();
            var ideal = new[] { "coal", "barrel", "basket", "cone", "rock", "stone", "flower", "ball", "mushroom" };
            return ideal.Any(source.Contains) ? 0 : source.Contains("vehicle") || source.Contains("car") ? 2 : 1;
        }

        private static Vector2 PreferredCenter(Item item, int map)
        {
            var h = StableHash(item.Body.StableInstanceId);
            var angle = (h % 360) * Mathf.Deg2Rad;
            var randomRegion = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (14f + (h / 360) % 30);
            if (item.Kind == "exhibit" || item.Kind == "rock-landmark") return randomRegion.normalized * 47f;
            if (item.Kind == "ferris")
                return map == 0 ? new Vector2(26, 27) : map == 1 ? new Vector2(-39, 29) : new Vector2(16, 19);
            if (item.Kind == "building")
            {
                if (map == 0) return new Vector2(new[] { -46f, -22f, 2f, 26f, 46f }[h % 5],
                    new[] { -46f, -22f, 2f, 26f, 46f }[(h / 5) % 5]);
                if (map == 1) return new Vector2(h % 2 == 0 ? -16f : 16f, (h / 2) % 3 * 24f - 24f);
                return randomRegion.normalized * 44f;
            }
            if (item.Kind == "garden")
                return map == 2 ? randomRegion.normalized * (12f + h % 13) :
                    map == 0 ? new Vector2(h % 2 == 0 ? -22 : 26, h % 2 == 0 ? 26 : -22) : new Vector2(-43, (h % 80) - 40);
            if (item.Kind == "waterfront") return map == 1 ? new Vector2(47, (h % 86) - 43) : new Vector2(45, 33);
            if (item.Kind == "cargo") return map == 1 ? new Vector2(20 + h % 19, (h / 19) % 70 - 35) : randomRegion;
            if (item.Kind == "market") return map == 2 ? new Vector2(-14, -14) + randomRegion * .25f :
                map == 0 ? new Vector2(2, 26) + randomRegion * .3f : new Vector2(-16, -22) + randomRegion * .3f;
            return randomRegion;
        }

        private static float PlacementScore(Item item, Vector2 p, Vector2 center, int map)
        {
            var road = CityMapSurfaceBuilder.RoadDistance(map, p);
            var score = (p - center).sqrMagnitude * .10f;
            if (item.Kind == "traffic") score += Mathf.Pow(road - 1.9f, 2) * 24f;
            else if (item.Kind == "person") score += Mathf.Pow(road - 5f, 2) * 5f;
            else if (item.Kind == "building") score += Mathf.Max(0, 5f + item.Radius - road) * 100f;
            else if (item.Radius > 1.4f) score += Mathf.Max(0, 4.2f - road) * 40f;
            else score += Mathf.Pow(road - 5.8f, 2) * .7f;
            if (item.Kind == "ferris") score += (p - center).sqrMagnitude * 20f;
            // Keep the central through route legible, even as small targets invite detours.
            if (Mathf.Abs(p.x) < 1.5f && Mathf.Abs(p.y - 2) < 20f) score += 25f;
            return score;
        }

        private static void Put(Item item, Vector2 point)
        {
            var bounds = item.Body.WorldBounds;
            var delta = new Vector3(point.x - bounds.center.x, SupportY - bounds.min.y, point.y - bounds.center.z);
            item.Body.transform.position += delta;
            Physics.SyncTransforms();
            item.Position = point;
            EditorUtility.SetDirty(item.Body.transform);
        }

        private static bool WithinBoundaryRect(Vector2 p, Vector2 half)
        {
            for (var x = -1; x <= 1; x += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var q = p + new Vector2(x * half.x, z * half.y);
                if (Mathf.Abs(q.x) > 55.5f || Mathf.Abs(q.y) > 55.5f || Mathf.Abs(q.x) + Mathf.Abs(q.y) > 107.5f) return false;
            }
            return true;
        }

        private static bool ClearsRoad(int map, Vector2 p, Vector2 half, float margin)
        {
            if (map == 0)
                return new[] { -34f, -10f, 14f, 38f }.All(axis =>
                    Mathf.Abs(p.x - axis) > half.x + 3.5f + margin &&
                    Mathf.Abs(p.y - axis) > half.y + 3.5f + margin);
            if (map == 1)
                return new[] { -32f, 0f, 32f }.All(axis => Mathf.Abs(p.x - axis) > half.x + 4f + margin) &&
                       Mathf.Abs(p.y - 34f) > half.y + 4f + margin && Mathf.Abs(p.y + 34f) > half.y + 4f + margin;
            if (Mathf.Abs(p.x) <= half.x + 3f + margin || Mathf.Abs(p.y) <= half.y + 3f + margin) return false;
            var near = new Vector2(Mathf.Max(0, Mathf.Abs(p.x) - half.x), Mathf.Max(0, Mathf.Abs(p.y) - half.y)).magnitude;
            var far = new Vector2(Mathf.Abs(p.x) + half.x, Mathf.Abs(p.y) + half.y).magnitude;
            return near > 11f + margin && (far < 26.5f - margin || near > 33.5f + margin);
        }

        private static bool RoadTangentAlongX(int map, Vector2 p)
        {
            if (map == 0)
            {
                var axes = new[] { -34f, -10f, 14f, 38f };
                return axes.Min(a => Mathf.Abs(p.y - a)) < axes.Min(a => Mathf.Abs(p.x - a));
            }
            if (map == 1) return Mathf.Min(Mathf.Abs(p.y - 34f), Mathf.Abs(p.y + 34f)) <
                new[] { -32f, 0f, 32f }.Min(a => Mathf.Abs(p.x - a));
            if (Mathf.Abs(p.magnitude - 30f) < Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y)))
                return Mathf.Abs(p.y) > Mathf.Abs(p.x);
            return Mathf.Abs(p.y) < Mathf.Abs(p.x);
        }

        private static List<List<Item>> Partition(List<Item> items, int count)
        {
            if (count == 1) return new List<List<Item>> { items };
            var rangeX = items.Max(i => i.Position.x) - items.Min(i => i.Position.x);
            var rangeZ = items.Max(i => i.Position.y) - items.Min(i => i.Position.y);
            var ordered = (rangeX >= rangeZ ? items.OrderBy(i => i.Position.x) : items.OrderBy(i => i.Position.y))
                .ThenBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).ToList();
            var leftCount = count / 2;
            var split = Mathf.RoundToInt((float)items.Count * leftCount / count);
            var result = Partition(ordered.Take(split).ToList(), leftCount);
            result.AddRange(Partition(ordered.Skip(split).ToList(), count - leftCount));
            return result;
        }

        private static void UpdateMarker(Item item, string route, int map)
        {
            var m = item.Marker;
            if (m == null) return;
            m.Configure(m.Ordinal, m.PackageId, m.SourceGuid, m.SourceAssetPath, m.SourcePrefab,
                route, MapIds[map], item.Kind, route, item.Height > 3.2f ? "future-landmark" : "route-target",
                item.Body.transform.position, item.Body.transform.eulerAngles.y, item.Body.transform.position,
                m.SourceVisualLocalEuler, m.VisualLift, m.UniformScale, m.TargetCaptureDiameter,
                m.NormalizedRendererDimensions, m.MaterialMappings);
            EditorUtility.SetDirty(m);
        }

        [MenuItem("Polarity Brawl/City Maps/Validate All Saved Districts")]
        public static void ValidateAll()
        {
            var source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            var sourceHash = HashFile(SourceScene);
            var sourceRoster = LivingRoster(source);
            foreach (var name in SceneNames)
            {
                var scene = EditorSceneManager.OpenScene(SceneFolder + "/" + name + ".unity", OpenSceneMode.Single);
                var authoredPhysics = PhysicsAuthoring(scene);
                if (name == "CityDowntown") Validate(scene);
                else
                {
                    // Retained source districts are disabled and deliberately keep their old
                    // rigs. Validate saved content, not readiness of the new motion lifecycle.
                    CityObjectBalanceAuthoring.Validate(scene, name == "CityHarbor" ? "harbor" : "gardens", false);
                    foreach (var root in scene.GetRootGameObjects())
                    foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                        Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) == 0,
                            "Missing script in retained district: " + transform.name);
                }
                Require(authoredPhysics.SequenceEqual(PhysicsAuthoring(scene)), "Validation changed Rigidbody settings: " + name);
                var receipt = JsonUtility.FromJson<MapReceipt>(File.ReadAllText(ReceiptFolder + "/" + name + ".json"));
                Require(receipt.sourceSceneSha256 == sourceHash ||
                    DowntownMotionMigration.MatchesHistoricalClassicSource(receipt.sourceSceneSha256),
                    "City historical source is not bound by the in-place migration: " + name);
                Require(sourceRoster.SequenceEqual(LivingRoster(scene)), "City living roster differs from the current source: " + name);
                Require(!scene.isDirty, "Validation modified " + name);
                Debug.Log("PB CITY SAVED CONTENT VALIDATION OK " + name + " living=" + sourceRoster.Length + " balancedBodies=" + authoredPhysics.Length + " historicalSource=" + receipt.sourceSceneSha256 + " currentMotionChecked=" + (name == "CityDowntown"));
            }
        }

        private static string[] LivingRoster(Scene scene) => Roots<LivingTrafficAgent>(scene)
            .Select(agent => agent.StableInstanceId + ":" + agent.Role + ":" + agent.CoordinatorOrder)
            .OrderBy(value => value, StringComparer.Ordinal).ToArray();

        private static string[] PhysicsAuthoring(Scene scene) => Roots<RuntimeCollectibleBody>(scene)
            .Select(body => body.StableInstanceId + ":" + Regex.Replace(
                EditorJsonUtility.ToJson(body.GetComponent<Rigidbody>()),
                "\"instanceID\"\\s*:\\s*-?[0-9]+", "\"instanceID\":0"))
            .OrderBy(value => value, StringComparer.Ordinal).ToArray();

        // Runtime RequiredCaptureDiameter initializes the motor and grounded physics policy.
        // Editor authoring must read the frozen definition without entering that lifecycle.
        private static float CaptureDiameter(RuntimeCollectibleBody body)
        {
            if (body.RequiredCaptureDiameterOverride > 0f) return body.RequiredCaptureDiameterOverride;
            var definition = body.GetComponent<CollectibleAuthoring>().definition;
            return definition.requiredCaptureDiameter > 0f ? definition.requiredCaptureDiameter :
                Mathf.Max(definition.normalizedDimensions.x, definition.normalizedDimensions.z);
        }

        public static void Validate(Scene scene)
        {
            var bindings = Roots<ArenaSceneBindings>(scene).Single();
            bindings.ValidateOrThrow();
            var bodies = bindings.collectibleBodies;
            var groups = Roots<ArenaMicroScene>(scene);
            var markers = Roots<DownloadedAssetPlacementMarker>(scene);
            var mapId = Roots<CityMapIdentity>(scene).Single().MapId;
            var expectedCount = CityObjectBalanceAuthoring.ExpectedCount(mapId);
            Require(bodies.Count == expectedCount && bodies.Select(b => b.StableInstanceId).Distinct().Count() == expectedCount, "City body identity mismatch.");
            Require(markers.Select(m => m.SourceGuid).Distinct().Count() == markers.Length, "City imported identity mismatch.");
            Require(groups.Length == 26 && groups.Sum(g => g.Bodies.Count) == expectedCount, "City replenishment mismatch.");
            CityObjectBalanceAuthoring.Validate(scene, mapId);
            Require(Roots<LivingTrafficCoordinator>(scene).Length == 1, "City has duplicated/missing traffic coordinator.");
            Require(Roots<CityMapIdentity>(scene).Length == 1, "City map identity missing.");
            Roots<CityMapIdentity>(scene).Single().ValidateOrThrow();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                    Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) == 0,
                        "Missing script: " + transform.name);
            foreach (var body in bodies)
            {
                var bounds = body.WorldBounds;
                Require(IsFinite(bounds.center) && IsFinite(bounds.size), "Non-finite bounds: " + body.StableInstanceId);
                Require(Mathf.Abs(bounds.min.y - SupportY) <= .022f, "Unsupported body: " + body.StableInstanceId + " bottom=" + bounds.min.y);
                Require(WithinBoundaryRect(new Vector2(bounds.center.x, bounds.center.z),
                    new Vector2(bounds.extents.x, bounds.extents.z)),
                    "Body outside city boundary: " + body.StableInstanceId);
                if (CityObjectBalanceAuthoring.For(body).Anchored)
                    Require(ClearsRoad(Array.IndexOf(MapIds, mapId), new Vector2(bounds.center.x, bounds.center.z),
                        new Vector2(bounds.extents.x, bounds.extents.z), .2f), "Fixed object blocks a road: " + body.StableInstanceId +
                        " center=" + bounds.center + " size=" + bounds.size);
                foreach (var renderer in body.GetComponentsInChildren<Renderer>(true))
                    foreach (var material in renderer.sharedMaterials)
                        Require(material != null && material.shader != null && material.shader.name != "Hidden/InternalErrorShader",
                            "Missing/error material: " + body.StableInstanceId);
            }
            for (var i = 0; i < bodies.Count; i++)
            for (var j = i + 1; j < bodies.Count; j++)
            {
                var a = bodies[i].WorldBounds;
                var b = bodies[j].WorldBounds;
                if (!a.Intersects(b)) continue;
                // Exact primitive penetration, not just the rotated world AABB.
                foreach (var ca in bodies[i].GetComponentsInChildren<Collider>().Where(c => c.enabled))
                foreach (var cb in bodies[j].GetComponentsInChildren<Collider>().Where(c => c.enabled))
                    if (Physics.ComputePenetration(ca, ca.transform.position, ca.transform.rotation,
                            cb, cb.transform.position, cb.transform.rotation, out _, out var distance))
                        Require(distance <= .02f, "Authored city overlap: " + bodies[i].StableInstanceId + " / " + bodies[j].StableInstanceId);
            }
            var nearby = bodies.Count(b => CaptureDiameter(b) <= 1.05f &&
                Vector2.Distance(new Vector2(b.WorldBounds.center.x, b.WorldBounds.center.z), Spawn) < 11f);
            Require(nearby >= 16, "Spawn appetite trail incomplete.");
            var startValue = bodies.Where(b => b.GetComponent<LivingTrafficAgent>() == null && CaptureDiameter(b) <= 1.05f &&
                Vector2.Distance(new Vector2(b.WorldBounds.center.x, b.WorldBounds.center.z), Spawn) < 11f)
                .Sum(b => b.GetComponent<CollectibleAuthoring>().definition.value);
            Require(startValue >= 30, "Nearby ordinary targets cannot reach the second level.");
        }

        public static T[] Roots<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
        private static bool WithinBoundary(Vector2 p, float radius) => Mathf.Abs(p.x) + radius <= 55.5f &&
            Mathf.Abs(p.y) + radius <= 55.5f && Mathf.Abs(p.x) + Mathf.Abs(p.y) + radius * 1.414214f <= 107.5f;
        private static bool IsFinite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
            float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
        private static int StableHash(string value)
        {
            unchecked { uint h = 2166136261; foreach (var c in value) { h ^= c; h *= 16777619; } return (int)(h & 0x7fffffff); }
        }
        public static string HashFile(string path)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }
        public static void EnsureFolder(string folder)
        {
            var bits = folder.Split('/');
            for (var i = 1; i < bits.Length; i++)
            {
                var parent = string.Join("/", bits.Take(i));
                var path = parent + "/" + bits[i];
                if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, bits[i]);
            }
        }
        private static void Require(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); }

        [Serializable] private sealed class MapReceipt
        {
            public string schema, recipe, mapId, scene, sourceSceneSha256, balanceCatalogSha256;
            public float supportTopY;
            public int bodyCount, groupCount, livingAgentCount;
            public BodyReceipt[] bodies;
            public CityObjectBalanceAuthoring.BalanceReceipt[] balance;
        }
        [Serializable] private sealed class BodyReceipt
        {
            public string stableId, sourceGuid, kind, group;
            public Vector3 position, rotation, colliderCenter, colliderSize;
            public float requiredDiameter;
            public bool living;
        }
    }
}
