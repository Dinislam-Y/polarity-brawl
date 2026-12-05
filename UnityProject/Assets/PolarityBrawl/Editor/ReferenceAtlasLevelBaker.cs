using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using PolarityBrawl.Runtime;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Editor
{
    /// <summary>
    /// One-shot editor baker for the saved reference-atlas production arena. Runtime never invokes this
    /// class: all prefabs, transforms, materials, meshes, bindings, and micro-scene receipts are serialized.
    /// </summary>
    public static class ReferenceAtlasLevelBaker
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string ModelFolder =
            "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models";
        private const string WrapperFolder = "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated";
        private const string GameplayFolder = "Assets/PolarityBrawl/Prefabs/Gameplay/CompleteCurated";
        private const string DefinitionFolder = "Assets/PolarityBrawl/Settings/Collectibles/CompleteCurated";
        private const string GeneratedMeshFolder = "Assets/PolarityBrawl/Art/Project/ReferenceAtlas";
        private const string GrassMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrass.mat";
        private const string MaskedGrassMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrass_ApertureMasked.mat";
        private const string WaterMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceWater.mat";
        private const string SkirtMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrassSkirt.mat";
        private const string CollectiblePhysicsMaterialPath =
            "Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset";
        private const string GeneratedWorldName = "ReferenceAtlas_Editable";
        private const string DynamicRootName = "DynamicBodies_255_ReferenceArena";
        private const string OverviewCameraName = "PB_CAM_ReferenceAtlasOverview";
        private const string AnnexLayerName = "ReferenceAnnex";
        private const string CaptureHiddenLayerName = "ReferenceCaptureHidden";
        private const int ExpectedOfficialSourceCount = 128;
        private const int ExpectedExistingBodyCount = 215;
        private const int ExpectedNewBodyCount = 40;
        private const float SupportTop = 0.12f;
        private const float WaterY = -0.04f;

        // Calibrated against the source image's broad, low-contrast daylight palette.
        private static readonly Color GrassColor = new Color32(113, 130, 42, 255);
        private static readonly Color WaterColor = new Color32(115, 191, 204, 255);
        private static readonly Color SkirtColor = new Color32(74, 95, 18, 255);
        private static readonly string[] MissingSourceFileNames =
        {
            "Farm_Dirt_Level1.fbx", "Farm_Dirt_Level2.fbx", "Farm_Dirt_Level3.fbx",
            "Farm_FirstAge_Level1.fbx", "Farm_FirstAge_Level1_Wheat.fbx",
            "Farm_FirstAge_Level2.fbx", "Farm_FirstAge_Level2_Wheat.fbx",
            "Farm_FirstAge_Level3.fbx", "Farm_FirstAge_Level3_Wheat.fbx",
            "Farm_SecondAge_Level1.fbx", "Farm_SecondAge_Level1_Wheat.fbx",
            "Farm_SecondAge_Level2.fbx", "Farm_SecondAge_Level2_Wheat.fbx",
            "Farm_SecondAge_Level3.fbx", "Farm_SecondAge_Level3_Wheat.fbx",
            "Logs.fbx", "MountainLarge_Single.fbx", "Mountain_Group_1.fbx", "Mountain_Group_2.fbx",
            "Mountain_Single.fbx", "Resource_Gold_1.fbx", "Resource_Gold_2.fbx", "Resource_Gold_3.fbx",
            "Resource_PineTree_Group_Cut.fbx", "Resource_Rock_1.fbx", "Resource_Rock_2.fbx",
            "Resource_Rock_3.fbx", "Resource_Tree_Group_Cut.fbx", "Rock.fbx", "Rock_Group.fbx",
            "WallTowers_DoorClosed_FirstAge.fbx", "WallTowers_DoorClosed_SecondAge.fbx",
            "WallTowers_Door_FirstAge.fbx", "WallTowers_Door_SecondAge.fbx", "WallTowers_FirstAge.fbx",
            "WallTowers_SecondAge.fbx", "Wall_FirstAge.fbx", "Wall_SecondAge.fbx",
            "WonderWalls_FirstAge.fbx", "WonderWalls_SecondAge.fbx"
        };

        [MenuItem("Polarity Brawl/Reference Atlas/Bake Saved Production Arena")]
        public static void BakeSavedProductionArena()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureFolder(GeneratedMeshFolder);
            EnsureFolder(WrapperFolder);
            EnsureFolder(GameplayFolder);
            EnsureFolder(DefinitionFolder);

            var sourcePaths = AssetDatabase.FindAssets(string.Empty, new[] { ModelFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
                .ToArray();
            Require(sourcePaths.Length == ExpectedOfficialSourceCount,
                $"Reference bake requires the complete official 128-FBX pack; found {sourcePaths.Length}.");

            var generatedGameplay = EnsureMissingGameplayPrefabs(sourcePaths);
            Require(generatedGameplay.Count == ExpectedNewBodyCount,
                $"Reference bake must generate exactly forty previously missing gameplay prefabs; generated {generatedGameplay.Count}.");

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var isRebake = bindings.collectibleBodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount;
            Require(bindings.collectibleBodies.Count == ExpectedExistingBodyCount || isRebake,
                $"Reference bake supports the preserved 215-body source scene or its saved 255-body output; found {bindings.collectibleBodies.Count}.");

            var annexLayer = LayerMask.NameToLayer(AnnexLayerName);
            Require(annexLayer >= 8, $"Project layer '{AnnexLayerName}' is not configured as a user layer.");
            var captureHiddenLayer = LayerMask.NameToLayer(CaptureHiddenLayerName);
            Require(captureHiddenLayer >= 8,
                $"Project layer '{CaptureHiddenLayerName}' is not configured as a user layer.");
            var grass = EnsureMaterial(GrassMaterialPath,
                "Assets/PolarityBrawl/Materials/PB_MAT_SandLight.mat", GrassColor, 0.07f);
            var maskedGrass = EnsureMaterial(MaskedGrassMaterialPath,
                "Assets/PolarityBrawl/Materials/PB_MAT_SandLight_ApertureMasked.mat", GrassColor, 0.07f);
            var water = EnsureUnlitMaterial(WaterMaterialPath, WaterColor);
            var skirt = EnsureMaterial(SkirtMaterialPath,
                "Assets/PolarityBrawl/Materials/PB_MAT_SandLight.mat", SkirtColor, 0.06f);
            ConfigureStencil(bindings.aperture, grass, maskedGrass);
            BakeWorld(bindings, grass, water, skirt, annexLayer, captureHiddenLayer);

            var microScenes = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
                .OrderBy(item => item.ClusterId, StringComparer.Ordinal).ToArray();
            Require(microScenes.Length == 6, "Reference bake requires the existing six saved micro-scenes.");
            var originalGroupByBody = microScenes.SelectMany((group, groupIndex) =>
                    group.Bodies.Select(body => new { body, groupIndex }))
                .ToDictionary(item => item.body, item => item.groupIndex);
            Require(originalGroupByBody.Count == bindings.collectibleBodies.Count,
                "Existing micro-scenes do not own every currently saved body exactly once.");

            var dynamicRoot = FindDynamicRoot(bindings);
            dynamicRoot.name = DynamicRootName;
            var allBodies = new List<RuntimeCollectibleBody>(bindings.collectibleBodies);
            var groupBodies = Enumerable.Range(0, 6).Select(_ => new List<RuntimeCollectibleBody>()).ToArray();

            var coreBySource = new Dictionary<string, RuntimeCollectibleBody>(StringComparer.Ordinal);
            foreach (var body in bindings.collectibleBodies)
            {
                var receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true);
                if (receipt == null || !Normalize(receipt.SourceAssetPath).StartsWith(ModelFolder + "/", StringComparison.Ordinal))
                    continue;
                Require(coreBySource.TryAdd(Normalize(receipt.SourceAssetPath), body),
                    "Existing scene repeats an official Quaternius source receipt: " + receipt.SourceAssetPath);
            }
            Require(coreBySource.Count == (isRebake ? ExpectedOfficialSourceCount : 88),
                $"Existing scene must contribute {(isRebake ? ExpectedOfficialSourceCount : 88)} unique Quaternius core bodies; found {coreBySource.Count}.");

            var placements = BuildCorePlacements();
            Require(placements.Count == ExpectedOfficialSourceCount,
                $"Placement manifest must contain 128 rows; found {placements.Count}.");
            Require(placements.Select(item => item.fileName).Distinct(StringComparer.Ordinal).Count() == placements.Count,
                "Placement manifest repeats a source filename.");
            foreach (var sourcePath in sourcePaths)
            {
                var fileName = Path.GetFileName(sourcePath);
                Require(placements.Any(item => item.fileName == fileName), "Placement manifest misses " + fileName);
            }

            foreach (var pair in isRebake
                         ? Enumerable.Empty<KeyValuePair<string, GameObject>>()
                         : generatedGameplay.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(pair.Value, scene);
                instance.transform.SetParent(dynamicRoot, true);
                instance.name = "PB_REF_BODY_" + Path.GetFileNameWithoutExtension(pair.Key);
                var body = instance.GetComponent<RuntimeCollectibleBody>();
                body.Configure("reference-q-" + Slug(Path.GetFileNameWithoutExtension(pair.Key)),
                    CapturePolicy.PhysicalAperture, instance.GetComponent<Rigidbody>(),
                    instance.GetComponent<CollectibleAuthoring>());
                coreBySource.Add(pair.Key, body);
                allBodies.Add(body);
            }
            Require(coreBySource.Count == ExpectedOfficialSourceCount,
                $"Reference core must have one scene body per official FBX; found {coreBySource.Count}.");
            Require(allBodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount,
                $"Reference arena must contain {PolarityArenaSession.ProductionCollectibleBodyCount} bodies; found {allBodies.Count}.");

            foreach (var placement in placements)
            {
                var sourcePath = ModelFolder + "/" + placement.fileName;
                var body = coreBySource[sourcePath];
                var imageCorrection = ReferencePixelCorrection(placement.fileName);
                var position = GroundWorldFromReferencePixel(
                    placement.pixelX + imageCorrection.x, placement.pixelY + imageCorrection.y);
                body.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, placement.yaw, 0f));
                body.transform.localScale = Vector3.one;
                body.Body.position = position;
                body.Body.rotation = body.transform.rotation;
                body.Body.linearVelocity = Vector3.zero;
                body.Body.angularVelocity = Vector3.zero;
                SetLayerRecursively(body.gameObject, 0);
                ApplyReferenceScale(body, placement.fileName);
            }
            BakeReferenceScenicRepeats(bindings, coreBySource);

            var annexBodies = bindings.collectibleBodies.Where(body => !coreBySource.ContainsValue(body)).ToArray();
            Require(annexBodies.Length == 127,
                $"Legacy annex must preserve exactly 127 prior non-reference bodies; found {annexBodies.Length}.");
            PlaceLegacyAnnex(annexBodies, originalGroupByBody, annexLayer);

            // Rebuild every membership from the explicit placement manifest on every bake. The previous
            // implementation retained historical group assignments for the 88 pre-existing official bodies,
            // which made the saved result depend on whether this was the first bake or a rebake.
            var placementBySource = placements.ToDictionary(
                item => ModelFolder + "/" + item.fileName, item => item, StringComparer.Ordinal);
            foreach (var pair in coreBySource)
                groupBodies[placementBySource[pair.Key].group].Add(pair.Value);
            foreach (var body in annexBodies)
            {
                // Keep the compact southwest low-tier cluster naturally clearable at L1. The one L2
                // surfboard remains preserved and playable in the adjacent progression group.
                var group = string.Equals(body.StableInstanceId, "bridge-02", StringComparison.Ordinal)
                    ? 1
                    : originalGroupByBody[body];
                groupBodies[group].Add(body);
            }
            Require(groupBodies[0].Count == 7 && groupBodies[0].All(body => body.Collectible.definition.tier == 1),
                "Reference arena 01 must remain the seven-body L1 natural replenishment loop.");

            var stories = new[]
            {
                "Compact southwest recreation loop for natural capture and replenishment.",
                "Reference market progression with the preserved southeast hospitality annex.",
                "Reference resources with the preserved west forest-and-park annex.",
                "Reference settlements with the preserved north residential annex.",
                "Reference defenses with the preserved northwest equipment annex.",
                "Reference wonders with the preserved east refreshment annex."
            };
            for (var index = 0; index < microScenes.Length; index++)
            {
                var patch = microScenes[index].SurfacePatch;
                if (patch != null)
                {
                    SetLayerRecursively(patch.gameObject, annexLayer);
                    foreach (var renderer in patch.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
                }
                microScenes[index].Configure("reference-arena-" + (index + 1).ToString("00"), stories[index], patch,
                    groupBodies[index]);
                microScenes[index].ConfigureReplenishment(true);
            }

            var sessionSerialized = new SerializedObject(bindings.session);
            sessionSerialized.FindProperty("spawnXZ").vector2Value = new Vector2(0f, 2f);
            SetObjectReferenceList(sessionSerialized, "collectibleBodies", allBodies);
            sessionSerialized.ApplyModifiedPropertiesWithoutUndo();
            var savedSpawn = new Vector3(0f, SupportTop + 0.018f, 2f);
            bindings.aperture.SetPositionAndRotation(savedSpawn, Quaternion.identity);
            var savedApertureBody = bindings.aperture.GetComponent<Rigidbody>();
            Require(savedApertureBody != null, "Reference arena aperture Rigidbody is missing.");
            savedApertureBody.position = savedSpawn;
            savedApertureBody.rotation = Quaternion.identity;
            savedApertureBody.linearVelocity = Vector3.zero;
            savedApertureBody.angularVelocity = Vector3.zero;
            var savedFollowCamera = bindings.gameplayCamera.GetComponent<ArenaFollowCamera>();
            Require(savedFollowCamera != null, "Reference arena gameplay follow camera is missing.");
            savedFollowCamera.Snap();
            bindings.collectibleBodies = allBodies;
            bindings.scenicClusters = microScenes.Select(item => item.transform).ToList();
            bindings.ferrisWheel = bindings.collectibleBodies.Single(body =>
                string.Equals(body.StableInstanceId, "ferris-east-01", StringComparison.Ordinal)).transform;
            SetLayerRecursively(bindings.aperture.gameObject, captureHiddenLayer);
            // The saved aperture actor must remain the colliderless Default-layer kinematic root used by
            // the production controller. Only its visual descendants are hidden from the overview camera.
            bindings.aperture.gameObject.layer = LayerMask.NameToLayer("Default");
            SetLayerRecursively(bindings.controlFeedbackRoot.gameObject, captureHiddenLayer);
            bindings.gameplayCamera.cullingMask |= (1 << annexLayer) | (1 << captureHiddenLayer);

            var sun = bindings.sun;
            sun.color = new Color32(255, 252, 245, 255);
            sun.intensity = 0.80f;
            sun.shadowStrength = 0.80f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(54f, -30f, 0f);
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(1.0824f, 1.1059f, 1.0118f, 1f);
            RenderSettings.ambientIntensity = 1.16f;

            Physics.SyncTransforms();
            ConfigurePhysicalCaptureFit(allBodies);
            ValidateGroundContact(allBodies);
            ValidateBodySpacing(allBodies);
            CompositeCollectibleBaker.BakeOpenScene(bindings);
            EditorUtility.SetDirty(bindings);
            EditorUtility.SetDirty(bindings.session);
            foreach (var microScene in microScenes) EditorUtility.SetDirty(microScene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("PB REFERENCE ATLAS BAKE PASS: 128 official core bodies + 127 preserved legacy annex bodies = 255 saved production bodies.");
        }

        private static Dictionary<string, GameObject> EnsureMissingGameplayPrefabs(IEnumerable<string> sourcePaths)
        {
            RemoveAccidentalReferenceAssets();
            var officialByName = sourcePaths.ToDictionary(Path.GetFileName, path => path, StringComparer.Ordinal);
            var existing = FindGameplayPrefabsBySource();
            var generated = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var fileName in MissingSourceFileNames)
            {
                Require(officialByName.TryGetValue(fileName, out var sourcePath),
                    "The official reference source is missing: " + fileName);
                if (existing.TryGetValue(sourcePath, out var existingPrefab) &&
                    AssetDatabase.GetAssetPath(existingPrefab).StartsWith(GameplayFolder + "/PB_GAME_BODY_Ref_Q_",
                        StringComparison.Ordinal))
                {
                    generated.Add(sourcePath, existingPrefab);
                    continue;
                }
                generated.Add(sourcePath, CreateGameplayPrefab(sourcePath));
            }
            return generated;
        }

        private static void RemoveAccidentalReferenceAssets()
        {
            var allowedSources = MissingSourceFileNames
                .Select(fileName => ModelFolder + "/" + fileName).ToHashSet(StringComparer.Ordinal);
            foreach (var folder in new[] { WrapperFolder, GameplayFolder })
            {
                foreach (var path in AssetDatabase.FindAssets("t:Prefab", new[] { folder })
                             .Select(AssetDatabase.GUIDToAssetPath).ToArray())
                {
                    if (!Path.GetFileName(path).StartsWith("PB_", StringComparison.Ordinal) ||
                        !Path.GetFileName(path).Contains("_Ref_Q_", StringComparison.Ordinal)) continue;
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var receipt = prefab == null ? null : prefab.GetComponentInChildren<CuratedSourceReceipt>(true);
                    if (receipt == null || allowedSources.Contains(Normalize(receipt.SourceAssetPath))) continue;
                    AssetDatabase.DeleteAsset(path);
                }
            }

            var allowedStableIds = MissingSourceFileNames
                .Select(fileName => "reference-q-" + Slug(Path.GetFileNameWithoutExtension(fileName)))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var path in AssetDatabase.FindAssets("t:CollectibleDefinitionAsset", new[] { DefinitionFolder })
                         .Select(AssetDatabase.GUIDToAssetPath).ToArray())
            {
                var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
                if (definition == null || !definition.stableId.StartsWith("reference-q-", StringComparison.Ordinal) ||
                    allowedStableIds.Contains(definition.stableId)) continue;
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();
        }

        private static Dictionary<string, GameObject> FindGameplayPrefabsBySource()
        {
            var result = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/PolarityBrawl/Prefabs/Gameplay" })
                         .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var receipt = prefab == null ? null : prefab.GetComponentInChildren<CuratedSourceReceipt>(true);
                if (receipt == null) continue;
                var source = Normalize(receipt.SourceAssetPath);
                if (!source.StartsWith(ModelFolder + "/", StringComparison.Ordinal) || result.ContainsKey(source)) continue;
                result.Add(source, prefab);
            }
            return result;
        }

        private static GameObject CreateGameplayPrefab(string sourcePath)
        {
            var profile = ProductionBalanceCatalog.Resolve("reference-q-" + Slug(Path.GetFileNameWithoutExtension(sourcePath)), sourcePath);
            var stem = Path.GetFileNameWithoutExtension(sourcePath);
            var suffix = "Tier" + profile.tier.ToString("00");
            var definitionPath = DefinitionFolder + "/PB_COL_Ref_Q_" + stem + "_" + suffix + "_Definition.asset";
            var wrapperPath = WrapperFolder + "/PB_COL_Ref_Q_" + stem + "_" + suffix + ".prefab";
            var gameplayPath = GameplayFolder + "/PB_GAME_BODY_Ref_Q_" + stem + "_" + suffix + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(gameplayPath) != null) AssetDatabase.DeleteAsset(gameplayPath);
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(wrapperPath) != null) AssetDatabase.DeleteAsset(wrapperPath);

            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(definitionPath);
            if (definition == null)
            {
                definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
                AssetDatabase.CreateAsset(definition, definitionPath);
            }
            definition.stableId = "reference-q-" + Slug(stem);
            definition.tier = profile.tier;
            definition.collectibleClass = profile.tier <= 2 ? CollectibleClass.Micro :
                profile.tier <= 4 ? CollectibleClass.Structural : CollectibleClass.Huge;
            definition.mass = profile.mass;
            definition.value = profile.valueHalfUnits;
            definition.semanticRole = "complete Quaternius reference atlas";
            definition.semanticClass = profile.semanticClass;
            definition.hierarchyRank = profile.hierarchyRank;
            definition.effectiveSize = profile.effectiveSize;
            definition.requiredCaptureDiameter = profile.requiredCaptureDiameter;
            definition.placementClearanceRadius = profile.placementClearanceRadius;
            definition.balanceRationale = profile.rationale;

            var wrapperRoot = new GameObject("PB_COL_Ref_Q_" + stem + "_" + suffix);
            var authoring = wrapperRoot.AddComponent<CollectibleAuthoring>();
            authoring.definition = definition;
            var receipt = wrapperRoot.AddComponent<CuratedSourceReceipt>();
            receipt.Configure("Quaternius", sourcePath, "included by complete 128-source reference atlas", new Vector3(-90f, 0f, 0f));

            var model = new GameObject("Model");
            model.transform.SetParent(wrapperRoot.transform, false);
            model.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            Require(sourcePrefab != null, "Missing imported source prefab: " + sourcePath);
            var sourceInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
            sourceInstance.name = "SourceVisual";
            sourceInstance.transform.SetParent(model.transform, false);
            sourceInstance.transform.localPosition = Vector3.zero;
            sourceInstance.transform.localRotation = Quaternion.identity;
            sourceInstance.transform.localScale = Vector3.one;

            var bounds = RendererBounds(wrapperRoot);
            var sourceDiagonal = Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z);
            Require(sourceDiagonal > 0.0001f, "Source has an empty horizontal renderer footprint: " + sourcePath);
            model.transform.localScale = Vector3.one * (profile.effectiveSize / sourceDiagonal);
            bounds = RendererBounds(wrapperRoot);
            model.transform.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
            bounds = RendererBounds(wrapperRoot);

            var compound = CompoundColliderCount(Path.GetFileName(sourcePath));
            AddColliders(wrapperRoot, bounds.size, compound);
            CreateSocket(wrapperRoot.transform, "GroundContact", Vector3.zero);
            CreateSocket(wrapperRoot.transform, "AttachmentSocket", new Vector3(0f, bounds.size.y * 0.55f, 0f));
            CreateSocket(wrapperRoot.transform, "VFXSocket", new Vector3(0f, bounds.size.y, 0f));
            definition.normalizedDimensions = bounds.size;
            EditorUtility.SetDirty(definition);
            var wrapperPrefab = PrefabUtility.SaveAsPrefabAsset(wrapperRoot, wrapperPath);
            definition.wrapperPrefab = wrapperPrefab;
            EditorUtility.SetDirty(definition);
            UnityEngine.Object.DestroyImmediate(wrapperRoot);

            var gameplayRoot = (GameObject)PrefabUtility.InstantiatePrefab(wrapperPrefab);
            gameplayRoot.name = "PB_GAME_BODY_Ref_Q_" + stem + "_" + suffix;
            var rigidbody = gameplayRoot.AddComponent<Rigidbody>();
            rigidbody.mass = profile.mass;
            rigidbody.linearDamping = 0.18f;
            rigidbody.angularDamping = 0.48f;
            rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var runtimeBody = gameplayRoot.AddComponent<RuntimeCollectibleBody>();
            runtimeBody.Configure("template-reference-q-" + Slug(stem), CapturePolicy.PhysicalAperture, rigidbody,
                gameplayRoot.GetComponent<CollectibleAuthoring>());
            var gameplayPrefab = PrefabUtility.SaveAsPrefabAsset(gameplayRoot, gameplayPath);
            UnityEngine.Object.DestroyImmediate(gameplayRoot);
            AssetDatabase.SaveAssets();
            return gameplayPrefab;
        }

        private static void AddColliders(GameObject root, Vector3 size, int count)
        {
            var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(CollectiblePhysicsMaterialPath);
            Require(material != null, "Collectible physics material is missing.");
            if (count <= 1)
            {
                var collider = root.AddComponent<BoxCollider>();
                collider.sharedMaterial = material;
                collider.size = size;
                collider.center = new Vector3(0f, size.y * 0.5f, 0f);
                return;
            }

            var splitX = size.x >= size.z;
            var length = splitX ? size.x : size.z;
            var segment = length / count;
            for (var index = 0; index < count; index++)
            {
                var collider = root.AddComponent<BoxCollider>();
                collider.sharedMaterial = material;
                collider.size = splitX ? new Vector3(segment, size.y, size.z) : new Vector3(size.x, size.y, segment);
                var offset = -length * 0.5f + segment * (index + 0.5f);
                collider.center = splitX
                    ? new Vector3(offset, size.y * 0.5f, 0f)
                    : new Vector3(0f, size.y * 0.5f, offset);
            }
        }

        private static int CompoundColliderCount(string fileName)
        {
            if (fileName.StartsWith("Mountain_Group_", StringComparison.Ordinal) ||
                fileName.StartsWith("WallTowers_", StringComparison.Ordinal) ||
                fileName.StartsWith("WonderWalls_", StringComparison.Ordinal)) return 3;
            return 1;
        }

        private static void CreateSocket(Transform parent, string name, Vector3 localPosition)
        {
            var socket = new GameObject(name);
            socket.transform.SetParent(parent, false);
            socket.transform.localPosition = localPosition;
        }

        private static void BakeReferenceScenicRepeats(
            ArenaSceneBindings bindings,
            IReadOnlyDictionary<string, RuntimeCollectibleBody> coreBySource)
        {
            var world = bindings.arenaSupport.Find(GeneratedWorldName);
            Require(world != null, "Reference editable world is missing before scenic repeat bake.");
            var root = new GameObject("ReferenceBackdrop_ScenicRepeats_26");
            root.transform.SetParent(world, false);
            CreateScenicRepeat(root.transform, coreBySource, "Mountain_Group_2.fbx", 55f, 350f, 15f, 0.92f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree.fbx", 35f, 165f, 345f, 0.82f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree_Group.fbx", 88f, 452f, 15f, 0.72f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree_Group.fbx", 385f, 532f, 345f, 1.10f, 3);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree_Group.fbx", 75f, 600f, 15f, 1.15f, 4);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree_Group.fbx", 270f, 64f, 345f, 0.85f, 5);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree_Group.fbx", 55f, 196f, 345f, 0.75f, 6);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree_Group.fbx", 285f, 568f, 15f, 1.00f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree_Group.fbx", 1840f, 513f, 345f, 1.00f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree_Group.fbx", 1080f, 1073f, 15f, 0.90f, 3);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree1.fbx", 1094f, 1064f, 345f, 1.00f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_PineTree.fbx", 20f, 260f, 345f, 0.72f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree1.fbx", 217f, 542f, 15f, 1.00f, 3);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree2.fbx", 1750f, 437f, 345f, 1.00f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Tree1.fbx", 1820f, 405f, 15f, 0.95f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Rock_1.fbx", 1644f, 704f, 15f, 0.78f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Rock_2.fbx", 1682f, 722f, 345f, 0.75f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Resource_Rock_3.fbx", 1661f, 769f, 15f, 0.68f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Rock.fbx", 1635f, 745f, 30f, 0.74f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Rock.fbx", 1910f, 805f, 345f, 0.55f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Logs.fbx", 387f, 634f, 0f, 0.82f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Logs.fbx", 538f, 528f, 15f, 0.78f, 2);
            CreateScenicRepeat(root.transform, coreBySource, "Logs.fbx", 1130f, 500f, 345f, 0.80f, 3);
            CreateScenicRepeat(root.transform, coreBySource, "Logs.fbx", 1370f, 705f, 15f, 0.42f, 4);
            CreateScenicRepeat(root.transform, coreBySource, "Dock_FirstAge.fbx", 20f, 940f, 105f, 0.72f, 1);
            CreateScenicRepeat(root.transform, coreBySource, "Dock_FirstAge.fbx", 150f, 1080f, 105f, 0.64f, 3);
        }

        private static void CreateScenicRepeat(
            Transform parent,
            IReadOnlyDictionary<string, RuntimeCollectibleBody> coreBySource,
            string fileName,
            float pixelX,
            float pixelY,
            float yaw,
            float scaleMultiplier,
            int ordinal)
        {
            var sourcePath = ModelFolder + "/" + fileName;
            Require(coreBySource.TryGetValue(sourcePath, out var sourceBody),
                "Cannot create scenic repeat without its production source body: " + fileName);
            var sourceModel = sourceBody.transform.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => item.name == "Model");
            Require(sourceModel != null, "Scenic repeat source has no Model transform: " + fileName);

            var root = new GameObject($"PB_REF_SCENIC_{Path.GetFileNameWithoutExtension(fileName)}_{ordinal:00}");
            root.transform.SetParent(parent, false);
            root.transform.position = GroundWorldFromReferencePixel(pixelX, pixelY);
            root.transform.rotation = Quaternion.identity;
            var model = UnityEngine.Object.Instantiate(sourceModel.gameObject, root.transform, false);
            model.name = "Model";
            model.transform.localScale *= scaleMultiplier;
            Physics.SyncTransforms();
            var bounds = RendererBounds(root);
            model.transform.position += Vector3.up * (SupportTop - bounds.min.y);
            Physics.SyncTransforms();
            bounds = RendererBounds(root);

            var collider = root.AddComponent<BoxCollider>();
            collider.sharedMaterial = sourceBody.GetComponentsInChildren<BoxCollider>(true)
                .First(item => !item.isTrigger).sharedMaterial;
            collider.center = root.transform.InverseTransformPoint(bounds.center);
            collider.size = bounds.size;
            var receipt = root.AddComponent<CuratedSourceReceipt>();
            receipt.Configure("Quaternius", sourcePath,
                "authored visual repeat required by the reference composition", new Vector3(-90f, 0f, 0f));
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            root.transform.localScale = Vector3.one;
            SetLayerRecursively(root, 0);
        }

        private static void BakeWorld(
            ArenaSceneBindings bindings,
            Material grass,
            Material water,
            Material skirt,
            int annexLayer,
            int captureHiddenLayer)
        {
            AssetDatabase.DeleteAsset(GeneratedMeshFolder + "/PB_MESH_ReferenceAnnexRing.asset");
            AssetDatabase.DeleteAsset(GeneratedMeshFolder + "/PB_MESH_ReferenceAnnexRingSkirt.asset");
            AssetDatabase.DeleteAsset(GeneratedMeshFolder + "/PB_MESH_ReferenceAnnexIsland.asset");
            AssetDatabase.DeleteAsset(GeneratedMeshFolder + "/PB_MESH_ReferenceAnnexIslandSkirt.asset");
            var oldGenerated = bindings.arenaSupport.Find(GeneratedWorldName);
            if (oldGenerated != null) UnityEngine.Object.DestroyImmediate(oldGenerated.gameObject);
            var world = new GameObject(GeneratedWorldName);
            world.transform.SetParent(bindings.arenaSupport, false);

            foreach (var visualOnly in bindings.transform.root.GetComponentsInChildren<Transform>(true)
                         .Where(item => item.name.EndsWith("_VisualOnly", StringComparison.Ordinal)).ToArray())
                SetLayerRecursively(visualOnly.gameObject, annexLayer);

            var corePolygon = new[]
            {
                new Vector2(0f, 0f), new Vector2(1210f, 0f), new Vector2(1240f, 12f),
                new Vector2(1280f, 25f), new Vector2(1320f, 38f), new Vector2(1360f, 50f),
                new Vector2(1400f, 58f), new Vector2(1450f, 62f), new Vector2(1500f, 70f),
                new Vector2(1550f, 82f), new Vector2(1600f, 96f), new Vector2(1650f, 112f),
                new Vector2(1700f, 132f), new Vector2(1750f, 155f), new Vector2(1800f, 187f),
                new Vector2(1845f, 220f), new Vector2(1880f, 260f), new Vector2(1905f, 305f),
                new Vector2(1920f, 342f), new Vector2(1920f, 1080f), new Vector2(700f, 1080f),
                new Vector2(670f, 1060f), new Vector2(635f, 1038f), new Vector2(600f, 1015f),
                new Vector2(560f, 992f), new Vector2(515f, 965f), new Vector2(470f, 935f),
                new Vector2(425f, 905f), new Vector2(380f, 875f), new Vector2(330f, 845f),
                new Vector2(280f, 815f), new Vector2(230f, 785f), new Vector2(175f, 760f),
                new Vector2(120f, 742f), new Vector2(60f, 735f), new Vector2(0f, 744f)
            }.Select(point => GroundWorldFromReferencePixel(point.x, point.y)).Select(point => new Vector2(point.x, point.z)).ToArray();
            var topMesh = CreateTopMesh(corePolygon, GeneratedMeshFolder + "/PB_MESH_ReferenceCore.asset");
            var skirtMesh = CreateSkirtMesh(corePolygon, SupportTop - WaterY,
                GeneratedMeshFolder + "/PB_MESH_ReferenceCoreSkirt.asset");
            CreateMeshObject(world.transform, "ReferenceCore_Grass", topMesh, grass, 0);
            CreateMeshObject(world.transform, "ReferenceCore_RaisedEdge", skirtMesh, skirt, 0);
            // The preserved legacy catalogue lives on six authored satellite islands. A single giant square
            // underlay had erased the reference shoreline in production even though the overview camera hid it.
            var annexRoot = new GameObject("ExternalAnnexes_127_EditableIslands");
            annexRoot.layer = annexLayer;
            annexRoot.transform.SetParent(world.transform, false);
            var annexBounds = new[]
            {
                new Vector4(-37f, -20f, -54f, -44f),
                new Vector4(11f, 28f, -55f, -45f),
                new Vector4(-54f, -41f, -36f, 34f),
                new Vector4(2f, 28f, 45f, 55f),
                new Vector4(-30f, -17f, 45f, 55f),
                new Vector4(43f, 53f, -25f, 13f)
            };
            for (var index = 0; index < annexBounds.Length; index++)
            {
                var bounds = annexBounds[index];
                var polygon = RoundedRectanglePolygon(bounds.x, bounds.y, bounds.z, bounds.w, 2.4f, 4);
                var top = CreateTopMesh(polygon,
                    $"{GeneratedMeshFolder}/PB_MESH_ReferenceAnnexIsland_{index + 1:00}.asset");
                var edge = CreateSkirtMesh(polygon, SupportTop - WaterY,
                    $"{GeneratedMeshFolder}/PB_MESH_ReferenceAnnexIslandSkirt_{index + 1:00}.asset");
                var island = new GameObject($"AnnexIsland_{index + 1:00}");
                island.layer = annexLayer;
                island.transform.SetParent(annexRoot.transform, false);
                var annexTop = CreateMeshObject(island.transform, "Grass", top, grass, annexLayer);
                annexTop.transform.localPosition = new Vector3(0f, -0.003f, 0f);
                CreateMeshObject(island.transform, "RaisedEdge", edge, skirt, annexLayer);
            }

            foreach (var renderer in bindings.arenaSupport.GetComponents<Renderer>()) renderer.enabled = false;
            foreach (var renderer in bindings.curb.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterial = skirt;
                // The previous arena curb is only a legacy service boundary. Rendering it across the new
                // reference islands produces a giant diagonal stripe in the normal player camera.
                renderer.enabled = false;
            }
            SetLayerRecursively(bindings.curb.gameObject, annexLayer);
            bindings.lagoonApron.position = new Vector3(0f, WaterY, 0f);
            foreach (var renderer in bindings.lagoonApron.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterial = water;
                renderer.enabled = true;
            }
            foreach (var collider in bindings.lagoonApron.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(collider);

            var oldCamera = sceneTransform(bindings, OverviewCameraName);
            if (oldCamera != null) UnityEngine.Object.DestroyImmediate(oldCamera.gameObject);
            var cameraObject = new GameObject(OverviewCameraName);
            cameraObject.transform.SetParent(bindings.transform.root, true);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 20f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = WaterColor;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            camera.cullingMask = bindings.gameplayCamera.cullingMask & ~(1 << annexLayer) &
                                 ~(1 << captureHiddenLayer) & ~(1 << LayerMask.NameToLayer("UI"));
            var target = new Vector3(0f, SupportTop, 2f);
            cameraObject.transform.rotation = Quaternion.Euler(35f, 60f, 0f);
            cameraObject.transform.position = target - cameraObject.transform.forward * 45f;
            camera.enabled = false;

            var overlayObject = new GameObject("ReferenceBrandOverlay", typeof(RectTransform));
            overlayObject.transform.SetParent(cameraObject.transform, false);
            var canvas = overlayObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 1f;
            canvas.sortingOrder = 100;
            var scaler = overlayObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var titleObject = new GameObject("Ultimate Fantasy RTS", typeof(RectTransform));
            titleObject.transform.SetParent(overlayObject.transform, false);
            var titleRect = (RectTransform)titleObject.transform;
            titleRect.anchorMin = titleRect.anchorMax = new Vector2(1f, 0f);
            titleRect.pivot = new Vector2(1f, 0f);
            titleRect.anchoredPosition = new Vector2(-43f, 11f);
            titleRect.sizeDelta = new Vector2(720f, 72f);
            var title = titleObject.AddComponent<TextMeshProUGUI>();
            title.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/PolarityBrawl/Art/Project/Fonts/PB_AtkinsonHyperlegible_Bold_TMP.asset");
            Require(title.font != null, "Reference title font asset is missing.");
            title.text = "Ultimate Fantasy RTS";
            title.fontSize = 53.5f;
            title.fontStyle = FontStyles.Bold;
            title.color = new Color32(72, 71, 39, 255);
            title.alignment = TextAlignmentOptions.BottomRight;
            title.raycastTarget = false;
        }

        private static Transform sceneTransform(ArenaSceneBindings bindings, string name)
        {
            return bindings.transform.root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => item.name == name);
        }

        private static void ConfigureStencil(Transform aperture, Material grass, Material maskedGrass)
        {
            var controller = aperture.GetComponent<ApertureSurfaceStencilController>();
            Require(controller != null, "Aperture stencil controller is missing.");
            var sources = ApertureVisualContract.SurfaceSourceMaterialPaths
                .Select(path => path == GrassMaterialPath ? grass : AssetDatabase.LoadAssetAtPath<Material>(path)).ToArray();
            var masked = ApertureVisualContract.MaskedSurfaceMaterialPaths
                .Select(path => path == MaskedGrassMaterialPath ? maskedGrass : AssetDatabase.LoadAssetAtPath<Material>(path)).ToArray();
            controller.Configure(sources, masked);
            EditorUtility.SetDirty(controller);
        }

        private static Material EnsureMaterial(string path, string templatePath, Color color, float smoothness)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var template = AssetDatabase.LoadAssetAtPath<Material>(templatePath);
            Require(template != null, "Material template is missing: " + templatePath);
            if (material == null)
            {
                material = new Material(template) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            material.color = color;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material EnsureUnlitMaterial(string path, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Require(shader != null, "URP Unlit shader is unavailable for the reference water.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            material.color = color;
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static GameObject CreateMeshObject(Transform parent, string name, Mesh mesh, Material material, int layer)
        {
            var item = new GameObject(name);
            item.layer = layer;
            item.transform.SetParent(parent, false);
            item.AddComponent<MeshFilter>().sharedMesh = mesh;
            item.AddComponent<MeshRenderer>().sharedMaterial = material;
            return item;
        }

        private static Vector2[] CreateOuterRingPolygon(IReadOnlyList<Vector2> inner)
        {
            var center = Vector2.zero;
            foreach (var point in inner) center += point;
            center /= inner.Count;
            var result = new Vector2[inner.Count];
            for (var index = 0; index < inner.Count; index++)
            {
                var expanded = center + (inner[index] - center) * 1.65f;
                result[index] = new Vector2(Mathf.Clamp(expanded.x, -54f, 54f),
                    Mathf.Clamp(expanded.y, -54f, 54f));
            }
            return result;
        }

        private static Mesh CreateRingMesh(IReadOnlyList<Vector2> inner, IReadOnlyList<Vector2> outer, string path)
        {
            Require(inner.Count == outer.Count, "Reference annex ring paths must have identical vertex counts.");
            var vertices = new Vector3[inner.Count * 2];
            var triangles = new int[inner.Count * 6];
            for (var index = 0; index < inner.Count; index++)
            {
                vertices[index * 2] = new Vector3(inner[index].x, 0f, inner[index].y);
                vertices[index * 2 + 1] = new Vector3(outer[index].x, 0f, outer[index].y);
                var next = (index + 1) % inner.Count;
                var offset = index * 6;
                triangles[offset] = index * 2 + 1;
                triangles[offset + 1] = next * 2;
                triangles[offset + 2] = index * 2;
                triangles[offset + 3] = index * 2 + 1;
                triangles[offset + 4] = next * 2 + 1;
                triangles[offset + 5] = next * 2;
            }
            return SaveMesh(path, vertices, triangles);
        }

        private static Vector2[] RoundedRectanglePolygon(
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float requestedRadius,
            int segmentsPerCorner)
        {
            Require(maxX > minX && maxZ > minZ && segmentsPerCorner >= 2,
                "Rounded annex island bounds are invalid.");
            var radius = Mathf.Min(requestedRadius, (maxX - minX) * 0.5f, (maxZ - minZ) * 0.5f);
            var centers = new[]
            {
                new Vector2(maxX - radius, minZ + radius),
                new Vector2(maxX - radius, maxZ - radius),
                new Vector2(minX + radius, maxZ - radius),
                new Vector2(minX + radius, minZ + radius)
            };
            var starts = new[] { -90f, 0f, 90f, 180f };
            var result = new List<Vector2>(segmentsPerCorner * centers.Length);
            for (var corner = 0; corner < centers.Length; corner++)
            for (var segment = 0; segment < segmentsPerCorner; segment++)
            {
                var angle = (starts[corner] + segment * 90f / segmentsPerCorner) * Mathf.Deg2Rad;
                result.Add(centers[corner] + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }
            return result.ToArray();
        }

        private static Mesh CreateTopMesh(IReadOnlyList<Vector2> polygon, string path)
        {
            var vertices = new Vector3[polygon.Count + 1];
            var center = Vector2.zero;
            var signedArea = 0f;
            for (var index = 0; index < polygon.Count; index++) center += polygon[index];
            for (var index = 0; index < polygon.Count; index++)
            {
                var next = (index + 1) % polygon.Count;
                signedArea += polygon[index].x * polygon[next].y - polygon[next].x * polygon[index].y;
            }
            center /= polygon.Count;
            vertices[0] = new Vector3(center.x, 0f, center.y);
            for (var index = 0; index < polygon.Count; index++)
                vertices[index + 1] = new Vector3(polygon[index].x, 0f, polygon[index].y);
            var triangles = new int[polygon.Count * 3];
            for (var index = 0; index < polygon.Count; index++)
            {
                triangles[index * 3] = 0;
                var current = index + 1;
                var next = (index + 1) % polygon.Count + 1;
                // Unity's XZ plane uses clockwise winding for an upward normal.
                triangles[index * 3 + 1] = signedArea > 0f ? next : current;
                triangles[index * 3 + 2] = signedArea > 0f ? current : next;
            }
            return SaveMesh(path, vertices, triangles);
        }

        private static Mesh CreateSkirtMesh(IReadOnlyList<Vector2> polygon, float depth, string path)
        {
            var vertices = new Vector3[polygon.Count * 2];
            for (var index = 0; index < polygon.Count; index++)
            {
                vertices[index * 2] = new Vector3(polygon[index].x, 0f, polygon[index].y);
                vertices[index * 2 + 1] = new Vector3(polygon[index].x, -depth, polygon[index].y);
            }
            var triangles = new int[polygon.Count * 6];
            for (var index = 0; index < polygon.Count; index++)
            {
                var next = (index + 1) % polygon.Count;
                var offset = index * 6;
                triangles[offset] = index * 2;
                triangles[offset + 1] = next * 2;
                triangles[offset + 2] = next * 2 + 1;
                triangles[offset + 3] = index * 2;
                triangles[offset + 4] = next * 2 + 1;
                triangles[offset + 5] = index * 2 + 1;
            }
            return SaveMesh(path, vertices, triangles);
        }

        private static Mesh SaveMesh(string path, Vector3[] vertices, int[] triangles)
        {
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null) AssetDatabase.DeleteAsset(path);
            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(path), vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static Transform FindDynamicRoot(ArenaSceneBindings bindings)
        {
            var first = bindings.collectibleBodies.First().transform;
            var cursor = first.parent;
            while (cursor != null && !cursor.name.StartsWith("DynamicBodies_", StringComparison.Ordinal)) cursor = cursor.parent;
            Require(cursor != null, "Could not locate the saved DynamicBodies root.");
            return cursor;
        }

        private static void PlaceLegacyAnnex(
            IEnumerable<RuntimeCollectibleBody> annexBodies,
            IReadOnlyDictionary<RuntimeCollectibleBody, int> groupByBody,
            int annexLayer)
        {
            // bridge-02 is intentionally promoted to the adjacent gameplay progression group, but its
            // authored southwest island placement remains part of the preserved source composition.
            var grouped = annexBodies.GroupBy(body =>
                    string.Equals(body.StableInstanceId, "bridge-02", StringComparison.Ordinal)
                        ? 0
                        : groupByBody[body])
                .ToDictionary(group => group.Key, group => group.OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray());
            var expectedCounts = new[] { 8, 11, 79, 14, 7, 8 };
            Require(grouped.Count == expectedCounts.Length && Enumerable.Range(0, expectedCounts.Length)
                    .All(index => grouped.TryGetValue(index, out var bodies) && bodies.Length == expectedCounts[index]),
                "Legacy annex source membership changed; expected authored group sizes 8/11/79/14/7/8.");

            foreach (var pair in grouped)
            {
                var bodies = pair.Value;
                var placements = pair.Key == 2
                    ? BuildParkAnnexPlacements(bodies)
                    : BuildFixedAnnexPlacements(pair.Key);
                Require(placements.Count == bodies.Length && bodies.All(body => placements.ContainsKey(body.StableInstanceId)),
                    $"Authored annex placement table {pair.Key} does not cover its complete saved stable-id set.");
                foreach (var body in bodies)
                {
                    var placement = placements[body.StableInstanceId];
                    var position = new Vector3(placement.x, SupportTop, placement.z);
                    var rotation = Quaternion.Euler(0f, placement.yaw, 0f);
                    body.transform.SetPositionAndRotation(position, rotation);
                    body.Body.position = position;
                    body.Body.rotation = rotation;
                    body.Body.linearVelocity = Vector3.zero;
                    body.Body.angularVelocity = Vector3.zero;
                    body.transform.localScale = Vector3.one;
                    SetLayerRecursively(body.gameObject, annexLayer);
                }
            }
        }

        private static Dictionary<string, AnnexPlacement> BuildFixedAnnexPlacements(int group)
        {
            var result = new Dictionary<string, AnnexPlacement>(StringComparer.Ordinal);
            void P(string id, float x, float z, float yaw = 0f) => result.Add(id, new AnnexPlacement(x, z, yaw));
            switch (group)
            {
                case 0: // Southwest beach activity cluster.
                    P("bridge-01", -31f, -50f, 45f);
                    P("bridge-02", -27f, -50f, 45f);
                    P("small-n-02", -34f, -49f, 15f);
                    P("small-s-04", -22.5f, -49f, 345f);
                    P("small-s-03", -27.5f, -47f, 0f);
                    P("small-s-01", -29.2f, -47f, 0f);
                    P("tall-w-01", -25.5f, -46.7f, 45f);
                    P("tall-w-02", -23.5f, -46.5f, 45f);
                    break;
                case 1: // Southeast grill-and-rest room.
                    P("compound-w-01", 20f, -50f, 0f);
                    P("bridge-05", 25f, -50f, 180f);
                    P("barrel-southeast-01", 14f, -52f, 0f);
                    P("barrel-southeast-02", 14f, -49f, 0f);
                    P("compound-w-02", 18f, -52f, 0f);
                    P("compound-w-03", 19.3f, -52f, 0f);
                    P("compound-w-04", 20.6f, -52f, 0f);
                    P("small-e-06", 18f, -47.8f, 0f);
                    P("small-s-02", 19.4f, -47.8f, 0f);
                    P("small-s-05", 21f, -47.8f, 0f);
                    P("small-s-06", 22.4f, -52f, 0f);
                    break;
                case 3: // North picnic room with a clear south approach.
                    P("bridge-08", 12f, 50f, 0f);
                    P("palm-large-northeast-01", 25f, 50f, 0f);
                    P("compound-e-01", 8f, 50f, 0f);
                    P("crate-north-02", 5f, 47.5f, 0f);
                    P("crate-north-03", 5f, 50f, 0f);
                    P("crate-north-04", 5f, 52.5f, 0f);
                    P("compound-e-02", 9.2f, 47.5f, 0f);
                    P("compound-e-03", 10.7f, 47.5f, 0f);
                    P("compound-e-04", 12.2f, 47.5f, 0f);
                    P("small-n-01", 14.5f, 47.5f, 0f);
                    P("small-n-04", 16f, 47.5f, 0f);
                    P("small-n-05", 17.5f, 47.5f, 0f);
                    P("small-n-06", 14.5f, 52f, 0f);
                    P("small-w-06", 16.2f, 52f, 0f);
                    break;
                case 4: // Northwest shore-gear semicircle.
                    P("bridge-03", -27f, 50.5f, 45f);
                    P("bridge-04", -23.5f, 50.5f, 45f);
                    P("small-e-05", -20f, 50f, 0f);
                    P("small-w-01", -23.5f, 47.8f, 0f);
                    P("tall-e-01", -26.5f, 52.5f, 45f);
                    P("tall-w-03", -23f, 52.5f, 45f);
                    P("tall-w-04", -19.8f, 52f, 45f);
                    break;
                case 5: // East Ferris landmark plus a separate refreshment cluster.
                    P("ferris-east-01", 49f, 10f, 0f);
                    P("bridge-06", 47f, -20f, 45f);
                    P("small-e-01", 45.7f, -22f, 0f);
                    P("small-e-03", 47.2f, -22f, 0f);
                    P("small-e-04", 48.7f, -22f, 0f);
                    P("small-n-03", 46f, -18f, 0f);
                    P("small-w-04", 48f, -18f, 0f);
                    P("tall-e-04", 50f, -19.5f, 45f);
                    break;
                default:
                    throw new InvalidOperationException("No fixed annex table for group " + group + ".");
            }
            return result;
        }

        private static Dictionary<string, AnnexPlacement> BuildParkAnnexPlacements(
            IReadOnlyCollection<RuntimeCollectibleBody> bodies)
        {
            var result = new Dictionary<string, AnnexPlacement>(StringComparer.Ordinal);
            var yughues = bodies.Where(body =>
                    SourceFileName(body).StartsWith("HP3_", StringComparison.Ordinal))
                .OrderBy(body => SourceFileName(body), StringComparer.Ordinal).ToArray();
            Require(yughues.Length == 67, "West woodland annex must preserve all 67 Yughues bodies.");
            RuntimeCollectibleBody[] Category(string token) => yughues
                .Where(body => SourceFileName(body).Contains(token, StringComparison.OrdinalIgnoreCase))
                .OrderBy(body => SourceFileName(body), StringComparer.Ordinal).ToArray();
            var bigPines = Category("pineBig");
            var pines = Category("pine").Except(bigPines).ToArray();
            var bushes = Category("bush");
            var weeds = Category("weed");
            var grass = Category("grass");
            var flowers = Category("flower");
            var clovers = Category("clovers");
            Require(bigPines.Length == 4 && pines.Length == 4 && bushes.Length == 14 && weeds.Length == 36 &&
                    grass.Length == 4 && flowers.Length == 4 && clovers.Length == 1,
                "West woodland category inventory changed.");

            PlaceWoodlandRoom(result, -26f,
                bigPines.Take(2).Concat(pines.Take(2)), bushes.Take(5), weeds.Take(12),
                grass.Take(1).Concat(flowers.Take(1)));
            PlaceWoodlandRoom(result, 0f,
                bigPines.Skip(2).Take(1).Concat(pines.Skip(2).Take(1)), bushes.Skip(5).Take(4),
                weeds.Skip(12).Take(12), grass.Skip(1).Take(2).Concat(clovers).Concat(flowers.Skip(1).Take(2)));
            PlaceWoodlandRoom(result, 26f,
                bigPines.Skip(3).Concat(pines.Skip(3)), bushes.Skip(9), weeds.Skip(24),
                grass.Skip(3).Concat(flowers.Skip(3)));

            void P(string id, float x, float z, float yaw = 0f) => result.Add(id, new AnnexPlacement(x, z, yaw));
            P("bridge-07", -48.5f, 9f, 0f);
            P("palm-small-west-01", -51f, 11f, 0f);
            P("bush-west-02", -47f, 8f, 0f);
            P("bush-west-03", -45f, 8f, 0f);
            P("flower-west-02", -44f, -7.5f, 0f);
            P("flower-west-03", -44f, 7f, 0f);
            P("small-e-02", -47f, -8f, 0f);
            P("small-w-02", -45.5f, -8f, 0f);
            P("small-w-03", -47f, -10f, 0f);
            P("small-w-05", -45.5f, -10f, 0f);
            P("tall-e-02", -49f, -9.5f, 45f);
            P("tall-e-03", -51f, -9.5f, 45f);
            Require(result.Count == bodies.Count && bodies.All(body => result.ContainsKey(body.StableInstanceId)),
                "West woodland authored room table does not cover every preserved body.");
            return result;
        }

        private static void PlaceWoodlandRoom(
            IDictionary<string, AnnexPlacement> result,
            float centerZ,
            IEnumerable<RuntimeCollectibleBody> trees,
            IEnumerable<RuntimeCollectibleBody> bushes,
            IEnumerable<RuntimeCollectibleBody> weeds,
            IEnumerable<RuntimeCollectibleBody> accents)
        {
            var treeRows = trees.ToArray();
            for (var index = 0; index < treeRows.Length; index++)
                result.Add(treeRows[index].StableInstanceId,
                    new AnnexPlacement(-51f, centerZ + (index - (treeRows.Length - 1) * 0.5f) * 4f,
                        index % 2 == 0 ? 15f : 345f));

            var bushRows = bushes.ToArray();
            for (var index = 0; index < bushRows.Length; index++)
                result.Add(bushRows[index].StableInstanceId,
                    new AnnexPlacement(index % 2 == 0 ? -48.5f : -46.7f,
                        centerZ - 5f + index * (10f / Mathf.Max(1, bushRows.Length - 1)), index % 2 * 20f));

            var weedRows = weeds.ToArray();
            Require(weedRows.Length == 12, "Each woodland room must retain twelve low-vegetation cues.");
            for (var index = 0; index < weedRows.Length; index++)
                result.Add(weedRows[index].StableInstanceId,
                    new AnnexPlacement(index % 2 == 0 ? -45.5f : -44f,
                        centerZ - 5f + index / 2 * 2f, index % 3 * 15f));

            var accentRows = accents.ToArray();
            for (var index = 0; index < accentRows.Length; index++)
                result.Add(accentRows[index].StableInstanceId,
                    new AnnexPlacement(-46.2f + index % 2 * 1.6f,
                        centerZ - 7f + index / 2 * 14f, index % 2 * 25f));
        }

        internal static List<CorePlacement> BuildCorePlacements()
        {
            var result = new List<CorePlacement>();
            // Quaternius' composite preview presents every source at its authored showcase facing.
            // The FBX import basis maps that facing to an absolute Unity Y rotation of 285 degrees.
            void P(string file, float x, float y, float yaw, int group)
            {
                var resolvedYaw = file.StartsWith("Wall", StringComparison.Ordinal) ||
                                  file.StartsWith("WonderWalls", StringComparison.Ordinal)
                    ? yaw
                    : 285f;
                result.Add(new CorePlacement(file, x, y, resolvedYaw, group));
            }

            P("Resource_PineTree_Group.fbx", 105, 105, 0, 2);
            P("Resource_PineTree.fbx", 335, 62, 15, 2);
            P("Temple_FirstAge_Level1.fbx", 382, 145, 0, 5);
            P("Temple_FirstAge_Level2.fbx", 549, 194, 0, 5);
            P("Temple_FirstAge_Level3.fbx", 688, 261, 0, 5);
            P("TownCenter_FirstAge_Level1.fbx", 648, 461, 0, 1);
            P("TownCenter_FirstAge_Level2.fbx", 758, 510, 0, 1);
            P("TownCenter_FirstAge_Level3.fbx", 881, 551, 0, 1);
            P("TownCenter_SecondAge_Level1.fbx", 742, 389, 0, 1);
            P("TownCenter_SecondAge_Level2.fbx", 854, 427, 0, 1);
            P("TownCenter_SecondAge_Level3.fbx", 969, 463, 0, 1);

            // The showcase's top agricultural row is the white/red Second Age
            // farmhouse family.  The earlier bake had placed the visually similar
            // furrow-only First Age family here, which doubled over the temples.
            P("Farm_SecondAge_Level1.fbx", 538, 55, 270, 2);
            P("Farm_SecondAge_Level1_Wheat.fbx", 710, 45, 270, 2);
            P("Farm_SecondAge_Level2.fbx", 676, 123, 270, 2);
            P("Farm_SecondAge_Level2_Wheat.fbx", 835, 70, 270, 2);
            P("Farm_SecondAge_Level3.fbx", 795, 170, 270, 2);
            P("Farm_SecondAge_Level3_Wheat.fbx", 930, 105, 270, 2);

            P("WonderWalls_SecondAge.fbx", 974, 190, 270, 4);
            P("WallTowers_DoorClosed_SecondAge.fbx", 926, 264, 270, 4);
            P("WallTowers_Door_SecondAge.fbx", 862, 293, 270, 4);
            P("WallTowers_SecondAge.fbx", 884, 289, 270, 4);
            P("Wall_SecondAge.fbx", 828, 326, 90, 4);
            P("WonderWalls_FirstAge.fbx", 1102, 242, 270, 4);
            P("WallTowers_DoorClosed_FirstAge.fbx", 1164, 307, 0, 4);
            P("WallTowers_Door_FirstAge.fbx", 983, 336, 270, 4);
            P("WallTowers_FirstAge.fbx", 1060, 293, 270, 4);
            P("Wall_FirstAge.fbx", 1063, 380, 270, 4);

            P("Mountain_Single.fbx", 1132, 92, 15, 5);
            P("MountainLarge_Single.fbx", 1270, 92, 345, 5);
            P("Mountain_Group_1.fbx", 1478, 185, 270, 5);
            P("Mountain_Group_2.fbx", 1786, 303, 270, 5);
            P("Rock.fbx", 1030, 85, 30, 5);
            P("Rock_Group.fbx", 1590, 290, 345, 5);

            P("Wonder_FirstAge_Level1.fbx", 1300, 343, 0, 5);
            P("Wonder_FirstAge_Level2.fbx", 1478, 395, 0, 5);
            P("Wonder_FirstAge_Level3.fbx", 1614, 452, 0, 5);
            P("Wonder_SecondAge_Level1.fbx", 1228, 416, 0, 5);
            P("Wonder_SecondAge_Level2.fbx", 1356, 465, 0, 5);
            P("Wonder_SecondAge_Level3.fbx", 1519, 534, 0, 5);
            P("Resource_Tree_Group.fbx", 1815, 440, 15, 2);
            P("Resource_Tree1.fbx", 1850, 505, 0, 2);
            P("Resource_Tree2.fbx", 1720, 530, 345, 2);

            P("Resource_PineTree_Group_Cut.fbx", 488, 555, 15, 2);
            P("Logs.fbx", 553, 505, 0, 2);
            P("Resource_Tree_Group_Cut.fbx", 405, 630, 345, 2);
            P("Resource_Gold_1.fbx", 805, 550, 15, 5);
            P("Resource_Gold_2.fbx", 935, 600, 345, 5);
            P("Resource_Gold_3.fbx", 1010, 575, 15, 5);
            P("WatchTower_FirstAge_Level1.fbx", 1148, 621, 0, 4);
            P("WatchTower_FirstAge_Level2.fbx", 1192, 648, 0, 4);
            P("WatchTower_FirstAge_Level3.fbx", 1255, 659, 0, 4);
            P("WatchTower_SecondAge_Level1.fbx", 975, 610, 0, 4);
            P("WatchTower_SecondAge_Level2.fbx", 1040, 625, 0, 4);
            P("WatchTower_SecondAge_Level3.fbx", 1105, 640, 0, 4);

            P("Archery_FirstAge_Level1.fbx", 270, 769, 270, 4);
            P("Archery_FirstAge_Level2.fbx", 367, 833, 270, 4);
            P("Archery_FirstAge_Level3.fbx", 500, 879, 270, 4);
            P("Archery_SecondAge_Level1.fbx", 316, 711, 270, 4);
            P("Archery_SecondAge_Level2.fbx", 434, 760, 270, 4);
            P("Archery_SecondAge_Level3.fbx", 572, 813, 270, 4);
            P("Barracks_FirstAge_Level1.fbx", 1229, 759, 90, 4);
            P("Barracks_FirstAge_Level2.fbx", 1351, 749, 90, 4);
            P("Barracks_FirstAge_Level3.fbx", 1469, 796, 90, 4);
            P("Barracks_SecondAge_Level1.fbx", 1131, 887, 90, 4);
            P("Barracks_SecondAge_Level2.fbx", 1248, 910, 90, 4);
            P("Barracks_SecondAge_Level3.fbx", 1335, 966, 90, 4);

            P("Farm_FirstAge_Level1.fbx", 1090, 500, 0, 3);
            P("Farm_FirstAge_Level1_Wheat.fbx", 1260, 505, 0, 3);
            P("Farm_Dirt_Level1.fbx", 1365, 540, 0, 3);
            P("Farm_FirstAge_Level2.fbx", 1140, 555, 0, 3);
            P("Farm_FirstAge_Level2_Wheat.fbx", 1330, 575, 0, 3);
            P("Farm_Dirt_Level2.fbx", 1490, 665, 0, 3);
            P("Farm_FirstAge_Level3.fbx", 1240, 600, 0, 3);
            P("Farm_FirstAge_Level3_Wheat.fbx", 1420, 620, 0, 3);
            P("Farm_Dirt_Level3.fbx", 1600, 655, 0, 3);
            P("Mine.fbx", 1650, 560, 0, 2);
            P("Windmill_FirstAge.fbx", 1815, 670, 0, 2);
            P("Windmill_SecondAge.fbx", 1880, 735, 0, 2);
            P("Resource_Rock_1.fbx", 1600, 600, 15, 5);
            P("Resource_Rock_2.fbx", 1660, 645, 345, 5);
            P("Resource_Rock_3.fbx", 1715, 690, 15, 5);

            P("TowerHouse_FirstAge.fbx", 1775, 610, 0, 3);
            P("TowerHouse_SecondAge.fbx", 1770, 790, 0, 3);
            P("Houses_FirstAge_1_Level1.fbx", 659, 558, 90, 3);
            P("Houses_FirstAge_1_Level2.fbx", 776, 585, 90, 3);
            P("Houses_FirstAge_1_Level3.fbx", 852, 634, 90, 3);
            P("Houses_FirstAge_2_Level1.fbx", 576, 656, 270, 3);
            P("Houses_FirstAge_2_Level2.fbx", 653, 694, 270, 3);
            P("Houses_FirstAge_2_Level3.fbx", 750, 710, 270, 3);
            P("Houses_FirstAge_3_Level1.fbx", 527, 696, 0, 3);
            P("Houses_FirstAge_3_Level2.fbx", 590, 750, 270, 3);
            P("Houses_FirstAge_3_Level3.fbx", 706, 769, 270, 3);

            P("Houses_SecondAge_1_Level1.fbx", 980, 653, 90, 3);
            P("Houses_SecondAge_1_Level2.fbx", 1040, 693, 90, 3);
            P("Houses_SecondAge_1_Level3.fbx", 1135, 736, 90, 3);
            P("Houses_SecondAge_2_Level1.fbx", 1201, 807, 0, 3);
            P("Houses_SecondAge_2_Level2.fbx", 1325, 833, 90, 3);
            P("Houses_SecondAge_2_Level3.fbx", 1412, 897, 90, 3);
            P("Houses_SecondAge_3_Level1.fbx", 885, 730, 270, 3);
            P("Houses_SecondAge_3_Level2.fbx", 963, 764, 270, 3);
            P("Houses_SecondAge_3_Level3.fbx", 1077, 779, 90, 3);

            P("Storage_FirstAge_Level1.fbx", 1565, 895, 270, 1);
            P("Storage_FirstAge_Level2.fbx", 1665, 935, 270, 1);
            P("Storage_FirstAge_Leve3.fbx", 1800, 970, 270, 1);
            P("Storage_SecondAge_Level1.fbx", 1630, 820, 270, 1);
            P("Storage_SecondAge_Level2.fbx", 1730, 885, 270, 1);
            P("Storage_SecondAge_Level3.fbx", 1860, 900, 270, 1);

            P("Market_FirstAge_Level1.fbx", 768, 822, 270, 1);
            P("Market_FirstAge_Level2.fbx", 859, 859, 270, 1);
            P("Market_FirstAge_Level3.fbx", 999, 917, 270, 1);
            P("Market_SecondAge_Level1.fbx", 637, 901, 0, 1);
            P("Market_SecondAge_Level2.fbx", 740, 937, 0, 1);
            P("Market_SecondAge_Level3.fbx", 912, 1018, 90, 1);
            P("Barrel.fbx", 1740, 720, 15, 1);
            P("Crate.fbx", 1780, 735, 345, 1);
            P("Crate_Stack1.fbx", 1825, 748, 15, 1);
            P("Crate_Stack2.fbx", 1780, 680, 345, 1);
            P("Crate_Big_Stack2.fbx", 1850, 650, 15, 1);

            P("Port_FirstAge_Level1.fbx", 180, 885, 315, 1);
            P("Port_FirstAge_Level2.fbx", 268, 908, 315, 1);
            P("Port_FirstAge_Level3.fbx", 470, 998, 315, 1);
            P("Port_SecondAge_Level1.fbx", 180, 960, 315, 1);
            P("Port_SecondAge_Level2.fbx", 227, 999, 315, 1);
            P("Port_SecondAge_Level3.fbx", 430, 1095, 315, 1);
            P("Dock_FirstAge.fbx", 1735, 760, 105, 1);

            P("Temple_SecondAge_Level1.fbx", 154, 227, 0, 5);
            P("Temple_SecondAge_Level2.fbx", 326, 294, 0, 5);
            P("Temple_SecondAge_Level3.fbx", 477, 357, 0, 5);
            return result;
        }

        private static void ApplyReferenceScale(RuntimeCollectibleBody body, string fileName)
        {
            var model = body.transform.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => item.name == "Model");
            Require(model != null, "Reference body has no baked Model transform: " + body.StableInstanceId);
            var sourceModel = PrefabUtility.GetCorrespondingObjectFromSource(model) as Transform;
            Require(sourceModel != null, "Reference Model is not backed by a saved prefab: " + body.StableInstanceId);
            Require(Mathf.Abs(sourceModel.localScale.x) > 0.0001f,
                "Reference source model has an invalid scale: " + body.StableInstanceId);
            var multiplier = ReferenceScaleMultiplier(fileName) * ReferenceScaleCorrection(fileName);
            model.localPosition = sourceModel.localPosition;
            model.localRotation = sourceModel.localRotation;
            model.localScale = sourceModel.localScale * multiplier;

            foreach (var collider in body.GetComponentsInChildren<BoxCollider>(true))
            {
                if (collider.isTrigger) continue;
                var source = PrefabUtility.GetCorrespondingObjectFromSource(collider) as BoxCollider;
                Require(source != null, "Reference collider is not backed by a saved prefab: " + body.StableInstanceId);
                collider.center = source.center * multiplier;
                collider.size = source.size * multiplier;
            }

            foreach (var socket in body.transform.GetComponentsInChildren<Transform>(true)
                         .Where(item => item.name == "AttachmentSocket" || item.name == "VFXSocket"))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(socket) as Transform;
                if (source != null) socket.localPosition = source.localPosition * multiplier;
            }

            Physics.SyncTransforms();
            var visualBounds = RendererBounds(body.gameObject);
            model.position += Vector3.up * (SupportTop - visualBounds.min.y);
            Physics.SyncTransforms();
        }

        internal static float ReferenceScaleMultiplier(string fileName)
        {
            if (fileName.StartsWith("WatchTower_FirstAge_", StringComparison.Ordinal))
                return ScaleFromLevel(fileName, 0.2355f, 0.238f, 0.1953f);
            if (fileName.StartsWith("WatchTower_SecondAge_", StringComparison.Ordinal))
                return ScaleFromLevel(fileName, 0.3927f, 0.3465f, 0.396f);
            if (fileName == "Barracks_FirstAge_Level1.fbx") return 1.2152f;
            if (fileName == "Barracks_FirstAge_Level2.fbx") return 1.1662f;
            if (fileName == "Barracks_FirstAge_Level3.fbx") return 1.008f;
            if (fileName == "Barracks_SecondAge_Level1.fbx") return 1.3164f;
            if (fileName == "Barracks_SecondAge_Level2.fbx") return 1.544f;
            if (fileName == "Barracks_SecondAge_Level3.fbx") return 1.428f;
            if (fileName == "Archery_FirstAge_Level1.fbx") return 1.2996f;
            if (fileName == "Archery_FirstAge_Level2.fbx") return 1.2825f;
            if (fileName == "Archery_FirstAge_Level3.fbx") return 1.56f;
            if (fileName == "Archery_SecondAge_Level1.fbx") return 1.9215f;
            if (fileName == "Archery_SecondAge_Level2.fbx") return 2.277f;
            if (fileName == "Archery_SecondAge_Level3.fbx") return 1.74f;
            if (fileName == "Farm_Dirt_Level1.fbx" || fileName == "Farm_Dirt_Level2.fbx") return 0.5984f;
            if (fileName == "Farm_Dirt_Level3.fbx") return 0.572f;
            if (fileName == "Farm_FirstAge_Level2_Wheat.fbx") return 0.6336f;
            if (fileName == "Farm_FirstAge_Level3.fbx") return 0.78f;
            if (fileName == "Farm_FirstAge_Level3_Wheat.fbx") return 0.616f;
            if (fileName.StartsWith("Farm_FirstAge_", StringComparison.Ordinal) &&
                fileName.Contains("_Wheat", StringComparison.Ordinal)) return 0.88f;
            if (fileName.StartsWith("Farm_FirstAge_", StringComparison.Ordinal)) return 1.00f;
            if (fileName == "Farm_SecondAge_Level1_Wheat.fbx") return 0.9135f;
            if (fileName == "Farm_SecondAge_Level2_Wheat.fbx") return 0.7347f;
            if (fileName == "Farm_SecondAge_Level3_Wheat.fbx") return 0.87f;
            if (fileName == "Farm_SecondAge_Level1.fbx") return 1.47f;
            if (fileName == "Farm_SecondAge_Level2.fbx") return 1.20f;
            if (fileName.StartsWith("Farm_SecondAge_", StringComparison.Ordinal)) return 0.98f;
            if (fileName == "Mountain_Group_1.fbx") return 2.05f;
            if (fileName == "Mountain_Group_2.fbx") return 1.406f;
            if (fileName == "Mountain_Single.fbx") return 0.7235f;
            if (fileName == "MountainLarge_Single.fbx") return 0.88f;
            if (fileName == "Resource_PineTree_Group.fbx") return 2.10f;
            if (fileName == "Resource_PineTree.fbx") return 0.72f;
            if (fileName == "Resource_PineTree_Group_Cut.fbx") return 1.70f;
            if (fileName == "Resource_Tree_Group.fbx") return 1.64f;
            if (fileName == "Resource_Tree_Group_Cut.fbx") return 0.72f;
            if (fileName.StartsWith("Resource_Gold_", StringComparison.Ordinal)) return 0.65f;
            if (fileName == "Port_FirstAge_Level1.fbx") return 1.50f;
            if (fileName == "Port_FirstAge_Level2.fbx") return 1.40f;
            if (fileName == "Port_FirstAge_Level3.fbx") return 1.30f;
            if (fileName == "Port_SecondAge_Level1.fbx") return 1.60f;
            if (fileName == "Port_SecondAge_Level2.fbx") return 1.65f;
            if (fileName == "Port_SecondAge_Level3.fbx") return 1.50f;
            if (fileName == "Dock_FirstAge.fbx") return 1.035f;
            if (fileName.StartsWith("TownCenter_FirstAge_", StringComparison.Ordinal))
                return ScaleFromLevel(fileName, 0.88f, 0.78f, 0.70f);
            if (fileName == "TownCenter_SecondAge_Level1.fbx") return 1.0942f;
            if (fileName.StartsWith("Temple_FirstAge_", StringComparison.Ordinal))
                return ScaleFromLevel(fileName, 1.40f, 1.14f, 0.93f);
            if (fileName.StartsWith("Temple_SecondAge_", StringComparison.Ordinal))
                return ScaleFromLevel(fileName, 1.35f, 1.235f, 1.045f);
            if (fileName == "Houses_FirstAge_1_Level1.fbx") return 0.5625f;
            if (fileName == "Houses_FirstAge_1_Level2.fbx") return 0.525f;
            if (fileName == "Houses_FirstAge_1_Level3.fbx") return 0.60f;
            if (fileName == "Houses_FirstAge_2_Level1.fbx") return 1.70f;
            if (fileName == "Houses_FirstAge_2_Level2.fbx") return 1.3125f;
            if (fileName == "Houses_FirstAge_2_Level3.fbx") return 0.84f;
            if (fileName == "Houses_FirstAge_3_Level1.fbx") return 0.72f;
            if (fileName == "Houses_FirstAge_3_Level2.fbx") return 0.8625f;
            if (fileName == "Houses_FirstAge_3_Level3.fbx") return 0.798f;
            if (fileName == "Houses_SecondAge_2_Level1.fbx") return 0.77f;
            if (fileName == "Houses_SecondAge_2_Level2.fbx") return 0.84f;
            if (fileName == "Houses_SecondAge_2_Level3.fbx") return 0.8736f;
            if (fileName == "Houses_SecondAge_1_Level1.fbx") return 0.70f;
            if (fileName == "Houses_SecondAge_1_Level2.fbx") return 0.595f;
            if (fileName == "Houses_SecondAge_1_Level3.fbx") return 0.4875f;
            if (fileName == "Houses_SecondAge_3_Level1.fbx") return 0.63f;
            if (fileName == "Houses_SecondAge_3_Level2.fbx") return 0.9634f;
            if (fileName == "Houses_SecondAge_3_Level3.fbx") return 0.77f;
            if (fileName.StartsWith("Houses_SecondAge_", StringComparison.Ordinal)) return 1.00f;
            if (fileName == "TowerHouse_FirstAge.fbx") return 0.688f;
            if (fileName == "TowerHouse_SecondAge.fbx") return 0.86f;
            if (fileName == "Market_FirstAge_Level1.fbx") return 0.77f;
            if (fileName == "Market_FirstAge_Level2.fbx") return 1.045f;
            if (fileName == "Market_FirstAge_Level3.fbx") return 0.84f;
            if (fileName == "Market_SecondAge_Level1.fbx") return 0.875f;
            if (fileName == "Market_SecondAge_Level2.fbx") return 0.77f;
            if (fileName == "Market_SecondAge_Level3.fbx") return 0.7784f;
            if (fileName == "WonderWalls_FirstAge.fbx") return 0.85f;
            if (fileName == "WonderWalls_SecondAge.fbx") return 0.8505f;
            if (fileName == "WallTowers_Door_SecondAge.fbx") return 0.6375f;
            if (fileName == "WallTowers_DoorClosed_SecondAge.fbx") return 0.792f;
            if (fileName == "WallTowers_SecondAge.fbx") return 0.704f;
            if (fileName == "WallTowers_Door_FirstAge.fbx" ||
                fileName == "Wall_FirstAge.fbx") return 0.80f;
            if (fileName == "WallTowers_FirstAge.fbx") return 0.90f;
            if (fileName == "Wall_SecondAge.fbx") return 0.85f;
            if (fileName == "Wonder_FirstAge_Level1.fbx" ||
                fileName == "Wonder_SecondAge_Level2.fbx") return 0.85f;
            if (fileName == "Storage_FirstAge_Level1.fbx") return 2.62f;
            if (fileName == "Storage_FirstAge_Level2.fbx") return 2.00f;
            if (fileName == "Storage_FirstAge_Leve3.fbx") return 1.91f;
            if (fileName == "Storage_SecondAge_Level1.fbx") return 2.72f;
            if (fileName == "Storage_SecondAge_Level2.fbx") return 1.96f;
            if (fileName == "Storage_SecondAge_Level3.fbx") return 1.80f;
            return 1f;
        }

        private static Vector2 ReferencePixelCorrection(string fileName) => fileName switch
        {
            "Archery_FirstAge_Level1.fbx" => new Vector2(-44f, -4f),
            "Archery_FirstAge_Level2.fbx" => new Vector2(-12f, -18f),
            "Archery_FirstAge_Level3.fbx" => new Vector2(-12f, 2f),
            "Archery_SecondAge_Level1.fbx" => new Vector2(-4f, -4f),
            "Archery_SecondAge_Level2.fbx" => new Vector2(-9f, 2f),
            "Archery_SecondAge_Level3.fbx" => new Vector2(-5f, 2f),
            "Barracks_FirstAge_Level2.fbx" => new Vector2(37f, 14f),
            "Barracks_FirstAge_Level3.fbx" => new Vector2(28f, 4f),
            "Barracks_SecondAge_Level1.fbx" => new Vector2(5f, -2f),
            "Barracks_SecondAge_Level2.fbx" => new Vector2(-3f, 5f),
            "Barracks_SecondAge_Level3.fbx" => new Vector2(30f, 3f),
            "Farm_SecondAge_Level1.fbx" => new Vector2(16f, -19f),
            "Farm_SecondAge_Level3.fbx" => new Vector2(-5f, -19f),
            "Houses_FirstAge_1_Level1.fbx" => new Vector2(4f, 4f),
            "Houses_FirstAge_1_Level2.fbx" => new Vector2(-22f, 8f),
            "Houses_FirstAge_1_Level3.fbx" => new Vector2(4f, 1f),
            "Houses_FirstAge_2_Level1.fbx" => new Vector2(21f, -35f),
            "Houses_FirstAge_2_Level3.fbx" => new Vector2(25f, -19f),
            "Houses_FirstAge_3_Level1.fbx" => new Vector2(-5f, -31f),
            "Houses_FirstAge_3_Level3.fbx" => new Vector2(4f, -30f),
            "Houses_SecondAge_1_Level1.fbx" => new Vector2(3f, 6f),
            "Houses_SecondAge_1_Level2.fbx" => new Vector2(32f, -1f),
            "Houses_SecondAge_1_Level3.fbx" => new Vector2(34f, -10f),
            "Houses_SecondAge_2_Level2.fbx" => new Vector2(-19f, -14f),
            "Houses_SecondAge_2_Level3.fbx" => new Vector2(-18f, -30f),
            "Houses_SecondAge_3_Level1.fbx" => new Vector2(10f, 1f),
            "Houses_SecondAge_3_Level2.fbx" => new Vector2(4f, 5f),
            "Houses_SecondAge_3_Level3.fbx" => new Vector2(-13f, 28f),
            "Market_FirstAge_Level1.fbx" => new Vector2(2f, -14f),
            "Market_FirstAge_Level3.fbx" => new Vector2(8f, 4f),
            "Market_SecondAge_Level1.fbx" => new Vector2(0f, 8f),
            "Market_SecondAge_Level2.fbx" => new Vector2(-2f, -16f),
            "Market_SecondAge_Level3.fbx" => new Vector2(-8f, 6f),
            "MountainLarge_Single.fbx" => new Vector2(25f, 8f),
            "Mountain_Group_1.fbx" => new Vector2(10f, 0f),
            "Mountain_Group_2.fbx" => new Vector2(0f, 14f),
            "Mountain_Single.fbx" => new Vector2(11f, 1f),
            "Mine.fbx" => new Vector2(-40f, 60f),
            "Port_FirstAge_Level1.fbx" => new Vector2(4f, -12f),
            "Port_FirstAge_Level2.fbx" => new Vector2(38f, 18f),
            "Port_FirstAge_Level3.fbx" => new Vector2(-5f, -12f),
            "Port_SecondAge_Level1.fbx" => new Vector2(-70f, -15f),
            "Port_SecondAge_Level2.fbx" => new Vector2(0f, -5f),
            "Port_SecondAge_Level3.fbx" => new Vector2(-36f, -28f),
            "Barrel.fbx" => new Vector2(68f, 71f),
            "Crate.fbx" => new Vector2(15f, 53f),
            "Crate_Big_Stack2.fbx" => new Vector2(10f, 156f),
            "Crate_Stack1.fbx" => new Vector2(55f, 68f),
            "Crate_Stack2.fbx" => new Vector2(58f, 115f),
            "Storage_FirstAge_Leve3.fbx" => new Vector2(-34f, -8f),
            "Resource_Gold_1.fbx" => new Vector2(7f, 14f),
            "Resource_Gold_2.fbx" => new Vector2(-2f, 4f),
            "Resource_Gold_3.fbx" => new Vector2(-5f, 23f),
            "Resource_PineTree_Group.fbx" => new Vector2(0f, 10f),
            "Resource_Rock_1.fbx" => new Vector2(8f, 94f),
            "Resource_Rock_2.fbx" => new Vector2(-75f, 92f),
            "Resource_Rock_3.fbx" => new Vector2(-83f, 54f),
            "Resource_Tree1.fbx" => new Vector2(-45f, -4f),
            "Resource_Tree2.fbx" => new Vector2(160f, 7f),
            "Resource_Tree_Group.fbx" => new Vector2(-35f, -26f),
            "Storage_FirstAge_Level1.fbx" => new Vector2(-10f, -4f),
            "Storage_FirstAge_Level2.fbx" => new Vector2(5f, 3f),
            "Storage_SecondAge_Level1.fbx" => new Vector2(26f, 19f),
            "Storage_SecondAge_Level2.fbx" => new Vector2(25f, -15f),
            "Storage_SecondAge_Level3.fbx" => new Vector2(-4f, 10f),
            "Temple_FirstAge_Level1.fbx" => new Vector2(5f, -4f),
            "Temple_FirstAge_Level2.fbx" => new Vector2(-6f, 12f),
            "Temple_FirstAge_Level3.fbx" => new Vector2(15f, 6f),
            "Temple_SecondAge_Level1.fbx" => new Vector2(4f, 10f),
            "Temple_SecondAge_Level2.fbx" => new Vector2(-2f, 6f),
            "Temple_SecondAge_Level3.fbx" => new Vector2(1f, 0f),
            "TowerHouse_FirstAge.fbx" => new Vector2(-55f, 46f),
            "TowerHouse_SecondAge.fbx" => new Vector2(52f, -95f),
            "TownCenter_FirstAge_Level1.fbx" => new Vector2(0f, -6f),
            "TownCenter_FirstAge_Level2.fbx" => new Vector2(4f, -2f),
            "TownCenter_FirstAge_Level3.fbx" => new Vector2(-2f, -16f),
            "TownCenter_SecondAge_Level1.fbx" => new Vector2(2f, -5f),
            "TownCenter_SecondAge_Level2.fbx" => new Vector2(4f, 2f),
            "TownCenter_SecondAge_Level3.fbx" => new Vector2(8f, 10f),
            "WallTowers_DoorClosed_FirstAge.fbx" => new Vector2(2f, 2f),
            "WallTowers_DoorClosed_SecondAge.fbx" => new Vector2(-12f, -24f),
            "WallTowers_Door_FirstAge.fbx" => new Vector2(-10f, 2f),
            "WallTowers_Door_SecondAge.fbx" => new Vector2(-8f, -3f),
            "WallTowers_FirstAge.fbx" => new Vector2(-16f, -4f),
            "Wall_FirstAge.fbx" => new Vector2(22f, 2f),
            "Wall_SecondAge.fbx" => new Vector2(-12f, 2f),
            "WatchTower_FirstAge_Level1.fbx" => new Vector2(9f, 9f),
            "WatchTower_FirstAge_Level2.fbx" => new Vector2(24f, 6f),
            "WatchTower_FirstAge_Level3.fbx" => new Vector2(25f, 5f),
            "WatchTower_SecondAge_Level1.fbx" => new Vector2(7f, -41f),
            "WatchTower_SecondAge_Level3.fbx" => new Vector2(-9f, -30f),
            "Windmill_FirstAge.fbx" => new Vector2(-43f, -73f),
            "Windmill_SecondAge.fbx" => new Vector2(-3f, -84f),
            "WonderWalls_FirstAge.fbx" => new Vector2(6f, 4f),
            "WonderWalls_SecondAge.fbx" => new Vector2(2f, 3f),
            "Wonder_FirstAge_Level1.fbx" => new Vector2(20f, -4f),
            "Wonder_FirstAge_Level2.fbx" => new Vector2(-6f, -4f),
            "Wonder_FirstAge_Level3.fbx" => new Vector2(0f, -2f),
            "Wonder_SecondAge_Level1.fbx" => new Vector2(10f, -1f),
            "Wonder_SecondAge_Level2.fbx" => new Vector2(0f, -2f),
            "Wonder_SecondAge_Level3.fbx" => new Vector2(20f, 10f),
            _ => Vector2.zero
        };

        private static float ReferenceScaleCorrection(string fileName) => fileName switch
        {
            "Archery_SecondAge_Level3.fbx" => 1.10f,
            "Archery_FirstAge_Level1.fbx" => 1.06f,
            "Archery_SecondAge_Level1.fbx" => 0.94f,
            "Barracks_FirstAge_Level2.fbx" => 1.3608f,
            "Barracks_SecondAge_Level1.fbx" => 1.1025f,
            "Barracks_SecondAge_Level2.fbx" => 1.155f,
            "Barracks_SecondAge_Level3.fbx" => 0.975f,
            "Houses_SecondAge_1_Level1.fbx" => 1.3585f,
            "Houses_SecondAge_1_Level2.fbx" => 1.23823f,
            "Houses_SecondAge_1_Level3.fbx" => 1.1424f,
            "Houses_SecondAge_2_Level2.fbx" => 1.152f,
            "Houses_SecondAge_3_Level1.fbx" => 1.10617f,
            "Houses_SecondAge_3_Level2.fbx" => 1.2075f,
            "Houses_SecondAge_3_Level3.fbx" => 1.26f,
            "Houses_FirstAge_1_Level1.fbx" => 1.55f,
            "Houses_FirstAge_1_Level2.fbx" => 1.70f,
            "Houses_FirstAge_1_Level3.fbx" => 1.1316f,
            "Houses_FirstAge_2_Level1.fbx" => 0.775f,
            "Houses_FirstAge_2_Level3.fbx" => 1.325f,
            "Houses_FirstAge_3_Level1.fbx" => 0.925f,
            "Houses_FirstAge_3_Level3.fbx" => 1.20f,
            "Farm_FirstAge_Level1_Wheat.fbx" => 1.40f,
            "Farm_FirstAge_Level2_Wheat.fbx" => 1.20f,
            "Farm_FirstAge_Level3_Wheat.fbx" => 1.25f,
            "Farm_SecondAge_Level1_Wheat.fbx" => 1.40f,
            "Farm_SecondAge_Level2_Wheat.fbx" => 1.40f,
            "Farm_SecondAge_Level3_Wheat.fbx" => 0.90f,
            "Farm_SecondAge_Level1.fbx" => 0.658f,
            "Barrel.fbx" => 0.50f,
            "Crate.fbx" => 0.43f,
            "Crate_Big_Stack2.fbx" => 0.65f,
            "Crate_Stack1.fbx" => 0.50f,
            "Crate_Stack2.fbx" => 0.45f,
            "Dock_FirstAge.fbx" => 0.57f,
            "Port_FirstAge_Level1.fbx" => 0.79f,
            "Port_FirstAge_Level2.fbx" => 0.90f,
            "Port_FirstAge_Level3.fbx" => 0.90f,
            "Port_SecondAge_Level1.fbx" => 1.21f,
            "Port_SecondAge_Level2.fbx" => 1.01f,
            "Port_SecondAge_Level3.fbx" => 0.61f,
            "Resource_PineTree.fbx" => 0.75f,
            "Resource_PineTree_Group.fbx" => 0.65f,
            "Resource_PineTree_Group_Cut.fbx" => 0.70f,
            "Resource_Gold_1.fbx" => 0.533f,
            "Resource_Gold_2.fbx" => 0.675f,
            "Resource_Gold_3.fbx" => 0.6525f,
            "Resource_Rock_1.fbx" => 2.00f,
            "Resource_Rock_2.fbx" => 1.90f,
            "Resource_Rock_3.fbx" => 1.20f,
            "Resource_Tree1.fbx" => 0.50f,
            "Resource_Tree2.fbx" => 0.50f,
            "Resource_Tree_Group.fbx" => 0.675f,
            "Resource_Tree_Group_Cut.fbx" => 1.55f,
            "Logs.fbx" => 1.90f,
            "MountainLarge_Single.fbx" => 0.65f,
            "Mountain_Single.fbx" => 1.14f,
            "Mine.fbx" => 1.60f,
            "Storage_FirstAge_Leve3.fbx" => 0.87f,
            "Storage_FirstAge_Level1.fbx" => 0.85f,
            "Storage_FirstAge_Level2.fbx" => 0.75f,
            "Storage_SecondAge_Level1.fbx" => 0.85f,
            "Storage_SecondAge_Level2.fbx" => 0.825f,
            "Temple_FirstAge_Level1.fbx" => 0.90f,
            "Temple_FirstAge_Level2.fbx" => 0.90f,
            "Temple_FirstAge_Level3.fbx" => 0.90f,
            "Temple_SecondAge_Level3.fbx" => 0.925f,
            "Temple_SecondAge_Level2.fbx" => 1.04f,
            "TowerHouse_FirstAge.fbx" => 1.45f,
            "TowerHouse_SecondAge.fbx" => 0.92f,
            "TownCenter_SecondAge_Level1.fbx" => 1.20f,
            "TownCenter_SecondAge_Level3.fbx" => 0.85f,
            "WallTowers_Door_SecondAge.fbx" => 1.25f,
            "WallTowers_FirstAge.fbx" => 0.675f,
            "WatchTower_FirstAge_Level1.fbx" => 1.02f,
            "WatchTower_SecondAge_Level1.fbx" => 1.482f,
            "WatchTower_SecondAge_Level3.fbx" => 0.98f,
            "Windmill_FirstAge.fbx" => 0.65f,
            "Windmill_SecondAge.fbx" => 0.67f,
            "WonderWalls_FirstAge.fbx" => 1.075f,
            "WonderWalls_SecondAge.fbx" => 1.075f,
            "Wonder_FirstAge_Level1.fbx" => 0.82f,
            "Wonder_SecondAge_Level1.fbx" => 0.825f,
            "Wonder_SecondAge_Level3.fbx" => 0.85f,
            _ => 1f
        };

        private static float ScaleFromLevel(string fileName, float level1, float level2, float level3)
        {
            if (fileName.Contains("Level1", StringComparison.Ordinal)) return level1;
            if (fileName.Contains("Level2", StringComparison.Ordinal)) return level2;
            return level3;
        }

        internal static Vector3 GroundWorldFromReferencePixel(float pixelX, float pixelY)
        {
            const float pixelsPerMetre = 27f;
            const float det = 0.5735764f;
            var a = (pixelX - 960f) / pixelsPerMetre;
            var b = (540f - pixelY) / pixelsPerMetre;
            var x = (a * 0.2867882f + 0.8660254f * b) / det;
            var zOffset = (0.5f * b - 0.4967318f * a) / det;
            return new Vector3(x, SupportTop, zOffset + 2f);
        }

        private static void ValidateGroundContact(IEnumerable<RuntimeCollectibleBody> bodies)
        {
            foreach (var body in bodies)
            {
                var renderers = body.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled).ToArray();
                var colliders = body.GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var rendererBounds = CombinedBounds(renderers.Select(renderer => renderer.bounds));
                var colliderBounds = CombinedBounds(colliders.Select(collider => collider.bounds));
                Require(Mathf.Abs(rendererBounds.min.y - SupportTop) <= 0.002f,
                    $"Renderer ground contact drifted for {body.StableInstanceId}: {rendererBounds.min.y:F5}.");
                Require(Mathf.Abs(colliderBounds.min.y - SupportTop) <= 0.002f,
                    $"Collider ground contact drifted for {body.StableInstanceId}: {colliderBounds.min.y:F5}.");
                Require(Mathf.Abs(body.transform.eulerAngles.x) <= 0.01f && Mathf.Abs(body.transform.eulerAngles.z) <= 0.01f,
                    "Body root is not upright: " + body.StableInstanceId);
            }
        }

        private static void ConfigurePhysicalCaptureFit(IEnumerable<RuntimeCollectibleBody> bodies)
        {
            const float physicalClearance = 0.08f;
            var maximumCaptureDiameter = GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count);
            foreach (var body in bodies)
            {
                // Clear any earlier bake override first so this pass is idempotent and the
                // definition remains the lower bound for every authored instance.
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, body.Collectible);
                var definitionRequirement = body.RequiredCaptureDiameter;
                var colliders = body.GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var bounds = CombinedBounds(colliders.Select(collider => collider.bounds));
                var physicalFootprintDiameter =
                    Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z) + physicalClearance;
                var authoredRequirement = Mathf.Max(definitionRequirement, physicalFootprintDiameter);
                var captureOverride = authoredRequirement > definitionRequirement + 0.001f
                    ? authoredRequirement
                    : 0f;
                body.Configure(body.StableInstanceId, body.CapturePolicy, body.Body, body.Collectible,
                    captureOverride);
                Require(body.RequiredCaptureDiameter <=
                        maximumCaptureDiameter * RuntimeCollectibleBody.CaptureFitClearanceRatio + 0.0001f,
                    $"Saved body cannot physically fit the maximum production aperture: {body.StableInstanceId} " +
                    $"requires {body.RequiredCaptureDiameter:F3}m; max clear diameter is " +
                    $"{maximumCaptureDiameter * RuntimeCollectibleBody.CaptureFitClearanceRatio:F3}m.");
                EditorUtility.SetDirty(body);
            }
        }

        private static void ValidateBodySpacing(IEnumerable<RuntimeCollectibleBody> productionBodies)
        {
            var bodies = productionBodies.ToArray();
            var overlaps = new List<string>();
            for (var left = 0; left < bodies.Length; left++)
            for (var right = left + 1; right < bodies.Length; right++)
            {
                var leftColliders = bodies[left].GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var rightColliders = bodies[right].GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var leftBounds = CombinedBounds(leftColliders.Select(collider => collider.bounds));
                var rightBounds = CombinedBounds(rightColliders.Select(collider => collider.bounds));
                var footprintX = Mathf.Min(leftBounds.max.x, rightBounds.max.x) -
                                 Mathf.Max(leftBounds.min.x, rightBounds.min.x);
                var footprintZ = Mathf.Min(leftBounds.max.z, rightBounds.max.z) -
                                 Mathf.Max(leftBounds.min.z, rightBounds.min.z);
                var maximumPenetration = 0f;
                var maximumDirection = Vector3.zero;
                foreach (var a in leftColliders)
                foreach (var b in rightColliders)
                {
                    if (!Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                            b, b.transform.position, b.transform.rotation, out var direction, out var distance)) continue;
                    if (distance <= maximumPenetration) continue;
                    maximumPenetration = distance;
                    maximumDirection = direction;
                }
                if (maximumPenetration <= 0.02f) continue;
                overlaps.Add($"{SourceFileName(bodies[left])} [{bodies[left].StableInstanceId}] / " +
                             $"{SourceFileName(bodies[right])} [{bodies[right].StableInstanceId}]: " +
                             $"{maximumPenetration:F2}m dir=({maximumDirection.x:F2},{maximumDirection.z:F2}) " +
                             $"footprint=({footprintX:F2},{footprintZ:F2})");
            }
            Require(overlaps.Count == 0,
                "PB REFERENCE ATLAS SPACING FAIL:\n" + string.Join("\n", overlaps.Take(40)));
        }

        private static Bounds RendererBounds(GameObject root) =>
            CombinedBounds(root.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled)
                .Select(renderer => renderer.bounds));

        private static Bounds CombinedBounds(IEnumerable<Bounds> bounds)
        {
            var items = bounds.ToArray();
            Require(items.Length > 0, "Cannot combine an empty bounds set.");
            var result = items[0];
            for (var index = 1; index < items.Length; index++) result.Encapsulate(items[index]);
            return result;
        }

        private static void SetObjectReferenceList<T>(SerializedObject serialized, string propertyName, IReadOnlyList<T> values)
            where T : UnityEngine.Object
        {
            var property = serialized.FindProperty(propertyName);
            Require(property != null && property.isArray, "Missing serialized object list: " + propertyName);
            property.arraySize = values.Count;
            for (var index = 0; index < values.Count; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true)) transform.gameObject.layer = layer;
        }

        private static string SourceFileName(RuntimeCollectibleBody body)
        {
            var receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true);
            return receipt == null ? string.Empty : Path.GetFileName(receipt.SourceAssetPath);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            Require(!string.IsNullOrWhiteSpace(parent), "Cannot create asset folder without a parent: " + folder);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static string Slug(string value) =>
            new string(value.ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray())
                .Trim('-');

        private static string Normalize(string path) => string.IsNullOrWhiteSpace(path) ? string.Empty : path.Replace('\\', '/');

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct AnnexPlacement
        {
            internal readonly float x;
            internal readonly float z;
            internal readonly float yaw;

            internal AnnexPlacement(float x, float z, float yaw)
            {
                this.x = x;
                this.z = z;
                this.yaw = yaw;
            }
        }

        internal readonly struct CorePlacement
        {
            internal readonly string fileName;
            internal readonly float pixelX;
            internal readonly float pixelY;
            internal readonly float yaw;
            internal readonly int group;

            internal CorePlacement(string fileName, float pixelX, float pixelY, float yaw, int group)
            {
                this.fileName = fileName;
                this.pixelX = pixelX;
                this.pixelY = pixelY;
                this.yaw = yaw;
                this.group = group;
            }
        }
    }
}
