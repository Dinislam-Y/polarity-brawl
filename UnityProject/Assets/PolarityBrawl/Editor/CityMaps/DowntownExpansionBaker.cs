using System;
using System.Collections.Generic;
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
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Saved, Downtown-only authoring. Reuses licensed models and existing physics.</summary>
    public static class DowntownExpansionBaker
    {
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        public const string AssetRoot = "Assets/PolarityBrawl/Art/Project/DowntownExpansion";
        public const string DefinitionRoot = "Assets/PolarityBrawl/Settings/CityMaps/DowntownExpansion";
        public const string PrefabRoot = "Assets/PolarityBrawl/Prefabs/Gameplay/DowntownExpansion";
        public const string ReceiptPath = "Assets/PolarityBrawl/Settings/CityMaps/DowntownExpansion.json";
        private const string BaselineCommit = "c15a6a96be59bbf27c908713f564631ff6874f99";
        private const string BaselineSceneHash = "398e6b5e2a51f0349cea857af3b697654739b1764bd25b1a76a94f25f55f781a";
        public static readonly float LayoutScale = Mathf.Sqrt(2f);
        public static readonly float HalfExtent = 56f * LayoutScale;
        private static readonly float[] Axes = { -34f, -10f, 14f, 38f };
        private static readonly Vector2[] Courts = { new Vector2(-30f,35f), new Vector2(34f,-30f), new Vector2(-65f,0f), new Vector2(0f,65f) };
        private static readonly int[] Rewards = { 2, 4, 6, 10, 16, 24, 34, 46, 64, 88, 118, 160 };
        private static readonly Vector2 Spawn = new Vector2(0f, 2f);
        private const float SupportY = .12f;
        private static readonly Dictionary<string, Material> Variants = new Dictionary<string, Material>();
        private static readonly string[] StallNames =
            { "Market_Canopy_Green", "Market_Canopy_Red", "Market_Tile_Green", "Market_Tile_Gold" };

        private sealed class Item
        {
            public RuntimeCollectibleBody Body;
            public string Source, Kind, Zone;
            public Vector2 Preferred, Position, Half;
            public Vector3 CenterOffset;
            public bool Building, Vehicle, Starter;
            public float Yaw;
            public RigidbodyConstraints SavedConstraints;
        }

        [Serializable] public sealed class Receipt
        {
            public string schema = "pb-downtown-expansion-v1";
            public string baselineSceneSha256, sceneSha256, recipe = "downtown-double-area-independent-props-1";
            public float baselineArea, area, layoutScale;
            public int bodyCount, livingCount, groupCount;
            public string[] excludedIds;
            public BodyRow[] bodies;
        }
        [Serializable] public sealed class BodyRow
        {
            public string id, source, family, zone, group, definition;
            public Vector3 position, rotation, scale, visualSize, colliderCenter, colliderSize;
            public float footprint, mass;
            public int valueHalfUnits, tier;
            public bool anchored, living;
        }
        [Serializable] private sealed class SeparatedSources { public SeparatedSource[] assets; }
        [Serializable] private sealed class SeparatedSource { public string name; public SourceMaterial[] materials; }
        [Serializable] private sealed class SourceMaterial { public string name; public float[] rgba; }

        [MenuItem("Polarity Brawl/City Maps/Bake Doubled Downtown")]
        public static void Bake()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Downtown authoring requires Edit Mode.");
            var baseline = ReadBaselineScene();
            var protectedPaths = new[] { CityMapCollectionBaker.SourceScene,
                CityMapCollectionBaker.SceneFolder + "/CityHarbor.unity", CityMapCollectionBaker.SceneFolder + "/CityGardens.unity" };
            var protectedHashes = protectedPaths.ToDictionary(p => p, CityMapCollectionBaker.HashFile);
            File.WriteAllBytes(ScenePath, baseline);
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceSynchronousImport);
            foreach (var folder in new[] { AssetRoot + "/Materials", DefinitionRoot, PrefabRoot })
                CityMapCollectionBaker.EnsureFolder(folder);
            Variants.Clear();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
            Require(bindings.collectibleBodies.Count == 363, "Unexpected baseline city roster.");
            var groups = CityMapCollectionBaker.Roots<ArenaMicroScene>(scene).OrderBy(g => g.ClusterId).ToArray();
            var actorRoot = new GameObject("Downtown_Independent_City_Objects").transform;
            SceneManager.MoveGameObjectToScene(actorRoot.gameObject, scene);
            var original = bindings.collectibleBodies.ToArray();
            var excluded = new List<string>();
            var items = new List<Item>();
            var compoundPlaces = new List<(string kind, Vector2 position)>();
            foreach (var body in original)
            {
                var row = CityObjectBalanceAuthoring.For(body);
                var p = new Vector2(body.transform.position.x, body.transform.position.z) * LayoutScale;
                var kind = row.sourcePath.Contains("Resource_Rock_3") ? "rock-scatter" : row.semanticClass;
                if (kind == "small-stone" || kind == "grass-tuft" || kind == "coal-pile" || kind == "fountain" ||
                    body.Collectible.definition.value < 2 ||
                    Mathf.Max(body.WorldBounds.size.x, body.WorldBounds.size.y, body.WorldBounds.size.z) < .60f)
                {
                    excluded.Add(body.StableInstanceId);
                    Object.DestroyImmediate(body.gameObject);
                    continue;
                }
                if (kind == "rock-scatter" || kind == "crate-stack" || kind == "logs" || kind == "campfire-logs" || kind == "felled-trees" ||
                    kind == "cafe-seating-with-umbrella")
                {
                    compoundPlaces.Add((kind, p));
                    excluded.Add(body.StableInstanceId);
                    Object.DestroyImmediate(body.gameObject);
                    continue;
                }
                // Saved scene objects are detached before enlarging any scenery parent.
                Unpack(body.gameObject);
                body.transform.SetParent(actorRoot, true);
                if (row.mobilityClass == "vegetation") body.ConfigureGroundedMobility(GroundedMobility.Movable);
                items.Add(MakeItem(body, row.sourcePath, kind, p));
            }
            ExpandGround(bindings, scene);
            foreach (var item in items.Where(i => i.Building)) OrientFacade(item);

            var crate = MakeSourcePrefab("SingleCrate", "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/Crate.fbx",
                .62f, false, .8f, "crate");
            var log = MakeExistingPartPrefab("SingleTimber", "Assets/PolarityBrawl/Prefabs/Gameplay/CompositeParts/PB_Composite_Logs_Element_01.prefab",
                1.8f, true, 1f, "timber");
            var rock = MakeExistingPartPrefab("SingleRock", "Assets/PolarityBrawl/Prefabs/Gameplay/CompositeParts/PB_Composite_Rock_Group_Element_01.prefab",
                1.4f, true, 1.4f, "boulder");
            var pine = MakeExistingPartPrefab("SingleCutTimber", "Assets/PolarityBrawl/Prefabs/Gameplay/CompositeParts/PB_Composite_Resource_PineTree_Group_Cut_Element_01.prefab",
                1.6f, true, 1f, "timber");
            var stalls = StallNames.Select(n => MakeSourcePrefab(n, AssetRoot + "/Models/" + n + ".fbx",
                2.3f, false, 2.4f, "market-stall")).ToArray();
            var chair = MakeSourcePrefab("Cafe_Chair", AssetRoot + "/Models/Cafe_Chair.fbx", 1f, false, .8f, "cafe-chair");
            var umbrella = MakeSourcePrefab("Cafe_Umbrella", AssetRoot + "/Models/Cafe_Umbrella.fbx", 2.5f, false, 1.6f, "cafe-umbrella");
            var serial = 0;
            foreach (var place in compoundPlaces)
            {
                // The source cafe is two chairs plus a parasol, not a table.
                if (place.kind == "cafe-seating-with-umbrella")
                {
                    AddPrefab(items, chair, "cafe-chair-" + serial++, place.position + new Vector2(-2f,0f), actorRoot,"cafe-court");
                    AddPrefab(items, chair, "cafe-chair-" + serial++, place.position + new Vector2(2f,0f), actorRoot,"cafe-court");
                    AddPrefab(items, umbrella, "cafe-umbrella-" + serial++, place.position + new Vector2(0f,4f), actorRoot,"cafe-court");
                    continue;
                }
                // Separate existing pieces at ground level; no shared score or stacked supports.
                var source = place.kind == "rock-scatter" ? rock : (place.kind == "logs" || place.kind == "campfire-logs") ? log : place.kind == "felled-trees" ? pine : crate;
                var count = place.kind == "rock-scatter" ? 2 : place.kind == "logs" ? 7 : place.kind == "felled-trees" ? 5 : 4;
                for (var n = 0; n < count; n++)
                    AddPrefab(items, source, "split-" + serial++, place.position + new Vector2(n % 3 * 2.5f, n / 3 * 2.5f), actorRoot, "service-yard");
            }

            // Explicit comfortable start: individual substantial props with at least one point each.
            // No hidden tiny rocks are needed to get out of level one.
            foreach (var item in items.Where(i => (i.Preferred / LayoutScale - Spawn).magnitude < 5.5f).ToArray())
                item.Preferred += new Vector2(9f, 0f);
            for (var n = 0; n < 16; n++)
            {
                var angle = (n % 8 * 45f + (n < 8 ? 22.5f : 0f)) * Mathf.Deg2Rad;
                var p = Spawn + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (n < 8 ? 2.2f : 4.2f);
                var item = AddPrefab(items, crate, "starter-" + n.ToString("00"), p, actorRoot, "central-plaza");
                item.Starter = true;
            }

            // Repeated architecture shares meshes and scale, but faces the camera and gains color variation.
            var buildings = items.Where(i => i.Building && i.Kind != "ferris-wheel").ToArray();
            foreach (var item in buildings)
            {
                var copy = Clone(item, "building-" + serial++, actorRoot);
                copy.Preferred += new Vector2((serial % 2 == 0 ? 1 : -1) * 13f, (serial % 3 - 1) * 12f);
                items.Add(copy);
            }
            var people = items.Where(i => i.Body.GetComponent<LivingTrafficAgent>()?.Role == LivingTrafficRole.Person).ToArray();
            foreach (var item in people)
            {
                var copy = Clone(item, "person-" + serial++, actorRoot);
                copy.Preferred = new Vector2(-item.Preferred.y, item.Preferred.x);
                items.Add(copy);
            }
            var cars = items.Where(i => i.Vehicle && i.Body.Collectible.definition.requiredCaptureDiameter < 6f).Take(18).ToArray();
            foreach (var item in cars)
            {
                var copy = Clone(item, "traffic-" + serial++, actorRoot);
                copy.Preferred = -item.Preferred;
                items.Add(copy);
            }

            // Four distinctive market courts and their independent cargo, off the traffic carriageways.
            var courts = Courts;
            for (var c = 0; c < courts.Length; c++)
            {
                for (var n = 0; n < 4; n++)
                {
                    var p = courts[c] + new Vector2((n % 2 - .5f) * 9f, (n / 2 - .5f) * 9f);
                    AddPrefab(items, stalls[(n + c) % stalls.Length], "market-" + serial++, p, actorRoot, "market-court-" + c);
                }
                for (var n = 0; n < 12; n++)
                    AddPrefab(items, crate, "market-crate-" + serial++, courts[c] + new Vector2((n % 4 - 1.5f) * 2f, (n / 4 - 1) * 2f), actorRoot, "market-court-" + c);
            }

            // Small-to-medium appetite trails join every block. Large props remain goals with open fronts.
            var props = items.Where(i => !i.Building && !i.Vehicle && i.Body.GetComponent<LivingTrafficAgent>() == null &&
                !i.Starter && !new[] { "market-stall", "boat", "surfboard", "towel", "tent-low", "tent-tall", "horse", "snowman", "christmas-ball", "wreath", "star-decoration", "campfire-logs", "camp-rack", "cauldron" }.Contains(i.Kind) && i.Body.Collectible.definition.requiredCaptureDiameter < 5.5f).ToArray();
            for (var n = 0; n < props.Length && n < 200; n++)
            {
                var copy = Clone(props[n], "street-prop-" + serial++, actorRoot);
                copy.Preferred = new Vector2(-copy.Preferred.y, copy.Preferred.x);
                items.Add(copy);
            }
            for (var z = -65; z <= 65; z += 13)
            for (var x = -65; x <= 65; x += 13)
            {
                if (new Vector2(x, z).magnitude < 9f) continue;
                AddPrefab(items, (x + z) % 3 == 0 ? log : crate, "route-" + serial++, new Vector2(x, z), actorRoot, "street-trail");
            }

            Place(items, ReadBoundary(bindings.session), bindings.gameplayCamera);
            // Reserve the previous packing positions, then omit exposed-water wells
            // without moving the rest of the city or renumbering its stable actors.
            foreach(var item in items.Where(i=>i.Kind=="well").ToArray())
            {
                excluded.Add(item.Body.StableInstanceId);
                Object.DestroyImmediate(item.Body.gameObject);
                items.Remove(item);
            }
            RepairEnclosedPedestrianStarts(items.Select(i => i.Body).ToArray(), ReadBoundary(bindings.session));
            foreach (var item in items)
                item.Position = new Vector2(item.Body.transform.position.x, item.Body.transform.position.z);
            var ordered = items.OrderBy(i => i.Position.x).ThenBy(i => i.Position.y).ToArray();
            for (var n = 0; n < groups.Length; n++)
            {
                var start = n * ordered.Length / groups.Length;
                var end = (n + 1) * ordered.Length / groups.Length;
                groups[n].Configure("DX-" + (n + 1).ToString("00"), "Independent city objects along a connected collection route.",
                    groups[n].SurfacePatch, ordered.Skip(start).Take(end - start).Select(i => i.Body));
                EditorUtility.SetDirty(groups[n]);
            }
            var living = items.Select(i => i.Body.GetComponent<LivingTrafficAgent>()).Where(a => a != null)
                .OrderBy(a => a.GetComponent<RuntimeCollectibleBody>().StableInstanceId, StringComparer.Ordinal).ToArray();
            for (var n = 0; n < living.Length; n++)
            {
                var a = living[n];
                a.Configure(n, a.Role, a.GetComponent<RuntimeCollectibleBody>(), a.GetComponent<Rigidbody>(), a.VisualPivot, a.MotionRig);
                a.ConfigureAuthoredBalance();
                EditorUtility.SetDirty(a);
            }
            var coordinator = CityMapCollectionBaker.Roots<LivingTrafficCoordinator>(scene).Single();
            coordinator.ConfigureDowntownRoster(living.Count(a => a.Role == LivingTrafficRole.Vehicle), living.Count(a => a.Role == LivingTrafficRole.Person));
            coordinator.Configure(living, coordinator.ObstacleMask);
            bindings.collectibleBodies = items.Select(i => i.Body).ToList();
            bindings.session.ConfigureCityGameplay(items.Count, bindings.collectibleBodies);
            EditorUtility.SetDirty(bindings); EditorUtility.SetDirty(bindings.session); EditorUtility.SetDirty(coordinator);
            Physics.SyncTransforms();
            Validate(scene);
            Require(items.All(i=>i.Body.Body.constraints==i.SavedConstraints),"Authoring changed a saved Rigidbody constraint policy.");
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene, ScenePath), "Could not save doubled Downtown.");
            AssetDatabase.SaveAssets();
            var receipt = new Receipt
            {
                baselineSceneSha256 = BaselineSceneHash, sceneSha256 = CityMapCollectionBaker.HashFile(ScenePath),
                baselineArea = 12512f, area = BoundaryArea(bindings.session), layoutScale = LayoutScale,
                bodyCount = items.Count, livingCount = living.Length, groupCount = groups.Length,
                excludedIds = excluded.ToArray(), bodies = items.OrderBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).Select(i => Describe(i, groups)).ToArray()
            };
            File.WriteAllText(ReceiptPath, JsonUtility.ToJson(receipt, true) + "\n");
            AssetDatabase.ImportAsset(ReceiptPath);
            foreach (var pair in protectedHashes) Require(CityMapCollectionBaker.HashFile(pair.Key) == pair.Value, "Changed a different city: " + pair.Key);
            Debug.Log($"PB DOUBLED DOWNTOWN SAVED: area={receipt.area:F3}; bodies={items.Count}; living={living.Length}; independent sources; sha={receipt.sceneSha256}");
        }

        public static void PreviewEnclosedPedestrianStartRepair()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
            var position = RepairEnclosedPedestrianStarts(bindings.collectibleBodies.ToArray(), ReadBoundary(bindings.session));
            var output = Environment.GetEnvironmentVariable("PB_PEDESTRIAN_START_OUTPUT");
            if (!string.IsNullOrEmpty(output)) File.WriteAllText(output, string.Join("\n", position.Select(p => p.Key + "=" + p.Value.ToString("F8", System.Globalization.CultureInfo.InvariantCulture))));
            Debug.Log("PB repaired resident start preview: " + position);
            // The preview is read-only on disk. The normal baker above persists
            // this same correction when recreating Downtown from its sources.
        }

        private static Dictionary<string, Vector3> RepairEnclosedPedestrianStarts(RuntimeCollectibleBody[] bodies, ConvexArenaBoundary boundary)
        {
            // The northern saved start is enclosed by solids. Southwest starts
            // were superseded by the accepted stadium and must remain authored.
            var repaired = new Dictionary<string, Vector3>();
            foreach (var id in new[] { "dx-person-95" })
            {
                var person = bodies.Single(b => b.StableInstanceId == id);
                Physics.SyncTransforms();
                var origin = person.transform.position;
                var bounds = person.WorldBounds;
                var hits = new Collider[128];
                for (var radius = 0f; radius <= 18f && !repaired.ContainsKey(id); radius += .5f)
                for (var angle = 0; angle < (radius == 0f ? 1 : 64); angle++)
                {
                    var radians = angle * (Mathf.PI * 2f / 64f);
                    var position = origin + new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians)) * radius;
                    // Prefer the connected inner city, never move this resident
                    // farther toward the map perimeter just to find empty space.
                    if (position.x * position.x + position.z * position.z > origin.x * origin.x + origin.z * origin.z + .001f ||
                        boundary.SignedDistance(new Float2(position.x, position.z)) < 3f) continue;
                    var centre = position + (bounds.center - origin);
                    var count = Physics.OverlapBoxNonAlloc(centre, new Vector3(2.1f, bounds.extents.y, 2.1f), hits,
                        Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore);
                    if (count == hits.Length) continue;
                    var blocked = false;
                    for (var hit = 0; hit < count; hit++)
                    {
                        var collider = hits[hit];
                        if (collider == null || collider.attachedRigidbody == person.Body || collider.bounds.max.y <= SupportY + .025f) continue;
                        blocked = true; break;
                    }
                    if (blocked) continue;
                    person.transform.position = position;
                    var marker = person.GetComponent<DownloadedAssetPlacementMarker>();
                    if (marker != null)
                    {
                        marker.Configure(marker.Ordinal, marker.PackageId, marker.SourceGuid, marker.SourceAssetPath,
                            marker.SourcePrefab, marker.RouteMicroScene, marker.ArtZone, marker.PlacementRole,
                            marker.SemanticCluster, marker.CompositionLayer, marker.ManifestPosition, marker.ManifestYaw,
                            position, marker.SourceVisualLocalEuler, marker.VisualLift, marker.UniformScale,
                            marker.TargetCaptureDiameter, marker.NormalizedRendererDimensions, marker.MaterialMappings);
                        EditorUtility.SetDirty(marker);
                    }
                    EditorUtility.SetDirty(person.transform); EditorUtility.SetDirty(person);
                    Physics.SyncTransforms();
                    repaired.Add(id, position);
                    break;
                }
                if (!repaired.ContainsKey(id)) throw new InvalidOperationException("No nearby open authored start for " + id);
            }
            return repaired;
        }

        private static void ExpandGround(ArenaSceneBindings bindings, Scene scene)
        {
            foreach (var t in new[] { bindings.arenaSupport, bindings.curb, bindings.lagoonApron })
            {
                // Retain unrelated nested source content at its existing world scale.
                var children = t.Cast<Transform>().ToArray();
                foreach (var child in children) child.SetParent(null, true);
                t.localScale = Vector3.Scale(t.localScale, new Vector3(LayoutScale, 1f, LayoutScale));
                foreach (var child in children) child.SetParent(t, true);
                EditorUtility.SetDirty(t);
            }
            var surface = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                .Single(t => t.name == "CitySurfaces_Downtown");
            surface.localScale = new Vector3(LayoutScale, 1f, LayoutScale);
            // A one-sided plane loses manifold contacts once a tipping object's centre
            // crosses it. A deep solid support keeps the actual rim pivot stable; the
            // contact modifier still opens the same visible circle for eligible objects.
            var oldSupport = bindings.supportCollider;
            Physics.SyncTransforms();
            var supportBounds = oldSupport.bounds;
            oldSupport.enabled = false;
            var solidSupport = oldSupport.gameObject.AddComponent<BoxCollider>();
            solidSupport.sharedMaterial = oldSupport.sharedMaterial;
            var supportScale = solidSupport.transform.lossyScale;
            solidSupport.center = solidSupport.transform.InverseTransformPoint(new Vector3(supportBounds.center.x,SupportY-20f,supportBounds.center.z));
            solidSupport.size = new Vector3(supportBounds.size.x/supportScale.x,40f/supportScale.y,supportBounds.size.z/supportScale.z);
            bindings.supportCollider = solidSupport;
            bindings.contactModifier.Configure(solidSupport);
            EditorUtility.SetDirty(oldSupport); EditorUtility.SetDirty(solidSupport); EditorUtility.SetDirty(bindings.contactModifier);
            var saved = new SerializedObject(bindings.session);
            saved.FindProperty("supportCollider").objectReferenceValue = solidSupport;
            saved.FindProperty("enforceConservativeCaptureFit").boolValue = true;
            var boundary = saved.FindProperty("boundaryVertices");
            for (var n = 0; n < boundary.arraySize; n++) boundary.GetArrayElementAtIndex(n).vector2Value *= LayoutScale;
            saved.ApplyModifiedPropertiesWithoutUndo();
            // The original blue lagoon apron reads as water: give this city a neutral ground surround.
            foreach (var renderer in bindings.lagoonApron.GetComponentsInChildren<Renderer>(true))
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => SolidSurround(m)).ToArray();
            bindings.gameplayCamera.backgroundColor = new Color(.24f, .29f, .28f);
            EditorUtility.SetDirty(surface); EditorUtility.SetDirty(bindings.gameplayCamera);
        }

        private static Material SolidSurround(Material source)
        {
            var path = AssetRoot + "/Materials/CitySurround.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) { material = new Material(source); AssetDatabase.CreateAsset(material, path); }
            // The surround passes beneath the real cavity and must share its floor cutout.
            material.shader = Shader.Find(ApertureVisualContract.MaskedSurfaceShaderName);
            var color = new Color(.25f, .30f, .28f);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Item MakeItem(RuntimeCollectibleBody body, string source, string kind, Vector2 preferred)
        {
            var a = body.GetComponent<LivingTrafficAgent>();
            var item = new Item { Body = body, Source = source, Kind = kind, Preferred = preferred, Zone = "existing-city",
                Building = body.IsAnchoredWhileGrounded && (body.Collectible.definition.semanticRole == "anchored-structure" || kind == "ferris-wheel"),
                Vehicle = a != null && a.Role == LivingTrafficRole.Vehicle, Yaw = body.transform.eulerAngles.y, SavedConstraints = body.Body.constraints };
            Measure(item);
            return item;
        }

        private static void Measure(Item item)
        {
            Physics.SyncTransforms();
            var bounds = item.Body.WorldBounds;
            item.Half = new Vector2(bounds.extents.x, bounds.extents.z);
            item.CenterOffset = bounds.center - item.Body.transform.position;
        }

        private static Item Clone(Item source, string id, Transform parent)
        {
            var copy = Object.Instantiate(source.Body.gameObject, parent);
            copy.name = "DX_" + id;
            var body = copy.GetComponent<RuntimeCollectibleBody>();
            body.Configure("dx-" + id, body.CapturePolicy, body.Body, body.Collectible, body.RequiredCaptureDiameterOverride);
            var result = MakeItem(body, source.Source, source.Kind, source.Preferred);
            result.Zone = "expanded-" + source.Zone;
            result.Building = source.Building;
            return result;
        }

        private static Item AddPrefab(List<Item> items, GameObject prefab, string id, Vector2 position, Transform parent, string zone)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            var body = go.GetComponent<RuntimeCollectibleBody>();
            body.Configure("dx-" + id, CapturePolicy.PhysicalAperture, body.Body, body.Collectible, body.RequiredCaptureDiameterOverride);
            go.name = "DX_" + id;
            var item = MakeItem(body, AssetDatabase.GetAssetPath(prefab), body.Collectible.definition.semanticClass, position);
            item.Zone = zone;
            items.Add(item);
            return item;
        }

        private static GameObject MakeSourcePrefab(string name, string source, float size, bool longest, float mass, string kind)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(source);
            Require(model != null, "Missing approved source " + source);
            var root = new GameObject("DX_" + name);
            var visual = Object.Instantiate(model, root.transform);
            visual.name = "SourceVisual";
            var sourceReceipt = JsonUtility.FromJson<SeparatedSources>(File.ReadAllText(AssetRoot + "/SeparatedSources.json"));
            var recipe = sourceReceipt.assets.SingleOrDefault(r => r.name == name);
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>())
            {
                var mats = renderer.sharedMaterials;
                for (var n = 0; n < mats.Length; n++)
                {
                    var color = new Color(.56f, .35f, .16f);
                    var materialName = mats[n] != null ? mats[n].name : "Wood";
                    var entry = recipe?.materials.FirstOrDefault(m => materialName == m.name || materialName.StartsWith(m.name + ".", StringComparison.Ordinal));
                    if (entry != null) color = new Color(entry.rgba[0], entry.rgba[1], entry.rgba[2], entry.rgba[3]).gamma;
                    mats[n] = SourceMaterialFor(name + "_" + n, color);
                }
                renderer.sharedMaterials = mats;
            }
            return FinishPrefab(root, name, size, longest, mass, kind);
        }

        private static GameObject MakeExistingPartPrefab(string name, string source, float size, bool longest, float mass, string kind)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(source);
            Require(model != null, "Missing separated existing source " + source);
            var root = Object.Instantiate(model);
            root.name = "DX_" + name;
            Unpack(root);
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            return FinishPrefab(root, name, size, longest, mass, kind);
        }

        private static GameObject FinishPrefab(GameObject root, string name, float size, bool longest, float mass, string kind)
        {
            try
            {
                var renders = root.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled).ToArray();
                var bounds = renders[0].bounds;
                foreach (var r in renders.Skip(1)) bounds.Encapsulate(r.bounds);
                var metric = longest ? Mathf.Max(bounds.size.x, bounds.size.z) : bounds.size.y;
                root.transform.localScale *= size / metric;
                bounds = renders[0].bounds;
                foreach (var r in renders.Skip(1)) bounds.Encapsulate(r.bounds);
                // Keep the model proportionate, with root directly below its horizontal center.
                var offset = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                if (root.GetComponent<Renderer>() != null)
                {
                    // Existing part mesh is on the root; use collider offset, not altered mesh geometry.
                    root.transform.position = Vector3.zero;
                }
                else foreach (Transform child in root.transform) child.position -= offset;
                bounds = renders[0].bounds;
                foreach (var r in renders.Skip(1)) bounds.Encapsulate(r.bounds);
                var box = root.AddComponent<BoxCollider>();
                box.center = root.transform.InverseTransformPoint(bounds.center);
                box.size = Vector3.Scale(bounds.size, new Vector3(1f/root.transform.lossyScale.x, 1f/root.transform.lossyScale.y, 1f/root.transform.lossyScale.z));
                var body = root.GetComponent<Rigidbody>();
                if (body == null) body = root.AddComponent<Rigidbody>();
                body.mass = mass; body.isKinematic = false; body.useGravity = true; body.constraints = RigidbodyConstraints.None;
                var authoring = root.GetComponent<CollectibleAuthoring>();
                if (authoring == null) authoring = root.AddComponent<CollectibleAuthoring>();
                var runtime = root.GetComponent<RuntimeCollectibleBody>();
                if (runtime == null) runtime = root.AddComponent<RuntimeCollectibleBody>();
                runtime.Configure("dx-prefab-" + name, CapturePolicy.PhysicalAperture, body, authoring);
                Physics.SyncTransforms();
                var footprint = CityObjectBalanceAuthoring.FootprintDiameter(runtime);
                var tier = CityObjectBalanceAuthoring.TierFor(footprint);
                var path = DefinitionRoot + "/DX_DEF_" + name + ".asset";
                var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
                if (definition == null) { definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>(); AssetDatabase.CreateAsset(definition, path); }
                definition.stableId = "dx-def-" + name; definition.semanticClass = kind; definition.semanticRole = "loose-prop";
                definition.tier = tier; definition.hierarchyRank = tier; definition.mass = mass; definition.value = Rewards[tier - 1];
                definition.normalizedDimensions = bounds.size; definition.effectiveSize = footprint; definition.requiredCaptureDiameter = footprint;
                definition.placementClearanceRadius = footprint * .5f + .08f;
                definition.balanceRationale = "Independent existing licensed geometry; Downtown expansion frozen balance; value in half-units.";
                authoring.definition = definition;
                runtime.Configure("dx-prefab-" + name, CapturePolicy.PhysicalAperture, body, authoring, footprint);
                runtime.ConfigureGroundedMobility(GroundedMobility.Movable);
                runtime.ConfigureAuthoredWorldCullingExtent(bounds.size.magnitude);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabRoot + "/DX_BODY_" + name + ".prefab");
                definition.wrapperPrefab = prefab;
                EditorUtility.SetDirty(definition);
                return prefab;
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static Material SourceMaterialFor(string name, Color color)
        {
            var path = AssetRoot + "/Materials/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
            mat.SetColor("_BaseColor", color); mat.SetFloat("_Smoothness", .12f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void OrientFacade(Item item)
        {
            if (item.Kind == "ferris-wheel") return;
            // Pick the cardinal pose exposing the most subdivided vertical facade geometry.
            // Sources use different forwards. This is an authoring aid; each result is visually reviewed.
            var scores = new double[4];
            var original = item.Body.transform.rotation;
            for (var direction = 0; direction < 4; direction++)
            {
                var q = Quaternion.Euler(0f, direction * 90f, 0f) * Quaternion.Inverse(Quaternion.Euler(0f, item.Body.transform.eulerAngles.y, 0f));
                foreach (var filter in item.Body.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh == null) continue;
                    using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
                    var verts = new Unity.Collections.NativeArray<Vector3>(data[0].vertexCount, Unity.Collections.Allocator.Temp);
                    data[0].GetVertices(verts);
                    try
                    {
                        for (var sub = 0; sub < data[0].subMeshCount; sub++)
                        {
                            var desc = data[0].GetSubMesh(sub);
                            var indices = new Unity.Collections.NativeArray<int>(desc.indexCount, Unity.Collections.Allocator.Temp);
                            data[0].GetIndices(indices, sub);
                            try
                            {
                                for (var n = 0; n + 2 < indices.Length; n += 3)
                                {
                                    var a = filter.transform.TransformPoint(verts[indices[n]]);
                                    var b = filter.transform.TransformPoint(verts[indices[n+1]]);
                                    var c = filter.transform.TransformPoint(verts[indices[n+2]]);
                                    var normal = q * Vector3.Cross(b-a,c-a).normalized;
                                    if (Mathf.Abs(normal.y) > .3f) continue;
                                    // Window/door detail has many smaller faces; large blank quads must not dominate.
                                    scores[direction] += Math.Max(0f, Vector3.Dot(normal, new Vector3(-.866f,0f,-.5f))) *
                                        Math.Min(1.0, Vector3.Cross(b-a,c-a).magnitude * 4.0);
                                }
                            }
                            finally { indices.Dispose(); }
                        }
                    }
                    finally { verts.Dispose(); }
                }
            }
            var best = Array.IndexOf(scores, scores.Max());
            item.Body.transform.rotation = Quaternion.Euler(0f, best * 90f, 0f) * Quaternion.Inverse(Quaternion.Euler(0f, item.Body.transform.eulerAngles.y, 0f)) * original;
            item.Yaw = item.Body.transform.eulerAngles.y;
            Measure(item);
        }

        private static void Place(List<Item> items, ConvexArenaBoundary boundary, Camera camera)
        {
            var placed = new List<Item>();
            var sorted = items.OrderByDescending(i => i.Starter).ThenByDescending(i => i.Building)
                .ThenByDescending(i => i.Half.x * i.Half.y).ThenBy(i => i.Body.StableInstanceId, StringComparer.Ordinal).ToArray();
            foreach (var item in sorted)
            {
                var candidates = new List<Vector2> { item.Preferred };
                if (!item.Starter)
                {
                    // Dense deterministic candidate lattice ordered by distance keeps named courts local.
                    for (var x = -76f; x <= 76f; x += 1.5f)
                    for (var z = -76f; z <= 76f; z += 1.5f) candidates.Add(new Vector2(x,z));
                    candidates = candidates.OrderBy(p => (p-item.Preferred).sqrMagnitude).ToList();
                }
                var found = false;
                foreach (var p in candidates)
                {
                    if (!Inside(p,item.Half,.5f)) continue;
                    if (!item.Starter && (p-Spawn).magnitude < 6.5f + item.Half.magnitude) continue;
                    if(!item.Zone.StartsWith("market-court-",StringComparison.Ordinal) && Courts.Any(c=>Overlap(p,item.Half,c,new Vector2(11.5f,11.5f),1f))) continue;
                    if ((item.Building || item.Body.IsAnchoredWhileGrounded || (!item.Vehicle && !item.Starter)) && !ClearRoad(p,item.Half)) continue;
                    if (item.Vehicle && RoadDistance(p) > 3.4f) continue;
                    if (placed.Any(o => Overlap(p,item.Half,o.Position,o.Half, item.Building && o.Building ? 5f : .35f))) continue;
                    if (!item.Building && BlocksHousePassage(p,item.Half,placed)) continue;
                    if (!HasCaptureApproach(boundary,p,item.Half,item.Body.Collectible.definition.tier,AuthoredRequiredDiameter(item.Body))) continue;
                    item.Position = p; found = true; break;
                }
                Require(found,"No clear city placement for " + item.Body.StableInstanceId);
                var bounds = item.Body.WorldBounds;
                item.Body.transform.position += new Vector3(item.Position.x - bounds.center.x, SupportY - bounds.min.y, item.Position.y - bounds.center.z);
                item.Body.Configure(item.Body.StableInstanceId, item.Body.CapturePolicy, item.Body.Body, item.Body.Collectible, item.Body.RequiredCaptureDiameterOverride);
                if(item.Kind!="well") ApplyVariant(item.Body, StableHash(item.Body.StableInstanceId) % 3);
                UpdateMarker(item.Body);
                EditorUtility.SetDirty(item.Body); EditorUtility.SetDirty(item.Body.transform);
                placed.Add(item);
            }
            // Repair only foreground architecture after packing: changing the early
            // building order would needlessly move traffic and hundreds of other props.
            foreach(var item in placed.Where(i=>i.Building).ToArray())
            {
                var visualBounds=CityObjectBalanceAuthoring.RenderBounds(item.Body);
                if(HasClearSpawnView(visualBounds,camera)) continue;
                var oldPosition=item.Position;
                var candidates=new List<Vector2>();
                for(var x=-76f;x<=76f;x+=1.5f)
                for(var z=-76f;z<=76f;z+=1.5f) candidates.Add(new Vector2(x,z));
                var found=false;
                foreach(var p in candidates.OrderBy(p=>(p-oldPosition).sqrMagnitude))
                {
                    if(!Inside(p,item.Half,.5f) || (p-Spawn).magnitude<6.5f+item.Half.magnitude || !ClearRoad(p,item.Half)) continue;
                    if(Courts.Any(c=>Overlap(p,item.Half,c,new Vector2(11.5f,11.5f),1f))) continue;
                    if(placed.Any(o=>o!=item && Overlap(p,item.Half,o.Position,o.Half,o.Building?5f:.35f))) continue;
                    var projectedBounds=visualBounds;
                    projectedBounds.center+=new Vector3(p.x-oldPosition.x,0,p.y-oldPosition.y);
                    if(!HasClearSpawnView(projectedBounds,camera)) continue;
                    if(!HasCaptureApproach(boundary,p,item.Half,item.Body.Collectible.definition.tier,AuthoredRequiredDiameter(item.Body))) continue;
                    item.Position=p;
                    var blocksPassage=placed.Where(o=>o.Building && o!=item).Any(h=>
                        placed.Where(o=>!o.Building).Any(o=>BlocksHousePassage(o.Position,o.Half,new List<Item>{item,h})));
                    if(blocksPassage) { item.Position=oldPosition;continue; }
                    found=true;break;
                }
                Require(found,"No isolated spawn-view repair for "+item.Body.StableInstanceId);
                item.Body.transform.position+=new Vector3(item.Position.x-oldPosition.x,0,item.Position.y-oldPosition.y);
                item.Body.Configure(item.Body.StableInstanceId,item.Body.CapturePolicy,item.Body.Body,item.Body.Collectible,item.Body.RequiredCaptureDiameterOverride);
                UpdateMarker(item.Body);
                EditorUtility.SetDirty(item.Body);EditorUtility.SetDirty(item.Body.transform);
                Debug.Log("PB DOWNTOWN SPAWN VIEW REPAIR "+item.Body.StableInstanceId+" "+oldPosition+" -> "+item.Position);
            }
        }

        private static bool HasClearSpawnView(Bounds visualBounds, Camera camera)
        {
            // Ground clearance alone cannot stop a foreground roof hiding the player.
            // Protect the opening and immediate starter approach in the saved camera plane;
            // the same world-space projection applies at every supported viewport size.
            var right=camera.transform.right;var up=camera.transform.up;
            var centre=visualBounds.center-new Vector3(Spawn.x,SupportY,Spawn.y);
            var half=visualBounds.extents;
            var horizontal=Vector3.Dot(centre,right);
            var vertical=Vector3.Dot(centre,up);
            var horizontalExtent=Mathf.Abs(right.x)*half.x+Mathf.Abs(right.y)*half.y+Mathf.Abs(right.z)*half.z;
            var verticalExtent=Mathf.Abs(up.x)*half.x+Mathf.Abs(up.y)*half.y+Mathf.Abs(up.z)*half.z;
            const float starterRadius=2f;
            var groundVertical=starterRadius*new Vector2(up.x,up.z).magnitude;
            return horizontal+horizontalExtent < -starterRadius || horizontal-horizontalExtent > starterRadius ||
                vertical+verticalExtent < -groundVertical || vertical-verticalExtent > groundVertical+.8f;
        }

        private static bool BlocksHousePassage(Vector2 p, Vector2 half, List<Item> placed)
        {
            var houses = placed.Where(i => i.Building).ToArray();
            for (var a = 0; a < houses.Length; a++)
            for (var b = a + 1; b < houses.Length; b++)
            {
                var first = houses[a]; var second = houses[b];
                for (var axis = 0; axis < 2; axis++)
                {
                    var other = 1-axis;
                    var left = first.Position[axis] < second.Position[axis] ? first : second;
                    var right = left == first ? second : first;
                    var lo = left.Position[axis] + left.Half[axis];
                    var hi = right.Position[axis] - right.Half[axis];
                    var acrossLo = Mathf.Max(left.Position[other]-left.Half[other], right.Position[other]-right.Half[other]);
                    var acrossHi = Mathf.Min(left.Position[other]+left.Half[other], right.Position[other]+right.Half[other]);
                    if (hi-lo < 5f || hi-lo > 12f || acrossHi <= acrossLo) continue;
                    var center = Vector2.zero; var extent = Vector2.zero;
                    center[axis]=(lo+hi)*.5f; extent[axis]=(hi-lo)*.5f;
                    center[other]=(acrossLo+acrossHi)*.5f; extent[other]=(acrossHi-acrossLo)*.5f+2.5f;
                    if (Overlap(p,half,center,extent,.10f)) return true;
                }
            }
            return false;
        }

        private static void ApplyVariant(RuntimeCollectibleBody body, int variant)
        {
            if (variant == 0) return;
            foreach (var renderer in body.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (var n = 0; n < materials.Length; n++)
                {
                    var source = materials[n];
                    if (source == null) continue;
                    var path = AssetDatabase.GetAssetPath(source);
                    var key = AssetDatabase.AssetPathToGUID(path) + "_" + source.name + "_" + variant;
                    if (!Variants.TryGetValue(key,out var mat))
                    {
                        var colorName = source.HasProperty("_BaseColor") ? "_BaseColor" : source.HasProperty("_Color") ? "_Color" : null;
                        if (colorName == null) continue;
                        var color = source.GetColor(colorName);
                        Color.RGBToHSV(color,out var hue,out var saturation,out var value);
                        // Glass, tires and neutral signs remain recognizable.
                        if (value < .22f || saturation < .13f) continue;
                        var tint = Color.HSVToRGB(Mathf.Repeat(hue + (variant==1 ? .055f : -.065f),1f), saturation*.90f, Mathf.Clamp01(value*(variant==1 ? 1.08f : .94f)));
                        tint.a = color.a;
                        var asset = AssetRoot + "/Materials/Variant_" + StableHash(key) + ".mat";
                        mat = AssetDatabase.LoadAssetAtPath<Material>(asset);
                        if (mat == null) { mat = new Material(source); AssetDatabase.CreateAsset(mat,asset); }
                        mat.SetColor(colorName,tint); EditorUtility.SetDirty(mat); Variants[key]=mat;
                    }
                    materials[n] = mat;
                }
                renderer.sharedMaterials = materials;
            }
        }

        private static void UpdateMarker(RuntimeCollectibleBody body)
        {
            var m = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (m == null) return;
            m.Configure(m.Ordinal,m.PackageId,m.SourceGuid,m.SourceAssetPath,m.SourcePrefab,m.RouteMicroScene,m.ArtZone,m.PlacementRole,
                m.SemanticCluster,m.CompositionLayer,body.transform.position,body.transform.eulerAngles.y,body.transform.position,
                m.SourceVisualLocalEuler,m.VisualLift,m.UniformScale,m.TargetCaptureDiameter,m.NormalizedRendererDimensions,m.MaterialMappings);
            EditorUtility.SetDirty(m);
        }

        [MenuItem("Polarity Brawl/City Maps/Validate Doubled Downtown")]
        public static void ValidateSaved()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            Validate(scene);
            Debug.Log("PB DOUBLED DOWNTOWN STATIC VALIDATION PASS");
        }

        public static void Validate(Scene scene)
        {
            var bindings = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
            bindings.ValidateOrThrow();
            Physics.SyncTransforms();
            var solid = bindings.supportCollider as BoxCollider;
            Require(solid != null && solid.enabled, "Downtown requires volumetric floor support.");
            Require(Mathf.Abs(solid.bounds.max.y-SupportY)<.001f && Mathf.Abs(solid.bounds.size.x-HalfExtent*2f)<.01f && Mathf.Abs(solid.bounds.size.z-HalfExtent*2f)<.01f,"Support top or expanded footprint is incorrect.");
            var sessionData = new SerializedObject(bindings.session);
            Require(sessionData.FindProperty("enforceConservativeCaptureFit").boolValue,"Downtown conservative capture guard is missing.");
            Require(sessionData.FindProperty("supportCollider").objectReferenceValue==solid && bindings.contactModifier.SupportCollider==solid,"Support references disagree.");
            Require(Mathf.Abs(BoundaryArea(bindings.session)/12512f-2f)<.0002f,"City playable area is not twice baseline.");
            var bodies = bindings.collectibleBodies;
            var boundary=ReadBoundary(bindings.session);
            Require(bodies.Count >= 600 && bodies.Count <= 900,"Unexpected doubled-city population: "+bodies.Count);
            foreach (var body in bodies)
            {
                var b=body.WorldBounds;
                Require(Inside(new Vector2(b.center.x,b.center.z),new Vector2(b.extents.x,b.extents.z),.2f),"Body outside expanded boundary: "+body.StableInstanceId);
                Require(HasCaptureApproach(boundary,new Vector2(b.center.x,b.center.z),new Vector2(b.extents.x,b.extents.z),body.Collectible.definition.tier,AuthoredRequiredDiameter(body)),"Boundary prevents full capture: "+body.StableInstanceId);
                Require(Mathf.Abs(b.min.y-SupportY)<.025f,"Unsupported saved body: "+body.StableInstanceId);
                Require((body.Body.constraints & RigidbodyConstraints.FreezePositionY)==0,"Authored Y lock prevents capture release: "+body.StableInstanceId);
                Require(body.Collectible.definition.value>=2,"Sub-point item in city: "+body.StableInstanceId);
                Require(body.Collectible.definition.semanticClass!="well" && body.Collectible.definition.semanticClass!="fountain", "Exposed water in city: "+body.StableInstanceId);
                if(body.IsAnchoredWhileGrounded && body.Collectible.definition.semanticRole=="anchored-structure")
                    Require(HasClearSpawnView(CityObjectBalanceAuthoring.RenderBounds(body),bindings.gameplayCamera),"Architecture occludes the starter view: "+body.StableInstanceId);
                Require(CityObjectBalanceAuthoring.FootprintDiameter(body)<=19.21715f,"Body does not fit maximum opening: "+body.StableInstanceId);
                foreach(var r in body.GetComponentsInChildren<Renderer>(true))
                foreach(var m in r.sharedMaterials) Require(m!=null && m.shader!=null && m.shader.name!="Hidden/InternalErrorShader","Missing material: "+body.StableInstanceId);
            }
            for(var a=0;a<bodies.Count;a++) for(var b=a+1;b<bodies.Count;b++)
                Require(!bodies[a].WorldBounds.Intersects(bodies[b].WorldBounds),"Saved city envelopes overlap: "+bodies[a].StableInstanceId+" / "+bodies[b].StableInstanceId);
            foreach(var t in scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)))
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)==0,"Missing script: "+t.name);
            var starters=bodies.Where(b=>b.StableInstanceId.StartsWith("dx-starter-",StringComparison.Ordinal)).ToArray();
            Require(starters.Length==16 && starters.All(b=>CityObjectBalanceAuthoring.FootprintDiameter(b)<=1.121f) && starters.Sum(b=>b.Collectible.definition.value)>=30,"Starter loop cannot reach L2.");
        }

        private static BodyRow Describe(Item item,ArenaMicroScene[] groups)
        {
            var b=item.Body;var d=b.Collectible.definition;var bounds=b.WorldBounds;
            return new BodyRow {id=b.StableInstanceId,source=item.Source,family=item.Kind,zone=item.Zone,group=groups.Single(g=>g.Bodies.Contains(b)).ClusterId,
                definition=AssetDatabase.GetAssetPath(d),position=b.transform.position,rotation=b.transform.eulerAngles,scale=b.transform.localScale,
                visualSize=CityObjectBalanceAuthoring.RenderBounds(b).size,colliderCenter=bounds.center,colliderSize=bounds.size,
                footprint=CityObjectBalanceAuthoring.FootprintDiameter(b),mass=b.Body.mass,valueHalfUnits=d.value,tier=d.tier,
                anchored=b.IsAnchoredWhileGrounded,living=b.GetComponent<LivingTrafficAgent>()!=null};
        }
        public static float BoundaryArea(PolarityArenaSession session)
        {
            var p=new SerializedObject(session).FindProperty("boundaryVertices");double area=0;
            for(var i=0;i<p.arraySize;i++) {var a=p.GetArrayElementAtIndex(i).vector2Value;var b=p.GetArrayElementAtIndex((i+1)%p.arraySize).vector2Value;area+=(double)a.x*b.y-(double)b.x*a.y;}
            return (float)Math.Abs(area*.5);
        }
        // Runtime RequiredCaptureDiameter lazily initializes physics. Authoring reads saved data only.
        private static float AuthoredRequiredDiameter(RuntimeCollectibleBody body) => body.RequiredCaptureDiameterOverride>0f
            ? body.RequiredCaptureDiameterOverride : body.Collectible.definition.requiredCaptureDiameter;
        private static ConvexArenaBoundary ReadBoundary(PolarityArenaSession session)
        {
            var vertices=new SerializedObject(session).FindProperty("boundaryVertices");
            var values=new List<Float2>();
            for(var n=0;n<vertices.arraySize;n++){var p=vertices.GetArrayElementAtIndex(n).vector2Value;values.Add(new Float2(p.x,p.y));}
            return new ConvexArenaBoundary(values);
        }
        private static bool HasCaptureApproach(ConvexArenaBoundary boundary,Vector2 center,Vector2 half,int tier,float required)
        {
            var openingRatio=ApertureVisualContract.OuterRadius*2f/GrowthCurve.BaseDiameter;
            var maximumRim=GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.City).Count,GrowthProfileId.City);
            var fullBandRim=Mathf.Min(maximumRim,required*1.18f/openingRatio);
            foreach(var rim in new[]{GrowthCurve.DiameterForAuthoredTier(tier,GrowthProfileId.City),fullBandRim,maximumRim})
            {
                // Runtime constrains the full visible rim. An object inside the polygon can
                // still be unreachable if the legal hole centre cannot cover its far corners.
                var hole=boundary.Clamp(new Float2(center.x,center.y),rim*.5f+.08f);
                var farthest=new Vector2(Mathf.Abs(center.x-hole.X)+half.x,Mathf.Abs(center.y-hole.Y)+half.y);
                if(farthest.magnitude>rim*openingRatio*.5f-.01f) return false;
            }
            return true;
        }
        private static bool Inside(Vector2 p,Vector2 h,float gap)=>Mathf.Abs(p.x)+h.x+gap<HalfExtent && Mathf.Abs(p.y)+h.y+gap<HalfExtent && Mathf.Abs(p.x)+Mathf.Abs(p.y)+h.x+h.y+gap<108f*LayoutScale;
        private static bool Overlap(Vector2 a,Vector2 ah,Vector2 b,Vector2 bh,float gap)=>Mathf.Abs(a.x-b.x)<ah.x+bh.x+gap && Mathf.Abs(a.y-b.y)<ah.y+bh.y+gap;
        private static float RoadDistance(Vector2 p)=>Axes.Min(a=>Mathf.Min(Mathf.Abs(p.x-a*LayoutScale),Mathf.Abs(p.y-a*LayoutScale)));
        private static bool ClearRoad(Vector2 p,Vector2 half)=>Axes.All(a=>Mathf.Abs(p.x-a*LayoutScale)>3.5f*LayoutScale+half.x+.35f && Mathf.Abs(p.y-a*LayoutScale)>3.5f*LayoutScale+half.y+.35f);
        private static void Unpack(GameObject go) { var root=PrefabUtility.GetOutermostPrefabInstanceRoot(go); if(root!=null) PrefabUtility.UnpackPrefabInstance(root,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction); }
        private static byte[] ReadBaselineScene()
        {
            // Reproducible after task artifacts are removed. Validate the immutable
            // Git blob completely before Bake can overwrite the currently saved scene.
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "git", Arguments = "show " + BaselineCommit + ":UnityProject/" + ScenePath,
                WorkingDirectory = Repo(string.Empty), UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            using (var process = System.Diagnostics.Process.Start(start))
            using (var stream = new MemoryStream())
            {
                Require(process != null, "Could not start git to read the frozen Downtown baseline.");
                process.StandardOutput.BaseStream.CopyTo(stream);
                var error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                Require(process.ExitCode == 0, "Cannot read frozen Downtown baseline: " + error);
                var bytes = stream.ToArray();
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    var hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
                    Require(hash == BaselineSceneHash, "Frozen Downtown baseline hash mismatch; scene was not changed.");
                }
                return bytes;
            }
        }

        private static string Repo(string p)=>Path.GetFullPath(Path.Combine(Application.dataPath,"../..",p));
        private static int StableHash(string value) {unchecked{uint h=2166136261;foreach(var c in value){h^=c;h*=16777619;}return (int)(h&0x7fffffff);}}
        private static void Require(bool value,string message) {if(!value)throw new InvalidOperationException(message);}
    }
}
