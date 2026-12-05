using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.SourceCampaign;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor
{
    /// <summary>Editor-only saved reconstruction. Never builds the world during a run.</summary>
    public static class SourceCampaignSceneBaker
    {
        public const string SourceScene = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        private const string DonorScene = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string SceneFolder = "Assets/PolarityBrawl/Scenes/SourceCampaign";
        public const string WorldFolder = "Assets/PolarityBrawl/Prefabs/SourceCampaign";
        public const string DefinitionFolder = "Assets/PolarityBrawl/Settings/SourceCampaign";
        private static readonly Vector2[] DistrictCenters =
        {
            new Vector2(-4, -4), new Vector2(10, -8), new Vector2(-10, 12), new Vector2(16, 15),
            new Vector2(-29, -20), new Vector2(28, -25), new Vector2(-38, 28), new Vector2(30, 30),
            new Vector2(-27, 55), new Vector2(32, 57)
        };
        private const float SupportY = .12f;
        private static readonly int[] Counts = { 24, 24, 24, 24, 24, 24, 24, 16, 12, 8 };
        private static readonly int[] Points = { 1, 2, 3, 4, 5, 8, 10, 14, 20, 30 };
        private static readonly float[] Diameters = { 1f, 1.5f, 2.1f, 2.85f, 3.7f, 5f, 6.8f, 8.6f, 11.4f, 15f };
        private static readonly string[][] Families =
        {
            new[] { "Props_Traffic cone.prefab", "trash can.prefab", "Box/box.prefab" },
            new[] { "Props_Dustbin.prefab", "Props_Traffic cone.prefab", "Box/box 2.prefab" },
            new[] { "Props_Bench_1.prefab", "Benchs/bench.prefab", "Props_Dustbin.prefab" },
            new[] { "Natures_Bush_01.prefab", "Props_Bench_2.prefab", "lamppost.prefab" },
            new[] { "Natures_Cube Tree.prefab", "fountain.prefab", "Props_Street Light.prefab" },
            new[] { "Natures_Big Tree.prefab", "Building_House_01_color01.prefab", "Natures_Cube Tree.prefab" },
            new[] { "Building_House_02_color02.prefab", "Building_House_03_color01.prefab", "Natures_Big Tree.prefab" },
            new[] { "Building_House_04_color02.prefab", "Building_Residential_color01.prefab", "Building_House_03_color03.prefab" },
            new[] { "Building Sky_small_color01.prefab", "Building_Residential_color02.prefab", "Building Sky_small_color02.prefab" },
            new[] { "Building Sky_big_color02.prefab", "Building Sky_big_color03.prefab", "Building Sky_small_color03.prefab" }
        };

        [MenuItem("Polarity Brawl/Source Campaign/Bake Five Saved Levels")]
        public static void BakeAll() => BakeAdditiveAll();

        [MenuItem("Polarity Brawl/Source Campaign/Bake Five Additive Content Layers")]
        public static void BakeAdditiveAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Source authoring requires Edit Mode.");
            EnsureFolder(SceneFolder);
            var baseHash = Hash(SourceScene); var primaryHash = Hash(DonorScene);
            for (var ordinal = 1; ordinal <= 5; ordinal++)
            {
                var levelId = "L" + ordinal.ToString("000");
                var prefabPath = WorldFolder + "/Source" + levelId + "_World.prefab";
                var prefabHash = Hash(prefabPath);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Require(prefab != null, "Saved source world prefab missing: " + prefabPath);
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var world = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                Require(world != null, "Could not instantiate the existing saved additions.");
                var additions = Find<RuntimeCollectibleBody>(scene).ToList();
                var groups = Find<ArenaMicroScene>(scene).ToArray();
                Require(additions.Count == 205 && groups.Length == 11, "Saved additive world must retain its 205 bodies and 11 finite groups.");
                Require(additions.All(b => !IsAutomotiveOrLiving(b)) &&
                    additions.Select(b => b.StableInstanceId).Distinct(StringComparer.Ordinal).Count() == additions.Count,
                    "Additive layer contains a moving actor or duplicate ID.");
                var tower = additions.Single(b => b.name == levelId + "_OBJECTIVE_TOWER");
                var system = new GameObject("Source" + levelId + "_System");
                SceneManager.MoveGameObjectToScene(system, scene);
                var controller = system.AddComponent<SourceCampaignSceneSession>();
                controller.Configure(levelId, SourceCampaignCatalog.Revision, additions, tower);
                controller.CreateSavedPresentation(null);
                Require(!Find<PolarityArenaSession>(scene).Any() && !Find<LivingTrafficAgent>(scene).Any() &&
                    !Find<CargoTruck>(scene).Any() && !Find<ArenaSceneBindings>(scene).Any(),
                    "Additive content must not duplicate the original session or automotive systems.");
                var path = SceneFolder + "/Source" + levelId + ".unity";
                Require(EditorSceneManager.SaveScene(scene, path), "Could not save additive source scene.");
                Require(prefabHash == Hash(prefabPath), "Saved world prefab changed while instancing.");
                Require(baseHash == Hash(SourceScene) && primaryHash == Hash(DonorScene), "Original map input bytes changed.");
                Debug.Log("PB_SOURCE_ADDITIVE_RECEIPT " + JsonUtility.ToJson(new AdditiveReceipt
                {
                    levelId = levelId, sourceRevision = SourceCampaignCatalog.Revision,
                    scope = "NativeMapUnchanged+SavedAdditiveLayer", baseSceneSha256 = baseHash,
                    primarySceneSha256 = primaryHash, worldPrefabSha256 = prefabHash,
                    additiveSceneSha256 = Hash(path), addedBodyCount = additions.Count, addedGroupCount = groups.Length,
                    sourceObjectiveCount = controller.Objectives.Count, originalInputsUnchanged = true
                }));
            }
            Debug.Log("PB_SOURCE_ADDITIVE_BAKE_PASS levels=5 originalMapUnchanged=true savedAdditionsOnly=true");
        }

        [MenuItem("Polarity Brawl/Source Campaign/Anchor Saved Source Buildings")]
        public static void AnchorSavedSourceBuildings()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Source prefab authoring requires Edit Mode.");
            var baseHash = Hash(SourceScene); var primaryHash = Hash(DonorScene);
            var definitionsHash = SourceDefinitionsHash();
            for (var ordinal = 1; ordinal <= 5; ordinal++)
            {
                var levelId = "L" + ordinal.ToString("000");
                var path = WorldFolder + "/Source" + levelId + "_World.prefab";
                var beforeHash = Hash(path);
                var world = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var bodies = world.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                    var groups = world.GetComponentsInChildren<ArenaMicroScene>(true);
                    Require(bodies.Length == 205 && groups.Length == 11, "Anchoring must retain 205 bodies and 11 groups.");
                    Require(bodies.All(b => !IsAutomotiveOrLiving(b)), "Source prefab unexpectedly contains automotive/living actors.");
                    var transforms = world.GetComponentsInChildren<Transform>(true).ToDictionary(t => t, t => EditorJsonUtility.ToJson(t));
                    var groupStates = groups.ToDictionary(g => g, g => EditorJsonUtility.ToJson(g));
                    var bodyStates = bodies.ToDictionary(b => b, b => WithoutGroundedMobility(EditorJsonUtility.ToJson(b)));
                    var selected = bodies.Where(b =>
                    {
                        var marker = b.GetComponent<DownloadedAssetPlacementMarker>();
                        if (marker == null) return false;
                        var file = Path.GetFileName(marker.SourceAssetPath);
                        return file.StartsWith("Building_", StringComparison.Ordinal) || file.StartsWith("Building Sky", StringComparison.Ordinal);
                    }).ToArray();
                    var changed = selected.Where(b => b.Mobility != GroundedMobility.AnchoredWhileGrounded).ToArray();
                    foreach (var body in changed) body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);
                    foreach (var pair in transforms) Require(pair.Value == EditorJsonUtility.ToJson(pair.Key), "Anchoring changed a saved transform.");
                    foreach (var pair in groupStates) Require(pair.Value == EditorJsonUtility.ToJson(pair.Key), "Anchoring changed a saved group.");
                    foreach (var pair in bodyStates) Require(pair.Value == WithoutGroundedMobility(EditorJsonUtility.ToJson(pair.Key)), "Anchoring changed another body field.");
                    if (changed.Length > 0)
                    {
                        PrefabUtility.SaveAsPrefabAsset(world, path, out var success);
                        Require(success, "Could not save anchored source world prefab.");
                    }
                    Require(definitionsHash == SourceDefinitionsHash(), "Anchoring changed source definitions.");
                    Require(baseHash == Hash(SourceScene) && primaryHash == Hash(DonorScene), "Anchoring changed original scenes.");
                    Debug.Log("PB_SOURCE_ANCHOR_RECEIPT " + JsonUtility.ToJson(new AnchorReceipt
                    {
                        levelId = levelId, sourceRevision = SourceCampaignCatalog.Revision,
                        worldPrefab = path, beforeSha256 = beforeHash, afterSha256 = Hash(path),
                        baseSceneSha256 = baseHash, primarySceneSha256 = primaryHash, definitionsSha256 = definitionsHash,
                        bodyCount = bodies.Length, groupCount = groups.Length, selectedBuildingCount = selected.Length,
                        changedBodyCount = changed.Length,
                        changedIds = changed.Select(b => b.StableInstanceId).OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                        positionsGroupsDefinitionsUnchanged = true
                    }));
                }
                finally { PrefabUtility.UnloadPrefabContents(world); }
            }
            Debug.Log("PB_SOURCE_ANCHOR_PASS levels=5 nativeGroundedPolicyOnly=true");
        }

        [MenuItem("Polarity Brawl/Source Campaign/Keep Saved Skyline Upright During Fall")]
        public static void KeepSavedSkylineUpright()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Skyline authoring requires Edit Mode.");
            var baseHash = Hash(SourceScene); var primaryHash = Hash(DonorScene);
            var definitionsHash = SourceDefinitionsHash();
            var sceneHashes = Directory.GetFiles(SceneFolder, "*", SearchOption.AllDirectories).ToDictionary(p => p, Hash);
            var paths = Enumerable.Range(1, 5).Select(n => WorldFolder + "/SourceL" + n.ToString("000") + "_World.prefab").ToArray();
            var originals = paths.ToDictionary(p => p, File.ReadAllBytes);
            // Preflight every world before the first write. Never select the SOURCE-10 tower.
            foreach (var path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(prefab != null, "Missing source world: " + path);
                var levelId = Path.GetFileNameWithoutExtension(path).Substring(6, 4);
                var bodies = prefab.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                Require(bodies.Length == 205 && prefab.GetComponentsInChildren<ArenaMicroScene>(true).Length == 11,
                    "Skyline preflight requires the existing 205/11 roster.");
                Require(bodies.All(b => !IsAutomotiveOrLiving(b)), "Skyline world contains a moving actor.");
                var selected = SkylineBodies(bodies, levelId);
                Require(selected.All(b => b.Body != null && b.Body == b.GetComponent<Rigidbody>() &&
                    b.Mobility == GroundedMobility.AnchoredWhileGrounded), "Skyline physics preflight failed.");
                Require(SkylineRigidbodyIds(System.Text.Encoding.UTF8.GetString(originals[path]), levelId).Count == 8,
                    "Skyline byte guard cannot resolve all eight native Rigidbody IDs.");
            }
            var upright = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            foreach (var path in paths)
            {
                var levelId = Path.GetFileNameWithoutExtension(path).Substring(6, 4);
                var beforeText = System.Text.Encoding.UTF8.GetString(originals[path]);
                var allowedIds = SkylineRigidbodyIds(beforeText, levelId);
                var beforeHash = Hash(path);
                var world = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var selected = SkylineBodies(world.GetComponentsInChildren<RuntimeCollectibleBody>(true), levelId);
                    var selectedRigidbodies = new HashSet<Component>(selected.Select(b => (Component)b.Body));
                    var components = world.GetComponentsInChildren<Component>(true);
                    Require(components.All(c => c != null), "Skyline prefab contains a missing component.");
                    string Snapshot(Component c) => selectedRigidbodies.Contains(c)
                        ? WithoutRigidbodyConstraints(EditorJsonUtility.ToJson(c)) : EditorJsonUtility.ToJson(c);
                    var snapshots = components.ToDictionary(c => c, Snapshot);
                    var changed = selected.Where(b => (b.Body.constraints & upright) != upright).ToArray();
                    var oldConstraints = changed.Select(b => (int)b.Body.constraints).ToArray();
                    foreach (var body in changed) body.Body.constraints |= upright;
                    foreach (var pair in snapshots) Require(pair.Value == Snapshot(pair.Key), "Skyline patch changed another component field: " + pair.Key.name);
                    if (changed.Length > 0)
                    {
                        PrefabUtility.SaveAsPrefabAsset(world, path, out var success);
                        Require(success, "Could not save upright skyline world.");
                        var afterText = File.ReadAllText(path);
                        if (WithoutSkylineConstraintLines(beforeText, allowedIds) != WithoutSkylineConstraintLines(afterText, allowedIds))
                        {
                            // Restore only this method's owned write when the byte guard rejects it.
                            File.WriteAllBytes(path, originals[path]);
                            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                            throw new InvalidOperationException("Skyline save altered bytes outside the eight allowed constraint fields; original world restored: " + path);
                        }
                    }
                    Require(definitionsHash == SourceDefinitionsHash() && baseHash == Hash(SourceScene) && primaryHash == Hash(DonorScene), "Skyline patch changed protected inputs.");
                    foreach (var pair in sceneHashes) Require(pair.Value == Hash(pair.Key), "Skyline patch changed a saved scene.");
                    Debug.Log("PB_SOURCE_UPRIGHT_RECEIPT " + JsonUtility.ToJson(new UprightReceipt
                    {
                        levelId = levelId, worldPrefab = path, beforeSha256 = beforeHash, afterSha256 = Hash(path),
                        definitionsSha256 = definitionsHash, baseSceneSha256 = baseHash, primarySceneSha256 = primaryHash,
                        changedIds = changed.Select(b => b.StableInstanceId).ToArray(), beforeConstraints = oldConstraints,
                        afterConstraints = changed.Select(b => (int)b.Body.constraints).ToArray(), changedCount = changed.Length,
                        bodyCount = 205, groupCount = 11, allOtherPrefabBytesUnchanged = true
                    }));
                }
                finally { PrefabUtility.UnloadPrefabContents(world); }
            }
            Debug.Log("PB_SOURCE_UPRIGHT_PASS levels=5 selectedPerLevel=8 towerUntouched=true idempotent=true");
        }

        private static RuntimeCollectibleBody[] SkylineBodies(IEnumerable<RuntimeCollectibleBody> bodies, string levelId)
        {
            var all = bodies.ToArray();
            var selected = Enumerable.Range(0, 8).Select(n => all.Single(b => b.StableInstanceId == levelId + "-SOURCE-9-" + n)).ToArray();
            Require(selected.All(b => b.GetComponent<DownloadedAssetPlacementMarker>() != null &&
                Path.GetFileName(b.GetComponent<DownloadedAssetPlacementMarker>().SourceAssetPath).StartsWith("Building Sky", StringComparison.Ordinal)),
                "Skyline IDs must belong to saved approved skyline donors.");
            return selected;
        }

        private static HashSet<string> SkylineRigidbodyIds(string text, string levelId)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (System.Text.RegularExpressions.Match block in System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!114 &\d+\r?\n.*?(?=^---|\z)"))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(block.Value, @"(?m)^  stableInstanceId: " + levelId + @"-SOURCE-9-[0-7]\r?$")) continue;
                var body = System.Text.RegularExpressions.Regex.Match(block.Value, @"(?m)^  body: \{fileID: (\d+)\}");
                Require(body.Success, "Skyline body has no saved Rigidbody reference."); ids.Add(body.Groups[1].Value);
            }
            return ids;
        }

        private static string WithoutRigidbodyConstraints(string snapshot) =>
            System.Text.RegularExpressions.Regex.Replace(snapshot, "\"m_Constraints\":\\s*[0-9]+", "\"m_Constraints\":<upright>");

        private static string WithoutSkylineConstraintLines(string text, HashSet<string> ids)
        {
            foreach (var id in ids)
                text = System.Text.RegularExpressions.Regex.Replace(text,
                    @"(?ms)(^--- !u!54 &" + id + @"\r?\n.*?^  m_Constraints: )[0-9]+", "$1<upright>");
            return text;
        }

        [Serializable]
        private sealed class UprightReceipt
        {
            public string levelId, worldPrefab, beforeSha256, afterSha256, definitionsSha256, baseSceneSha256, primarySceneSha256;
            public string[] changedIds;
            public int[] beforeConstraints, afterConstraints;
            public int changedCount, bodyCount, groupCount;
            public bool allOtherPrefabBytesUnchanged;
        }

        [MenuItem("Polarity Brawl/Source Campaign/Repair Saved Tower Clearance")]
        public static void RepairSavedTowerClearance()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Tower clearance authoring requires Edit Mode.");
            var paths = Enumerable.Range(1, 5).Select(n => WorldFolder + "/SourceL" + n.ToString("000") + "_World.prefab").ToArray();
            var inputs = AssetDatabase.GetDependencies(paths.Concat(new[] { SourceScene, DonorScene }).ToArray(), true)
                .Concat(Directory.GetFiles(DefinitionFolder, "*", SearchOption.AllDirectories))
                .Concat(Directory.GetFiles("Assets/PolarityBrawl/Art/SourceCampaign/U13Tower", "*", SearchOption.AllDirectories))
                .SelectMany(p => new[] { p, p + ".meta" }).Where(File.Exists)
                .Where(p => !paths.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal)
                .ToDictionary(p => p, Hash);
            var nativeScene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            var bindings = Find<ArenaSceneBindings>(nativeScene).Single();
            var nativeSnapshots = Find<Component>(nativeScene).Where(c => c != null).ToDictionary(c => c, c => EditorJsonUtility.ToJson(c));
            // Saved authored geometry only: never consume mutable runtime checkpoint poses.
            Physics.SyncTransforms();
            var nativeColliderBounds = SavedNativeColliderReservations(nativeScene, bindings.supportCollider, inputs, out var nativeMeshReceipts);
            var nativeBounds = Find<RuntimeCollectibleBody>(nativeScene).Select(b => RenderBounds(b.gameObject))
                .Concat(nativeColliderBounds).ToArray();
            foreach (var collider in Find<Collider>(nativeScene).Where(c => c.enabled && !c.isTrigger && c != bindings.supportCollider &&
                c.bounds.size.x > 30f && c.bounds.size.z > 30f))
                Debug.Log("PB_SOURCE_TOWER_NATIVE_WIDE_COLLIDER object=" + GlobalObjectId.GetGlobalObjectIdSlow(collider) +
                    " name=" + collider.name + " type=" + collider.GetType().Name + " bounds=" + collider.bounds + " retained=true");
            var roads = SavedDowntownRoadTriangleReservations(nativeScene, out var roadSourceObjects, out var roadMeshPaths, out var roadTriangleCount);
            Require(nativeBounds.Length > 0 && roads.Length > 0, "Saved native collision/road reservations are missing.");
            var domain = new PlacementDomain(bindings);
            const float radius = 9f, margin = .3f, roadMargin = 1.5f;
            var motorInset = GrowthCurve.DiameterForLevel(11, GrowthProfileId.SourceCampaign) * ApertureVisualContract.OuterRadius / GrowthCurve.BaseDiameter + .08f;
            var plans = new List<TowerMovePlan>();
            try
            {
                // Every level must obtain a certified parcel before any prefab is saved.
                foreach (var path in paths)
                {
                    var world = PrefabUtility.LoadPrefabContents(path);
                    var plan = new TowerMovePlan { path = path, world = world, beforeBytes = File.ReadAllBytes(path) };
                    plans.Add(plan);
                    plan.levelId = Path.GetFileNameWithoutExtension(path).Substring(6, 4);
                    var bodies = world.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                    var groups = world.GetComponentsInChildren<ArenaMicroScene>(true);
                    Require(bodies.Length == 205 && groups.Length == 11 && bodies.All(b => !IsAutomotiveOrLiving(b)), "Tower repair requires the existing 205/11 static addition roster.");
                    plan.tower = bodies.Single(b => b.StableInstanceId == plan.levelId + "-SOURCE-10-0");
                    plan.plaza = world.GetComponentsInChildren<Transform>(true).Single(t => t.name == "TowerPlaza");
                    plan.marker = plan.tower.GetComponent<DownloadedAssetPlacementMarker>();
                    var capsule = plan.tower.GetComponent<CapsuleCollider>();
                    Require(capsule != null && Mathf.Abs(capsule.radius - radius) < .0001f && capsule.direction == 1 &&
                        plan.tower.transform.lossyScale == Vector3.one && Vector3.Distance(plan.tower.transform.up, Vector3.up) < .0001f &&
                        Mathf.Abs(capsule.center.x) < .0001f && Mathf.Abs(capsule.center.z) < .0001f && plan.marker != null, "Tower clearance requires the saved unchanged upright R9 capsule.");
                    Require(SkylineBodies(bodies, plan.levelId).All(b => (b.GetComponent<Rigidbody>().constraints & (RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ)) ==
                        (RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ)), "The 40 skyline upright constraints must remain saved.");
                    plan.oldPosition = plan.tower.transform.position;
                    plan.oldPlazaPosition = plan.plaza.position;
                    plan.oldTowerLocal = plan.tower.transform.localPosition;
                    plan.oldPlazaLocal = plan.plaza.localPosition;
                    var savedMarker = new SerializedObject(plan.marker);
                    plan.oldManifest = savedMarker.FindProperty("manifestPosition").vector3Value;
                    plan.oldResolved = savedMarker.FindProperty("resolvedPosition").vector3Value;
                    plan.otherBounds = bodies.Where(b => b != plan.tower).Select(b => RenderBounds(b.gameObject))
                        .Concat(bodies.Where(b => b != plan.tower).SelectMany(b => b.GetComponentsInChildren<Collider>(true)).Where(c => c.enabled && !c.isTrigger).Select(c => c.bounds)).ToArray();
                    var preferred = new Vector2(plan.oldPosition.x, plan.oldPosition.z);
                    plan.beforeNativeClearance = MinimumCircleClearance(preferred, radius, nativeBounds);
                    plan.beforeOwnClearance = MinimumCircleClearance(preferred, radius, plan.otherBounds);
                    plan.beforeRoadClearance = MinimumCircleClearance(preferred, radius, roads);
                    bool Safe(Vector2 q) => domain.Contains(q, motorInset) && Vector2.Distance(q, new Vector2(0, 2)) >= radius + 2.2f &&
                        MinimumCircleClearance(q, radius, nativeBounds) >= margin &&
                        MinimumCircleClearance(q, radius, plan.otherBounds) >= margin && MinimumCircleClearance(q, radius, roads) >= roadMargin;
                    Vector2 selected;
                    if (Safe(preferred)) selected = preferred;
                    else
                    {
                        var candidates = new List<Vector2>();
                        var best = preferred; var bestMargin = float.NegativeInfinity;
                        for (var z = Mathf.Ceil(domain.Support.min.z + motorInset); z <= domain.Support.max.z - motorInset; z += 1f)
                            for (var x = Mathf.Ceil(domain.Support.min.x + motorInset); x <= domain.Support.max.x - motorInset; x += 1f)
                            {
                                var q = new Vector2(x, z);
                                if (!domain.Contains(q, motorInset) || Vector2.Distance(q, new Vector2(0, 2)) < radius + 2.2f) continue;
                                var available = Mathf.Min(MinimumCircleClearance(q, radius, nativeBounds) - margin,
                                    MinimumCircleClearance(q, radius, plan.otherBounds) - margin, MinimumCircleClearance(q, radius, roads) - roadMargin);
                                if (available > bestMargin) { bestMargin = available; best = q; }
                                if (Safe(q)) candidates.Add(q);
                            }
                        if (candidates.Count == 0)
                        {
                            var ownBlockers = bodies.Where(b => b != plan.tower).Select(b => new { id = b.StableInstanceId,
                                clearance = MinimumCircleClearance(best, radius, new[] { RenderBounds(b.gameObject) }) })
                                .OrderBy(b => b.clearance).Take(4).Select(b => b.id + ":" + b.clearance.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                            var nativeBlockers = Find<RuntimeCollectibleBody>(nativeScene).Select(b => new { id = b.StableInstanceId,
                                clearance = MinimumCircleClearance(best, radius, new[] { RenderBounds(b.gameObject) }) })
                                .OrderBy(b => b.clearance).Take(4).Select(b => b.id + ":" + b.clearance.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                            Debug.Log("PB_SOURCE_TOWER_PARCEL_BLOCKED level=" + plan.levelId + " bestCenter=" + best + " worstMargin=" + bestMargin +
                                " nativeClearance=" + MinimumCircleClearance(best, radius, nativeBounds) +
                                " ownClearance=" + MinimumCircleClearance(best, radius, plan.otherBounds) +
                                " roadClearance=" + MinimumCircleClearance(best, radius, roads) + " nearestOwn=" + string.Join(",", ownBlockers) + " nearestNativeBodies=" + string.Join(",", nativeBlockers));
                        }
                        Require(candidates.Count > 0, "BLOCKED: no certified R9+.3 parcel for " + plan.levelId + "; no prefabs saved and no original objects moved.");
                        selected = candidates.OrderBy(q => (q - preferred).sqrMagnitude).ThenBy(q => q.y).ThenBy(q => q.x).First();
                    }
                    plan.newPosition = new Vector3(selected.x, plan.oldPosition.y, selected.y);
                    plan.afterNativeClearance = MinimumCircleClearance(selected, radius, nativeBounds);
                    plan.afterOwnClearance = MinimumCircleClearance(selected, radius, plan.otherBounds);
                    plan.afterRoadClearance = MinimumCircleClearance(selected, radius, roads);
                    plan.components = world.GetComponentsInChildren<Component>(true);
                    Require(plan.components.All(c => c != null), "Tower prefab contains a missing component.");
                    plan.snapshots = plan.components.ToDictionary(c => c, c => TowerComponentSnapshot(plan, c));
                    plan.gameObjects = world.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.gameObject, t => EditorJsonUtility.ToJson(t.gameObject));
                    // Capture file IDs before any change; the byte guard whitelists only these exact fields.
                    var text = System.Text.Encoding.UTF8.GetString(plan.beforeBytes);
                    plan.towerTransformId = SavedComponentId(text, 4, SavedBodyGameObjectId(text, plan.tower.StableInstanceId));
                    plan.markerId = SavedMarkerId(text, SavedBodyGameObjectId(text, plan.tower.StableInstanceId));
                    plan.plazaTransformId = SavedComponentId(text, 4, SavedGameObjectId(text, "TowerPlaza"));
                }
                AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                foreach (var plan in plans)
                {
                    if (plan.newPosition != plan.oldPosition)
                    {
                        plan.tower.transform.position = plan.newPosition;
                        plan.plaza.position = plan.oldPlazaPosition + (plan.newPosition - plan.oldPosition);
                        var marker = new SerializedObject(plan.marker);
                        marker.FindProperty("manifestPosition").vector3Value = plan.newPosition;
                        marker.FindProperty("resolvedPosition").vector3Value = plan.newPosition;
                        marker.ApplyModifiedPropertiesWithoutUndo();
                    }
                    foreach (var pair in plan.snapshots) Require(pair.Value == TowerComponentSnapshot(plan, pair.Key), "Tower repair changed an unapproved component field: " + pair.Key.name);
                    foreach (var pair in plan.gameObjects) Require(pair.Value == EditorJsonUtility.ToJson(pair.Key), "Tower repair changed GameObject structure.");
                }
                AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                foreach (var plan in plans)
                {
                    if (plan.newPosition != plan.oldPosition)
                    {
                        PrefabUtility.SaveAsPrefabAsset(plan.world, plan.path, out var success);
                        Require(success, "Could not save relocated tower.");
                    }
                    Require(NormalizeTowerPoseBytes(plan, System.Text.Encoding.UTF8.GetString(plan.beforeBytes)) == NormalizeTowerPoseBytes(plan, File.ReadAllText(plan.path)),
                        "Tower repair changed prefab bytes outside the exact pose whitelist.");
                    AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                    Debug.Log("PB_SOURCE_TOWER_CLEARANCE_RECEIPT " + JsonUtility.ToJson(new TowerClearanceReceipt
                    {
                        levelId = plan.levelId, worldPrefab = plan.path, beforeSha256 = HashBytes(plan.beforeBytes), afterSha256 = Hash(plan.path),
                        dependenciesSha256 = HashText(string.Join("\n", inputs.Select(p => p.Key + ":" + p.Value))),
                        baseSceneSha256 = inputs[SourceScene], primarySceneSha256 = inputs[DonorScene], definitionsSha256 = SourceDefinitionsHash(),
                        protectedInputCount = inputs.Count,
                        roadSourceObjects = roadSourceObjects, roadMeshPaths = roadMeshPaths, roadMeshSha256s = roadMeshPaths.Select(p => inputs[p]).ToArray(),
                        roadTriangleCount = roadTriangleCount, nativeMeshColliderInputs = nativeMeshReceipts,
                        oldPosition = plan.oldPosition, newPosition = plan.newPosition, radius = radius, motorInset = motorInset,
                        beforeNativeClearance = plan.beforeNativeClearance, afterNativeClearance = plan.afterNativeClearance,
                        beforeOwnClearance = plan.beforeOwnClearance, afterOwnClearance = plan.afterOwnClearance,
                        beforeRoadClearance = plan.beforeRoadClearance, afterRoadClearance = plan.afterRoadClearance,
                        changedFields = new[] { plan.towerTransformId + ":Transform.m_LocalPosition", plan.plazaTransformId + ":TowerPlaza.Transform.m_LocalPosition",
                            plan.markerId + ":Marker.manifestPosition", plan.markerId + ":Marker.resolvedPosition" },
                        oldFieldValues = new[] { plan.oldTowerLocal, plan.oldPlazaLocal, plan.oldManifest, plan.oldResolved },
                        newFieldValues = new[] { plan.tower.transform.localPosition, plan.plaza.localPosition,
                            new SerializedObject(plan.marker).FindProperty("manifestPosition").vector3Value,
                            new SerializedObject(plan.marker).FindProperty("resolvedPosition").vector3Value },
                        allOtherPrefabBytesAndDependenciesUnchanged = true, bodyCount = 205, groupCount = 11,
                        nativeEnvelopeCount = nativeBounds.Length, roadEnvelopeCount = roads.Length,
                        otherAdditionEnvelopeCount = plan.otherBounds.Length
                    }));
                }
                Debug.Log("PB_SOURCE_TOWER_CLEARANCE_PASS levels=5 originalSceneUntouched=true snapshot=saved-authored-only");
            }
            catch
            {
                // Atomic owned rollback after any save/guard failure; never restore external inputs.
                foreach (var plan in plans)
                    if (!File.ReadAllBytes(plan.path).SequenceEqual(plan.beforeBytes))
                    { File.WriteAllBytes(plan.path, plan.beforeBytes); AssetDatabase.ImportAsset(plan.path, ImportAssetOptions.ForceSynchronousImport); }
                throw;
            }
            finally
            {
                foreach (var plan in plans) if (plan.world != null) PrefabUtility.UnloadPrefabContents(plan.world);
                EditorSceneManager.CloseScene(nativeScene, true);
            }
        }

        public static void RepairSavedSourceRoadClearance() => RepairSavedSourceRoadClearanceCore(false);
        public static void RepairSavedSourceRoadClearanceWithScaling() => RepairSavedSourceRoadClearanceCore(true);

        private static void RepairSavedSourceRoadClearanceCore(bool allowScaling)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Source road authoring requires Edit Mode.");
            var paths = Enumerable.Range(1, 5).Select(n => WorldFolder + "/SourceL" + n.ToString("000") + "_World.prefab").ToArray();
            var inputs = AssetDatabase.GetDependencies(paths.Concat(new[] { SourceScene, DonorScene }).ToArray(), true)
                .Concat(Directory.GetFiles(DefinitionFolder, "*", SearchOption.AllDirectories))
                .SelectMany(p => new[] { p, p + ".meta" }).Where(File.Exists)
                .Where(p => !paths.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal)
                .ToDictionary(p => p, Hash);
            var definitionEdits = new Dictionary<string, SourceDefinitionEdit>();
            if (allowScaling)
                foreach (var level in Enumerable.Range(1, 5))
                    foreach (var stage in new[] { 7, 8, 9 })
                        for (var slot = 0; slot < (stage == 7 ? 16 : stage == 8 ? 12 : 8); slot++)
                        {
                            var path = DefinitionFolder + "/L" + level.ToString("000") + "-SOURCE-" + stage + "-" + slot + ".asset";
                            var asset = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
                            Require(asset != null, "Own scaled definition is missing: " + path);
                            definitionEdits.Add(path, new SourceDefinitionEdit { path = path, asset = asset, beforeBytes = File.ReadAllBytes(path), beforeJson = EditorJsonUtility.ToJson(asset) });
                            inputs.Remove(path); // exact own derived fields are guarded separately below, all other inputs remain SHA-locked
                        }
            Require(definitionEdits.Count == (allowScaling ? 180 : 0), "Source7-9 exact own definition whitelist coverage changed.");
            Debug.Log("PB_SOURCE_SCALE_INPUT_RECEIPT " + JsonUtility.ToJson(new SourceScaleInputReceipt { baseSceneSha256 = inputs[SourceScene],
                primarySceneSha256 = inputs[DonorScene], sourceModelAndDependencyPaths = inputs.Keys.ToArray(), sourceModelAndDependencySha256s = inputs.Values.ToArray(),
                ownDefinitionPaths = definitionEdits.Keys.ToArray(), ownDefinitionBeforeSha256s = definitionEdits.Values.Select(e => HashBytes(e.beforeBytes)).ToArray() }));
            var nativeScene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
            var plans = new List<RoadRepackPlan>();
            RepackIntrinsicCache searchCache = null;
            Exception originalFailure = null;
            try
            {
                // Single scene opening can unload asset objects. File/JSON snapshots remain authoritative, object references do not.
                foreach (var edit in definitionEdits.Values) RefreshSourceDefinitionReference(edit);
                var bindings = Find<ArenaSceneBindings>(nativeScene).Single();
                var nativeSnapshots = Find<Component>(nativeScene).Where(c => c != null).ToDictionary(c => c, c => EditorJsonUtility.ToJson(c));
                Physics.SyncTransforms();
                var nativeRenderers = SavedNativeRendererReservations(nativeScene, out var nativeRendererLabels, out var nativeRendererCoverage);
                var colliderLabels = new List<string>();
                var native = nativeRenderers.Concat(SavedNativeColliderReservations(nativeScene, bindings.supportCollider, inputs,
                    out var nativeMeshReceipts, colliderLabels)).ToArray();
                var nativeLabels = nativeRendererLabels.Concat(colliderLabels).ToArray();
                Require(native.Length == nativeLabels.Length, "Native obstacle provenance coverage differs from bounds coverage.");
                var roadGeometry = new List<RoadTriangle>();
                var roads = SavedDowntownRoadTriangleReservations(nativeScene, out var roadObjects, out var roadPaths, out var roadTriangles, roadGeometry);
                var exactRoads = roadGeometry.ToArray();
                Require(exactRoads.Length == 34 && roads.Length == exactRoads.Length, "Exact road triangle coverage is incomplete.");
                var domain = new PlacementDomain(bindings);
                var inset = GrowthCurve.DiameterForLevel(11, GrowthProfileId.SourceCampaign) * ApertureVisualContract.OuterRadius / GrowthCurve.BaseDiameter + .08f;
                var grid = new List<Vector2>();
                for (var z = Mathf.Ceil(domain.Support.min.z + inset); z <= domain.Support.max.z - inset; z += 1f)
                    for (var x = Mathf.Ceil(domain.Support.min.x + inset); x <= domain.Support.max.x - inset; x += 1f)
                        if (domain.Contains(new Vector2(x, z), inset)) grid.Add(new Vector2(x, z));
                Require(grid.Count > 0 && native.Length > 0 && roads.Length == 34, "Saved source repack geometry coverage is incomplete.");
                searchCache = new RepackIntrinsicCache(domain, inset, native, exactRoads, grid);
                foreach (var path in paths)
                {
                    var world = PrefabUtility.LoadPrefabContents(path);
                    var plan = new RoadRepackPlan { path = path, world = world, beforeBytes = File.ReadAllBytes(path), levelId = Path.GetFileNameWithoutExtension(path).Substring(6, 4) };
                    plans.Add(plan);
                    var bodies = world.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                    Require(bodies.Length == 205 && world.GetComponentsInChildren<ArenaMicroScene>(true).Length == 11 &&
                        bodies.All(b => !IsAutomotiveOrLiving(b)), "Source road repack requires the unchanged 205/11 static roster.");
                    Require(world.GetComponentsInChildren<ArenaMicroScene>(true).All(g => !g.ReplenishmentEnabled), "Source road repack must retain finite groups.");
                    var tower = bodies.Single(b => b.StableInstanceId == plan.levelId + "-SOURCE-10-0");
                    var capsule = tower.GetComponent<CapsuleCollider>();
                    Require(capsule != null && Mathf.Abs(capsule.radius - 9f) < .0001f && tower.transform.lossyScale == Vector3.one,
                        "Certified fixed source tower geometry changed.");
                    var plaza = world.GetComponentsInChildren<Transform>(true).Single(t => t.name == "TowerPlaza");
                    var towerCenter = new Vector2(tower.transform.position.x, tower.transform.position.z);
                    var plazaBounds = RenderBounds(plaza.gameObject);
                    Require(SkylineBodies(bodies, plan.levelId).All(b => (int)b.GetComponent<Rigidbody>().constraints == 80), "Source skyline upright constraints changed.");
                    var text = System.Text.Encoding.UTF8.GetString(plan.beforeBytes);
                    var moves = bodies.Where(b => b != tower).Select(b =>
                    {
                        var marker = b.GetComponent<DownloadedAssetPlacementMarker>();
                        Require(marker != null, "Source repack lacks its own provenance marker: " + b.StableInstanceId);
                        var bounds = RenderBounds(b.gameObject);
                        foreach (var c in b.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger)) bounds.Encapsulate(c.bounds);
                        var goId = SavedBodyGameObjectId(text, b.StableInstanceId);
                        var serializedMarker = new SerializedObject(marker);
                        return new SourcePoseMove { body = b, marker = marker, bounds = bounds, originalBounds = bounds, oldPosition = b.transform.position,
                            oldScale = b.transform.localScale, originalRendererDimensions = RenderBounds(b.gameObject).size,
                            bodyComponentId = SavedBodyComponentId(text, b.StableInstanceId),
                            definition = b.GetComponent<CollectibleAuthoring>().definition,
                            scaleAllowed = allowScaling && (b.StableInstanceId.StartsWith(plan.levelId + "-SOURCE-7-", StringComparison.Ordinal) || b.StableInstanceId.StartsWith(plan.levelId + "-SOURCE-8-", StringComparison.Ordinal) || b.StableInstanceId.StartsWith(plan.levelId + "-SOURCE-9-", StringComparison.Ordinal)),
                            oldLocal = b.transform.localPosition, oldManifest = serializedMarker.FindProperty("manifestPosition").vector3Value,
                            oldResolved = serializedMarker.FindProperty("resolvedPosition").vector3Value,
                            transformId = SavedComponentId(text, 4, goId), markerId = SavedMarkerId(text, goId) };
                    }).OrderByDescending(m => m.bounds.size.x * m.bounds.size.z).ThenBy(m => m.body.StableInstanceId, StringComparer.Ordinal).ToArray();
                    Require(moves.Length == 204, "Source repack addition count changed.");
                    // Try retain-first, then all-movable large-first if retained small props block a parcel.
                    var complete = PlanRoadRepack(moves, true, grid, domain, inset, native, nativeLabels, exactRoads, towerCenter, plazaBounds, plan.levelId, allowScaling, searchCache, 1f, !allowScaling);
                    plan.strategy = "retain-safe-large-first";
                    if (!complete)
                    {
                        complete = PlanRoadRepack(moves, false, grid, domain, inset, native, nativeLabels, exactRoads, towerCenter, plazaBounds, plan.levelId, allowScaling, searchCache, 1f, !allowScaling);
                        plan.strategy = "all-movable-large-first";
                    }
                    if (!complete && allowScaling)
                        foreach (var cap in new[] { .95f, .9f, .85f, .8f, .75f, .7f, .65f, .6f, .55f, .5f, .45f, .4f, .35f, .3f, .25f })
                        {
                            complete = PlanRoadRepack(moves, false, grid, domain, inset, native, nativeLabels, exactRoads,
                                towerCenter, plazaBounds, plan.levelId, true, searchCache, cap, cap == .25f);
                            plan.strategy = "all-movable-large-first-cap=" + cap.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                            if (complete) break;
                        }
                    Require(complete, "BLOCKED: no complete native-safe 204-body road repack for " + plan.levelId + "; no prefabs saved.");
                    plan.moves = moves;
                    plan.changed = moves.Where(m => m.newPosition != m.oldPosition || m.scaleFactor < 1f).ToArray();
                    foreach (var move in moves.Where(m => m.scaleFactor < 1f))
                    {
                        var definitionPath = AssetDatabase.GetAssetPath(move.definition);
                        Require(definitionEdits.ContainsKey(definitionPath),
                            "Scale attempted a shared/unapproved definition: " + move.body.StableInstanceId + " path=" + definitionPath);
                        var edit = definitionEdits[definitionPath];
                        if (edit.asset == null) RefreshSourceDefinitionReference(edit);
                        Require(edit.asset == move.definition, "Scaled definition identity differs after reload: " + move.body.StableInstanceId + " path=" + definitionPath);
                        edit.move = move;
                    }
                    plan.components = world.GetComponentsInChildren<Component>(true);
                    Require(plan.components.All(c => c != null), "Source world has a missing component.");
                    plan.snapshots = plan.components.ToDictionary(c => c, c => RepackComponentSnapshot(plan, c));
                    plan.gameObjects = world.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.gameObject, t => EditorJsonUtility.ToJson(t.gameObject));
                    Debug.Log("PB_SOURCE_ROAD_REPACK_PLANNED level=" + plan.levelId + " strategy=" + plan.strategy + " moved=" + plan.changed.Length + " retained=" + (204 - plan.changed.Length));
                }
                AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                // All five plans are complete before any mutation or save.
                foreach (var plan in plans)
                {
                    foreach (var move in plan.changed)
                    {
                        move.body.transform.position = move.newPosition;
                        if (move.scaleFactor < 1f) ApplySavedSourceScale(move);
                        var marker = new SerializedObject(move.marker);
                        marker.FindProperty("manifestPosition").vector3Value = move.newPosition;
                        marker.FindProperty("resolvedPosition").vector3Value = move.newPosition;
                        marker.ApplyModifiedPropertiesWithoutUndo();
                    }
                    Physics.SyncTransforms();
                    foreach (var move in plan.moves)
                    {
                        var actual = RenderBounds(move.body.gameObject);
                        foreach (var collider in move.body.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger)) actual.Encapsulate(collider.bounds);
                        var predicted = new Bounds(move.bounds.center + (move.newPosition - move.oldPosition), move.bounds.size);
                        Require(Vector3.Distance(actual.center, predicted.center) < .01f && Vector3.Distance(actual.size, predicted.size) < .01f,
                            "Scaled actual renderer/collider envelope differs from certified planned geometry: " + move.body.StableInstanceId);
                    }
                    var actualEnvelopes = plan.moves.Select(move =>
                    {
                        var footprint = RenderBounds(move.body.gameObject);
                        foreach (var collider in move.body.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger)) footprint.Encapsulate(collider.bounds);
                        return footprint;
                    }).ToArray();
                    var fixedTower = plan.world.GetComponentsInChildren<RuntimeCollectibleBody>(true).Single(b => b.StableInstanceId == plan.levelId + "-SOURCE-10-0");
                    var fixedTowerCenter = new Vector2(fixedTower.transform.position.x, fixedTower.transform.position.z);
                    var fixedPlaza = RenderBounds(plan.world.GetComponentsInChildren<Transform>(true).Single(t => t.name == "TowerPlaza").gameObject);
                    for (var i = 0; i < actualEnvelopes.Length; i++)
                    {
                        var move = plan.moves[i]; var footprint = actualEnvelopes[i];
                        move.nativeClearance = MinimumRectangleClearance(footprint, native); move.roadClearance = MinimumRoadClearance(footprint, exactRoads);
                        move.ownClearance = Mathf.Min(MinimumRectangleClearance(footprint, actualEnvelopes.Where((b, index) => index != i)),
                            MinimumRectangleClearance(footprint, new[] { fixedPlaza }), MinimumCircleClearance(fixedTowerCenter, 9f, new[] { footprint }));
                        Require(move.nativeClearance >= .3f && move.roadClearance >= 1.5f && move.ownClearance >= .3f &&
                            MinimumCircleClearance(new Vector2(0, 2), 2.2f, new[] { footprint }) >= .3f &&
                            domain.Contains(new Vector2(move.newPosition.x, move.newPosition.z), inset) &&
                            domain.Contains(new Vector2(footprint.min.x, footprint.min.z), 0) && domain.Contains(new Vector2(footprint.min.x, footprint.max.z), 0) &&
                            domain.Contains(new Vector2(footprint.max.x, footprint.min.z), 0) && domain.Contains(new Vector2(footprint.max.x, footprint.max.z), 0),
                            "Actual measured scaled/moved geometry failed final clearance: " + move.body.StableInstanceId);
                    }
                    foreach (var pair in plan.snapshots) Require(pair.Value == RepackComponentSnapshot(plan, pair.Key), "Source repack changed an unapproved component: " + pair.Key.name);
                    foreach (var pair in plan.gameObjects) Require(pair.Value == EditorJsonUtility.ToJson(pair.Key), "Source repack changed a GameObject structure.");
                }
                AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                foreach (var edit in definitionEdits.Values)
                {
                    Require(NormalizeScaledDefinitionJson(edit.beforeJson, edit.move != null) == NormalizeScaledDefinitionJson(EditorJsonUtility.ToJson(edit.asset), edit.move != null),
                        "Scaling changed a definition field outside approved geometry metadata: " + edit.path);
                    if (edit.move != null) { EditorUtility.SetDirty(edit.asset); AssetDatabase.SaveAssetIfDirty(edit.asset); }
                    Require(NormalizeScaledDefinitionBytes(System.Text.Encoding.UTF8.GetString(edit.beforeBytes), edit.move != null) == NormalizeScaledDefinitionBytes(File.ReadAllText(edit.path), edit.move != null),
                        "Scaled definition bytes changed outside exact geometry whitelist: " + edit.path);
                }
                AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                foreach (var plan in plans)
                {
                    if (plan.changed.Length > 0)
                    { PrefabUtility.SaveAsPrefabAsset(plan.world, plan.path, out var success); Require(success, "Source road repack save failed."); }
                    Require(NormalizeRepackBytes(plan, System.Text.Encoding.UTF8.GetString(plan.beforeBytes)) == NormalizeRepackBytes(plan, File.ReadAllText(plan.path)),
                        "Source repack changed bytes outside its exact authorized pose/Source7-9 scale metadata whitelist.");
                    AssertTowerInputsUnchanged(inputs, nativeSnapshots);
                    Debug.Log("PB_SOURCE_ROAD_REPACK_RECEIPT " + JsonUtility.ToJson(new RoadRepackReceipt
                    {
                        levelId = plan.levelId, worldPrefab = plan.path, strategy = plan.strategy,
                        beforeSha256 = HashBytes(plan.beforeBytes), afterSha256 = Hash(plan.path),
                        baseSceneSha256 = inputs[SourceScene], primarySceneSha256 = inputs[DonorScene], definitionsSha256 = SourceDefinitionsHash(),
                        dependenciesSha256 = HashText(string.Join("\n", inputs.Select(p => p.Key + ":" + p.Value))), protectedInputCount = inputs.Count,
                        roadSourceObjects = roadObjects, roadMeshPaths = roadPaths, roadMeshSha256s = roadPaths.Select(p => inputs[p]).ToArray(),
                        nativeMeshColliderInputs = nativeMeshReceipts, nativeRendererCoverage = nativeRendererCoverage, roadTriangleCount = roadTriangles,
                        roadClearanceMethod = "exact transformed triangle/XZ rectangle Euclidean minimum distance >=1.5; all34triangles retained",
                        bodyCount = 205, groupCount = 11, movedCount = plan.moves.Count(m => m.newPosition != m.oldPosition), retainedCount = plan.moves.Count(m => m.newPosition == m.oldPosition),
                        scaledCount = plan.moves.Count(m => m.scaleFactor < 1f),
                        motorInset = inset, nativeMargin = .3f, ownMargin = .3f, roadMargin = 1.5f,
                        poses = plan.moves.Select(m => new RepackPoseReceipt { id = m.body.StableInstanceId, oldPosition = m.oldPosition, newPosition = m.newPosition,
                            transformId = m.transformId, markerId = m.markerId, changed = m.newPosition != m.oldPosition || m.scaleFactor < 1f,
                            oldFieldValues = new[] { m.oldLocal, m.oldManifest, m.oldResolved },
                            scaleFactor = m.scaleFactor, oldScale = m.oldScale, newScale = m.body.transform.localScale,
                            actualRendererDimensions = RenderBounds(m.body.gameObject).size,
                            requiredCaptureDiameter = m.body.RequiredCaptureDiameterOverride, cullingExtent = m.body.AuthoredWorldCullingExtent,
                            scaledDefinitionPath = m.scaleFactor < 1f ? AssetDatabase.GetAssetPath(m.definition) : "",
                            newFieldValues = new[] { m.body.transform.localPosition, new SerializedObject(m.marker).FindProperty("manifestPosition").vector3Value,
                                new SerializedObject(m.marker).FindProperty("resolvedPosition").vector3Value },
                            minimumNativeClearance = m.nativeClearance, minimumRoadClearance = m.roadClearance, minimumOwnClearance = m.ownClearance }).ToArray(),
                        allOtherPrefabBytesAndDependenciesUnchanged = true, towersPlazasAndGroupsUnchanged = true,
                        scalingEnabled = allowScaling, scaleWhitelist = SourceScaleWhitelist,
                        definitions = definitionEdits.Values.Where(e => e.move != null && e.move.body.StableInstanceId.StartsWith(plan.levelId, StringComparison.Ordinal))
                            .Select(e => new SourceDefinitionReceipt { path = e.path, beforeSha256 = HashBytes(e.beforeBytes), afterSha256 = Hash(e.path), scaleFactor = e.move.scaleFactor,
                                value = e.asset.value, mass = e.asset.mass, tier = e.asset.tier, id = e.asset.stableId }).ToArray()
                    }));
                }
                Debug.Log("PB_SOURCE_ROAD_REPACK_PASS levels=5 savedSourceOnly=true");
            }
            catch (Exception exception)
            {
                originalFailure = exception;
                Debug.LogError("PB_SOURCE_ROAD_REPACK_ORIGINAL_EXCEPTION " + exception);
                // Restore every owned file even when its Unity object was unloaded; each cleanup failure is separate from the original cause.
                foreach (var edit in definitionEdits.Values)
                    try
                    {
                        if (!File.Exists(edit.path) || !File.ReadAllBytes(edit.path).SequenceEqual(edit.beforeBytes))
                        {
                            File.WriteAllBytes(edit.path, edit.beforeBytes);
                            AssetDatabase.ImportAsset(edit.path, ImportAssetOptions.ForceSynchronousImport);
                        }
                        if (edit.asset == null) edit.asset = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(edit.path);
                        if (edit.asset != null)
                        { EditorJsonUtility.FromJsonOverwrite(edit.beforeJson, edit.asset); EditorUtility.ClearDirty(edit.asset); }
                        Require(File.ReadAllBytes(edit.path).SequenceEqual(edit.beforeBytes), "Definition rollback byte mismatch: " + edit.path);
                    }
                    catch (Exception cleanup) { Debug.LogError("PB_SOURCE_ROAD_REPACK_ROLLBACK_FAILED definition=" + edit.path + " original=" + exception.GetType().Name + " cleanup=" + cleanup); }
                foreach (var plan in plans)
                    try
                    {
                        if (!File.Exists(plan.path) || !File.ReadAllBytes(plan.path).SequenceEqual(plan.beforeBytes))
                        { File.WriteAllBytes(plan.path, plan.beforeBytes); AssetDatabase.ImportAsset(plan.path, ImportAssetOptions.ForceSynchronousImport); }
                        Require(File.ReadAllBytes(plan.path).SequenceEqual(plan.beforeBytes), "World rollback byte mismatch: " + plan.path);
                    }
                    catch (Exception cleanup) { Debug.LogError("PB_SOURCE_ROAD_REPACK_ROLLBACK_FAILED world=" + plan.path + " original=" + exception.GetType().Name + " cleanup=" + cleanup); }
                throw;
            }
            finally
            {
                searchCache?.LogTotals();
                Exception cleanupFailure = null;
                foreach (var plan in plans)
                    try { if (plan.world != null) PrefabUtility.UnloadPrefabContents(plan.world); }
                    catch (Exception cleanup) { cleanupFailure = cleanup; Debug.LogError("PB_SOURCE_ROAD_REPACK_UNLOAD_FAILED world=" + plan.path + " cleanup=" + cleanup); }
                try { EditorSceneManager.CloseScene(nativeScene, true); }
                catch (Exception cleanup) { cleanupFailure = cleanup; Debug.LogError("PB_SOURCE_ROAD_REPACK_CLOSE_FAILED " + cleanup); }
                if (originalFailure == null && cleanupFailure != null) throw new InvalidOperationException("Source repack cleanup failed.", cleanupFailure);
            }
        }

        private static void RefreshSourceDefinitionReference(SourceDefinitionEdit edit)
        {
            var wasLive = edit.asset != null;
            Require(File.ReadAllBytes(edit.path).SequenceEqual(edit.beforeBytes), "Own definition changed before scaled editing: " + edit.path);
            edit.asset = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(edit.path);
            Require(edit.asset != null, "Own scaled definition cannot reload after scene opening: " + edit.path);
            Require(EditorJsonUtility.ToJson(edit.asset) == edit.beforeJson, "Own definition differs after scene-open reload: " + edit.path);
            Debug.Log("PB_SOURCE_DEFINITION_REFERENCE_RELOADED path=" + edit.path + " previousReferenceLive=" + wasLive + " currentInstance=" + edit.asset.GetInstanceID());
        }

        private static bool PlanRoadRepack(SourcePoseMove[] moves, bool retainFirst, List<Vector2> grid, PlacementDomain domain, float inset,
            Bounds[] native, string[] nativeLabels, RoadTriangle[] roads, Vector2 tower, Bounds plaza, string levelId, bool allowScaling = false, RepackIntrinsicCache searchCache = null, float maximumFactor = 1f, bool detailedFailure = true)
        {
            Require(searchCache != null, "Repack requires the invocation-bound exact intrinsic cache.");
            Require(maximumFactor >= .25f && maximumFactor <= 1f, "Invalid own scaling cap.");
            foreach (var move in moves)
            {
                move.scaleFactor = move.scaleAllowed ? maximumFactor : 1f;
                move.bounds = move.scaleFactor == 1f ? move.originalBounds : new Bounds(
                    move.oldPosition + (move.originalBounds.center - move.oldPosition) * move.scaleFactor, move.originalBounds.size * move.scaleFactor);
                move.newPosition = move.oldPosition;
            }
            Debug.Log("PB_SOURCE_REPACK_CAP_BEGIN level=" + levelId + " retainFirst=" + retainFirst + " cap=" + maximumFactor);
            var occupied = new List<Bounds> { plaza };
            var pending = new List<SourcePoseMove>();
            Bounds At(SourcePoseMove move, Vector2 p) => new Bounds(move.bounds.center + new Vector3(p.x - move.oldPosition.x, 0, p.y - move.oldPosition.z), move.bounds.size);
            bool DynamicSafe(SourcePoseMove move, Vector2 p)
            {
                var b = At(move, p);
                return RectanglesClear(b, occupied, .3f) && MinimumCircleClearance(tower, 9f, new[] { b }) >= .3f &&
                    MinimumCircleClearance(new Vector2(0, 2), 2.2f, new[] { b }) >= .3f;
            }
            bool Safe(SourcePoseMove move, Vector2 p) => searchCache.IntrinsicSafe(At(move, p), p) && DynamicSafe(move, p);
            IEnumerable<Vector2> OrderedLegal(SourcePoseMove move, bool fine, Vector2 preferred) => searchCache.LegalPositions(move, fine)
                .OrderBy(p => (p - preferred).sqrMagnitude).ThenBy(p => p.y).ThenBy(p => p.x);
            void Place(SourcePoseMove move, Vector2 p)
            { move.newPosition = new Vector3(p.x, move.oldPosition.y, p.y); occupied.Add(At(move, p)); }
            if (retainFirst)
                foreach (var move in moves)
                {
                    var p = new Vector2(move.oldPosition.x, move.oldPosition.z);
                    if (Safe(move, p)) Place(move, p); else pending.Add(move);
                }
            else pending.AddRange(moves.OrderByDescending(m => m.bounds.size.x * m.bounds.size.z).ThenBy(m => m.body.StableInstanceId, StringComparer.Ordinal));
            foreach (var move in pending)
            {
                var preferred = new Vector2(move.oldPosition.x, move.oldPosition.z);
                if (!retainFirst && Safe(move, preferred)) { Place(move, preferred); continue; }
                var found = false;
                foreach (var p in OrderedLegal(move, false, preferred))
                    if (DynamicSafe(move, p)) { Place(move, p); found = true; break; }
                if (!found) foreach (var p in OrderedLegal(move, true, preferred))
                    if (DynamicSafe(move, p)) { Place(move, p); found = true; break; }
                if (!found && move.scaleAllowed)
                {
                    // Largest successful uniform factor wins; factors are relative to this saved instance, never the source asset.
                    foreach (var factor in new[] { 1f, .95f, .9f, .85f, .8f, .75f, .7f, .65f, .6f, .55f, .5f, .45f, .4f, .35f, .3f, .25f }.Where(f => f < maximumFactor))
                    {
                        move.scaleFactor = factor;
                        move.bounds = new Bounds(move.oldPosition + (move.originalBounds.center - move.oldPosition) * factor, move.originalBounds.size * factor);
                        if (Safe(move, preferred)) { Place(move, preferred); found = true; }
                        else foreach (var candidate in OrderedLegal(move, false, preferred)) if (DynamicSafe(move, candidate)) { Place(move, candidate); found = true; break; }
                        if (!found) foreach (var candidate in OrderedLegal(move, true, preferred)) if (DynamicSafe(move, candidate)) { Place(move, candidate); found = true; break; }
                        if (found) break;
                    }
                    Debug.Log("PB_SOURCE_SCALE_PLAN id=" + move.body.StableInstanceId + " factor=" + move.scaleFactor + " found=" + found + " plannedEnvelope=" + move.bounds);
                }
                if (found) continue;
                if (!found)
                {
                    Debug.Log("PB_SOURCE_REPACK_CAP_FAILED level=" + levelId + " retainFirst=" + retainFirst + " cap=" + maximumFactor +
                        " id=" + move.body.StableInstanceId + " factor=" + move.scaleFactor + " size=" + move.bounds.size);
                    if (!detailedFailure) return false;
                    DiagnoseRoadRepackCapacity(move, 1f, domain, inset, native, nativeLabels, roads, occupied, tower, plaza, levelId, retainFirst);
                    var finer = DiagnoseRoadRepackCapacity(move, .25f, domain, inset, native, nativeLabels, roads, occupied, tower, plaza, levelId, retainFirst);
                    if (finer.ownFeasibleCount > 0) { Place(move, finer.nearestOwnFeasible); continue; }
                    var best = grid.Select(p => new { p, b = At(move, p) }).Select(q => new { q.p, q.b,
                        n = MinimumRectangleClearance(q.b, native), r = MinimumRoadClearance(q.b, roads), o = MinimumRectangleClearance(q.b, occupied) })
                        .OrderByDescending(q => Mathf.Min(q.n - .3f, q.r - 1.5f, q.o - .3f, MinimumCircleClearance(tower, 9f, new[] { q.b }) - .3f))
                        .ThenBy(q => (q.p - preferred).sqrMagnitude).First();
                    foreach (var probe in new[] { best.p, best.p + Vector2.right, best.p - Vector2.right, best.p + Vector2.up, best.p - Vector2.up,
                        best.p + Vector2.right * 2, best.p - Vector2.right * 2, best.p + Vector2.up * 2, best.p - Vector2.up * 2 }.Where(p => domain.Contains(p, inset)))
                    {
                        var footprint = At(move, probe);
                        var blockers = native.Select((bounds, index) => new { bounds, label = nativeLabels[index], clearance = MinimumRectangleClearance(footprint, new[] { bounds }) })
                            .OrderBy(b => b.clearance).ThenBy(b => b.label, StringComparer.Ordinal).Take(12)
                            .Select(b => b.label + "|bounds=" + b.bounds + "|clearance=" + b.clearance.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                        Debug.Log("PB_SOURCE_ROAD_REPACK_NATIVE_BLOCKERS level=" + levelId + " id=" + move.body.StableInstanceId +
                            " candidate=" + probe + " footprint=" + footprint + " road=" + MinimumRoadClearance(footprint, roads) +
                            " native=" + MinimumRectangleClearance(footprint, native) + " envelopes=" + string.Join(" ; ", blockers));
                    }
                    Debug.Log("PB_SOURCE_ROAD_REPACK_BLOCKED level=" + levelId + " retainFirst=" + retainFirst + " id=" + move.body.StableInstanceId +
                        " size=" + move.bounds.size + " bestCenter=" + best.p + " native=" + best.n + " road=" + best.r + " own=" + best.o);
                    return false;
                }
            }
            // Revalidate every final pair, including bodies planned later, before returning a complete plan.
            var final = moves.Select(m => At(m, new Vector2(m.newPosition.x, m.newPosition.z))).ToArray();
            for (var i = 0; i < moves.Length; i++)
            {
                moves[i].nativeClearance = MinimumRectangleClearance(final[i], native);
                moves[i].roadClearance = MinimumRoadClearance(final[i], roads);
                moves[i].ownClearance = Mathf.Min(MinimumRectangleClearance(final[i], final.Where((b, index) => index != i)),
                    MinimumRectangleClearance(final[i], new[] { plaza }), MinimumCircleClearance(tower, 9f, new[] { final[i] }));
                Require(moves[i].nativeClearance >= .3f && moves[i].roadClearance >= 1.5f && moves[i].ownClearance >= .3f, "Final repack pair clearance failed.");
            }
            Debug.Log("PB_SOURCE_REPACK_CAP_COMPLETE level=" + levelId + " retainFirst=" + retainFirst + " cap=" + maximumFactor);
            return true;
        }

        private static float MinimumRectangleClearance(Bounds a, IEnumerable<Bounds> rectangles)
        {
            var minimum = float.PositiveInfinity;
            foreach (var b in rectangles)
            {
                var dx = Mathf.Max(0f, Mathf.Max(a.min.x - b.max.x, b.min.x - a.max.x));
                var dz = Mathf.Max(0f, Mathf.Max(a.min.z - b.max.z, b.min.z - a.max.z));
                minimum = Mathf.Min(minimum, Mathf.Sqrt(dx * dx + dz * dz));
                if (minimum == 0f) break;
            }
            return minimum;
        }

        public static void DiagnoseSavedSourceFixedGuards()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Saved fixed-guard diagnostic requires Edit Mode.");
            var path = WorldFolder + "/SourceL001_World.prefab";
            var inputs = AssetDatabase.GetDependencies(new[] { path, SourceScene, DonorScene }, true)
                .SelectMany(p => new[] { p, p + ".meta" }).Where(File.Exists).Distinct(StringComparer.Ordinal).ToDictionary(p => p, Hash);
            var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single); GameObject world = null;
            try
            {
                var bindings = Find<ArenaSceneBindings>(scene).Single();
                var original = Find<Component>(scene).Where(c => c != null).ToDictionary(c => c, c => EditorJsonUtility.ToJson(c));
                Physics.SyncTransforms();
                var renderers = SavedNativeRendererReservations(scene, out var rendererLabels, out var coverage);
                var colliderLabels = new List<string>();
                var native = renderers.Concat(SavedNativeColliderReservations(scene, bindings.supportCollider, inputs, out var meshInputs, colliderLabels)).ToArray();
                var labels = rendererLabels.Concat(colliderLabels).ToArray();
                var exact = new List<RoadTriangle>();
                SavedDowntownRoadTriangleReservations(scene, out var roadObjects, out var roadPaths, out var roadCount, exact);
                Require(exact.Count == 34 && roadCount == 34, "Diagnostic exact road coverage differs.");
                world = PrefabUtility.LoadPrefabContents(path);
                var componentSnapshots = world.GetComponentsInChildren<Component>(true).Where(c => c != null).ToDictionary(c => c, c => EditorJsonUtility.ToJson(c));
                var target = world.GetComponentsInChildren<RuntimeCollectibleBody>(true).Single(b => b.StableInstanceId == "L001-SOURCE-9-2");
                var bounds = RenderBounds(target.gameObject);
                foreach (var collider in target.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger)) bounds.Encapsulate(collider.bounds);
                var move = new SourcePoseMove { body = target, oldPosition = target.transform.position, bounds = bounds };
                var tower = world.GetComponentsInChildren<RuntimeCollectibleBody>(true).Single(b => b.StableInstanceId == "L001-SOURCE-10-0");
                var towerCenter = new Vector2(tower.transform.position.x, tower.transform.position.z);
                var plaza = world.GetComponentsInChildren<Transform>(true).Single(t => t.name == "TowerPlaza");
                var plazaBounds = RenderBounds(plaza.gameObject);
                Debug.Log("PB_SOURCE_FIXED_GUARD_INPUT worldSha256=" + inputs[path] + " target=" + target.StableInstanceId + " footprint=" + bounds +
                    " plazaColliders=" + plaza.GetComponentsInChildren<Collider>(true).Length + " plazaPosition=" + plaza.position + " plazaScale=" + plaza.lossyScale);
                var domain = new PlacementDomain(bindings);
                var inset = GrowthCurve.DiameterForLevel(11, GrowthProfileId.SourceCampaign) * ApertureVisualContract.OuterRadius / GrowthCurve.BaseDiameter + .08f;
                foreach (var step in new[] { 1f, .25f })
                    DiagnoseRoadRepackCapacity(move, step, domain, inset, native, labels, exact.ToArray(), new List<Bounds> { plazaBounds },
                        towerCenter, plazaBounds, "L001", true);
                foreach (var pair in componentSnapshots) Require(pair.Value == EditorJsonUtility.ToJson(pair.Key), "Diagnostic changed source prefab state.");
                AssertTowerInputsUnchanged(inputs, original);
                Debug.Log("PB_SOURCE_FIXED_GUARD_DIAGNOSTIC_COMPLETE saved=false inputsUnchanged=true " + coverage);
            }
            finally
            {
                if (world != null) PrefabUtility.UnloadPrefabContents(world);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private sealed class RoadTriangle
        { public Vector2 a, b, c; public Bounds bounds; public string source; }

        private static bool RectanglesClear(Bounds a, IEnumerable<Bounds> obstacles, float margin)
        {
            var squared = margin * margin;
            foreach (var b in obstacles)
            {
                var dx = Mathf.Max(0f, Mathf.Max(a.min.x - b.max.x, b.min.x - a.max.x));
                var dz = Mathf.Max(0f, Mathf.Max(a.min.z - b.max.z, b.min.z - a.max.z));
                if (dx * dx + dz * dz < squared) return false;
            }
            return true;
        }

        private static bool RoadRectanglesClear(Bounds rectangle, RoadTriangle[] triangles, float margin)
        {
            foreach (var triangle in triangles)
            {
                var dx = Mathf.Max(0f, Mathf.Max(rectangle.min.x - triangle.bounds.max.x, triangle.bounds.min.x - rectangle.max.x));
                var dz = Mathf.Max(0f, Mathf.Max(rectangle.min.z - triangle.bounds.max.z, triangle.bounds.min.z - rectangle.max.z));
                if (dx * dx + dz * dz < margin * margin && RectangleTriangleClearance(rectangle, triangle) < margin) return false;
            }
            return true;
        }

        private static float MinimumRoadClearance(Bounds rectangle, RoadTriangle[] triangles)
        {
            var minimum = float.PositiveInfinity;
            foreach (var triangle in triangles)
            {
                minimum = Mathf.Min(minimum, RectangleTriangleClearance(rectangle, triangle));
                if (minimum == 0f) break;
            }
            return minimum;
        }

        private static float RectangleTriangleClearance(Bounds rectangle, RoadTriangle triangle)
        {
            // SAT gives zero for every actual intersection/touch. Otherwise closest features
            // are a triangle vertex/rectangle edge or a rectangle vertex/triangle edge.
            bool Separated(Vector2 axis)
            {
                if (axis.sqrMagnitude < .000000000001f) return false;
                var middle = rectangle.center.x * axis.x + rectangle.center.z * axis.y;
                var extent = rectangle.extents.x * Mathf.Abs(axis.x) + rectangle.extents.z * Mathf.Abs(axis.y);
                var a = Vector2.Dot(triangle.a, axis); var b = Vector2.Dot(triangle.b, axis); var c = Vector2.Dot(triangle.c, axis);
                return Mathf.Max(a, Mathf.Max(b, c)) < middle - extent || Mathf.Min(a, Mathf.Min(b, c)) > middle + extent;
            }
            Vector2 Normal(Vector2 edge) => new Vector2(-edge.y, edge.x);
            if (!Separated(Vector2.right) && !Separated(Vector2.up) && !Separated(Normal(triangle.b - triangle.a)) &&
                !Separated(Normal(triangle.c - triangle.b)) && !Separated(Normal(triangle.a - triangle.c))) return 0f;
            float PointRectangleSquared(Vector2 p)
            {
                var dx = Mathf.Max(0f, Mathf.Max(rectangle.min.x - p.x, p.x - rectangle.max.x));
                var dz = Mathf.Max(0f, Mathf.Max(rectangle.min.z - p.y, p.y - rectangle.max.z)); return dx * dx + dz * dz;
            }
            float PointSegmentSquared(Vector2 p, Vector2 a, Vector2 b)
            {
                var edge = b - a;
                if (edge.sqrMagnitude < .000000000001f) return (p - a).sqrMagnitude;
                return (p - (a + edge * Mathf.Clamp01(Vector2.Dot(p - a, edge) / edge.sqrMagnitude))).sqrMagnitude;
            }
            var minimum = Mathf.Min(PointRectangleSquared(triangle.a), Mathf.Min(PointRectangleSquared(triangle.b), PointRectangleSquared(triangle.c)));
            for (var i = 0; i < 4; i++)
            {
                var corner = new Vector2((i & 1) == 0 ? rectangle.min.x : rectangle.max.x, (i & 2) == 0 ? rectangle.min.z : rectangle.max.z);
                minimum = Mathf.Min(minimum, Mathf.Min(PointSegmentSquared(corner, triangle.a, triangle.b),
                    Mathf.Min(PointSegmentSquared(corner, triangle.b, triangle.c), PointSegmentSquared(corner, triangle.c, triangle.a))));
            }
            return Mathf.Sqrt(minimum);
        }

        private sealed class RoadPackingCapacity
        {
            public int domainCount, nativeOnlyCount, roadOnlyCount, nativeRoadCount, intrinsicCount, ownFeasibleCount;
            public Vector2 nearestOwnFeasible, bestIntrinsicCenter; public float bestIntrinsicGap = float.NegativeInfinity;
            public int towerBlockedAmongNativeRoad, plazaBlockedAmongNativeRoad, spawnBlockedAmongNativeRoad;
            public int[] fixedFailureMasks = new int[8]; public Vector2 bestFixedNativeRoadCenter;
            public float bestFixedGapAmongNativeRoad = float.NegativeInfinity, bestTowerGap, bestPlazaGap, bestSpawnGap;
        }

        private static RoadPackingCapacity DiagnoseRoadRepackCapacity(SourcePoseMove move, float step, PlacementDomain domain, float inset,
            Bounds[] native, string[] nativeLabels, RoadTriangle[] roads, List<Bounds> occupied, Vector2 tower, Bounds plaza, string levelId, bool retainFirst)
        {
            var result = new RoadPackingCapacity(); var preferred = new Vector2(move.oldPosition.x, move.oldPosition.z);
            var nearestDistance = float.PositiveInfinity;
            for (var z = Mathf.Ceil((domain.Support.min.z + inset) / step) * step; z <= domain.Support.max.z - inset; z += step)
                for (var x = Mathf.Ceil((domain.Support.min.x + inset) / step) * step; x <= domain.Support.max.x - inset; x += step)
                {
                    var p = new Vector2(x, z); if (!domain.Contains(p, inset)) continue;
                    var b = new Bounds(move.bounds.center + new Vector3(x - move.oldPosition.x, 0, z - move.oldPosition.z), move.bounds.size);
                    if (!domain.Contains(new Vector2(b.min.x, b.min.z), 0) || !domain.Contains(new Vector2(b.min.x, b.max.z), 0) ||
                        !domain.Contains(new Vector2(b.max.x, b.min.z), 0) || !domain.Contains(new Vector2(b.max.x, b.max.z), 0)) continue;
                    result.domainCount++;
                    var roadOkay = RoadRectanglesClear(b, roads, 1.5f);
                    var nativeOkay = RectanglesClear(b, native, .3f);
                    if (roadOkay) result.roadOnlyCount++;
                    if (nativeOkay) result.nativeOnlyCount++;
                    if (roadOkay && nativeOkay) result.nativeRoadCount++;
                    var towerGap = MinimumCircleClearance(tower, 9f, new[] { b });
                    var plazaGap = MinimumRectangleClearance(b, new[] { plaza });
                    var spawnGap = MinimumCircleClearance(new Vector2(0, 2), 2.2f, new[] { b });
                    var fixedOkay = towerGap >= .3f && plazaGap >= .3f && spawnGap >= .3f;
                    if (roadOkay && nativeOkay)
                    {
                        var mask = (towerGap < .3f ? 1 : 0) | (plazaGap < .3f ? 2 : 0) | (spawnGap < .3f ? 4 : 0);
                        result.fixedFailureMasks[mask]++;
                        if ((mask & 1) != 0) result.towerBlockedAmongNativeRoad++;
                        if ((mask & 2) != 0) result.plazaBlockedAmongNativeRoad++;
                        if ((mask & 4) != 0) result.spawnBlockedAmongNativeRoad++;
                        var fixedGap = Mathf.Min(towerGap, Mathf.Min(plazaGap, spawnGap)) - .3f;
                        if (fixedGap > result.bestFixedGapAmongNativeRoad)
                        {
                            result.bestFixedGapAmongNativeRoad = fixedGap; result.bestFixedNativeRoadCenter = p;
                            result.bestTowerGap = towerGap; result.bestPlazaGap = plazaGap; result.bestSpawnGap = spawnGap;
                        }
                    }
                    var intrinsic = roadOkay && nativeOkay && fixedOkay;
                    if (intrinsic) result.intrinsicCount++;
                    if (intrinsic && RectanglesClear(b, occupied, .3f))
                    {
                        result.ownFeasibleCount++; var distance = (p - preferred).sqrMagnitude;
                        if (distance < nearestDistance) { nearestDistance = distance; result.nearestOwnFeasible = p; }
                    }
                    var gap = Mathf.Min(MinimumRectangleClearance(b, native) - .3f, MinimumRoadClearance(b, roads) - 1.5f,
                        MinimumCircleClearance(tower, 9f, new[] { b }) - .3f, MinimumRectangleClearance(b, new[] { plaza }) - .3f,
                        MinimumCircleClearance(new Vector2(0, 2), 2.2f, new[] { b }) - .3f);
                    if (gap > result.bestIntrinsicGap) { result.bestIntrinsicGap = gap; result.bestIntrinsicCenter = p; }
                }
            var bestBounds = new Bounds(move.bounds.center + new Vector3(result.bestIntrinsicCenter.x - move.oldPosition.x, 0,
                result.bestIntrinsicCenter.y - move.oldPosition.z), move.bounds.size);
            var nativeBlockers = native.Select((b, i) => new { b, i, gap = MinimumRectangleClearance(bestBounds, new[] { b }) })
                .OrderBy(p => p.gap).ThenBy(p => nativeLabels[p.i], StringComparer.Ordinal).Take(8)
                .Select(p => nativeLabels[p.i] + "|bounds=" + p.b + "|gap=" + p.gap);
            var roadBlockers = roads.Select(t => new { t, gap = RectangleTriangleClearance(bestBounds, t) }).OrderBy(p => p.gap).Take(4)
                .Select(p => p.t.source + "|gap=" + p.gap);
            Debug.Log("PB_SOURCE_ROAD_FIXED_GUARDS level=" + levelId + " id=" + move.body.StableInstanceId + " step=" + step +
                " nativeRoad=" + result.nativeRoadCount + " towerBlocked=" + result.towerBlockedAmongNativeRoad +
                " plazaBlocked=" + result.plazaBlockedAmongNativeRoad + " spawnBlocked=" + result.spawnBlockedAmongNativeRoad +
                " masks0to7=" + string.Join(",", result.fixedFailureMasks) + " maskBits=tower1,plaza2,spawn4" +
                " bestNativeRoadCenter=" + result.bestFixedNativeRoadCenter + " fixedGap=" + result.bestFixedGapAmongNativeRoad +
                " towerGap=" + result.bestTowerGap + " plazaGap=" + result.bestPlazaGap + " spawnGap=" + result.bestSpawnGap +
                " towerCenter=" + tower + " towerRadius=9 plazaBounds=" + plaza + " spawnCenter=(0,2) spawnRadius=2.2 fixedMargins=.3");
            Debug.Log("PB_SOURCE_ROAD_REPACK_CAPACITY level=" + levelId + " id=" + move.body.StableInstanceId + " retainFirst=" + retainFirst +
                " step=" + step + " domain=" + result.domainCount + " nativeOnly=" + result.nativeOnlyCount + " roadOnly=" + result.roadOnlyCount +
                " nativeRoad=" + result.nativeRoadCount + " intrinsicWithoutOwn=" + result.intrinsicCount + " withOwn=" + result.ownFeasibleCount +
                " bestIntrinsicCenter=" + result.bestIntrinsicCenter + " bestIntrinsicGap=" + result.bestIntrinsicGap +
                " nativeBlockers=" + string.Join(" ; ", nativeBlockers) + " roadBlockers=" + string.Join(" ; ", roadBlockers));
            return result;
        }

        private static string RepackComponentSnapshot(RoadRepackPlan plan, Component component)
        {
            var text = EditorJsonUtility.ToJson(component);
            var scaled = plan.changed.FirstOrDefault(m => m.scaleFactor < 1f && (m.body.transform == component || m.marker == component || m.body == component));
            if (plan.changed.Any(m => m.body.transform == component))
            {
                text = NormalizeJsonVector(text, "m_LocalPosition");
                return scaled != null ? NormalizeJsonVector(text, "m_LocalScale") : text;
            }
            if (plan.changed.Any(m => m.marker == component))
            {
                text = NormalizeJsonVector(NormalizeJsonVector(text, "manifestPosition"), "resolvedPosition");
                if (scaled != null)
                {
                    text = NormalizeJsonVector(text, "normalizedRendererDimensions");
                    foreach (var field in new[] { "uniformScale", "targetCaptureDiameter", "visualLift" }) text = NormalizeJsonScalar(text, field);
                }
                return text;
            }
            if (scaled != null && scaled.body == component)
            { foreach (var field in new[] { "requiredCaptureDiameterOverride", "authoredWorldCullingExtent" }) text = NormalizeJsonScalar(text, field); }
            return text;
        }

        private static string NormalizeRepackBytes(RoadRepackPlan plan, string text)
        {
            foreach (var move in plan.changed)
            {
                text = NormalizeSavedPoseField(text, 4, move.transformId, "m_LocalPosition");
                text = NormalizeSavedPoseField(text, 114, move.markerId, "manifestPosition");
                text = NormalizeSavedPoseField(text, 114, move.markerId, "resolvedPosition");
                if (move.scaleFactor < 1f)
                {
                    text = NormalizeSavedPoseField(text, 4, move.transformId, "m_LocalScale");
                    text = NormalizeSavedPoseField(text, 114, move.markerId, "normalizedRendererDimensions");
                    foreach (var field in new[] { "uniformScale", "targetCaptureDiameter", "visualLift" }) text = NormalizeSavedScalarField(text, 114, move.markerId, field);
                    foreach (var field in new[] { "requiredCaptureDiameterOverride", "authoredWorldCullingExtent" }) text = NormalizeSavedScalarField(text, 114, move.bodyComponentId, field);
                }
            }
            return text;
        }

        private static readonly string[] SourceScaleWhitelist = {
            "Source7/8/9 Transform.m_LocalScale", "moved own Transform.m_LocalPosition", "own marker.manifestPosition", "own marker.resolvedPosition",
            "scaled marker.normalizedRendererDimensions", "scaled marker.uniformScale", "scaled marker.targetCaptureDiameter", "scaled marker.visualLift",
            "scaled Body.requiredCaptureDiameterOverride", "scaled Body.authoredWorldCullingExtent",
            "scaled own Definition.normalizedDimensions", "scaled own Definition.effectiveSize", "scaled own Definition.requiredCaptureDiameter", "scaled own Definition.placementClearanceRadius" };

        private static void ApplySavedSourceScale(SourcePoseMove move)
        {
            Require(move.scaleAllowed && move.scaleFactor > 0f && move.scaleFactor < 1f, "Unapproved source scaling target/factor.");
            move.body.transform.localScale = move.oldScale * move.scaleFactor;
            Physics.SyncTransforms();
            var dims = RenderBounds(move.body.gameObject).size;
            var physical = RenderBounds(move.body.gameObject);
            foreach (var collider in move.body.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && !c.isTrigger)) physical.Encapsulate(collider.bounds);
            var effective = Mathf.Sqrt(physical.size.x * physical.size.x + physical.size.z * physical.size.z);
            var capture = effective + .12f;
            Require(float.IsFinite(capture) && capture > .12f, "Scaled source physical footprint is invalid.");
            var body = new SerializedObject(move.body);
            body.FindProperty("requiredCaptureDiameterOverride").floatValue = capture;
            body.FindProperty("authoredWorldCullingExtent").floatValue = physical.size.magnitude * .5f + .15f;
            body.ApplyModifiedPropertiesWithoutUndo();
            var marker = new SerializedObject(move.marker);
            marker.FindProperty("normalizedRendererDimensions").vector3Value = dims;
            marker.FindProperty("targetCaptureDiameter").floatValue = capture;
            marker.FindProperty("uniformScale").floatValue *= move.scaleFactor;
            marker.FindProperty("visualLift").floatValue *= move.scaleFactor;
            marker.ApplyModifiedPropertiesWithoutUndo();
            move.definition.normalizedDimensions = dims; move.definition.effectiveSize = effective;
            move.definition.requiredCaptureDiameter = capture; move.definition.placementClearanceRadius = effective * .5f + .15f;
        }

        private static string SavedBodyComponentId(string text, string id) =>
            System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!114 &(\d+)\r?\n.*?(?=^---|\z)").Cast<System.Text.RegularExpressions.Match>()
                .Single(m => System.Text.RegularExpressions.Regex.IsMatch(m.Value, @"(?m)^  stableInstanceId: " + System.Text.RegularExpressions.Regex.Escape(id) + @"\r?$"))
                .Groups[1].Value;

        private static string NormalizeJsonScalar(string text, string field)
        {
            var expression = "(\"" + System.Text.RegularExpressions.Regex.Escape(field) + "\":)[-+0-9.eE]+";
            Require(System.Text.RegularExpressions.Regex.Matches(text, expression).Count == 1, "Exact JSON scalar field missing: " + field);
            return System.Text.RegularExpressions.Regex.Replace(text, expression, "$1<derived>");
        }

        private static string NormalizeSavedScalarField(string text, int type, string id, string field)
        {
            var pattern = @"(?ms)^--- !u!" + type + " &" + id + @"\r?\n.*?(?=^---|\z)";
            var block = System.Text.RegularExpressions.Regex.Matches(text, pattern);
            Require(block.Count == 1, "Exact saved scalar component block missing: " + id);
            var fieldPattern = @"(?m)(^  " + System.Text.RegularExpressions.Regex.Escape(field) + @": )[-+0-9.eE]+(?=\r?$)";
            Require(System.Text.RegularExpressions.Regex.Matches(block[0].Value, fieldPattern).Count == 1, "Exact saved scalar field missing: " + id + ":" + field);
            return System.Text.RegularExpressions.Regex.Replace(text, pattern, m => System.Text.RegularExpressions.Regex.Replace(m.Value, fieldPattern, "$1<derived>"));
        }

        private static string NormalizeScaledDefinitionJson(string text, bool scaled)
        {
            if (!scaled) return text;
            text = NormalizeJsonVector(text, "normalizedDimensions");
            foreach (var field in new[] { "effectiveSize", "requiredCaptureDiameter", "placementClearanceRadius" }) text = NormalizeJsonScalar(text, field);
            return text;
        }
        private static string NormalizeScaledDefinitionBytes(string text, bool scaled)
        {
            if (!scaled) return text;
            var block = System.Text.RegularExpressions.Regex.Match(text, @"(?m)^--- !u!114 &(\d+)\r?$");
            Require(block.Success, "Definition component block missing."); var id = block.Groups[1].Value;
            text = NormalizeSavedPoseField(text, 114, id, "normalizedDimensions");
            foreach (var field in new[] { "effectiveSize", "requiredCaptureDiameter", "placementClearanceRadius" }) text = NormalizeSavedScalarField(text, 114, id, field);
            return text;
        }
        private sealed class SourceDefinitionEdit
        { public string path, beforeJson; public byte[] beforeBytes; public CollectibleDefinitionAsset asset; public SourcePoseMove move; }
        [Serializable] private sealed class SourceDefinitionReceipt
        { public string path, id, beforeSha256, afterSha256; public float scaleFactor, mass; public int value, tier; }
        [Serializable] private sealed class SourceScaleInputReceipt
        { public string baseSceneSha256, primarySceneSha256; public string[] sourceModelAndDependencyPaths, sourceModelAndDependencySha256s, ownDefinitionPaths, ownDefinitionBeforeSha256s; }

        // Lifetime is one invocation: exact native/road/domain inputs cannot change beneath this cache.
        private sealed class RepackIntrinsicCache
        {
            private readonly PlacementDomain domain; private readonly float inset;
            private readonly RoadTriangle[] roads; private readonly Vector2[] coarse, fine;
            private readonly NativeRectangleIndex native;
            private readonly Dictionary<string, Vector2[]> legal = new Dictionary<string, Vector2[]>(StringComparer.Ordinal);
            private long hits, cold, candidates, nativeChecks;
            private readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
            public RepackIntrinsicCache(PlacementDomain domain, float inset, Bounds[] obstacles, RoadTriangle[] roads, List<Vector2> coarse)
            {
                this.domain = domain; this.inset = inset; this.roads = roads; this.coarse = coarse.ToArray();
                native = new NativeRectangleIndex(obstacles);
                var points = new List<Vector2>();
                for (var z = Mathf.Ceil((domain.Support.min.z + inset) * 4f) * .25f; z <= domain.Support.max.z - inset; z += .25f)
                    for (var x = Mathf.Ceil((domain.Support.min.x + inset) * 4f) * .25f; x <= domain.Support.max.x - inset; x += .25f)
                        if (domain.Contains(new Vector2(x, z), inset)) points.Add(new Vector2(x, z));
                fine = points.ToArray();
                Debug.Log("PB_SOURCE_REPACK_CACHE_READY coarse=" + this.coarse.Length + " fine=" + fine.Length + " native=" + obstacles.Length + " road=" + roads.Length);
            }
            public bool IntrinsicSafe(Bounds b, Vector2 p)
            {
                if (!domain.Contains(p, inset) || !domain.Contains(new Vector2(b.min.x, b.min.z), 0) ||
                    !domain.Contains(new Vector2(b.min.x, b.max.z), 0) || !domain.Contains(new Vector2(b.max.x, b.min.z), 0) ||
                    !domain.Contains(new Vector2(b.max.x, b.max.z), 0)) return false;
                if (!native.Clear(b, .3f, ref nativeChecks)) return false;
                return RoadRectanglesClear(b, roads, 1.5f);
            }
            private static string Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0).ToString("X8");
            public Vector2[] LegalPositions(SourcePoseMove move, bool useFine)
            {
                // Include the arithmetic operands, not a rounded size/offset: At retains its original float operation order.
                var key = (useFine ? "F:" : "C:") + Bits(move.bounds.center.x) + Bits(move.bounds.center.z) +
                    Bits(move.bounds.size.x) + Bits(move.bounds.size.z) + Bits(move.oldPosition.x) + Bits(move.oldPosition.z);
                if (legal.TryGetValue(key, out var cached)) { hits++; return cached; }
                cold++; var timer = System.Diagnostics.Stopwatch.StartNew(); var positions = new List<Vector2>();
                var grid = useFine ? fine : coarse;
                foreach (var p in grid)
                {
                    candidates++;
                    var b = new Bounds(move.bounds.center + new Vector3(p.x - move.oldPosition.x, 0, p.y - move.oldPosition.z), move.bounds.size);
                    if (IntrinsicSafe(b, p)) positions.Add(p);
                }
                cached = positions.ToArray(); legal.Add(key, cached);
                Debug.Log("PB_SOURCE_REPACK_CACHE_COLD id=" + move.body.StableInstanceId + " factor=" + move.scaleFactor + " fine=" + useFine +
                    " tested=" + grid.Length + " legal=" + cached.Length + " elapsedMs=" + timer.ElapsedMilliseconds + " hits=" + hits + " cold=" + cold);
                return cached;
            }
            public void LogTotals() => Debug.Log("PB_SOURCE_REPACK_CACHE_TOTAL hits=" + hits + " cold=" + cold + " candidates=" + candidates +
                " nativeExactChecks=" + nativeChecks + " elapsedMs=" + elapsed.ElapsedMilliseconds);
        }

        private sealed class NativeRectangleIndex
        {
            private const float Cell = 8f;
            private readonly Bounds[] obstacles;
            private readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();
            private readonly int[] seen; private int epoch;
            public NativeRectangleIndex(Bounds[] obstacles)
            {
                this.obstacles = obstacles; seen = new int[obstacles.Length];
                for (var i = 0; i < obstacles.Length; i++)
                    for (var z = Mathf.FloorToInt(obstacles[i].min.z / Cell); z <= Mathf.FloorToInt(obstacles[i].max.z / Cell); z++)
                        for (var x = Mathf.FloorToInt(obstacles[i].min.x / Cell); x <= Mathf.FloorToInt(obstacles[i].max.x / Cell); x++)
                        {
                            var key = new Vector2Int(x, z);
                            if (!cells.TryGetValue(key, out var list)) { list = new List<int>(); cells.Add(key, list); }
                            list.Add(i);
                        }
            }
            public bool Clear(Bounds b, float margin, ref long checks)
            {
                if (epoch == int.MaxValue) { Array.Clear(seen, 0, seen.Length); epoch = 0; }
                epoch++; var squared = margin * margin;
                // Expanded query covers every AABB with Euclidean XZ gap < margin, including across cell boundaries.
                for (var z = (int)Math.Floor(((double)b.min.z - margin) / Cell); z <= (int)Math.Floor(((double)b.max.z + margin) / Cell); z++)
                    for (var x = (int)Math.Floor(((double)b.min.x - margin) / Cell); x <= (int)Math.Floor(((double)b.max.x + margin) / Cell); x++)
                        if (cells.TryGetValue(new Vector2Int(x, z), out var list)) foreach (var index in list)
                        {
                            if (seen[index] == epoch) continue; seen[index] = epoch; checks++;
                            var a = obstacles[index];
                            var dx = Mathf.Max(0f, Mathf.Max(b.min.x - a.max.x, a.min.x - b.max.x));
                            var dz = Mathf.Max(0f, Mathf.Max(b.min.z - a.max.z, a.min.z - b.max.z));
                            if (dx * dx + dz * dz < squared) return false;
                        }
                return true;
            }
        }

        private sealed class SourcePoseMove
        {
            public RuntimeCollectibleBody body; public DownloadedAssetPlacementMarker marker; public Bounds bounds, originalBounds;
            public CollectibleDefinitionAsset definition; public bool scaleAllowed; public float scaleFactor = 1f;
            public Vector3 oldScale, originalRendererDimensions; public string bodyComponentId;
            public Vector3 oldPosition, newPosition, oldLocal, oldManifest, oldResolved; public string transformId, markerId;
            public float nativeClearance, roadClearance, ownClearance;
        }
        private sealed class RoadRepackPlan
        {
            public string path, levelId, strategy; public GameObject world; public byte[] beforeBytes;
            public SourcePoseMove[] moves, changed; public Component[] components;
            public Dictionary<Component, string> snapshots; public Dictionary<GameObject, string> gameObjects;
        }
        [Serializable] private sealed class RepackPoseReceipt
        {
            public string id, transformId, markerId; public bool changed; public Vector3 oldPosition, newPosition;
            public Vector3[] oldFieldValues, newFieldValues; public float minimumNativeClearance, minimumRoadClearance, minimumOwnClearance;
            public float scaleFactor, requiredCaptureDiameter, cullingExtent; public Vector3 oldScale, newScale, actualRendererDimensions; public string scaledDefinitionPath;
        }
        [Serializable] private sealed class RoadRepackReceipt
        {
            public string levelId, worldPrefab, strategy, beforeSha256, afterSha256, baseSceneSha256, primarySceneSha256, definitionsSha256, dependenciesSha256;
            public string[] roadSourceObjects, roadMeshPaths, roadMeshSha256s, nativeMeshColliderInputs; public string nativeRendererCoverage, roadClearanceMethod; public RepackPoseReceipt[] poses;
            public int protectedInputCount, roadTriangleCount, bodyCount, groupCount, movedCount, retainedCount, scaledCount;
            public float motorInset, nativeMargin, ownMargin, roadMargin; public bool allOtherPrefabBytesAndDependenciesUnchanged, towersPlazasAndGroupsUnchanged, scalingEnabled;
            public string[] scaleWhitelist; public SourceDefinitionReceipt[] definitions;
        }

        private static Bounds[] SavedNativeRendererReservations(Scene scene, out string[] labels, out string coverage)
        {
            var bodies = Find<RuntimeCollectibleBody>(scene).ToArray();
            var rendererOwners = new Dictionary<Renderer, List<string>>();
            foreach (var body in bodies)
            {
                var renderers = body.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
                Require(renderers.Length > 0, "Native renderer coverage lost body owner: " + body.StableInstanceId);
                foreach (var renderer in renderers)
                {
                    if (!rendererOwners.TryGetValue(renderer, out var owners)) rendererOwners.Add(renderer, owners = new List<string>());
                    owners.Add(body.StableInstanceId);
                }
            }
            Require(bodies.Length > 0 && rendererOwners.Count > 0, "Native renderer reservation coverage is empty.");
            var ordered = rendererOwners.OrderBy(p => GlobalObjectId.GetGlobalObjectIdSlow(p.Key).ToString(), StringComparer.Ordinal).ToArray();
            labels = ordered.Select(p =>
            {
                var renderer = p.Key; var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : (renderer is SkinnedMeshRenderer skin ? skin.sharedMesh : null);
                var path = mesh != null ? AssetDatabase.GetAssetPath(mesh) : "non-mesh-renderer:" + renderer.GetType().Name;
                return "renderer=" + GlobalObjectId.GetGlobalObjectIdSlow(renderer) + " name=" + renderer.name + " mesh=" + path +
                    " nearestOwner=" + (renderer.GetComponentInParent<RuntimeCollectibleBody>()?.StableInstanceId ?? "UNKNOWN") +
                    " coveredOwners=" + string.Join(",", p.Value.OrderBy(id => id, StringComparer.Ordinal));
            }).ToArray();
            coverage = "bodyOwners=" + bodies.Length + " uniqueRenderers=" + ordered.Length + " ownerAssignments=" + rendererOwners.Sum(p => p.Value.Count) +
                " provenanceSha256=" + HashText(string.Join("\n", labels)) + " allEnabledNonParticleRenderersRetained=true noOwnerDropped=true";
            Debug.Log("PB_SOURCE_ROAD_NATIVE_RENDERER_COVERAGE " + coverage);
            // Individual real renderer envelopes retain nested cargo while eliminating empty aggregate bridges.
            return ordered.Select(p => p.Key.bounds).ToArray();
        }

        private static Bounds[] SavedNativeColliderReservations(Scene scene, Collider support, Dictionary<string, string> inputs, out string[] meshReceipts, List<string> envelopeLabels = null)
        {
            var reservations = new List<Bounds>(); var receipts = new List<string>();
            foreach (var collider in Find<Collider>(scene).Where(c => c.enabled && !c.isTrigger && c != support))
            {
                if (!(collider is MeshCollider meshCollider) || meshCollider.convex)
                {
                    reservations.Add(collider.bounds);
                    envelopeLabels?.Add("collider=" + GlobalObjectId.GetGlobalObjectIdSlow(collider) + " name=" + collider.name + " type=" + collider.GetType().Name +
                        " owner=" + (collider.GetComponentInParent<RuntimeCollectibleBody>()?.StableInstanceId ?? "native-fixture"));
                    continue;
                }
                var mesh = meshCollider.sharedMesh;
                Require(mesh != null && mesh.isReadable, "Saved non-convex collider mesh is missing/unreadable: " + collider.name);
                var path = AssetDatabase.GetAssetPath(mesh);
                var identified = AssetDatabase.TryGetGUIDAndLocalFileIdentifier(mesh, out string guid, out long localId);
                Require(!string.IsNullOrEmpty(path) && inputs.ContainsKey(path) && identified &&
                    AssetDatabase.GUIDToAssetPath(guid) == path, "Saved non-convex collider mesh provenance is unguarded: " + collider.name);
                var vertices = mesh.vertices; var triangleCount = 0;
                Require(vertices.Length > 0 && mesh.subMeshCount > 0, "Saved non-convex collider has empty geometry.");
                for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    Require(mesh.GetTopology(submesh) == MeshTopology.Triangles, "Saved non-convex collider topology is not triangular.");
                    var triangles = mesh.GetTriangles(submesh);
                    Require(triangles.Length > 0 && triangles.Length % 3 == 0, "Saved collider triangle coverage is empty/invalid.");
                    for (var i = 0; i < triangles.Length; i += 3)
                    {
                        var a = collider.transform.TransformPoint(vertices[triangles[i]]);
                        var b = collider.transform.TransformPoint(vertices[triangles[i + 1]]);
                        var c = collider.transform.TransformPoint(vertices[triangles[i + 2]]);
                        var envelope = new Bounds(a, Vector3.zero); envelope.Encapsulate(b); envelope.Encapsulate(c);
                        // Vertical triangles project to lines; retain those too rather than dropping surfaces.
                        reservations.Add(envelope);
                        envelopeLabels?.Add("meshCollider=" + GlobalObjectId.GetGlobalObjectIdSlow(collider) + " name=" + collider.name + " mesh=" + path +
                            " owner=" + (collider.GetComponentInParent<RuntimeCollectibleBody>()?.StableInstanceId ?? "native-fixture") + " submesh=" + submesh + " triangle=" + i / 3);
                        triangleCount++;
                    }
                }
                var receipt = "object=" + GlobalObjectId.GetGlobalObjectIdSlow(collider) + " name=" + collider.name +
                    " mesh=" + path + " guid=" + guid + " localId=" + localId + " sha256=" + inputs[path] +
                    " convex=false readable=true vertices=" + vertices.Length + " triangles=" + triangleCount + " allSurfacesRetained=true";
                receipts.Add(receipt); Debug.Log("PB_SOURCE_TOWER_NATIVE_MESH_INPUT " + receipt);
            }
            meshReceipts = receipts.ToArray();
            Require(reservations.Count > 0, "Saved native collider reservations are empty.");
            return reservations.ToArray();
        }

        private static Bounds[] SavedDowntownRoadTriangleReservations(Scene scene, out string[] sourceObjects, out string[] meshPaths, out int triangleCount, List<RoadTriangle> exactTriangles = null)
        {
            // The saved native scene uses the stadium-clipped city roads plus two stadium streets.
            // Reserve every actual transformed triangle AABB, never the merged mesh mega-AABB.
            const string folder = "Assets/PolarityBrawl/Art/Project/SoccerStadium/Meshes/";
            var names = new[] { "Road", "ST_WestStreet", "ST_SouthStreet" };
            var assets = new[] { "City_Road.asset", "ST_WestStreet.asset", "ST_SouthStreet.asset" };
            var guids = new[] { "dbf1931d649ea4ebd8c24d9dfc72d39d", "1194f3269f47f4462bccee4dc9317ae7", "537841bc69fed463992de77ea678e0ad" };
            var expectedCounts = new[] { 90, 6, 6 };
            sourceObjects = new string[names.Length]; meshPaths = new string[names.Length]; triangleCount = 0;
            var reservations = new List<Bounds>();
            var savedRenderers = Find<MeshRenderer>(scene).ToArray();
            for (var road = 0; road < names.Length; road++)
            {
                var expectedPath = folder + assets[road];
                Require(AssetDatabase.GUIDToAssetPath(guids[road]) == expectedPath, "Saved road GUID/path provenance changed: " + names[road]);
                var renderers = savedRenderers.Where(r => r.name == names[road]).ToArray();
                Require(renderers.Length == 1 && renderers[0].enabled, "Saved Downtown road renderer is missing, disabled or ambiguous: " + names[road]);
                var renderer = renderers[0]; var filter = renderer.GetComponent<MeshFilter>();
                Require(filter != null && AssetDatabase.GetAssetPath(filter.sharedMesh) == expectedPath,
                    "Saved Downtown renderer has a different road mesh: " + names[road]);
                var mesh = filter.sharedMesh;
                Require(mesh != null && mesh.isReadable && mesh.vertexCount == expectedCounts[road] && mesh.subMeshCount == 1 &&
                    mesh.GetTopology(0) == MeshTopology.Triangles, "Saved road geometry contract changed: " + expectedPath);
                var vertices = mesh.vertices; var triangles = mesh.triangles;
                Require(triangles.Length == expectedCounts[road], "Saved road triangle coverage changed: " + expectedPath);
                for (var i = 0; i < triangles.Length; i += 3)
                {
                    var a = renderer.transform.TransformPoint(vertices[triangles[i]]);
                    var b = renderer.transform.TransformPoint(vertices[triangles[i + 1]]);
                    var c = renderer.transform.TransformPoint(vertices[triangles[i + 2]]);
                    Require(Mathf.Abs(a.y - b.y) < .001f && Mathf.Abs(a.y - c.y) < .001f,
                        "Saved road triangle is no longer horizontal.");
                    var envelope = new Bounds(a, Vector3.zero); envelope.Encapsulate(b); envelope.Encapsulate(c);
                    Require(envelope.size.x > .01f && envelope.size.z > .01f, "Saved road triangle has a degenerate footprint.");
                    reservations.Add(envelope);
                    exactTriangles?.Add(new RoadTriangle { a = new Vector2(a.x, a.z), b = new Vector2(b.x, b.z), c = new Vector2(c.x, c.z),
                        bounds = envelope, source = names[road] + ":" + i / 3 });
                }
                sourceObjects[road] = GlobalObjectId.GetGlobalObjectIdSlow(renderer).ToString();
                meshPaths[road] = expectedPath; triangleCount += triangles.Length / 3;
                Debug.Log("PB_SOURCE_TOWER_ROAD_INPUT object=" + sourceObjects[road] + " mesh=" + expectedPath + " sha256=" + Hash(expectedPath) +
                    " triangles=" + triangles.Length / 3 + " conservativeTriangleEnvelopes=" + triangles.Length / 3);
            }
            Require(reservations.Count == 34, "Saved road footprint coverage must retain all 34 triangles across three native meshes.");
            return reservations.ToArray();
        }

        private static float MinimumCircleClearance(Vector2 point, float radius, IEnumerable<Bounds> rectangles)
        {
            var minimum = float.PositiveInfinity;
            foreach (var b in rectangles)
            {
                var dx = Mathf.Max(b.min.x - point.x, 0f, point.x - b.max.x);
                var dz = Mathf.Max(b.min.z - point.y, 0f, point.y - b.max.z);
                minimum = Mathf.Min(minimum, Mathf.Sqrt(dx * dx + dz * dz) - radius);
            }
            return minimum;
        }

        private static string TowerComponentSnapshot(TowerMovePlan plan, Component component)
        {
            var text = EditorJsonUtility.ToJson(component);
            if (component == plan.tower.transform || component == plan.plaza) text = NormalizeJsonVector(text, "m_LocalPosition");
            if (component == plan.marker) { text = NormalizeJsonVector(text, "manifestPosition"); text = NormalizeJsonVector(text, "resolvedPosition"); }
            return text;
        }

        private static string NormalizeJsonVector(string text, string field)
        {
            var expression = "(\"" + field + "\":)\\{[^}]+\\}";
            Require(System.Text.RegularExpressions.Regex.Matches(text, expression).Count == 1, "Exact serialized pose field missing: " + field);
            return System.Text.RegularExpressions.Regex.Replace(text, expression, "$1<pose>");
        }

        private static void AssertTowerInputsUnchanged(Dictionary<string, string> inputs, Dictionary<Component, string> native)
        {
            foreach (var pair in inputs) Require(pair.Value == Hash(pair.Key), "Tower repair changed a dependency: " + pair.Key);
            foreach (var pair in native) Require(pair.Key != null && pair.Value == EditorJsonUtility.ToJson(pair.Key), "Tower repair changed original scene state.");
        }

        private static string SavedBodyGameObjectId(string text, string id)
        {
            var block = System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!114 &\d+\r?\n.*?(?=^---|\z)").Cast<System.Text.RegularExpressions.Match>()
                .Single(m => System.Text.RegularExpressions.Regex.IsMatch(m.Value, @"(?m)^  stableInstanceId: " + System.Text.RegularExpressions.Regex.Escape(id) + @"\r?$"));
            return System.Text.RegularExpressions.Regex.Match(block.Value, @"m_GameObject: \{fileID: (\d+)\}").Groups[1].Value;
        }

        private static string SavedGameObjectId(string text, string name)
        {
            var block = System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!1 &(\d+)\r?\n.*?(?=^---|\z)").Cast<System.Text.RegularExpressions.Match>()
                .Single(m => System.Text.RegularExpressions.Regex.IsMatch(m.Value, @"(?m)^  m_Name: " + name + @"\r?$"));
            return block.Groups[1].Value;
        }

        private static string SavedComponentId(string text, int type, string gameObjectId) =>
            System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!" + type + @" &(\d+)\r?\n.*?(?=^---|\z)").Cast<System.Text.RegularExpressions.Match>()
                .Single(m => m.Value.Contains("m_GameObject: {fileID: " + gameObjectId + "}")).Groups[1].Value;

        private static string SavedMarkerId(string text, string gameObjectId) =>
            System.Text.RegularExpressions.Regex.Matches(text, @"(?ms)^--- !u!114 &(\d+)\r?\n.*?(?=^---|\z)").Cast<System.Text.RegularExpressions.Match>()
                .Single(m => m.Value.Contains("m_GameObject: {fileID: " + gameObjectId + "}") && m.Value.Contains("guid: b2de0dae7591e4284bcec82f513dfeb7")).Groups[1].Value;

        private static string NormalizeTowerPoseBytes(TowerMovePlan plan, string text)
        {
            text = NormalizeSavedPoseField(text, 4, plan.towerTransformId, "m_LocalPosition");
            text = NormalizeSavedPoseField(text, 4, plan.plazaTransformId, "m_LocalPosition");
            text = NormalizeSavedPoseField(text, 114, plan.markerId, "manifestPosition");
            return NormalizeSavedPoseField(text, 114, plan.markerId, "resolvedPosition");
        }

        private static string NormalizeSavedPoseField(string text, int type, string id, string field)
        {
            var blockPattern = @"(?ms)^--- !u!" + type + " &" + id + @"\r?\n.*?(?=^---|\z)";
            var blocks = System.Text.RegularExpressions.Regex.Matches(text, blockPattern);
            Require(blocks.Count == 1, "Exact saved component block missing: " + id);
            var fieldPattern = @"(?m)(^  " + field + @": )\{[^\r\n]+\}";
            Require(System.Text.RegularExpressions.Regex.Matches(blocks[0].Value, fieldPattern).Count == 1,
                "Exact saved pose field missing: " + id + ":" + field);
            return System.Text.RegularExpressions.Regex.Replace(text, blockPattern,
                m => System.Text.RegularExpressions.Regex.Replace(m.Value, fieldPattern, "$1<pose>"));
        }

        private static string HashBytes(byte[] bytes)
        { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }

        private sealed class TowerMovePlan
        {
            public string path, levelId, towerTransformId, plazaTransformId, markerId;
            public GameObject world; public RuntimeCollectibleBody tower; public Transform plaza; public DownloadedAssetPlacementMarker marker;
            public byte[] beforeBytes; public Bounds[] otherBounds; public Component[] components;
            public Dictionary<Component, string> snapshots; public Dictionary<GameObject, string> gameObjects;
            public Vector3 oldPosition, newPosition, oldPlazaPosition, oldTowerLocal, oldPlazaLocal, oldManifest, oldResolved;
            public float beforeNativeClearance, afterNativeClearance, beforeOwnClearance, afterOwnClearance, beforeRoadClearance, afterRoadClearance;
        }

        [Serializable]
        private sealed class TowerClearanceReceipt
        {
            public string levelId, worldPrefab, beforeSha256, afterSha256, dependenciesSha256, baseSceneSha256, primarySceneSha256, definitionsSha256;
            public Vector3 oldPosition, newPosition;
            public float radius, motorInset, beforeNativeClearance, afterNativeClearance, beforeOwnClearance, afterOwnClearance, beforeRoadClearance, afterRoadClearance;
            public string[] changedFields, roadSourceObjects, roadMeshPaths, roadMeshSha256s, nativeMeshColliderInputs;
            public Vector3[] oldFieldValues, newFieldValues;
            public bool allOtherPrefabBytesAndDependenciesUnchanged;
            public int bodyCount, groupCount, nativeEnvelopeCount, roadEnvelopeCount, otherAdditionEnvelopeCount, protectedInputCount, roadTriangleCount;
        }

        private static string WithoutGroundedMobility(string snapshot) =>
            System.Text.RegularExpressions.Regex.Replace(snapshot, "\"groundedMobility\":\\s*[0-9]+", "\"groundedMobility\":<policy>");

        private static string SourceDefinitionsHash() => HashText(string.Join("\n",
            Directory.GetFiles(DefinitionFolder, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).Select(p => p + ":" + Hash(p))));

        [Serializable]
        private sealed class AnchorReceipt
        {
            public string levelId, sourceRevision, worldPrefab, beforeSha256, afterSha256, baseSceneSha256, primarySceneSha256, definitionsSha256;
            public int bodyCount, groupCount, selectedBuildingCount, changedBodyCount;
            public string[] changedIds;
            public bool positionsGroupsDefinitionsUnchanged;
        }

        [Serializable]
        private sealed class AdditiveReceipt
        {
            public string levelId, sourceRevision, scope, baseSceneSha256, primarySceneSha256, worldPrefabSha256, additiveSceneSha256;
            public int addedBodyCount, addedGroupCount, sourceObjectiveCount;
            public bool originalInputsUnchanged;
        }

        private static void BakeLevel(int ordinal)
        {
            var levelId = "L" + ordinal.ToString("000");
            var scenePath = SceneFolder + "/Source" + levelId + ".unity";
            File.Copy(SourceScene, scenePath, true);
            AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var donorScene = EditorSceneManager.OpenScene(DonorScene, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            try
            {
            var bindings = Find<ArenaSceneBindings>(scene).Single();
            var oldBodies = Find<RuntimeCollectibleBody>(scene).ToArray();
            var oldGroups = Find<ArenaMicroScene>(scene).ToArray();
            var originals = oldBodies.Concat(Find<RuntimeCollectibleBody>(donorScene))
                .Where(b => !IsAutomotiveOrLiving(b) && b.GetComponent<DownloadedAssetPlacementMarker>() != null)
                .GroupBy(b => b.GetComponent<DownloadedAssetPlacementMarker>().SourceAssetPath, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var required = Families.SelectMany(f => f).Concat(new[] { "Building Sky_big_color01.prefab" }).Distinct().ToArray();
            var missing = required.Where(suffix => !originals.Keys.Any(path => path.EndsWith(suffix, StringComparison.Ordinal))).ToArray();
            Require(missing.Length == 0, "Approved saved donor coverage missing: " + string.Join(", ", missing));
            Debug.Log("PB_SOURCE_DONOR_COVERAGE_PASS families=" + required.Length + " approvedProductionScene=true");
            // Owner amendment: preserve the entire baseline map, including non-automotive content.
            var kept = new HashSet<RuntimeCollectibleBody>(oldBodies);
            var keptGroups = oldGroups;
            var protectedState = kept.ToDictionary(b => b, b => EditorJsonUtility.ToJson(b));
            var protectedGroupState = keptGroups.ToDictionary(g => g, g => EditorJsonUtility.ToJson(g));
            var world = new GameObject("Source" + levelId + "_PermanentWorld");
            SceneManager.MoveGameObjectToScene(world, scene);
            var objectives = new List<RuntimeCollectibleBody>();
            var occupied = kept.Where(b => b != null).Select(b => RenderBounds(b.gameObject)).ToList();
            var roads = RoadReservations(scene);
            var domain = new PlacementDomain(bindings);
            var spawn = new Vector3(0, SupportY, 2);
            var stageGroups = new List<ArenaMicroScene>();
            // Reserve the final landmark and larger parcels before small props fragment free space.
            var towerDonor = ResolveDonor(originals, "Building Sky_big_color01.prefab");
            var towerRoot = Object.Instantiate(towerDonor.gameObject, world.transform);
            towerRoot.name = levelId + "_OBJECTIVE_TOWER"; NormalizeVisual(towerRoot, 18f);
            var towerPosition = FindPlacement(new Vector2(-42, 42), RenderBounds(towerRoot).size, occupied, roads, spawn, domain);
            towerRoot.transform.position = new Vector3(towerPosition.x, SupportY, towerPosition.y);
            occupied.Add(RenderBounds(towerRoot));
            for (var stage = Counts.Length - 1; stage >= 0; stage--)
            {
                var district = new GameObject("District_" + (stage + 1).ToString("00"));
                district.transform.SetParent(world.transform, false);
                var members = new List<RuntimeCollectibleBody>();
                for (var slot = 0; slot < Counts[stage]; slot++)
                {
                    var donor = ResolveDonor(originals, Families[stage][slot % Families[stage].Length]);
                    var root = Object.Instantiate(donor.gameObject, district.transform);
                    root.name = levelId + "_S" + (stage + 1).ToString("00") + "_" + slot.ToString("000");
                    var body = root.GetComponent<RuntimeCollectibleBody>();
                    Require(!IsAutomotiveOrLiving(body), "A static donor unexpectedly contains automotive/living logic.");
                    NormalizeVisual(root, Diameters[stage]);
                    // Courtyard rows and block-front targets, rather than a radial tutorial layout.
                    var columns = stage < 7 ? 6 : 4;
                    var rows = (Counts[stage] + columns - 1) / columns;
                    var pitch = Diameters[stage] + .7f;
                    var offset = new Vector2((slot % columns - (columns - 1) * .5f) * pitch,
                        (slot / columns - (rows - 1) * .5f) * pitch);
                    var center = DistrictCenters[stage];
                    var preferred = ordinal % 2 == 0 ? new Vector2(-center.x - offset.x, center.y + offset.y) : center + offset;
                    root.transform.rotation = Quaternion.Euler(0, stage >= 5 ? ((slot + ordinal) % 4) * 90f : slot * 37f, 0);
                    var size = RenderBounds(root).size;
                    var position = FindPlacement(preferred, size, occupied, roads, spawn, domain);
                    root.transform.position = new Vector3(position.x, SupportY, position.y);
                    Physics.SyncTransforms();
                    ConfigureBody(root, body, levelId, stage, slot, Points[stage]);
                    occupied.Add(RenderBounds(root)); members.Add(body); objectives.Add(body);
                }
                var patch = Surface("DistrictSurface", district.transform, Vector3.zero, new Vector3(1, .005f, 1), "PB_MAT_Paving_ApertureMasked.mat");
                patch.GetComponent<Renderer>().enabled = false;
                var group = district.AddComponent<ArenaMicroScene>();
                group.Configure(levelId + "-SOURCE-" + stage, "Saved source reconstruction; unique finite targets, original counts UNKNOWN.", patch.transform, members);
                group.ConfigureReplenishment(false); stageGroups.Add(group);
            }
            var tower = towerRoot.GetComponent<RuntimeCollectibleBody>();
            ConfigureBody(towerRoot, tower, levelId, 10, 0, 40);
            objectives.Add(tower);
            var towerPatch = Surface("TowerPlaza", world.transform, towerRoot.transform.position + Vector3.up * .012f,
                new Vector3(23, .008f, 23), "PB_MAT_Paving_ApertureMasked.mat");
            var towerGroup = towerRoot.AddComponent<ArenaMicroScene>();
            towerGroup.Configure(levelId + "-SOURCE-TOWER", "Unique physical final tower objective.", towerPatch.transform, new[] { tower });
            towerGroup.ConfigureIndependentSlotReceipt(); stageGroups.Add(towerGroup);
            BuildParkAndCourt(world.transform, ordinal);
            foreach (var pair in protectedState) Require(pair.Key != null && pair.Value == EditorJsonUtility.ToJson(pair.Key), "Baseline body state changed during authoring.");
            foreach (var pair in protectedGroupState) Require(pair.Key != null && pair.Value == EditorJsonUtility.ToJson(pair.Key), "Baseline micro-group changed during authoring.");
            var additionsCount = objectives.Count;
            bindings.collectibleBodies = kept.Concat(objectives).ToList();
            objectives.AddRange(oldBodies.Where(b => !IsAutomotiveOrLiving(b)));
            Require(objectives.All(b => !string.IsNullOrWhiteSpace(b.StableInstanceId)) &&
                objectives.Select(b => b.StableInstanceId).Distinct(StringComparer.Ordinal).Count() == objectives.Count,
                "Source objective IDs must be nonempty and unique across baseline and additions.");
            bindings.scenicClusters = keptGroups.Concat(stageGroups).Select(g => g.transform).ToList();
            bindings.session.ConfigureSourceCampaignGameplay(bindings.collectibleBodies, spawn);
            var controller = bindings.session.gameObject.AddComponent<SourceCampaignSceneSession>();
            controller.Configure(levelId, SourceCampaignCatalog.Revision, objectives, tower);
            controller.CreateSavedPresentation(bindings.canvas);
            PrefabUtility.SaveAsPrefabAsset(world, WorldFolder + "/Source" + levelId + "_World.prefab");
            Require(EditorSceneManager.SaveScene(scene, scenePath), "Could not save source scene.");
            var receipt = new BakeReceipt
            {
                levelId = levelId, sourceRevision = SourceCampaignCatalog.Revision,
                baselineSceneSha256 = Hash(SourceScene), donorSceneSha256 = Hash(DonorScene),
                savedSceneSha256 = Hash(scenePath), baselineBodyCount = oldBodies.Length,
                baselineGroupCount = oldGroups.Length, baselineStaticObjectiveCount = objectives.Count - additionsCount,
                addedObjectiveCount = additionsCount, totalObjectiveCount = objectives.Count,
                totalSavedBodyCount = bindings.collectibleBodies.Count,
                baselineBodySnapshotSha256 = HashText(string.Join("\n", protectedState.OrderBy(p => p.Key.StableInstanceId, StringComparer.Ordinal).Select(p => p.Key.StableInstanceId + ":" + p.Value))),
                baselineGroupSnapshotSha256 = HashText(string.Join("\n", protectedGroupState.OrderBy(p => p.Key.ClusterId, StringComparer.Ordinal).Select(p => p.Key.ClusterId + ":" + p.Value))),
                baselineBodyAndGroupSnapshotsUnchanged = true
            };
            Debug.Log("PB_SOURCE_BAKE_RECEIPT " + JsonUtility.ToJson(receipt));
            Debug.Log("PB_SOURCE_LEVEL_SAVED id=" + levelId + " objectives=" + objectives.Count + " preservedBodies=" + kept.Count + " addedPoints=" + objectives.Take(additionsCount).Sum(b => b.GetComponent<CollectibleAuthoring>().definition.value / 2));
            }
            finally { EditorSceneManager.CloseScene(donorScene, true); }
        }

        [Serializable]
        private sealed class BakeReceipt
        {
            public string levelId, sourceRevision, baselineSceneSha256, donorSceneSha256, savedSceneSha256;
            public int baselineBodyCount, baselineGroupCount, baselineStaticObjectiveCount, addedObjectiveCount, totalObjectiveCount, totalSavedBodyCount;
            // Snapshot hashes include Unity reference IDs and are scoped to this editor invocation.
            public string baselineBodySnapshotSha256, baselineGroupSnapshotSha256;
            public bool baselineBodyAndGroupSnapshotsUnchanged;
        }

        private static string HashText(string value)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }

        private static bool IsAutomotiveOrLiving(RuntimeCollectibleBody body) => body != null &&
            (body.GetComponent<LivingTrafficAgent>() != null || body.GetComponent<CargoTruck>() != null || body.CargoCarrier != null);

        private static RuntimeCollectibleBody ResolveDonor(Dictionary<string, RuntimeCollectibleBody> originals, string suffix)
        {
            var match = originals.FirstOrDefault(pair => pair.Key.EndsWith(suffix, StringComparison.Ordinal));
            Require(match.Value != null, "Approved saved donor missing: " + suffix);
            return match.Value;
        }

        private static void NormalizeVisual(GameObject root, float diameter)
        {
            root.transform.rotation = Quaternion.identity;
            var size = RenderBounds(root).size;
            var diagonal = Mathf.Sqrt(size.x * size.x + size.z * size.z);
            Require(diagonal > .01f, "Donor has no measurable horizontal footprint.");
            root.transform.localScale *= diameter / diagonal;
        }

        private static void ConfigureBody(GameObject root, RuntimeCollectibleBody body, string levelId, int stage, int slot, int points)
        {
            var dims = RenderBounds(root).size;
            var effective = Mathf.Sqrt(dims.x * dims.x + dims.z * dims.z);
            var stableId = levelId + "-SOURCE-" + stage + "-" + slot;
            var path = DefinitionFolder + "/" + stableId + ".asset";
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
            if (definition == null) { definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>(); AssetDatabase.CreateAsset(definition, path); }
            definition.stableId = stableId; definition.tier = Math.Min(11, stage + 1);
            definition.collectibleClass = stage < 2 ? CollectibleClass.Micro : stage < 5 ? CollectibleClass.Structural : CollectibleClass.Huge;
            definition.normalizedDimensions = dims; definition.mass = Mathf.Max(.8f, effective * effective * .65f);
            definition.value = points * 2; definition.semanticRole = stage == 10 ? "source-final-tower" : "source-finite-collectible";
            definition.semanticClass = definition.semanticRole; definition.hierarchyRank = stage + 1; definition.effectiveSize = effective;
            definition.requiredCaptureDiameter = effective + .12f; definition.placementClearanceRadius = effective * .5f + .15f;
            definition.balanceRationale = "Saved playable reconstruction; projected source size progression, inferred geometry and counts. Points are ledger half-units/2.";
            definition.wrapperPrefab = null; EditorUtility.SetDirty(definition);
            var authoring = root.GetComponent<CollectibleAuthoring>(); authoring.definition = definition;
            var rigidbody = root.GetComponent<Rigidbody>(); rigidbody.mass = definition.mass;
            body.Configure(stableId, CapturePolicy.PhysicalAperture, rigidbody, authoring, definition.requiredCaptureDiameter);
            body.ConfigureAuthoredWorldCullingExtent(dims.magnitude * .5f + .15f);
            var marker = root.GetComponent<DownloadedAssetPlacementMarker>();
            if (marker != null) marker.Configure(marker.Ordinal, marker.PackageId, marker.SourceGuid, marker.SourceAssetPath, marker.SourcePrefab,
                levelId + "-SOURCE-" + stage, "Source coastal city reconstruction", "finite-target", "SOURCE", "saved-authored", root.transform.position,
                root.transform.eulerAngles.y, root.transform.position, marker.SourceVisualLocalEuler, marker.VisualLift,
                marker.UniformScale, definition.requiredCaptureDiameter, dims, marker.MaterialMappings);
        }

        private sealed class PlacementDomain
        {
            public readonly Bounds Support;
            public readonly Vector2[] Polygon;
            public PlacementDomain(ArenaSceneBindings bindings)
            {
                Support = bindings.supportCollider.bounds;
                var vertices = new SerializedObject(bindings.session).FindProperty("boundaryVertices");
                Require(vertices != null && vertices.arraySize >= 3, "Saved placement boundary is missing.");
                Polygon = Enumerable.Range(0, vertices.arraySize).Select(i => vertices.GetArrayElementAtIndex(i).vector2Value).ToArray();
                Debug.Log("PB_SOURCE_PLACEMENT_DOMAIN support=" + Support + " polygonVertices=" + Polygon.Length);
            }
            public bool Contains(Vector2 p, float radius)
            {
                if (p.x - radius < Support.min.x || p.x + radius > Support.max.x ||
                    p.y - radius < Support.min.z || p.y + radius > Support.max.z) return false;
                var inside = false;
                for (int i = 0, j = Polygon.Length - 1; i < Polygon.Length; j = i++)
                {
                    var a = Polygon[j]; var b = Polygon[i];
                    if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                    var edge = b - a;
                    var t = Mathf.Clamp01(Vector2.Dot(p - a, edge) / edge.sqrMagnitude);
                    if ((p - (a + t * edge)).sqrMagnitude < radius * radius) return false;
                }
                return inside;
            }
        }

        private static bool FootprintIntersects(Vector2 p, Vector2 halfSize, float margin, Bounds rectangle)
        {
            // Actual rotated render AABB; no diagonal-square reservation around rectangular models.
            return Mathf.Abs(rectangle.center.x - p.x) < rectangle.extents.x + halfSize.x + margin &&
                Mathf.Abs(rectangle.center.z - p.y) < rectangle.extents.z + halfSize.y + margin;
        }

        private static Vector2 FindPlacement(Vector2 preferred, Vector3 size, List<Bounds> occupied, List<Bounds> roads, Vector3 spawn, PlacementDomain domain)
        {
            var reserve = Mathf.Sqrt(size.x * size.x + size.z * size.z) * .5f + .2f;
            var halfSize = new Vector2(size.x, size.z) * .5f;
            bool Safe(Vector2 p) => domain.Contains(p, reserve + .3f) &&
                Vector2.Distance(p, new Vector2(spawn.x, spawn.z)) >= reserve + 2.2f &&
                !occupied.Any(other => FootprintIntersects(p, halfSize, .3f, other)) &&
                !roads.Any(other => FootprintIntersects(p, halfSize, 1.5f, other));
            if (Safe(preferred)) return preferred;
            for (var attempt = 1; attempt < 900; attempt++)
            {
                var angle = attempt * 2.399963f;
                var p = preferred + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (.8f * Mathf.Sqrt(attempt));
                if (Safe(p)) return p;
            }
            // Enumerate the whole saved support at fixed pitch; stable nearest candidate wins.
            var candidates = new List<Vector2>();
            for (var z = Mathf.Ceil(domain.Support.min.z + reserve); z <= domain.Support.max.z - reserve; z += 1f)
                for (var x = Mathf.Ceil(domain.Support.min.x + reserve); x <= domain.Support.max.x - reserve; x += 1f)
                {
                    var p = new Vector2(x, z);
                    if (Safe(p)) candidates.Add(p);
                }
            if (candidates.Count > 0)
            {
                var selected = candidates.OrderBy(p => (p - preferred).sqrMagnitude).ThenBy(p => p.y).ThenBy(p => p.x).First();
                Debug.Log("PB_SOURCE_GLOBAL_PARCEL preferred=" + preferred + " selected=" + selected + " reserve=" + reserve + " candidates=" + candidates.Count);
                return selected;
            }
            throw new InvalidOperationException("No safe parcel in saved support/boundary near " + preferred + " reserve=" + reserve + " occupied=" + occupied.Count + "; preserved traffic and clearance unchanged.");
        }

        private static List<Bounds> RoadReservations(Scene scene) => Find<Renderer>(scene)
            .Where(r => r.name == "Road" && (r.bounds.size.x < 14 || r.bounds.size.z < 14)).Select(r => r.bounds).ToList();

        private static Bounds RenderBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && r.enabled).ToArray();
            Require(renderers.Length > 0, "Missing visible donor meshes: " + root.name);
            var bounds = renderers[0].bounds; foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds); return bounds;
        }

        private static GameObject Surface(string name, Transform parent, Vector3 position, Vector3 size, string material)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube); root.name = name; root.transform.SetParent(parent, false);
            root.transform.position = position; root.transform.localScale = size; Object.DestroyImmediate(root.GetComponent<Collider>());
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/PolarityBrawl/Materials/" + material);
            Require(mat != null, "Approved material missing: " + material); root.GetComponent<Renderer>().sharedMaterial = mat; return root;
        }

        private static void BuildParkAndCourt(Transform parent, int ordinal)
        {
            Surface("ParkGreen", parent, new Vector3(-29, .127f, -29), new Vector3(24, .005f, 24), "PB_MAT_ReferenceGrass_ApertureMasked.mat");
            Surface("CourtPaving", parent, new Vector3(30, .132f, -29), new Vector3(18, .005f, 27), "PB_MAT_Paving_ApertureMasked.mat");
            for (var i = 0; i < 2; i++) Surface("CourtSideline", parent, new Vector3(22 + i * 16, .14f, -29), new Vector3(.18f, .003f, 24), "PB_MAT_ApertureWarmWhite.mat");
            for (var i = 0; i < 3; i++) Surface("CourtCrossline", parent, new Vector3(30, .14f, -41 + i * 12), new Vector3(16, .003f, .18f), "PB_MAT_ApertureWarmWhite.mat");
        }

        private static IEnumerable<T> Find<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));
        private static void EnsureFolder(string path) { Directory.CreateDirectory(path); AssetDatabase.Refresh(); }
        private static string Hash(string path) { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant(); }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
