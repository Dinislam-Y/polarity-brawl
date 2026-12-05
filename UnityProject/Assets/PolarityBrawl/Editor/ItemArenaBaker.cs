using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor
{
    /// <summary>
    /// One-shot editor bake for the owner-approved hub-and-halo arena composition.
    /// Every group has one dominant centre, an inner size bridge, and an outer ring
    /// of smaller targets. All instances remain serialized and editable.
    /// </summary>
    public static class ItemArenaBaker
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string ContentName = "ArenaContent_Editable_HubHalo_58";
        private const string GameplayPrefabRoot = "Assets/PolarityBrawl/Prefabs/Gameplay/";
        private const string LagoonMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_Lagoon.mat";
        private const string FerrisDryMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_WarmYellow.mat";
        private const string DeepNeutralMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_DeepNeutral.mat";
        private const string FoodBridgeMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_BoardwalkWood.mat";
        private const float SupportTop = 0.12f;
        private const int ProductionBodyCount = 58;
        private const int ProductionGameplayPrefabCount = 29;
        private const int ProductionTotalHalfUnits = 2889;

        private static readonly BodyPlacement[] BodyPlacements =
        {
            // Food court: a compact seven-prop outer halo, two size bridges, one centre.
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_Burger.prefab",
                "Food_Outer_Burger_01", "hub-food-burger-01", 5f, 3.4f, 15f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_PicnicBasket.prefab",
                "Food_Outer_Basket_01", "hub-food-basket-01", 2.7f, 3.9f, 45f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_PicnicBasket.prefab",
                "Food_Outer_Basket_02", "hub-food-basket-02", 1.5f, 5.9f, 95f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_Bench.prefab",
                "Food_Outer_Bench_01", "hub-food-bench-01", 1.8f, 8.7f, 15f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_Drink.prefab",
                "Food_Outer_Drink_01", "hub-food-drink-01", 5f, 10.6f, 185f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_Plate.prefab",
                "Food_Outer_Plate_01", "hub-food-plate-01", 8.2f, 8.7f, 300f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_SodaCan.prefab",
                "Food_Outer_Soda_01", "hub-food-soda-01", 8.5f, 5.7f, 35f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_PicnicTable.prefab",
                "Food_Inner_PicnicTable_01", "hub-food-picnic-table-01", 7.8f, 7.1f, 90f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_BBQ.prefab",
                "Food_Inner_BBQ_01", "hub-food-bbq-01", 2.2f, 7.1f, 270f),
            B("Hub_01_Food_Pavilion_10", "hub-food-pavilion", "PB_GAME_BODY_Landmark_Pavilion_Tier04.prefab",
                "Food_Centre_Pavilion", "hub-food-pavilion-centre", 5f, 7f, 45f, true),

            // Beach: six small outer props, three close bridges, one umbrella centre.
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Bucket.prefab",
                "Beach_Outer_Bucket_01", "hub-beach-bucket-01", -13f, -9f, 5f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Towel.prefab",
                "Beach_Outer_Towel_01", "hub-beach-towel-01", -15.8f, -7.4f, 330f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Bucket.prefab",
                "Beach_Outer_Bucket_02", "hub-beach-bucket-02", -17f, -5f, 70f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Towel.prefab",
                "Beach_Outer_Towel_02", "hub-beach-towel-02", -15.8f, -2.6f, 25f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Bucket.prefab",
                "Beach_Outer_Bucket_03", "hub-beach-bucket-03", -10.2f, -2.6f, 210f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Bucket.prefab",
                "Beach_Outer_Bucket_04", "hub-beach-bucket-04", -9f, -5f, 285f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Surfboard.prefab",
                "Beach_Inner_Surfboard_01", "hub-beach-surfboard-01", -15.8f, -5f, 20f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Surfboard.prefab",
                "Beach_Inner_Surfboard_02", "hub-beach-surfboard-02", -10.2f, -5f, 80f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Landmark_PalmSmall_Tier04.prefab",
                "Beach_Inner_PalmSmall_01", "hub-beach-palm-small-01", -13f, -1.9f, 45f),
            B("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella", "PB_GAME_BODY_Beach_Umbrella_Tier04.prefab",
                "Beach_Centre_Umbrella", "hub-beach-umbrella-centre", -13f, -5f, 35f, true),

            // Playground: six small outer props, three close bridges, one slide centre.
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Bench.prefab",
                "Play_Outer_Bench_01", "hub-play-bench-01", 13f, -10f, 0f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Play_Outer_Barrel_01", "hub-play-barrel-01", 9.5f, -8.5f, 25f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Bench.prefab",
                "Play_Outer_Bench_02", "hub-play-bench-02", 8f, -5f, 90f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Play_Outer_Barrel_02", "hub-play-barrel-02", 9.5f, -1.5f, 120f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Bench.prefab",
                "Play_Outer_Bench_03", "hub-play-bench-03", 16.5f, -8.5f, 90f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Play_Outer_Barrel_03", "hub-play-barrel-03", 18f, -5f, 235f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_Rock_3_Tier02.prefab",
                "Play_Inner_Rock3_01", "hub-play-rock3-01", 13f, -1.5f, 305f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Park_Bicycle_Tier04.prefab",
                "Play_Inner_Bicycle_01", "hub-play-bicycle-01", 9.4f, -4.8f, 20f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "CompleteCurated/PB_GAME_BODY_Curated_Q_Resource_Tree1_Tier04.prefab",
                "Play_Inner_Tree1_01", "hub-play-tree1-01", 16.7f, -2.3f, 45f),
            B("Hub_03_Playground_Slide_10", "hub-playground-slide", "PB_GAME_BODY_Park_Slide_Tier05.prefab",
                "Play_Centre_Slide", "hub-play-slide-centre", 13f, -5f, 90f, true),

            // Outcrop: a compact outer stone halo and a large mountain centre.
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_Rock_3_Tier02.prefab",
                "Outcrop_Outer_Rock3_01", "hub-outcrop-rock3-01", -16f, 12.8f, 10f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_Rock_3_Tier02.prefab",
                "Outcrop_Outer_Rock3_02", "hub-outcrop-rock3-02", -21.4f, 15.8f, 75f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_Rock_3_Tier02.prefab",
                "Outcrop_Outer_Rock3_03", "hub-outcrop-rock3-03", -22.7f, 23.5f, 155f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_Rock_3_Tier02.prefab",
                "Outcrop_Outer_Rock3_04", "hub-outcrop-rock3-04", -19.5f, 24.3f, 230f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Logs_Tier02.prefab",
                "Outcrop_Inner_Logs_01", "hub-outcrop-logs-01", -11.3f, 21.5f, 25f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Big_Stack2_Tier03.prefab",
                "Outcrop_Inner_BigCrate_01", "hub-outcrop-big-crate-01", -11.3f, 16.3f, 0f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Resource_PineTree_Group_Cut_Tier05.prefab",
                "Outcrop_Inner_FelledPines_01", "hub-outcrop-felled-pines-01", -14f, 24f, 35f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Mountain_Single_Tier06.prefab",
                "Outcrop_Inner_MountainSingle_01", "hub-outcrop-mountain-single-01", -21.7f, 19f, 20f),
            B("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain", "CompleteCurated/PB_GAME_BODY_Ref_Q_Mountain_Group_1_Tier07.prefab",
                "Outcrop_Centre_MountainGroup1", "hub-outcrop-mountain-centre", -16f, 19f, 35f, true),

            // Harbour: a compact cargo ring, one intermediate port, one large central port.
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Stack1_Tier02.prefab",
                "Harbour_Outer_CrateStack_01", "hub-harbour-crate-stack-01", -4.7f, 26f, 15f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Big_Stack2_Tier03.prefab",
                "Harbour_Outer_BigCrate_01", "hub-harbour-big-crate-01", -3.4f, 22.6f, 70f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Ref_Q_Logs_Tier02.prefab",
                "Harbour_Outer_Logs_01", "hub-harbour-logs-01", 0f, 21.2f, 115f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Stack1_Tier02.prefab",
                "Harbour_Outer_CrateStack_02", "hub-harbour-crate-stack-02", 3.5f, 22.6f, 165f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Big_Stack2_Tier03.prefab",
                "Harbour_Outer_BigCrate_02", "hub-harbour-big-crate-02", 4.7f, 26f, 220f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Ref_Q_Logs_Tier02.prefab",
                "Harbour_Outer_Logs_02", "hub-harbour-logs-02", 3.5f, 29.5f, 285f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Crate_Stack1_Tier02.prefab",
                "Harbour_Outer_CrateStack_03", "hub-harbour-crate-stack-03", -3.5f, 29.5f, 330f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Port_FirstAge_Level1_Tier05.prefab",
                "Harbour_Inner_PortL1_01", "hub-harbour-port-l1-01", 0f, 29.6f, 90f),
            B("Hub_05_Harbour_Port_09", "hub-harbour-port", "CompleteCurated/PB_GAME_BODY_Curated_Q_Port_FirstAge_Level3_Tier07.prefab",
                "Harbour_Centre_PortL3", "hub-harbour-port-centre", 0f, 26f, 270f, true),

            // Ferris plaza: a tight seating halo, three bridges, one hero centre.
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Bench.prefab",
                "Ferris_Outer_Bench_01", "hub-ferris-bench-01", 17f, 11.2f, 0f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Ferris_Outer_Barrel_01", "hub-ferris-barrel-01", 12.7f, 13f, 45f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Bench.prefab",
                "Ferris_Outer_Bench_02", "hub-ferris-bench-02", 11.2f, 17f, 90f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Ferris_Outer_Barrel_02", "hub-ferris-barrel-02", 12.2f, 21.5f, 135f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Bench.prefab",
                "Ferris_Outer_Bench_03", "hub-ferris-bench-03", 21.3f, 21f, 180f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Prop_Barrel_Tier01.prefab",
                "Ferris_Outer_Barrel_03", "hub-ferris-barrel-03", 22.8f, 17f, 225f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Park_Bicycle_Tier04.prefab",
                "Ferris_Inner_Bicycle_01", "hub-ferris-bicycle-01", 20.8f, 14f, 20f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Beach_Umbrella_Tier04.prefab",
                "Ferris_Inner_Umbrella_01", "hub-ferris-umbrella-01", 12.8f, 19f, 35f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Landmark_PalmLarge_Tier05.prefab",
                "Ferris_Inner_PalmLarge_01", "hub-ferris-palm-large-01", 17f, 21.3f, 45f),
            B("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza", "PB_GAME_BODY_Landmark_FerrisWheel_Tier07.prefab",
                "Ferris_Centre_Wheel", "hub-ferris-wheel-centre", 17f, 17f, 45f, true)
        };

        private static readonly ReceiptDefinition[] Receipts =
        {
            new ReceiptDefinition("hub-food-pavilion", "Hub_01_Food_Pavilion_10", "FoodHalo_Surface_VisualOnly",
                "Ten-member food court: outer snacks, two size bridges, and the pavilion centre restore only after all ten are pooled.",
                "hub-food-pavilion-centre", 10),
            new ReceiptDefinition("hub-beach-umbrella", "Hub_02_Beach_Umbrella_10", "BeachHalo_Surface_VisualOnly",
                "Beach props progress inward from buckets and towels to the large umbrella centre.",
                "hub-beach-umbrella-centre", 10),
            new ReceiptDefinition("hub-playground-slide", "Hub_03_Playground_Slide_10", "PlayHalo_Surface_VisualOnly",
                "Park seating and medium play props surround the large slide centre.",
                "hub-play-slide-centre", 10),
            new ReceiptDefinition("hub-outcrop-mountain", "Hub_04_Outcrop_Mountain_09", "OutcropHalo_Surface_VisualOnly",
                "A loose stone halo grows through timber and a single peak into the mountain-group centre.",
                "hub-outcrop-mountain-centre", 9),
            new ReceiptDefinition("hub-harbour-port", "Hub_05_Harbour_Port_09", "HarbourHalo_Surface_VisualOnly",
                "Cargo surrounds an intermediate port and the large central harbour structure.",
                "hub-harbour-port-centre", 9),
            new ReceiptDefinition("hub-ferris-plaza", "Hub_06_Ferris_Plaza_10", "FerrisHalo_Surface_VisualOnly",
                "Small plaza seating and three medium silhouettes surround the Ferris-wheel centre.",
                "hub-ferris-wheel-centre", 10)
        };

        [MenuItem("Polarity Brawl/Item Arena/Bake Saved Hub And Halo Arena")]
        public static void BakeSavedDryProductionArena()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Production scene did not open.");
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var previousContent = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(transform => transform.name.StartsWith("ArenaContent_Editable_", StringComparison.Ordinal));
            var gameplayParent = previousContent.parent;
            Require(gameplayParent != null, "Saved arena content has no editable gameplay parent.");
            UnityEngine.Object.DestroyImmediate(previousContent.gameObject);

            var content = new GameObject(ContentName).transform;
            content.SetParent(gameplayParent, false);
            var zonesRoot = new GameObject("HubHaloGroups_Editable").transform;
            zonesRoot.SetParent(content, false);
            var zones = CreateZones(zonesRoot);
            var surfacePatches = CreateSurfacePatches(zones);

            var bodies = new List<RuntimeCollectibleBody>(BodyPlacements.Length);
            var membership = Receipts.ToDictionary(receipt => receipt.Id,
                _ => new List<RuntimeCollectibleBody>(), StringComparer.Ordinal);
            foreach (var placement in BodyPlacements)
            {
                var body = InstantiateBody(scene, zones[placement.Zone], placement);
                bodies.Add(body);
                membership[placement.Receipt].Add(body);
            }
            var receipts = CreateReplenishmentReceipts(content, surfacePatches, membership);
            ConfigureSerializedBindings(bindings, bodies, receipts);
            PositionApertureAtSpawn(bindings);
            Physics.SyncTransforms();

            Require(bodies.Count == ProductionBodyCount &&
                    bodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount,
                $"Hub-and-halo arena must contain exactly {ProductionBodyCount} bodies.");
            Require(bodies.Select(GameplayPrefabPath).Distinct(StringComparer.Ordinal).Count() ==
                    ProductionGameplayPrefabCount,
                $"Hub-and-halo arena must use exactly {ProductionGameplayPrefabCount} gameplay prefab paths.");
            Require(bodies.Sum(body => body.ValueHalfUnits) == ProductionTotalHalfUnits,
                $"Hub-and-halo arena total value must be exactly {ProductionTotalHalfUnits} half-units.");
            var tierCounts = Enumerable.Range(1, 7)
                .Select(tier => bodies.Count(body => body.Collectible.definition.tier == tier)).ToArray();
            Require(tierCounts.SequenceEqual(new[] { 28, 14, 3, 4, 4, 3, 2 }),
                "Hub-and-halo tier distribution must be 28/14/3/4/4/3/2.");
            ValidateHubContracts(bodies, receipts);
            Require(scene.GetRootGameObjects().SelectMany(root =>
                        root.GetComponentsInChildren<SavedIndependentCollectibleGroup>(true)).Count() == 0,
                "Hub-and-halo arena must not retain source-composite grouping components.");

            Save(scene, bindings);
            WriteBakeReceipt(bodies, receipts);
            ReferenceAtlasValidationRunner.ValidateSavedProductionArena();
            Debug.Log("PB HUB HALO BAKE PASS: 58 bodies / 29 prefabs / 6 atomic receipts / " +
                      "one dominant centre per receipt / 2889 half-units.");
        }

        private static Dictionary<string, Transform> CreateZones(Transform parent)
        {
            var names = Receipts.Select(receipt => receipt.GroupName).ToArray();
            return names.ToDictionary(name => name, name =>
            {
                var zone = new GameObject(name).transform;
                zone.SetParent(parent, false);
                return zone;
            }, StringComparer.Ordinal);
        }

        private static Dictionary<string, Transform> CreateSurfacePatches(IReadOnlyDictionary<string, Transform> zones)
        {
            var result = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var receipt in Receipts)
            {
                var patch = new GameObject(receipt.PatchName).transform;
                patch.SetParent(zones[receipt.GroupName], false);
                result.Add(receipt.Id, patch);
            }
            return result;
        }

        private static RuntimeCollectibleBody InstantiateBody(Scene scene, Transform parent, BodyPlacement placement)
        {
            var path = GameplayPrefabRoot + placement.Prefab;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Require(prefab != null, "Gameplay prefab is missing: " + path);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Require(instance != null, "Could not instantiate gameplay prefab: " + path);
            instance.name = placement.Name;
            instance.transform.SetParent(parent, true);
            instance.transform.SetPositionAndRotation(
                new Vector3(placement.X, SupportTop, placement.Z), Quaternion.Euler(0f, placement.Yaw, 0f));
            instance.transform.localScale = Vector3.one;
            SetLayerRecursively(instance, 0);
            if (placement.StableId == "hub-ferris-wheel-centre")
                ReplaceMaterial(instance, LagoonMaterialPath, FerrisDryMaterialPath,
                    "dry Ferris-wheel hero treatment");
            if (placement.StableId == "hub-food-bbq-01")
                ReplaceMaterial(instance, DeepNeutralMaterialPath, FoodBridgeMaterialPath,
                    "warm subordinate food-bridge treatment");

            var body = instance.GetComponent<RuntimeCollectibleBody>();
            var rigidbody = instance.GetComponent<Rigidbody>();
            var authoring = instance.GetComponent<CollectibleAuthoring>();
            Require(body != null && rigidbody != null && authoring != null && authoring.definition != null,
                instance.name + " is missing its saved gameplay root.");
            body.Configure(placement.StableId, CapturePolicy.PhysicalAperture, rigidbody, authoring,
                body.RequiredCaptureDiameterOverride);
            rigidbody.position = instance.transform.position;
            rigidbody.rotation = instance.transform.rotation;
            rigidbody.linearVelocity = Vector3.zero;
            rigidbody.angularVelocity = Vector3.zero;
            EditorUtility.SetDirty(body);
            EditorUtility.SetDirty(rigidbody);
            return body;
        }

        private static void ReplaceMaterial(
            GameObject instance,
            string sourcePath,
            string replacementPath,
            string purpose)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            var replacement = AssetDatabase.LoadAssetAtPath<Material>(replacementPath);
            Require(source != null && replacement != null, purpose + " materials are missing.");
            var replacementCount = 0;
            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var index = 0; index < materials.Length; index++)
                {
                    if (materials[index] != source) continue;
                    materials[index] = replacement;
                    replacementCount++;
                    changed = true;
                }
                if (!changed) continue;
                renderer.sharedMaterials = materials;
                EditorUtility.SetDirty(renderer);
            }
            Require(replacementCount > 0, instance.name + " has no source material for its " + purpose + ".");
        }

        private static void ValidateHubContracts(
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyList<ArenaMicroScene> receipts)
        {
            Require(BodyPlacements.Select(placement => placement.StableId)
                    .Distinct(StringComparer.Ordinal).Count() == BodyPlacements.Length,
                "Hub-and-halo placement IDs must be unique.");
            Require(receipts.Count == Receipts.Length, "Every authored hub must have one receipt.");

            foreach (var definition in Receipts)
            {
                var receipt = receipts.Single(item => item.ClusterId == definition.Id);
                Require(receipt.Bodies.Count == definition.ExpectedMemberCount,
                    $"{definition.Id} must contain {definition.ExpectedMemberCount} bodies.");
                Require(receipt.ReplenishmentEnabled,
                    definition.Id + " must use atomic replenishment.");

                var centrePlacement = BodyPlacements.SingleOrDefault(placement =>
                    placement.Receipt == definition.Id && placement.IsCentre);
                Require(!string.IsNullOrEmpty(centrePlacement.StableId) &&
                        centrePlacement.StableId == definition.CentreStableId,
                    definition.Id + " must declare exactly one authored centre.");
                var centre = receipt.Bodies.Single(body => body.StableInstanceId == definition.CentreStableId);
                Require(centre.Collectible.definition.tier ==
                        receipt.Bodies.Max(body => body.Collectible.definition.tier),
                    definition.Id + " centre must be in the largest tier used by that hub.");
                Require(receipt.Bodies.All(body =>
                        HorizontalFootprintArea(body) <= HorizontalFootprintArea(centre) + 0.0001f),
                    definition.Id + " centre must have the largest physical footprint in its hub.");
                Require(receipt.Bodies[receipt.Bodies.Count - 1] == centre,
                    definition.Id + " must restore its large centre after the surrounding rings.");
            }

            Require(receipts.SelectMany(receipt => receipt.Bodies).Distinct().Count() == bodies.Count,
                "Every body must belong to exactly one atomic hub receipt.");
        }

        private static ArenaMicroScene[] CreateReplenishmentReceipts(Transform content,
            IReadOnlyDictionary<string, Transform> surfacePatches,
            IReadOnlyDictionary<string, List<RuntimeCollectibleBody>> membership)
        {
            var root = new GameObject("AtomicReplenishmentReceipts_06").transform;
            root.SetParent(content, false);
            var result = new ArenaMicroScene[Receipts.Length];
            for (var index = 0; index < Receipts.Length; index++)
            {
                var definition = Receipts[index];
                var receiptRoot = new GameObject($"Receipt_{index + 1:00}_{definition.Id}");
                receiptRoot.transform.SetParent(root, false);
                var receipt = receiptRoot.AddComponent<ArenaMicroScene>();
                receipt.Configure(definition.Id, definition.Story, surfacePatches[definition.Id], membership[definition.Id]);
                receipt.ConfigureReplenishment(true);
                receipt.ValidateOrThrow();
                EditorUtility.SetDirty(receipt);
                result[index] = receipt;
            }
            return result;
        }

        private static void ConfigureSerializedBindings(ArenaSceneBindings bindings,
            IReadOnlyList<RuntimeCollectibleBody> bodies, IReadOnlyList<ArenaMicroScene> receipts)
        {
            var ferris = bodies.Single(body => body.StableInstanceId == "hub-ferris-wheel-centre");
            bindings.collectibleBodies = bodies.ToList();
            bindings.scenicClusters = receipts.Select(receipt => receipt.transform).ToList();
            bindings.ferrisWheel = ferris.transform;
            var session = new SerializedObject(bindings.session);
            SetObjectReferenceList(session, "collectibleBodies", bodies.Cast<UnityEngine.Object>().ToArray());
            session.FindProperty("spawnXZ").vector2Value = new Vector2(0f, 2f);
            session.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(bindings);
            EditorUtility.SetDirty(bindings.session);
        }

        private static void PositionApertureAtSpawn(ArenaSceneBindings bindings)
        {
            var position = new Vector3(0f, SupportTop + 0.018f, 2f);
            bindings.aperture.SetPositionAndRotation(position, Quaternion.identity);
            var body = bindings.aperture.GetComponent<Rigidbody>();
            Require(body != null, "Production aperture Rigidbody is missing.");
            body.position = position;
            body.rotation = Quaternion.identity;
            EditorUtility.SetDirty(bindings.aperture);
            EditorUtility.SetDirty(body);
        }

        private static void WriteBakeReceipt(IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyList<ArenaMicroScene> receipts)
        {
            var document = new BakeReceipt
            {
                status = "PASS",
                scene = ScenePath,
                contentRoot = ContentName,
                bodyCount = bodies.Count,
                gameplayPrefabCount = bodies.Select(GameplayPrefabPath).Distinct(StringComparer.Ordinal).Count(),
                environmentPrefabInstanceCount = 0,
                receiptCount = receipts.Count,
                independentCompositeGroupCount = 0,
                totalHalfUnits = bodies.Sum(body => body.ValueHalfUnits),
                tierCounts = Enumerable.Range(1, 7)
                    .Select(tier => bodies.Count(body => body.Collectible.definition.tier == tier)).ToArray(),
                bodies = bodies.Select(body => new BodyReceipt
                {
                    stableId = body.StableInstanceId,
                    prefabPath = GameplayPrefabPath(body),
                    tier = body.Collectible.definition.tier,
                    valueHalfUnits = body.ValueHalfUnits,
                    position = body.transform.position,
                    yaw = body.transform.eulerAngles.y,
                    receiptId = receipts.Single(receipt => receipt.Bodies.Contains(body)).ClusterId
                }).OrderBy(row => row.stableId, StringComparer.Ordinal).ToArray(),
                receipts = receipts.Select(receipt => new ReplenishmentReceipt
                {
                    id = receipt.ClusterId,
                    story = receipt.Story,
                    memberIds = receipt.Bodies.Select(body => body.StableInstanceId).ToArray()
                }).ToArray()
            };
            var output = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../docs/release-candidate/evidence/hub-halo-arena/Hub_Halo_Bake_Receipt.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? throw new InvalidOperationException());
            File.WriteAllText(output, JsonUtility.ToJson(document, true), new UTF8Encoding(false));
        }

        private static void SetObjectReferenceList(SerializedObject owner, string propertyName,
            IReadOnlyList<UnityEngine.Object> values)
        {
            var property = owner.FindProperty(propertyName);
            Require(property != null && property.isArray, "Serialized object list is missing: " + propertyName);
            property.arraySize = values.Count;
            for (var index = 0; index < values.Count; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            for (var index = 0; index < root.transform.childCount; index++)
                SetLayerRecursively(root.transform.GetChild(index).gameObject, layer);
        }

        private static string GameplayPrefabPath(RuntimeCollectibleBody body) =>
            (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject) ?? string.Empty).Replace('\\', '/');

        private static float HorizontalFootprintArea(RuntimeCollectibleBody body)
        {
            var dimensions = body.Collectible.definition.normalizedDimensions;
            return dimensions.x * dimensions.z;
        }

        private static void Save(Scene scene, ArenaSceneBindings bindings)
        {
            EditorUtility.SetDirty(bindings);
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene, ScenePath, false), "Could not save hub-and-halo arena.");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static BodyPlacement B(string zone, string receipt, string prefab, string name, string stableId,
            float x, float z, float yaw, bool isCentre = false) =>
            new BodyPlacement(zone, receipt, prefab, name, stableId, x, z, yaw, isCentre);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct BodyPlacement
        {
            public BodyPlacement(string zone, string receipt, string prefab, string name, string stableId,
                float x, float z, float yaw, bool isCentre)
            {
                Zone = zone; Receipt = receipt; Prefab = prefab; Name = name; StableId = stableId;
                X = x; Z = z; Yaw = yaw; IsCentre = isCentre;
            }
            public string Zone { get; }
            public string Receipt { get; }
            public string Prefab { get; }
            public string Name { get; }
            public string StableId { get; }
            public float X { get; }
            public float Z { get; }
            public float Yaw { get; }
            public bool IsCentre { get; }
        }

        private readonly struct ReceiptDefinition
        {
            public ReceiptDefinition(string id, string groupName, string patchName, string story,
                string centreStableId, int expectedMemberCount)
            {
                Id = id;
                GroupName = groupName;
                PatchName = patchName;
                Story = story;
                CentreStableId = centreStableId;
                ExpectedMemberCount = expectedMemberCount;
            }
            public string Id { get; }
            public string GroupName { get; }
            public string PatchName { get; }
            public string Story { get; }
            public string CentreStableId { get; }
            public int ExpectedMemberCount { get; }
        }

        [Serializable]
        private sealed class BakeReceipt
        {
            public string status;
            public string scene;
            public string contentRoot;
            public int bodyCount;
            public int gameplayPrefabCount;
            public int environmentPrefabInstanceCount;
            public int receiptCount;
            public int independentCompositeGroupCount;
            public int totalHalfUnits;
            public int[] tierCounts;
            public BodyReceipt[] bodies;
            public ReplenishmentReceipt[] receipts;
        }

        [Serializable]
        private sealed class BodyReceipt
        {
            public string stableId;
            public string prefabPath;
            public int tier;
            public int valueHalfUnits;
            public Vector3 position;
            public float yaw;
            public string receiptId;
        }

        [Serializable]
        private sealed class ReplenishmentReceipt
        {
            public string id;
            public string story;
            public string[] memberIds;
        }
    }
}
