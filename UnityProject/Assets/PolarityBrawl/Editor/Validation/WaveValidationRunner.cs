using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.Validation
{
    public static class WaveValidationRunner
    {
        public const string GalleryScene = "Assets/PolarityBrawl/Scenes/AssetGallery.unity";
        public const string ProductionScene = "Assets/PolarityBrawl/Scenes/CoastalResort_Prototype.unity";
        public const string ReleaseCandidateScene = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string GroundPrefabFolder = "Assets/PolarityBrawl/Prefabs/Environment";
        private const string GroundMeshFolder = "Assets/PolarityBrawl/Art/Project/GroundMeshes/";
        private const string CethielGroundPath = "Assets/PolarityBrawl/Art/ThirdParty/CethielBrickGround/Original/Ground_01.png";
        private const string AlpGroundPath = "Assets/ALP_Assets/Realistic Terrain Textures Lite/Textures/GroundPatchCracked01.tif";
        private const string YughuesTexturePath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_grass00.tga";
        private const string YughuesLicensePath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/License.txt";
        private const string YughuesBushModelPath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models/HP3_bush024.fbx";
        private const string YughuesFlowerModelPath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models/HP3_flower4.fbx";
        private const string YughuesBushTexturePath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_bush02.tga";
        private const string YughuesFlowerTexturePath = "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_flower.tga";
        private const string CethielMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_GroundAB_A_Cethiel_Ground01.mat";
        private const string AlpMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_GroundAB_B_ALP_GroundPatchCracked01.mat";
        private const string YughuesMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_Yughues_GrassCutout.mat";
        private const string FerrisPlazaChunkPath =
            "Assets/PolarityBrawl/Prefabs/World/Chunks/PB_CHUNK_22_FerrisWheelPlaza.prefab";

        private static readonly string[] YughuesModelPaths =
        {
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models/HP3_grass001.fbx",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models/HP3_grass003.fbx",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models/HP3_grass004.fbx"
        };

        private static readonly string[] CompleteYughuesTexturePaths =
        {
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_bush01.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_bush02.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_bush03.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_bush04.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_clovers.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_flower.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_grass00.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_pine.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed00.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed01.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed02.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed03.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed04.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed05.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed06.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed07.tga",
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Textures/HP3_weed08.tga"
        };

        private static readonly string[] YughuesWrapperPaths =
        {
            "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Yughues_Grass001.prefab",
            "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Yughues_Grass003.prefab",
            "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Yughues_Grass004.prefab"
        };

        private static readonly SemanticWrapperContract[] SemanticWrapperContracts =
        {
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Guardian_PalmLarge.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/Beach_Prop_Pack/Models/Large_Palm.fbx",
                Quaternion.Euler(0f, -12f, 4f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.UprightPalm),
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Guardian_PalmSmall.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/Beach_Prop_Pack/Models/Small_Palm.fbx",
                Quaternion.Euler(0f, 18f, -5f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.UprightPalm),
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Beach_Umbrella_Tier04.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/Beach_Prop_Pack/Models/Beach_Umbrella_2.fbx",
                Quaternion.Euler(0f, 18f, 0f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.UprightUmbrella),
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Beach_Towel_Tier03.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/Beach_Prop_Pack/Models/Beach_Towel_1.fbx",
                Quaternion.Euler(0f, 12f, 0f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.FlatTowel),
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Beach_Surfboard_Tier03.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/Beach_Prop_Pack/Models/Surfboard_1.fbx",
                Quaternion.Euler(0f, -28f, 0f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.FlatSurfboard),
            new SemanticWrapperContract(
                "Assets/PolarityBrawl/Prefabs/Landmarks/PB_LM_Carnival_FerrisWheel.prefab",
                "Assets/PolarityBrawl/Art/ThirdParty/PolyPizza/FerrisWheel/Original/Ferris_wheel_Poly_by_Google.fbx",
                Quaternion.Euler(0f, 135f, 0f) * Quaternion.Euler(-90f, 0f, 0f),
                SemanticPose.UprightFerris)
        };

        [MenuItem("Polarity Brawl/Validation/Run Final Validation")]
        public static void RunFinalValidation()
        {
            var lines = new List<string>
            {
                "POLARITY BRAWL Wave 0-1 final validation",
                $"Unity: {Application.unityVersion}",
                $"UTC: {DateTime.UtcNow:O}"
            };
            ValidateBuildSettingsSceneGuids(lines);
            ValidateScene(GalleryScene, false, lines);
            ValidateScene(ProductionScene, true, lines);

            var theme = AssetDatabase.LoadAssetAtPath<VisualThemeAsset>("Assets/PolarityBrawl/Settings/VisualTheme.asset");
            Require(theme != null, "VisualTheme.asset is missing.");
            Require(theme.sharedMaterials.Count <= 18, $"Runtime material budget exceeded: {theme.sharedMaterials.Count}.");
            Require(theme.sharedMaterials.All(material => material != null), "VisualTheme contains a missing material reference.");
            lines.Add($"Shared runtime materials: {theme.sharedMaterials.Count} (budget <= 18)");

            var chunks = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/PolarityBrawl/Prefabs/World/Chunks" });
            Require(chunks.Length == 9, $"Expected 9 chunk prefabs, found {chunks.Length}.");
            lines.Add("Chunk prefabs: 9");

            var wrapperGuids = AssetDatabase.FindAssets("t:Prefab", new[]
            {
                "Assets/PolarityBrawl/Prefabs/Collectibles",
                "Assets/PolarityBrawl/Prefabs/Environment",
                "Assets/PolarityBrawl/Prefabs/Landmarks",
                "Assets/PolarityBrawl/Prefabs/Presentation"
            });
            foreach (var guid in wrapperGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(root != null, $"Wrapper cannot be loaded: {path}");
                Require(root.transform.localScale == Vector3.one, $"Wrapper root scale is not 1,1,1: {path}");
                Require(root.transform.localRotation == Quaternion.identity, $"Wrapper root rotation is not identity: {path}");
                Require(root.transform.Find("Model") != null, $"Wrapper has no Model child: {path}");
            }
            lines.Add($"Production wrappers checked: {wrapperGuids.Length}");
            ValidateSemanticWrapperAssets(lines);
            ValidateGroundUvDensity(lines);
            ValidatePhase3AbAndVegetation(lines);

            var bakeFolder = Path.Combine(Application.dataPath, "PolarityBrawl/Editor/Bake");
            Require(!Directory.Exists(bakeFolder) || Directory.GetFiles(bakeFolder, "*", SearchOption.AllDirectories).Length == 0,
                "Retired Editor/Bake code still exists.");
            lines.Add("Generator retirement: no Editor/Bake files");

            var evidenceDir = GetEvidenceDirectory();
            Directory.CreateDirectory(evidenceDir);
            var hashLines = EnumerateProtectedAssets()
                .Select(path => $"{Sha256(Path.GetFullPath(path))}  {path}")
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            lines.Add("Protected output hashes:");
            lines.AddRange(hashLines);
            File.WriteAllLines(Path.Combine(evidenceDir, "60_final_validation_receipt.txt"), lines, new UTF8Encoding(false));

            Debug.Log("PB FINAL VALIDATION PASS\n" + string.Join("\n", lines));
        }

        [MenuItem("Polarity Brawl/Validation/Repair Build Settings Scene GUIDs")]
        public static void RepairBuildSettingsSceneGuids()
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureBuildSettingsScenes();

            var lines = new List<string>();
            ValidateBuildSettingsSceneGuids(lines);
            Debug.Log("PB BUILD SETTINGS GUID REPAIR PASS\n" + string.Join("\n", lines));
        }

        [MenuItem("Polarity Brawl/Validation/Build WebGL Smoke")]
        public static void BuildWebGlSmoke()
        {
            var switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
            if (!switched) throw new InvalidOperationException("Unable to switch active build target to WebGL.");

            PlayerSettings.productName = "Polarity Brawl Coastal Resort Prototype";
            PlayerSettings.companyName = "Polarity Brawl";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.WebGL, "com.polaritybrawl.coastalprototype");
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.dataCaching = false;

            ConfigureBuildSettingsScenes();
            ValidateBuildSettingsSceneGuids();

            var output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Builds/WebGLSmoke"));
            Directory.CreateDirectory(output);
            var options = new BuildPlayerOptions
            {
                scenes = CityMapSceneCatalog.ReleaseBuildScenePaths,
                locationPathName = output,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = BuildOptions.Development
            };

            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            var message = $"PB WEBGL SMOKE result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings} size={summary.totalSize} duration={summary.totalTime} output={output}";
            Debug.Log(message);
            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0)
                throw new InvalidOperationException(message);
        }

        public static void ValidateBuildSettingsSceneGuids(List<string> evidence = null)
        {
            var expectedPaths = CityMapSceneCatalog.ReleaseBuildScenePaths;
            var configuredScenes = EditorBuildSettings.scenes;
            var serializedScenes = ReadSerializedBuildSettingsScenes();
            Require(configuredScenes.Length == expectedPaths.Length,
                $"Expected exactly {expectedPaths.Length} build-settings scenes, found {configuredScenes.Length}.");
            Require(serializedScenes.Count == expectedPaths.Length,
                $"Expected exactly {expectedPaths.Length} serialized build-settings scenes, found {serializedScenes.Count}.");

            foreach (var expectedPath in expectedPaths)
            {
                var importedScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(expectedPath);
                Require(importedScene != null, $"Build-settings scene is not imported: {expectedPath}");

                var expectedGuid = AssetDatabase.AssetPathToGUID(expectedPath);
                Require(IsValidNonzeroGuid(expectedGuid),
                    $"Imported scene has a missing or zero GUID: {expectedPath}");

                var configured = configuredScenes.SingleOrDefault(scene =>
                    string.Equals(scene.path, expectedPath, StringComparison.Ordinal));
                Require(configured != null, $"Scene is missing from build settings: {expectedPath}");
                Require(configured.enabled, $"Build-settings scene is disabled: {expectedPath}");

                var serialized = serializedScenes.SingleOrDefault(scene =>
                    string.Equals(scene.Path, expectedPath, StringComparison.Ordinal));
                Require(serialized != null, $"Serialized build-settings scene is missing: {expectedPath}");
                Require(IsValidNonzeroGuid(serialized.Guid),
                    $"Serialized build-settings scene has a missing or zero GUID: {expectedPath}");
                Require(string.Equals(serialized.Guid, expectedGuid, StringComparison.OrdinalIgnoreCase),
                    $"Build-settings GUID mismatch for {expectedPath}: serialized={serialized.Guid}, imported={expectedGuid}");

                evidence?.Add($"Build settings PASS: {expectedPath}; guid={expectedGuid}; enabled=true");
            }

            for (var index = 0; index < expectedPaths.Length; index++)
            {
                Require(string.Equals(configuredScenes[index].path, expectedPaths[index], StringComparison.Ordinal),
                    $"Build Settings order mismatch at {index}: expected {expectedPaths[index]}, found {configuredScenes[index].path}.");
                Require(string.Equals(serializedScenes[index].Path, expectedPaths[index], StringComparison.Ordinal),
                    $"Serialized Build Settings order mismatch at {index}: expected {expectedPaths[index]}, found {serializedScenes[index].Path}.");
            }
            Require(configuredScenes[0].path == CityMapSceneCatalog.LoadingScenePath &&
                    serializedScenes[0].Path == CityMapSceneCatalog.LoadingScenePath,
                "The loading entry scene must be first in Build Settings.");

        }

        public static void ValidateScene(string path, bool production, List<string> evidence = null)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, $"Scene failed to load: {path}");
            Require(scene.rootCount > 0, $"Scene is empty: {path}");

            var roots = scene.GetRootGameObjects();
            var allObjects = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).Select(t => t.gameObject).ToArray();
            var missingScripts = allObjects.Sum(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount);
            Require(missingScripts == 0, $"Scene contains {missingScripts} missing scripts: {path}");

            var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            Require(renderers.Length > 0, $"Scene contains no visible renderers: {path}");
            foreach (var renderer in renderers)
            {
                if (renderer.gameObject.CompareTag("EditorOnly")) continue;
                Require(renderer.sharedMaterials.Length > 0 && renderer.sharedMaterials.All(material => material != null),
                    $"Renderer has missing material: {GetHierarchyPath(renderer.transform)}");
                foreach (var material in renderer.sharedMaterials)
                {
                    var materialPath = AssetDatabase.GetAssetPath(material);
                    Require(materialPath.StartsWith("Assets/PolarityBrawl/Materials/", StringComparison.Ordinal),
                        $"Renderer uses non-project material '{materialPath}': {GetHierarchyPath(renderer.transform)}");
                }
            }

            var cameras = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true)).Where(camera => camera.enabled).ToArray();
            Require(cameras.Length == 1, $"Expected one enabled camera in {path}, found {cameras.Length}.");
            Require(cameras[0].orthographic, $"Camera must be orthographic in {path}.");
            Require(cameras[0].backgroundColor.maxColorComponent > 0.4f, $"Camera background is too dark in {path}.");

            var wrapperInstanceCount = ValidateWrapperInstanceRootScales(roots, path, evidence);
            ValidateSavedSemanticInstances(roots, path, evidence);

            var realtimeDirectionalLights = roots
                .SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Where(light => light.enabled && light.type == LightType.Directional && light.lightmapBakeType == LightmapBakeType.Realtime)
                .ToArray();
            Require(realtimeDirectionalLights.Length == 1, $"Expected one realtime directional light in {path}, found {realtimeDirectionalLights.Length}.");

            if (production)
            {
                var bindings = roots.SelectMany(root => root.GetComponentsInChildren<SceneBindings>(true)).SingleOrDefault();
                Require(bindings != null, "Production SceneBindings is missing or duplicated.");
                bindings.ValidateOrThrow();
                Require(bindings.districtRoots.Count == 9, "Production scene does not bind nine districts.");
                Require(allObjects.Any(go => go.name == "PB_LM_Carnival_FerrisWheel"), "Ferris Wheel landmark is missing.");
                Require(allObjects.Count(go => go.GetComponent<CollectibleAuthoring>() != null) >= 12, "Fewer than 12 collectible wrapper instances are present.");
                Require(bindings.presentationObjects != null && bindings.presentationObjects.Count == 2 &&
                        bindings.presentationObjects.All(item => item != null && item.scene == scene),
                    "Production presentation references must remain exactly two saved, scene-owned, manually editable objects.");
                Require(roots.SelectMany(root => root.GetComponentsInChildren<Canvas>(true)).Count() == 0,
                    "Wave 0-1 intentionally has no production HUD; a runtime or unspecced Canvas appeared.");
                evidence?.Add($"Presentation/UI scope PASS: serialized SceneBindings.presentationObjects=2 [{string.Join(", ", bindings.presentationObjects.Select(item => item.name))}]; Canvas/HUD=0 by Wave 0-1 spec; no runtime UI bootstrap.");
                ValidateCentralPlayArea(bindings, evidence);
                ValidateSavedGameplayComposition(bindings, evidence);
            }

            evidence?.Add($"Scene PASS: {path}; roots={scene.rootCount}; renderers={renderers.Length}; wrapperInstances={wrapperInstanceCount}; missingScripts=0");
        }

        public static int ValidateWrapperInstanceRootScales(string path)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, $"Scene failed to load for wrapper-instance validation: {path}");
            return ValidateWrapperInstanceRootScales(scene.GetRootGameObjects(), path, null);
        }

        public static void ValidateProductionLayout()
        {
            var scene = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Production scene failed to load for layout validation.");
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<SceneBindings>(true))
                .SingleOrDefault();
            Require(bindings != null, "Production SceneBindings is missing or duplicated.");
            ValidateCentralPlayArea(bindings, null);
            ValidateSavedGameplayComposition(bindings, null);
        }

        public static void ValidateSemanticOrientationAndContact()
        {
            ValidateSemanticWrapperAssets(null);
            var gallery = EditorSceneManager.OpenScene(GalleryScene, OpenSceneMode.Single);
            ValidateSavedSemanticInstances(gallery.GetRootGameObjects(), GalleryScene, null);
            var production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            ValidateSavedSemanticInstances(production.GetRootGameObjects(), ProductionScene, null);
        }

        [MenuItem("Polarity Brawl/Validation/Validate Post-UV Semantic Contact")]
        public static void ValidatePostUvSemanticContact()
        {
            var lines = new List<string>
            {
                "POLARITY BRAWL post-UV semantic/contact validation",
                $"Unity: {Application.unityVersion}",
                $"UTC: {DateTime.UtcNow:O}"
            };
            ValidateGroundUvDensity(lines);
            ValidateSemanticWrapperAssets(lines);
            var gallery = EditorSceneManager.OpenScene(GalleryScene, OpenSceneMode.Single);
            ValidateSavedSemanticInstances(gallery.GetRootGameObjects(), GalleryScene, lines);
            var production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            ValidateSavedSemanticInstances(production.GetRootGameObjects(), ProductionScene, lines);

            var evidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "../../docs/unity-migration/evidence/wave-01-upright-ground-ab"));
            Directory.CreateDirectory(evidenceDirectory);
            var output = Path.Combine(evidenceDirectory, "73_final_post_uv_semantic_contact_receipt.txt");
            File.WriteAllLines(output, lines, new UTF8Encoding(false));
            Debug.Log("PB POST-UV SEMANTIC CONTACT PASS\n" + string.Join("\n", lines));
        }

        public static void ValidateGroundUvDensity(List<string> evidence = null)
        {
            var groundPrefabPaths = AssetDatabase.FindAssets("t:Prefab", new[] { GroundPrefabFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(IsGroundPrefabPath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Require(groundPrefabPaths.Length == 17,
                $"Expected 17 serialized Surface/Path/Swatch ground wrappers, found {groundPrefabPaths.Length}.");

            var meshPaths = new HashSet<string>(StringComparer.Ordinal);
            var colliderCount = 0;
            foreach (var prefabPath in groundPrefabPaths)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Require(root != null, $"Ground wrapper cannot be loaded: {prefabPath}");
                Require(root.transform.localRotation == Quaternion.identity && ApproximatelyOne(root.transform.localScale),
                    $"Ground wrapper root transform drifted from the identity contract: {prefabPath}");

                var model = root.transform.Find("Model");
                Require(model != null, $"Ground wrapper lost Model child: {prefabPath}");
                Require(model.localPosition.sqrMagnitude <= 0.000001f && model.localRotation == Quaternion.identity && ApproximatelyOne(model.localScale),
                    $"Ground Model must contain baked geometry at an identity transform: {prefabPath}");
                var filter = model.GetComponent<MeshFilter>();
                var renderer = model.GetComponent<MeshRenderer>();
                Require(filter != null && filter.sharedMesh != null && renderer != null,
                    $"Ground wrapper lost its serialized mesh/renderer: {prefabPath}");

                var mesh = filter.sharedMesh;
                var meshPath = AssetDatabase.GetAssetPath(mesh);
                Require(meshPath.StartsWith(GroundMeshFolder, StringComparison.Ordinal) && meshPath.EndsWith("_UV1m.asset", StringComparison.Ordinal),
                    $"Ground wrapper is not backed by the editor-baked UV mesh library: {prefabPath}; mesh={meshPath}");
                meshPaths.Add(meshPath);

                var dimensions = ParseGroundDimensions(root.name);
                Require(Mathf.Abs(mesh.bounds.size.x - dimensions.x) <= 0.001f &&
                        Mathf.Abs(mesh.bounds.size.z - dimensions.y) <= 0.001f &&
                        Mathf.Abs(mesh.bounds.size.y) <= 0.001f &&
                        Mathf.Abs(mesh.bounds.center.y) <= 0.001f,
                    $"Ground mesh dimensions/contact plane drifted: {prefabPath}; bounds={mesh.bounds}");
                Require(mesh.vertexCount == 4 && mesh.triangles.Length == 6,
                    $"Ground mesh is no longer the intended mobile four-vertex/two-triangle plane: {meshPath}");

                var vertices = mesh.vertices;
                var uv = mesh.uv;
                var normals = mesh.normals;
                Require(uv.Length == vertices.Length && normals.Length == vertices.Length,
                    $"Ground mesh UV/normal channels are incomplete: {meshPath}");
                for (var index = 0; index < vertices.Length; index++)
                {
                    Require(Mathf.Abs(uv[index].x - vertices[index].x) <= 0.001f &&
                            Mathf.Abs(uv[index].y - vertices[index].z) <= 0.001f,
                        $"Ground UV density is not one UV unit per world metre: {meshPath}; vertex={vertices[index]}; uv={uv[index]}");
                    Require(Vector3.Dot(normals[index], Vector3.up) >= 0.999f,
                        $"Ground normal no longer faces upward: {meshPath}; vertex={index}");
                }

                var uvMin = uv.Aggregate(Vector2.Min);
                var uvMax = uv.Aggregate(Vector2.Max);
                Require(Mathf.Abs((uvMax.x - uvMin.x) - dimensions.x) <= 0.001f &&
                        Mathf.Abs((uvMax.y - uvMin.y) - dimensions.y) <= 0.001f,
                    $"Ground UV span no longer matches the authored metre dimensions: {prefabPath}");
                Require(renderer.sharedMaterial != null &&
                        AssetDatabase.GetAssetPath(renderer.sharedMaterial).StartsWith("Assets/PolarityBrawl/Materials/", StringComparison.Ordinal),
                    $"Ground material is missing or is not project-owned/editable: {prefabPath}");

                var collider = root.GetComponent<BoxCollider>();
                if (collider != null)
                {
                    colliderCount++;
                    Require(Mathf.Abs(collider.center.y + collider.size.y * 0.5f) <= 0.001f,
                        $"Ground collider top does not match the visible Y=0 surface: {prefabPath}; centerY={collider.center.y:F4}; sizeY={collider.size.y:F4}");
                    Require(Mathf.Abs(collider.size.x - dimensions.x) <= 0.001f &&
                            Mathf.Abs(collider.size.z - dimensions.y) <= 0.001f,
                        $"Ground collider footprint no longer matches the baked mesh: {prefabPath}; collider={collider.size}; expected={dimensions}");
                }
            }

            Require(meshPaths.Count == 14,
                $"Expected 14 reusable editor-baked ground mesh dimensions, found {meshPaths.Count}.");
            Require(colliderCount == 14,
                $"Expected 14 collidable ground/path wrappers (water and swatch are visual-only), found {colliderCount}.");
            ValidateGroundInstances(GalleryScene, 13);
            ValidateGroundInstances(ProductionScene, 31);
            evidence?.Add($"Ground UV/contact PASS: wrappers={groundPrefabPaths.Length}; reusableMeshes={meshPaths.Count}; colliders={colliderCount} with top=visible Y=0; UV density=1 unit/metre; Model transforms identity; Gallery instances>=13; Production instances>=31");
        }

        [MenuItem("Polarity Brawl/Validation/Validate Phase 3 A-B and Vegetation")]
        public static void ValidatePhase3AbAndVegetationAssets()
        {
            var lines = new List<string>
            {
                "POLARITY BRAWL Phase 3 permanent validation",
                $"Unity: {Application.unityVersion}",
                $"UTC: {DateTime.UtcNow:O}"
            };
            ValidatePhase3AbAndVegetation(lines);
            var evidenceDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "../../docs/unity-migration/evidence/wave-01-upright-ground-ab"));
            Directory.CreateDirectory(evidenceDirectory);
            var output = Path.Combine(evidenceDirectory, "53_phase3_permanent_validation_final_receipt.txt");
            File.WriteAllLines(output, lines, new UTF8Encoding(false));
            Debug.Log("PB PHASE 3 PERMANENT VALIDATION PASS\n" + string.Join("\n", lines));
        }

        public static void ValidatePhase3AbAndVegetation(List<string> evidence = null)
        {
            var expectedHashes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [CethielGroundPath] = "6e6395a63b06174b3a3007dae14020d205c62b0a289b8b47f5f5dbc5c3edc3b0",
                [AlpGroundPath] = "55c4054e9ea2d3a579bc7c3eb44f1a1fe53a1ab5d120bc8f3e5c2c078c5cbd01",
                [YughuesTexturePath] = "87d846b42dcf8b671138f01e300bae03357aa481b71bbc22a8ac84513d7c716e",
                [YughuesModelPaths[0]] = "1df9af43a94f6fcde3140df7242a271e7fe94132d8586c76e6c7ad3751db6bf2",
                [YughuesModelPaths[1]] = "f781c4a5f86f8ccfbfdb3fa428487b6ddbe9a93021a008038046dc30203879b1",
                [YughuesModelPaths[2]] = "ef6137fe2039174b408bee3325f22fa03fd5901d4061ab6d7308b1d63b9dcd13",
                [YughuesLicensePath] = "0ac3d60c32848e1d8a0884b985582ad99850e7d2f987a3c3a1c5fdc88e0f1438",
                [YughuesBushModelPath] = "534af6b1a1aa019bc730aeb871613dca90db82ed4ec8989ae153f088309d983c",
                [YughuesFlowerModelPath] = "30191356e328d3e69eb71fddbbaafe66842e531718b9da8e77106bc139b0d032",
                [YughuesBushTexturePath] = "f18d1f0de7024a13f86f364f61fe1d868ec84fbfbba31856e0cbaf4183fdd1ea",
                [YughuesFlowerTexturePath] = "c366f3a56ac718e8907a6f9ce3e1172d918b1d6c1d816a7ec18412ee3f0bc813"
            };
            foreach (var pair in expectedHashes)
            {
                Require(File.Exists(Path.GetFullPath(pair.Key)), $"Phase 3 selected source is missing: {pair.Key}");
                Require(string.Equals(Sha256(Path.GetFullPath(pair.Key)), pair.Value, StringComparison.Ordinal),
                    $"Phase 3 selected source hash changed: {pair.Key}");
            }

            RequireExactSourceFiles(
                "Assets/PolarityBrawl/Art/ThirdParty/CethielBrickGround/Original",
                new[] { CethielGroundPath });
            RequireExactSourceFiles(
                "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original",
                ReleaseCandidateValidationRunner.ExpectedYughuesSourceAssetPaths
                    .Concat(CompleteYughuesTexturePaths)
                    .Append(YughuesLicensePath)
                    .ToArray());
            RequireExactSourceFiles(
                "Assets/ALP_Assets/Realistic Terrain Textures Lite",
                new[] { AlpGroundPath });

            ValidateOpaqueAlbedoImporter(CethielGroundPath, 512);
            ValidateOpaqueAlbedoImporter(AlpGroundPath, 512);
            var grassTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(YughuesTexturePath);
            var grassTextureImporter = AssetImporter.GetAtPath(YughuesTexturePath) as TextureImporter;
            Require(grassTexture != null && grassTextureImporter != null, "Yughues grass texture/importer is missing.");
            Require(grassTexture.width == 256 && grassTexture.height == 256 && grassTextureImporter.maxTextureSize == 256,
                $"Yughues grass texture must remain an effective 256x256 import; found {grassTexture.width}x{grassTexture.height}, max={grassTextureImporter.maxTextureSize}.");
            Require(grassTextureImporter.textureType == TextureImporterType.Default && grassTextureImporter.sRGBTexture &&
                    grassTextureImporter.wrapMode == TextureWrapMode.Clamp && grassTextureImporter.mipmapEnabled &&
                    !grassTextureImporter.isReadable && grassTextureImporter.alphaSource == TextureImporterAlphaSource.FromInput &&
                    grassTextureImporter.alphaIsTransparency,
                "Yughues grass texture importer no longer matches the saved cutout contract.");

            foreach (var modelPath in YughuesModelPaths)
            {
                var importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
                Require(importer != null, $"Yughues ModelImporter is missing: {modelPath}");
                Require(!importer.importAnimation && importer.animationType == ModelImporterAnimationType.None &&
                        importer.materialImportMode == ModelImporterMaterialImportMode.None && !importer.isReadable &&
                        !importer.generateSecondaryUV,
                    $"Yughues decorative FBX importer drifted from static/no-vendor-material settings: {modelPath}");
            }

            var cethielMaterial = ValidateGroundAbMaterial(CethielMaterialPath, CethielGroundPath);
            var alpMaterial = ValidateGroundAbMaterial(AlpMaterialPath, AlpGroundPath);
            Require(Vector2.Distance(cethielMaterial.GetTextureScale("_BaseMap"), alpMaterial.GetTextureScale("_BaseMap")) <= 0.0001f,
                "A/B ground materials no longer use the same deterministic tile density.");
            var grassMaterial = AssetDatabase.LoadAssetAtPath<Material>(YughuesMaterialPath);
            Require(grassMaterial != null && grassMaterial.shader != null &&
                    string.Equals(grassMaterial.shader.name, "Universal Render Pipeline/Unlit", StringComparison.Ordinal),
                "Project-owned Yughues cutout material is missing or not URP Unlit.");
            Require(grassMaterial.GetTexture("_BaseMap") == grassTexture && grassMaterial.GetFloat("_AlphaClip") >= 0.5f &&
                    Mathf.Abs(grassMaterial.GetFloat("_Cutoff") - 0.40f) <= 0.001f && grassMaterial.GetFloat("_Cull") == 0f &&
                    grassMaterial.IsKeywordEnabled("_ALPHATEST_ON") && !grassMaterial.IsKeywordEnabled("_NORMALMAP") &&
                    grassMaterial.doubleSidedGI &&
                    (!grassMaterial.HasProperty("_BumpMap") || grassMaterial.GetTexture("_BumpMap") == null),
                "Yughues shared material lost its Unlit/albedo-only/alpha-clip/double-sided contract.");

            var theme = AssetDatabase.LoadAssetAtPath<VisualThemeAsset>("Assets/PolarityBrawl/Settings/VisualTheme.asset");
            Require(theme != null && theme.sharedMaterials.Count == 18,
                $"Phase 3 material arithmetic must remain exactly 15+2+1=18; found {theme?.sharedMaterials.Count ?? -1}.");
            Require(theme.sharedMaterials.Contains(cethielMaterial) && theme.sharedMaterials.Contains(alpMaterial) && theme.sharedMaterials.Contains(grassMaterial),
                "VisualTheme does not retain all three project-owned Phase 3 materials.");

            var expectedHeights = new[] { 0.28f, 0.30f, 0.80f };
            for (var index = 0; index < YughuesWrapperPaths.Length; index++)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(YughuesWrapperPaths[index]);
                Require(root != null, $"Yughues wrapper is missing: {YughuesWrapperPaths[index]}");
                Require(root.transform.localPosition.sqrMagnitude <= 0.000001f && root.transform.localRotation == Quaternion.identity && ApproximatelyOne(root.transform.localScale),
                    $"Yughues wrapper root must remain identity: {YughuesWrapperPaths[index]}");
                Require(root.transform.Find("Model") != null, $"Yughues wrapper lost Model child: {YughuesWrapperPaths[index]}");
                Require(root.GetComponentsInChildren<Collider>(true).Length == 0,
                    $"Decorative Yughues wrapper must not have colliders: {YughuesWrapperPaths[index]}");
                var renderers = root.GetComponentsInChildren<Renderer>(true);
                Require(renderers.Length > 0 && renderers.All(renderer => renderer.sharedMaterials.Length > 0 && renderer.sharedMaterials.All(material => material == grassMaterial)),
                    $"Yughues wrapper must use only the one shared project material: {YughuesWrapperPaths[index]}");
                var bounds = CalculateExactMeshBounds(root);
                Require(Mathf.Abs(bounds.min.y) <= 0.002f && Mathf.Abs(bounds.size.y - expectedHeights[index]) <= 0.01f,
                    $"Yughues wrapper normalization/contact drifted: {YughuesWrapperPaths[index]}; minY={bounds.min.y:F4}; height={bounds.size.y:F3}");
            }

            ValidatePhase3Gallery(cethielMaterial, alpMaterial);
            var production = EditorSceneManager.OpenScene(ProductionScene, OpenSceneMode.Single);
            var productionRoots = production.GetRootGameObjects();
            var productionTransforms = productionRoots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var productionGrass = productionTransforms.Where(transform => IsYughuesInstanceRoot(transform.gameObject)).ToArray();
            Require(productionGrass.Length == 4, $"Expected exactly four sparse production Yughues wrappers, found {productionGrass.Length}.");
            var productionRenderers = productionRoots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            foreach (var instance in productionGrass)
            {
                Require(ApproximatelyOne(instance.localScale), $"Production Yughues wrapper root scale changed: {GetHierarchyPath(instance)}");
                Require(GetHierarchyPath(instance).Contains("PB_CHUNK_02_HotelGarden/Environment/", StringComparison.Ordinal),
                    $"Yughues decorative instance escaped the intended Hotel Garden environment: {GetHierarchyPath(instance)}");
                Require(instance.GetComponentsInChildren<Collider>(true).Length == 0,
                    $"Production Yughues decorative instance gained a collider: {GetHierarchyPath(instance)}");
                var bounds = CalculateExactMeshBounds(instance.gameObject);
                Require(TryFindSupportTop(productionRenderers, instance.gameObject, bounds, out var top, out _),
                    $"Production Yughues instance has no saved ground support: {GetHierarchyPath(instance)}");
                Require(Mathf.Abs(bounds.min.y - top) <= 0.012f,
                    $"Production Yughues instance is floating/buried: {GetHierarchyPath(instance)}; delta={bounds.min.y - top:F4}");
            }

            ValidatePhase3ProductionWinner(production, cethielMaterial, alpMaterial);
            var structuralEstimate = EstimateGameplayCameraDrawCalls(production, out var totalSlots, out var frustumRenderers, out var visibleLodGroups);
            Require(structuralEstimate <= 120,
                $"Preliminary camera-frustum structural estimate exceeds 120 before the required live Game View Stats gate: {structuralEstimate}");

            evidence?.Add("Phase 3 source/import PASS: exact selected-file inventory and SHA-256; Cethiel/ALP effective 512 albedo; Yughues 256 cutout; static FBX importers; no extra package maps/models.");
            evidence?.Add("Phase 3 material/prefab PASS: material arithmetic=15+2+1=18; A/B URP Lit albedo-only at 2.5m/repeat; three identity-root/no-collider Yughues wrappers at 0.28/0.30/0.80m share one URP Unlit alpha-cutout material; Gallery A/B=2 and Yughues=3; Production Yughues=4 with ground contact.");
            evidence?.Add("Phase 3 winner PASS: Cethiel A is saved only on PB_CHUNK_22_FerrisWheelPlaza/PB_ENV_Path_Plaza_18x18; ALP B remains Gallery-only; beach sand, lagoon, and other production paths are unchanged.");
            evidence?.Add($"Phase 3 preliminary structural metric: enabled renderer/material slots={totalSlots}; gameplay-frustum non-LOD renderers={frustumRenderers}; visible LOD groups={visibleLodGroups}; estimate={structuralEstimate}. Final <=120 gate requires live Game View Stats evidence.");
        }

        private static void ValidateOpaqueAlbedoImporter(string path, int expectedSize)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Require(texture != null && importer != null, $"Ground albedo/importer is missing: {path}");
            Require(texture.width == expectedSize && texture.height == expectedSize && importer.maxTextureSize == expectedSize,
                $"Ground albedo must remain effective {expectedSize}x{expectedSize}: {path}; effective={texture.width}x{texture.height}; max={importer.maxTextureSize}");
            Require(importer.textureType == TextureImporterType.Default && importer.sRGBTexture && importer.wrapMode == TextureWrapMode.Repeat &&
                    importer.mipmapEnabled && !importer.isReadable && importer.alphaSource == TextureImporterAlphaSource.None,
                $"Ground albedo importer drifted from Repeat+mips+sRGB+opaque/non-readable: {path}");
        }

        private static Material ValidateGroundAbMaterial(string materialPath, string texturePath)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            Require(material != null && texture != null && material.shader != null &&
                    string.Equals(material.shader.name, "Universal Render Pipeline/Lit", StringComparison.Ordinal),
                $"A/B material is missing or not URP Lit: {materialPath}");
            Require(material.GetTexture("_BaseMap") == texture && Vector2.Distance(material.GetTextureScale("_BaseMap"), new Vector2(0.4f, 0.4f)) <= 0.0001f,
                $"A/B material lost its albedo or deterministic 2.5m/repeat scale: {materialPath}");
            Require(!material.IsKeywordEnabled("_NORMALMAP") && (!material.HasProperty("_BumpMap") || material.GetTexture("_BumpMap") == null) &&
                    (!material.HasProperty("_ParallaxMap") || material.GetTexture("_ParallaxMap") == null) &&
                    (!material.HasProperty("_OcclusionMap") || material.GetTexture("_OcclusionMap") == null),
                $"A/B first-pass material must remain albedo-only: {materialPath}");
            return material;
        }

        private static void ValidatePhase3Gallery(Material cethielMaterial, Material alpMaterial)
        {
            var gallery = EditorSceneManager.OpenScene(GalleryScene, OpenSceneMode.Single);
            var transforms = gallery.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var abRow = transforms.SingleOrDefault(transform => transform.name == "ROW_Ground_Texture_AB");
            var vegetationRow = transforms.SingleOrDefault(transform => transform.name == "ROW_Yughues_CC0_Plants");
            Require(abRow != null && vegetationRow != null, "AssetGallery lost a labelled Phase 3 A/B or Yughues row.");
            var swatchA = transforms.SingleOrDefault(transform => transform.name == "PB_ENV_GroundAB_A_Cethiel_Ground01");
            var swatchB = transforms.SingleOrDefault(transform => transform.name == "PB_ENV_GroundAB_B_ALP_GroundPatchCracked01");
            Require(swatchA != null && swatchB != null && swatchA.parent == abRow && swatchB.parent == abRow,
                "AssetGallery must retain both A/B swatches below the labelled comparison row.");
            Require(swatchA.Find("Model")?.GetComponent<MeshRenderer>()?.sharedMaterial == cethielMaterial &&
                    swatchB.Find("Model")?.GetComponent<MeshRenderer>()?.sharedMaterial == alpMaterial,
                "AssetGallery A/B swatches no longer reference their intended saved materials.");
            var galleryGrass = transforms.Where(transform => IsYughuesInstanceRoot(transform.gameObject)).ToArray();
            Require(galleryGrass.Length == 3 && galleryGrass.All(instance => instance.parent == vegetationRow),
                $"AssetGallery must show exactly three curated Yughues wrappers in its labelled row; found {galleryGrass.Length}.");
            foreach (var row in new[] { abRow, vegetationRow })
                Require(row.GetComponentsInChildren<TextMesh>(true).All(text => text.gameObject.CompareTag("EditorOnly")),
                    $"Phase 3 gallery labels must remain serialized EditorOnly TextMesh objects: {row.name}");
        }

        private static void ValidatePhase3ProductionWinner(Scene production, Material cethielMaterial, Material alpMaterial)
        {
            var chunkAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FerrisPlazaChunkPath);
            Require(chunkAsset != null, $"Ferris plaza chunk is missing: {FerrisPlazaChunkPath}");
            var savedPlazaRoots = chunkAsset.GetComponentsInChildren<Transform>(true)
                .Where(transform => transform.name == "PB_ENV_Path_Plaza_18x18")
                .ToArray();
            Require(savedPlazaRoots.Length == 1,
                $"Saved Ferris chunk must contain exactly one 18x18 plaza wrapper; found {savedPlazaRoots.Length}.");
            var savedRenderer = savedPlazaRoots[0].GetComponentsInChildren<Renderer>(true).SingleOrDefault();
            Require(savedRenderer != null && savedRenderer.sharedMaterials.Length == 1 && savedRenderer.sharedMaterial == cethielMaterial,
                "Saved Ferris plaza nested material override is missing or does not reference Cethiel winner A.");

            var transforms = production.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .ToArray();
            var ferrisChunks = transforms.Where(transform => transform.name == "PB_CHUNK_22_FerrisWheelPlaza").ToArray();
            Require(ferrisChunks.Length == 1,
                $"Production must contain exactly one Ferris plaza chunk, found {ferrisChunks.Length}.");
            var productionPlazas = ferrisChunks[0].GetComponentsInChildren<Transform>(true)
                .Where(transform => transform.name == "PB_ENV_Path_Plaza_18x18")
                .ToArray();
            Require(productionPlazas.Length == 1,
                $"Production Ferris chunk must contain exactly one 18x18 plaza wrapper, found {productionPlazas.Length}.");
            var productionRenderer = productionPlazas[0].GetComponentsInChildren<Renderer>(true).SingleOrDefault();
            Require(productionRenderer != null && productionRenderer.sharedMaterials.Length == 1 &&
                    productionRenderer.sharedMaterial == cethielMaterial,
                "Cethiel winner A did not propagate to the saved production Ferris plaza.");

            var productionRenderers = production.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .ToArray();
            var cethielSlots = productionRenderers.Sum(renderer => renderer.sharedMaterials.Count(material => material == cethielMaterial));
            var alpSlots = productionRenderers.Sum(renderer => renderer.sharedMaterials.Count(material => material == alpMaterial));
            Require(cethielSlots == 1,
                $"Cethiel winner A must be limited to exactly one production material slot; found {cethielSlots}.");
            Require(alpSlots == 0,
                $"Rejected ALP B must remain Gallery-only; found {alpSlots} production material slots.");
        }

        private static void RequireExactSourceFiles(string folder, IEnumerable<string> expectedPaths)
        {
            var absoluteFolder = Path.GetFullPath(folder);
            Require(Directory.Exists(absoluteFolder), $"Selected source folder is missing: {folder}");
            var actual = Directory.GetFiles(absoluteFolder, "*", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) &&
                               !path.EndsWith(".DS_Store", StringComparison.OrdinalIgnoreCase))
                .Select(path => "Assets/" + Path.GetRelativePath(Application.dataPath, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var expected = expectedPaths.OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Require(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Selective source inventory changed below {folder}. Actual=[{string.Join(",", actual)}]; expected=[{string.Join(",", expected)}]");
        }

        private static void ValidateGroundInstances(string scenePath, int minimumCount)
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, $"Ground instance scene failed to load: {scenePath}");
            var instances = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Where(transform => PrefabUtility.IsAnyPrefabInstanceRoot(transform.gameObject))
                .Where(transform => IsGroundPrefabPath(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(transform.gameObject)))
                .ToArray();
            Require(instances.Length >= minimumCount,
                $"Ground instance inventory unexpectedly shrank in {scenePath}: {instances.Length} < {minimumCount}.");
            foreach (var instance in instances)
            {
                Require(ApproximatelyOne(instance.localScale),
                    $"Ground instance root scale must remain one after the editor bake: {GetHierarchyPath(instance)}");
                var model = instance.Find("Model");
                Require(model != null, $"Ground instance lost Model child: {GetHierarchyPath(instance)}");
                Require(!HasPrefabOverride(model, "m_LocalPosition") &&
                        !HasPrefabOverride(model, "m_LocalRotation") &&
                        !HasPrefabOverride(model, "m_LocalEulerAnglesHint") &&
                        !HasPrefabOverride(model, "m_LocalScale"),
                    $"Ground instance retains a nested Model transform override that can defeat the UV bake: {GetHierarchyPath(instance)}");
                var filter = model.GetComponent<MeshFilter>();
                Require(filter != null && !HasPrefabOverride(filter, "m_Mesh"),
                    $"Ground instance retains a mesh override that can defeat the UV bake: {GetHierarchyPath(instance)}");
                var collider = instance.GetComponent<BoxCollider>();
                Require(collider == null ||
                        (!HasPrefabOverride(collider, "m_Center") && !HasPrefabOverride(collider, "m_Size")),
                    $"Ground instance retains a collider override that can separate physics contact from the visible plane: {GetHierarchyPath(instance)}");
            }
        }

        private static bool HasPrefabOverride(UnityEngine.Object target, string propertyPath)
        {
            var property = new SerializedObject(target).FindProperty(propertyPath);
            return property != null && property.prefabOverride;
        }

        private static Vector2 ParseGroundDimensions(string prefabName)
        {
            var delimiter = prefabName.LastIndexOf('_');
            Require(delimiter >= 0 && delimiter + 1 < prefabName.Length,
                $"Ground wrapper name does not encode dimensions: {prefabName}");
            var parts = prefabName.Substring(delimiter + 1).Split('x');
            var width = 0;
            var depth = 0;
            Require(parts.Length == 2 && int.TryParse(parts[0], out width) && int.TryParse(parts[1], out depth),
                $"Ground wrapper name does not encode integer dimensions: {prefabName}");
            return new Vector2(width, depth);
        }

        private static bool IsGroundPrefabPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var name = Path.GetFileNameWithoutExtension(path);
            return name.StartsWith("PB_ENV_Surface_", StringComparison.Ordinal) ||
                   name.StartsWith("PB_ENV_Path_", StringComparison.Ordinal) ||
                   name.StartsWith("PB_ENV_Swatch_", StringComparison.Ordinal);
        }

        private static void ValidateSemanticWrapperAssets(List<string> evidence)
        {
            foreach (var contract in SemanticWrapperContracts)
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(contract.SourcePath);
                Require(source != null, $"Semantic source model is missing: {contract.SourcePath}");
                var sourceMeshTransform = source.GetComponentsInChildren<MeshFilter>(true)
                    .Select(filter => filter.transform)
                    .FirstOrDefault();
                Require(sourceMeshTransform != null, $"Semantic source has no mesh: {contract.SourcePath}");
                var sourceCorrectedUp = sourceMeshTransform.localRotation * Vector3.forward;
                Require(Vector3.Dot(sourceCorrectedUp.normalized, Vector3.up) >= 0.999f,
                    $"Source up-axis contract changed for {contract.SourcePath}; imported node no longer maps mesh +Z to Unity +Y.");

                var root = AssetDatabase.LoadAssetAtPath<GameObject>(contract.WrapperPath);
                Require(root != null, $"Semantic wrapper is missing: {contract.WrapperPath}");
                Require(root.transform.localRotation == Quaternion.identity,
                    $"Semantic wrapper root rotation must remain identity: {contract.WrapperPath}");
                Require(ApproximatelyOne(root.transform.localScale),
                    $"Semantic wrapper root scale must remain one: {contract.WrapperPath}");

                var model = root.transform.Find("Model");
                Require(model != null, $"Semantic wrapper lost Model child: {contract.WrapperPath}");
                Require(Quaternion.Angle(model.localRotation, contract.ExpectedModelRotation) <= 0.1f,
                    $"Model pose no longer composes source-axis correction with the approved presentation pose: {contract.WrapperPath}; actual={model.localRotation.eulerAngles}; expected={contract.ExpectedModelRotation.eulerAngles}");

                var sourceAxisUp = model.localRotation * Vector3.forward;
                var upAlignment = Vector3.Dot(sourceAxisUp.normalized, Vector3.up);
                var exactBounds = CalculateExactMeshBounds(root);
                Require(Mathf.Abs(exactBounds.min.y) <= 0.002f,
                    $"Wrapper mesh ground contact drifted from Y=0: {contract.WrapperPath}; minY={exactBounds.min.y:F4}");

                ValidateSemanticShape(contract, root, model, exactBounds, upAlignment);
                ValidateCollectibleColliderAndSockets(contract, root, exactBounds);
                evidence?.Add($"Semantic wrapper PASS: {contract.WrapperPath}; pose={contract.Pose}; sourceZ/upDot={upAlignment:F4}; exactBounds={exactBounds.size}; minY={exactBounds.min.y:F4}");
            }
        }

        private static void ValidateSemanticShape(
            SemanticWrapperContract contract,
            GameObject root,
            Transform model,
            Bounds bounds,
            float upAlignment)
        {
            switch (contract.Pose)
            {
                case SemanticPose.UprightPalm:
                {
                    Require(upAlignment >= 0.99f, $"Palm trunk axis is not upright: {contract.WrapperPath}; upDot={upAlignment:F3}");
                    Require(bounds.size.y >= 4f, $"Palm crown is not above the trunk base: {contract.WrapperPath}; height={bounds.size.y:F2}m");
                    var lowPoints = CollectMeshPointsBelow(root, bounds.min.y + 0.08f);
                    Require(lowPoints.Count > 0, $"Palm has no authored trunk/base contact vertices: {contract.WrapperPath}");
                    Require(Span(lowPoints, point => point.x) <= 1.2f && Span(lowPoints, point => point.z) <= 1.2f,
                        $"Palm ground contact is crown-wide instead of trunk-base-sized: {contract.WrapperPath}");
                    break;
                }
                case SemanticPose.UprightUmbrella:
                {
                    Require(upAlignment >= 0.999f, $"Umbrella pole axis is not upright: {contract.WrapperPath}");
                    Require(bounds.size.y >= 2.4f && bounds.size.x >= 2.3f && bounds.size.z >= 2.3f,
                        $"Umbrella semantic dimensions are implausible: {contract.WrapperPath}; {bounds.size}");
                    var lowPoints = CollectMeshPointsBelow(root, bounds.min.y + 0.05f);
                    Require(lowPoints.Count > 0 && Span(lowPoints, point => point.x) <= 0.2f && Span(lowPoints, point => point.z) <= 0.2f,
                        $"Umbrella contact must be the pole base, not the canopy edge: {contract.WrapperPath}");
                    break;
                }
                case SemanticPose.FlatTowel:
                {
                    var longSide = Mathf.Max(bounds.size.x, bounds.size.z);
                    var shortSide = Mathf.Min(bounds.size.x, bounds.size.z);
                    Require(upAlignment >= 0.999f && bounds.size.y <= shortSide * 0.05f &&
                            shortSide >= longSide * 0.45f,
                        $"Towel is not deliberately flat with its broad face visible: {contract.WrapperPath}; upDot={upAlignment:F3}; size={bounds.size}");
                    break;
                }
                case SemanticPose.FlatSurfboard:
                {
                    var longSide = Mathf.Max(bounds.size.x, bounds.size.z);
                    var shortSide = Mathf.Min(bounds.size.x, bounds.size.z);
                    Require(upAlignment >= 0.999f && bounds.size.y <= shortSide * 0.15f &&
                            longSide >= shortSide * 1.20f,
                        $"Surfboard is not in the approved flat, physically credible pose: {contract.WrapperPath}; upDot={upAlignment:F3}; size={bounds.size}");
                    break;
                }
                case SemanticPose.UprightFerris:
                {
                    const float expectedModelScale = 0.22110088f * 0.62f;
                    var uniformModelScale = Mathf.Abs(model.localScale.x - model.localScale.y) <= 0.00001f &&
                                            Mathf.Abs(model.localScale.x - model.localScale.z) <= 0.00001f;
                    Require(upAlignment >= 0.999f && uniformModelScale &&
                            Mathf.Abs(model.localScale.x - expectedModelScale) <= 0.0001f &&
                            Mathf.Abs(bounds.size.x - 6.2734f) <= 0.02f &&
                            Mathf.Abs(bounds.size.y - 6.9808f) <= 0.02f &&
                            Mathf.Abs(bounds.size.z - 6.2734f) <= 0.02f,
                        $"Ferris vertical axis/height is invalid: {contract.WrapperPath}; upDot={upAlignment:F3}; size={bounds.size}");
                    var rotorNormal = (model.localRotation * Vector3.right).normalized;
                    var southwest = new Vector3(-1f, 0f, -1f).normalized;
                    Require(Mathf.Abs(Vector3.Dot(rotorNormal, Vector3.up)) <= 0.01f,
                        $"Ferris rotor plane is not vertical: {contract.WrapperPath}");
                    Require(Vector3.Dot(rotorNormal, southwest) >= 0.99f,
                        $"Ferris face is not aimed at the southwest gameplay camera: {contract.WrapperPath}; normal={rotorNormal}");
                    var supportColliders = root.GetComponentsInChildren<BoxCollider>(true);
                    Require(supportColliders.Length == 4 && supportColliders.All(collider => collider.name.StartsWith("SupportFoot_", StringComparison.Ordinal)),
                        $"Ferris must have exactly four base-foot colliders and no rim collider: {contract.WrapperPath}");
                    Require(supportColliders.All(collider =>
                    {
                        var colliderBounds = CalculateBoxColliderBounds(collider);
                        return Mathf.Abs(colliderBounds.min.y) <= 0.002f && colliderBounds.max.y <= 0.56f;
                    }),
                        $"Ferris collider extends above the real support bases or misses ground: {contract.WrapperPath}");
                    var lowPoints = CollectMeshPointsBelow(root, bounds.min.y + 0.05f);
                    Require(lowPoints.Count >= 8 && Span(lowPoints, point => point.x) >= 5.5f && Span(lowPoints, point => point.z) >= 5.5f,
                        $"Ferris support feet do not form the expected separated ground contacts: {contract.WrapperPath}");
                    foreach (var collider in supportColliders)
                    {
                        var colliderBounds = CalculateBoxColliderBounds(collider);
                        var closest = lowPoints.Min(point => HorizontalDistance(point, colliderBounds.center));
                        Require(closest <= 0.5f,
                            $"Ferris foot collider does not align with a real low support vertex: {GetHierarchyPath(collider.transform)}; nearest={closest:F2}m");
                    }
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        private static void ValidateCollectibleColliderAndSockets(SemanticWrapperContract contract, GameObject root, Bounds exactBounds)
        {
            if (contract.Pose == SemanticPose.UprightPalm || contract.Pose == SemanticPose.UprightFerris) return;
            var colliders = root.GetComponentsInChildren<BoxCollider>(true);
            Require(colliders.Length == 1 && colliders[0].gameObject == root,
                $"Collectible semantic wrapper must retain one root BoxCollider: {contract.WrapperPath}");
            var colliderBounds = CalculateBoxColliderBounds(colliders[0]);
            Require(Mathf.Abs(colliderBounds.min.y - exactBounds.min.y) <= 0.002f,
                $"Collectible collider does not start at mesh contact: {contract.WrapperPath}");
            Require(Mathf.Abs(colliderBounds.size.x - exactBounds.size.x) <= 0.03f &&
                    Mathf.Abs(colliderBounds.size.z - exactBounds.size.z) <= 0.03f &&
                    colliderBounds.size.y + 0.001f >= exactBounds.size.y,
                $"Collectible collider no longer matches mesh footprint: {contract.WrapperPath}; collider={colliderBounds.size}; mesh={exactBounds.size}");

            var attachment = root.transform.Find("AttachmentSocket");
            var vfx = root.transform.Find("VFXSocket");
            Require(attachment != null && vfx != null, $"Collectible semantic wrapper lost sockets: {contract.WrapperPath}");
            Require(attachment.localPosition.y >= exactBounds.min.y && attachment.localPosition.y <= exactBounds.max.y + 0.01f,
                $"AttachmentSocket is outside the collectible body: {contract.WrapperPath}");
            Require(vfx.localPosition.y >= exactBounds.max.y + 0.08f,
                $"VFXSocket must sit above the collectible silhouette: {contract.WrapperPath}");

            var definition = root.GetComponent<CollectibleAuthoring>()?.definition;
            Require(definition != null, $"Collectible semantic wrapper lost its definition: {contract.WrapperPath}");
            Require(Vector3.Distance(definition.normalizedDimensions, exactBounds.size) <= 0.003f,
                $"Collectible definition dimensions do not match the corrected saved mesh: {contract.WrapperPath}; definition={definition.normalizedDimensions}; mesh={exactBounds.size}");
        }

        private static void ValidateSavedSemanticInstances(GameObject[] roots, string scenePath, List<string> evidence)
        {
            var allRenderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            var instances = roots.SelectMany(FindSemanticInstanceRoots).ToArray();
            if (string.Equals(scenePath, ProductionScene, StringComparison.Ordinal))
                Require(instances.Length == 18, $"Production semantic wrapper inventory changed; expected 18 affected instances, found {instances.Length}.");
            if (string.Equals(scenePath, GalleryScene, StringComparison.Ordinal))
                Require(SemanticWrapperContracts.All(contract => instances.Any(instance =>
                        string.Equals(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance), contract.WrapperPath, StringComparison.Ordinal))),
                    "AssetGallery must show every one of the six corrected semantic wrappers.");

            foreach (var instance in instances)
            {
                var prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance);
                var contract = SemanticWrapperContracts.Single(candidate => string.Equals(candidate.WrapperPath, prefabPath, StringComparison.Ordinal));
                var model = instance.transform.Find("Model");
                Require(model != null && Quaternion.Angle(model.localRotation, contract.ExpectedModelRotation) <= 0.1f,
                    $"Saved instance overrides the corrected Model pose: {scenePath}/{GetHierarchyPath(instance.transform)}");
                Require(!HasTransformPoseOverride(model),
                    $"Saved instance retains a nested Model transform override: {scenePath}/{GetHierarchyPath(model)}");
                foreach (var collider in instance.GetComponentsInChildren<BoxCollider>(true))
                    Require(!HasColliderShapeOverride(collider),
                        $"Saved instance retains a nested collider shape override: {scenePath}/{GetHierarchyPath(collider.transform)}");
                foreach (var socketName in new[] { "AttachmentSocket", "VFXSocket" })
                {
                    var socket = instance.transform.Find(socketName);
                    if (socket != null)
                        Require(!HasTransformPoseOverride(socket),
                            $"Saved instance retains a nested socket transform override: {scenePath}/{GetHierarchyPath(socket)}");
                }

                var exactBounds = CalculateExactMeshBounds(instance);
                Require(TryFindSupportTop(allRenderers, instance, exactBounds, out var supportTop, out var supportRenderer),
                    $"Saved semantic instance has no authored supporting surface: {scenePath}/{GetHierarchyPath(instance.transform)}");
                Require(Mathf.Abs(exactBounds.min.y - supportTop) <= 0.012f,
                    $"Saved semantic instance is floating or buried: {scenePath}/{GetHierarchyPath(instance.transform)}; meshMinY={exactBounds.min.y:F4}; surfaceTop={supportTop:F4}");
                evidence?.Add($"Semantic instance contact PASS: {scenePath}/{GetHierarchyPath(instance.transform)}; pose={contract.Pose}; contactDelta={exactBounds.min.y - supportTop:F4}; surface={GetHierarchyPath(supportRenderer.transform)}");
            }
            evidence?.Add($"Semantic instance inventory PASS: {scenePath}; count={instances.Length}; no nested Model/collider shape overrides; authored-ground contact within 0.012m");
        }

        private static IEnumerable<GameObject> FindSemanticInstanceRoots(GameObject hierarchyRoot)
        {
            return hierarchyRoot.GetComponentsInChildren<Transform>(true)
                .Where(transform => PrefabUtility.IsAnyPrefabInstanceRoot(transform.gameObject))
                .Where(transform => SemanticWrapperContracts.Any(contract => string.Equals(
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(transform.gameObject), contract.WrapperPath, StringComparison.Ordinal)))
                .Select(transform => transform.gameObject)
                .Distinct();
        }

        private static bool HasTransformPoseOverride(Transform transform)
        {
            return IsOverride(transform, "m_LocalPosition") || IsOverride(transform, "m_LocalRotation") || IsOverride(transform, "m_LocalScale");
        }

        private static bool HasColliderShapeOverride(BoxCollider collider)
        {
            return IsOverride(collider, "m_Center") || IsOverride(collider, "m_Size");
        }

        private static bool IsOverride(UnityEngine.Object target, string propertyPath)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(target)) return false;
            var property = new SerializedObject(target).FindProperty(propertyPath);
            return property != null && property.prefabOverride;
        }

        private static Bounds CalculateExactMeshBounds(GameObject target)
        {
            var initialized = false;
            var bounds = new Bounds();
            foreach (var filter in target.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;
                using var meshData = Mesh.AcquireReadOnlyMeshData(mesh);
                using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
                meshData[0].GetVertices(vertices);
                foreach (var vertex in vertices)
                {
                    var point = filter.transform.TransformPoint(vertex);
                    if (!initialized)
                    {
                        bounds = new Bounds(point, Vector3.zero);
                        initialized = true;
                    }
                    else bounds.Encapsulate(point);
                }
            }
            Require(initialized, $"No mesh vertices below {GetHierarchyPath(target.transform)}");
            return bounds;
        }

        private static Bounds CalculateBoxColliderBounds(BoxCollider collider)
        {
            var initialized = false;
            var bounds = new Bounds();
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var local = collider.center + Vector3.Scale(collider.size * 0.5f, new Vector3(x, y, z));
                var point = collider.transform.TransformPoint(local);
                if (!initialized)
                {
                    bounds = new Bounds(point, Vector3.zero);
                    initialized = true;
                }
                else bounds.Encapsulate(point);
            }
            return bounds;
        }

        private static List<Vector3> CollectMeshPointsBelow(GameObject target, float maximumY)
        {
            var points = new List<Vector3>();
            foreach (var filter in target.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;
                using var meshData = Mesh.AcquireReadOnlyMeshData(mesh);
                using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
                meshData[0].GetVertices(vertices);
                foreach (var vertex in vertices)
                {
                    var point = filter.transform.TransformPoint(vertex);
                    if (point.y <= maximumY) points.Add(point);
                }
            }
            return points;
        }

        private static float Span(IEnumerable<Vector3> points, Func<Vector3, float> selector)
        {
            var values = points.Select(selector).ToArray();
            return values.Max() - values.Min();
        }

        private static bool TryFindSupportTop(Renderer[] renderers, GameObject target, Bounds targetBounds, out float top, out Renderer support)
        {
            top = float.NegativeInfinity;
            support = null;
            foreach (var renderer in renderers)
            {
                if (renderer.transform.IsChildOf(target.transform)) continue;
                var hierarchyPath = GetHierarchyPath(renderer.transform);
                if (!hierarchyPath.Contains("PB_ENV_Surface_", StringComparison.Ordinal) &&
                    !hierarchyPath.Contains("PB_ENV_Path_", StringComparison.Ordinal) &&
                    !hierarchyPath.Contains("PB_ENV_Swatch", StringComparison.Ordinal)) continue;
                var bounds = renderer.bounds;
                if (target.transform.position.x < bounds.min.x - 0.02f || target.transform.position.x > bounds.max.x + 0.02f ||
                    target.transform.position.z < bounds.min.z - 0.02f || target.transform.position.z > bounds.max.z + 0.02f) continue;
                if (bounds.max.y > targetBounds.min.y + 1.5f || bounds.max.y <= top) continue;
                top = bounds.max.y;
                support = renderer;
            }
            return support != null;
        }

        public static string ComputeSceneHierarchyHash(Scene scene)
        {
            var builder = new StringBuilder();
            foreach (var root in scene.GetRootGameObjects().OrderBy(go => go.name, StringComparer.Ordinal))
            {
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    builder.Append(GetHierarchyPath(transform)).Append('|')
                        .Append(transform.localPosition.ToString("F4")).Append('|')
                        .Append(transform.localRotation.eulerAngles.ToString("F4")).Append('|')
                        .Append(transform.localScale.ToString("F4")).Append('|')
                        .Append(transform.gameObject.activeSelf).Append('\n');
                }
            }
            using var sha = SHA256.Create();
            return HexDigest(sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString())));
        }

        private static void ConfigureBuildSettingsScenes()
        {
            var scenePaths = CityMapSceneCatalog.ReleaseBuildScenePaths;
            foreach (var scenePath in scenePaths)
            {
                Require(AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null,
                    $"Cannot configure build settings before scene import: {scenePath}");
                Require(IsValidNonzeroGuid(AssetDatabase.AssetPathToGUID(scenePath)),
                    $"Cannot configure build settings with a missing scene GUID: {scenePath}");
            }

            // Clear the stale list first, then re-add only after both saved scenes are
            // present in the AssetDatabase. The Editor API owns serialization.
            EditorBuildSettings.scenes = Array.Empty<EditorBuildSettingsScene>();
            EditorBuildSettings.scenes = scenePaths
                .Select(path => new EditorBuildSettingsScene(path, true))
                .ToArray();
            AssetDatabase.SaveAssets();
        }

        private static int ValidateWrapperInstanceRootScales(GameObject[] roots, string scenePath, List<string> evidence)
        {
            var wrapperRoots = roots
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Where(transform => IsWrapperInstanceRoot(transform.gameObject))
                .ToArray();
            Require(wrapperRoots.Length > 0, $"No instantiated production wrappers found in {scenePath}.");

            foreach (var wrapperRoot in wrapperRoots)
            {
                Require(ApproximatelyOne(wrapperRoot.localScale),
                    $"Wrapper instance root scale must be (1,1,1): {GetHierarchyPath(wrapperRoot)} is {wrapperRoot.localScale}");
                Require(IsFinite(wrapperRoot.position),
                    $"Wrapper instance pivot is not finite: {GetHierarchyPath(wrapperRoot)}");

                var renderers = wrapperRoot.GetComponentsInChildren<Renderer>(true);
                Require(renderers.Length > 0 && renderers.All(renderer => IsFinite(renderer.bounds.center) && IsFinite(renderer.bounds.size)),
                    $"Wrapper instance has missing or invalid renderer bounds: {GetHierarchyPath(wrapperRoot)}");

                if (wrapperRoot.GetComponent<CollectibleAuthoring>() != null)
                {
                    Require(wrapperRoot.GetComponentsInChildren<Collider>(true).Length > 0,
                        $"Collectible wrapper instance lost its collider: {GetHierarchyPath(wrapperRoot)}");
                    Require(wrapperRoot.GetComponentsInChildren<Transform>(true).Count(child => child.name == "AttachmentSocket") == 1,
                        $"Collectible wrapper instance lost or duplicated AttachmentSocket: {GetHierarchyPath(wrapperRoot)}");
                    Require(wrapperRoot.GetComponentsInChildren<Transform>(true).Count(child => child.name == "VFXSocket") == 1,
                        $"Collectible wrapper instance lost or duplicated VFXSocket: {GetHierarchyPath(wrapperRoot)}");
                }
            }

            evidence?.Add($"Wrapper instance roots PASS: {scenePath}; count={wrapperRoots.Length}; all root scales=(1,1,1); collectible colliders/sockets present");
            return wrapperRoots.Length;
        }

        private static void ValidateCentralPlayArea(SceneBindings bindings, List<string> evidence)
        {
            var central = bindings.districtRoots.SingleOrDefault(root => root != null && root.name == "PB_CHUNK_11_CentralPlayArea");
            Require(central != null, "CentralPlayArea district binding is missing.");
            var origin = central.transform.position;
            var highBlockerNames = new[]
            {
                "PB_PRES_PULL_InwardCompression",
                "PB_PRES_PUSH_OutwardBurst",
                "PB_POLISH_Palm_LagoonWest",
                "PB_POLISH_Palm_LagoonEast",
                "PB_POLISH_Flowers_West",
                "PB_POLISH_Bush_East",
                "PB_POLISH_Lamp_Bridge",
                "PB_COL_Park_Bicycle_Tier04",
                "PB_POLISH_Structural_Umbrella",
                "PB_POLISH_Huge_Slide",
                "PB_POLISH_Huge_PicnicTable",
                "PB_POLISH_Huge_Bench"
            };

            // The single lagoon plane is intentional non-blocking scenery. It may visually
            // overlap the open circle, but it must never become collidable dressing or a
            // general exemption for the remaining high/blocking objects.
            var permittedLagoon = FindUnique(central.gameObject, "PB_POLISH_CentralLagoon");
            var permittedLagoonBounds = CalculateRendererBounds(permittedLagoon.gameObject);
            var permittedLagoonPivotRadius = HorizontalDistance(origin, permittedLagoon.position);
            var permittedLagoonClearance = DistanceFromPointToBoundsXZ(origin, permittedLagoonBounds);
            var permittedLagoonRenderers = permittedLagoon.GetComponentsInChildren<Renderer>(true);
            Require(permittedLagoon.GetComponentsInChildren<Collider>(true).Length == 0,
                "The permitted central lagoon role must remain visual-only and non-collidable.");
            Require(permittedLagoonBounds.size.y <= 0.05f && permittedLagoonPivotRadius >= 15f &&
                    permittedLagoonClearance >= 3.5f,
                $"The permitted lagoon plane drifted from its saved perimeter-water role: pivot={permittedLagoonPivotRadius:F2}m; clearance={permittedLagoonClearance:F2}m; height={permittedLagoonBounds.size.y:F3}m.");
            Require(permittedLagoonRenderers.Length == 1 && permittedLagoonRenderers
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .All(material => material != null && string.Equals(
                        AssetDatabase.GetAssetPath(material),
                        "Assets/PolarityBrawl/Materials/PB_MAT_Lagoon.mat",
                        StringComparison.Ordinal)),
                "The permitted lagoon object must remain exactly one saved Lagoon-water renderer.");

            // The authored bridge is the one traversable exception paired with the
            // lagoon plane. It is validated as low, correctly colliding infrastructure,
            // not omitted from validation or generalized to other props.
            var permittedLagoonBridge = FindUnique(central.gameObject, "PB_POLISH_LagoonBridge");
            var permittedBridgeBounds = CalculateRendererBounds(permittedLagoonBridge.gameObject);
            var permittedBridgePivotRadius = HorizontalDistance(origin, permittedLagoonBridge.position);
            var permittedBridgeClearance = DistanceFromPointToBoundsXZ(origin, permittedBridgeBounds);
            var permittedBridgeRenderers = permittedLagoonBridge.GetComponentsInChildren<Renderer>(true);
            var permittedBridgeColliders = permittedLagoonBridge.GetComponentsInChildren<BoxCollider>(true);
            Require(permittedLagoonBridge.parent != null && permittedLagoonBridge.parent.name == "Paths" &&
                    string.Equals(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(permittedLagoonBridge.gameObject),
                        "Assets/PolarityBrawl/Prefabs/Environment/PB_ENV_Path_Bridge_18x5.prefab",
                        StringComparison.Ordinal),
                "The lagoon-bridge exception must remain the exact saved bridge wrapper below CentralPlayArea/Paths.");
            Require(permittedBridgePivotRadius >= 14.8f && permittedBridgeClearance >= 8f &&
                    permittedBridgeBounds.size.y <= 0.05f,
                $"The permitted lagoon bridge drifted from its low perimeter-infrastructure role: pivot={permittedBridgePivotRadius:F2}m; clearance={permittedBridgeClearance:F2}m; height={permittedBridgeBounds.size.y:F3}m.");
            Require(permittedBridgeRenderers.Length == 1 && permittedBridgeRenderers
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .All(material => material != null && string.Equals(
                        AssetDatabase.GetAssetPath(material),
                        "Assets/PolarityBrawl/Materials/PB_MAT_BoardwalkWood.mat",
                        StringComparison.Ordinal)),
                "The permitted lagoon bridge must remain exactly one saved BoardwalkWood renderer.");
            Require(permittedBridgeColliders.Length == 1 && !permittedBridgeColliders[0].isTrigger &&
                    Mathf.Abs(permittedBridgeColliders[0].bounds.max.y - permittedBridgeBounds.max.y) <= 0.002f,
                "The permitted lagoon bridge must retain exactly one aligned, non-trigger walking collider.");

            var minimumClearance = float.PositiveInfinity;
            var blockerBounds = new List<Bounds>();
            foreach (var objectName in highBlockerNames)
            {
                var target = central.GetComponentsInChildren<Transform>(true).SingleOrDefault(transform => transform.name == objectName);
                Require(target != null, $"CentralPlayArea perimeter object is missing or duplicated: {objectName}");
                var bounds = CalculateRendererBounds(target.gameObject);
                var clearance = DistanceFromPointToBoundsXZ(origin, bounds);
                minimumClearance = Mathf.Min(minimumClearance, clearance);
                Require(clearance >= 10f - 0.01f,
                    $"CentralPlayArea open-circle breach: {objectName} renderer footprint reaches radius {clearance:F2}m (<10m).");
                blockerBounds.Add(bounds);
            }

            var northSouthPath = FindUnique(central.gameObject, "PB_ENV_Path_Paving_NS_8x30");
            var eastWestPath = FindUnique(central.gameObject, "PB_ENV_Path_Paving_EW_30x8");
            Require(CalculateRendererBounds(northSouthPath.gameObject).size.x >= 6f,
                "CentralPlayArea north/south exit path is narrower than 6m.");
            Require(CalculateRendererBounds(eastWestPath.gameObject).size.z >= 6f,
                "CentralPlayArea east/west exit path is narrower than 6m.");

            var exitCorridors = new[]
            {
                new RectXZ(-3f, 3f, 9f, 15f, "north"),
                new RectXZ(-3f, 3f, -15f, -9f, "south"),
                new RectXZ(9f, 15f, -3f, 3f, "east"),
                new RectXZ(-15f, -9f, -3f, 3f, "west")
            };
            foreach (var corridor in exitCorridors)
            foreach (var bounds in blockerBounds)
                Require(!corridor.Intersects(bounds, origin),
                    $"CentralPlayArea {corridor.Name} 6m exit corridor is obstructed by a high/blocking prop.");

            var structuralRing = central.GetComponentsInChildren<CollectibleAuthoring>(true)
                .Where(collectible => collectible.definition != null &&
                                      collectible.definition.collectibleClass == CollectibleClass.Structural)
                .Select(collectible => new
                {
                    Collectible = collectible,
                    PivotRadius = HorizontalDistance(origin, collectible.transform.position),
                    Bounds = CalculateRendererBounds(collectible.gameObject)
                })
                .Where(entry => entry.PivotRadius >= 7f && entry.PivotRadius <= 10f)
                .ToArray();
            Require(structuralRing.Length >= 3,
                $"CentralPlayArea requires at least 3 Structural collectible pivots at inclusive radius 7-10m; found {structuralRing.Length}.");
            foreach (var entry in structuralRing)
            foreach (var corridor in exitCorridors)
                Require(!corridor.Intersects(entry.Bounds, origin),
                    $"Low Structural ring object {entry.Collectible.name} intersects the {corridor.Name} 6m exit corridor.");

            var starterCollectibles = central.GetComponentsInChildren<CollectibleAuthoring>(true)
                .Count(collectible => HorizontalDistance(origin, collectible.transform.position) <= 5f);
            Require(starterCollectibles >= 8,
                $"CentralPlayArea must retain at least 8 starter collectibles inside 5m; found {starterCollectibles}.");

            var ringSummary = string.Join(", ", structuralRing
                .OrderBy(entry => entry.Collectible.name, StringComparer.Ordinal)
                .Select(entry =>
                    $"{entry.Collectible.name}@{entry.PivotRadius:F2}m/boundsXZ={entry.Bounds.size.x:F2}x{entry.Bounds.size.z:F2}m"));
            evidence?.Add($"CentralPlayArea PASS: 18m plaza/open circle; exact permitted lagoon infrastructure is one visual-only water plane pivot={permittedLagoonPivotRadius:F2}m/clearance={permittedLagoonClearance:F2}m and one low traversable bridge pivot={permittedBridgePivotRadius:F2}m/clearance={permittedBridgeClearance:F2}m/aligned collider; all remaining high/blocking renderer clearance min={minimumClearance:F2}m; four 6m exits clear; starterCollectibles={starterCollectibles}; lowStructuralRing={structuralRing.Length} [{ringSummary}]");
        }

        private static void ValidateSavedGameplayComposition(SceneBindings bindings, List<string> evidence)
        {
            var camera = bindings.gameplayCamera;
            Require(camera != null && camera.orthographic, "Saved gameplay camera is missing or not orthographic.");
            Require(camera.orthographicSize >= 14f && camera.orthographicSize <= 17.5f,
                $"Saved gameplay camera orthographic size must be 14-17.5; found {camera.orthographicSize:F2}.");

            var playerBounds = CalculateRendererBounds(bindings.playerScaleReference.gameObject);
            var playerDiameter = Mathf.Max(playerBounds.size.x, playerBounds.size.z);
            Require(Mathf.Abs(playerDiameter - 1.4f) <= 0.02f,
                $"Player scale reference must measure 1.4m in XZ; found {playerDiameter:F3}m.");
            var playerDesignPixels = playerDiameter * 640f / (2f * camera.orthographicSize);
            Require(playerDesignPixels >= 28f - 0.01f && playerDesignPixels <= 36f + 0.01f,
                $"Player scale reference must resolve to 28-36 px at 640 portrait height; found {playerDesignPixels:F2}px.");

            var nearestCollectible = bindings.districtRoots
                .SelectMany(root => root.GetComponentsInChildren<CollectibleAuthoring>(true))
                .Min(collectible => HorizontalDistance(bindings.playerScaleReference.position, collectible.transform.position));
            Require(nearestCollectible >= 2.2f,
                $"Player scale reference is not visually isolated; nearest collectible pivot is {nearestCollectible:F2}m away.");

            var previousAspect = camera.aspect;
            camera.aspect = 360f / 640f;
            try
            {
                var playerRect = ProjectBounds(camera, playerBounds, 360, 640);
                Require(IsInsideFrame(playerRect, 360, 640), "Player scale reference is clipped in saved 360x640 gameplay framing.");

                var ferrisBounds = CalculateRendererBounds(bindings.ferrisWheelLandmark.gameObject);
                var ferrisRect = ProjectBounds(camera, ferrisBounds, 360, 640);
                Require(IsInsideFrame(ferrisRect, 360, 640), "Ferris Wheel is clipped in saved 360x640 gameplay framing.");
                var ferrisFrameFraction = ferrisRect.width * ferrisRect.height / (360f * 640f);
                Require(ferrisFrameFraction <= 0.20f,
                    $"Ferris Wheel projected AABB exceeds 20% of portrait frame: {ferrisFrameFraction:P1}.");

                evidence?.Add($"Gameplay composition PASS: ortho={camera.orthographicSize:F1}; player={playerDiameter:F2}m/{playerDesignPixels:F1}px; nearest collectible={nearestCollectible:F2}m; Ferris full-frame AABB={ferrisFrameFraction:P1}");
            }
            finally
            {
                camera.aspect = previousAspect;
            }
        }

        private static List<SerializedBuildSettingsScene> ReadSerializedBuildSettingsScenes()
        {
            var path = Path.GetFullPath("ProjectSettings/EditorBuildSettings.asset");
            Require(File.Exists(path), $"Editor build settings file is missing: {path}");

            var result = new List<SerializedBuildSettingsScene>();
            string currentPath = null;
            var inScenes = false;
            foreach (var rawLine in File.ReadLines(path))
            {
                var line = rawLine.Trim();
                if (line == "m_Scenes:")
                {
                    inScenes = true;
                    continue;
                }
                if (!inScenes) continue;
                if (line.StartsWith("m_configObjects:", StringComparison.Ordinal)) break;
                if (line.StartsWith("path:", StringComparison.Ordinal))
                {
                    currentPath = line.Substring("path:".Length).Trim();
                    continue;
                }
                if (line.StartsWith("guid:", StringComparison.Ordinal) && currentPath != null)
                {
                    result.Add(new SerializedBuildSettingsScene(
                        currentPath,
                        line.Substring("guid:".Length).Trim()));
                    currentPath = null;
                }
            }

            return result;
        }

        private static bool IsWrapperInstanceRoot(GameObject gameObject)
        {
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(gameObject)) return false;
            var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(gameObject);
            if (string.IsNullOrEmpty(path)) return false;
            return path.StartsWith("Assets/PolarityBrawl/Prefabs/Collectibles/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/PolarityBrawl/Prefabs/Environment/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/PolarityBrawl/Prefabs/Landmarks/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/PolarityBrawl/Prefabs/Presentation/", StringComparison.Ordinal);
        }

        private static bool IsYughuesInstanceRoot(GameObject gameObject)
        {
            if (!PrefabUtility.IsAnyPrefabInstanceRoot(gameObject)) return false;
            var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(gameObject);
            return YughuesWrapperPaths.Contains(path, StringComparer.Ordinal);
        }

        private static int EstimateGameplayCameraDrawCalls(Scene scene, out int totalRendererSlots, out int frustumRenderers, out int visibleLodGroups)
        {
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true)).Single(candidate => candidate.enabled);
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.gameObject.CompareTag("EditorOnly"))
                .ToArray();
            totalRendererSlots = renderers.Sum(MaterialSlotCount);

            var lodRenderers = new HashSet<Renderer>();
            var drawCalls = 0;
            visibleLodGroups = 0;
            foreach (var lodGroup in roots.SelectMany(root => root.GetComponentsInChildren<LODGroup>(true))
                         .Where(group => group.enabled && group.gameObject.activeInHierarchy))
            {
                var levels = lodGroup.GetLODs();
                foreach (var renderer in levels.SelectMany(level => level.renderers).Where(renderer => renderer != null))
                    lodRenderers.Add(renderer);
                var groupRenderers = levels.SelectMany(level => level.renderers).Where(renderer => renderer != null).ToArray();
                if (groupRenderers.Length == 0) continue;
                var bounds = groupRenderers[0].bounds;
                foreach (var renderer in groupRenderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
                if (!GeometryUtility.TestPlanesAABB(planes, bounds)) continue;
                visibleLodGroups++;
                drawCalls += levels.Length == 0
                    ? 0
                    : levels.Max(level => level.renderers.Where(renderer => renderer != null).Sum(MaterialSlotCount));
            }

            frustumRenderers = 0;
            foreach (var renderer in renderers)
            {
                if (lodRenderers.Contains(renderer) || !GeometryUtility.TestPlanesAABB(planes, renderer.bounds)) continue;
                frustumRenderers++;
                drawCalls += MaterialSlotCount(renderer);
            }
            return drawCalls;
        }

        private static int MaterialSlotCount(Renderer renderer)
        {
            return Mathf.Max(1, renderer.sharedMaterials.Length);
        }

        private static bool ApproximatelyOne(Vector3 value)
        {
            return Mathf.Abs(value.x - 1f) < 0.0001f &&
                   Mathf.Abs(value.y - 1f) < 0.0001f &&
                   Mathf.Abs(value.z - 1f) < 0.0001f;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                   !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                   !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private static Transform FindUnique(GameObject hierarchyRoot, string objectName)
        {
            var matches = hierarchyRoot.GetComponentsInChildren<Transform>(true)
                .Where(transform => transform.name == objectName)
                .ToArray();
            Require(matches.Length == 1,
                $"Expected exactly one '{objectName}' below {hierarchyRoot.name}; found {matches.Length}.");
            return matches[0];
        }

        private static Bounds CalculateRendererBounds(GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            Require(renderers.Length > 0, $"Object has no renderers: {GetHierarchyPath(target.transform)}");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            Require(IsFinite(bounds.center) && IsFinite(bounds.size),
                $"Object has invalid renderer bounds: {GetHierarchyPath(target.transform)}");
            return bounds;
        }

        private static float DistanceFromPointToBoundsXZ(Vector3 point, Bounds bounds)
        {
            var dx = Mathf.Max(Mathf.Abs(bounds.center.x - point.x) - bounds.extents.x, 0f);
            var dz = Mathf.Max(Mathf.Abs(bounds.center.z - point.z) - bounds.extents.z, 0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z).magnitude;
        }

        private static Rect ProjectBounds(Camera camera, Bounds bounds, int width, int height)
        {
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in BoundsCorners(bounds))
            {
                var viewport = camera.WorldToViewportPoint(corner);
                Require(viewport.z > 0f, "Saved gameplay camera has a focal bounds corner behind the camera.");
                var pixel = new Vector2(viewport.x * width, viewport.y * height);
                min = Vector2.Min(min, pixel);
                max = Vector2.Max(max, pixel);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static IEnumerable<Vector3> BoundsCorners(Bounds bounds)
        {
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
                yield return bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
        }

        private static bool IsInsideFrame(Rect rect, int width, int height)
        {
            return rect.xMin >= 0f && rect.yMin >= 0f && rect.xMax <= width && rect.yMax <= height;
        }

        private static bool IsValidNonzeroGuid(string value)
        {
            return value != null && value.Length == 32 && value.Any(character => character != '0') && value.All(Uri.IsHexDigit);
        }

        private static IEnumerable<string> EnumerateProtectedAssets()
        {
            var roots = new[]
            {
                "Assets/PolarityBrawl/Scenes",
                "Assets/PolarityBrawl/Prefabs/World/Chunks",
                "Assets/PolarityBrawl/Prefabs/Collectibles",
                "Assets/PolarityBrawl/Prefabs/Environment",
                "Assets/PolarityBrawl/Prefabs/Landmarks",
                "Assets/PolarityBrawl/Settings"
            };
            foreach (var root in roots)
            {
                var absolute = Path.GetFullPath(root);
                if (!Directory.Exists(absolute)) continue;
                foreach (var path in Directory.GetFiles(absolute, "*", SearchOption.AllDirectories))
                {
                    if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                    yield return Path.GetRelativePath(Directory.GetCurrentDirectory(), path).Replace('\\', '/');
                }
            }
        }

        private static string GetEvidenceDirectory()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../../docs/unity-migration/evidence/wave-01-upright-ground-ab"));
        }

        private static string Sha256(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return HexDigest(sha.ComputeHash(stream));
        }

        private static string HexDigest(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static string GetHierarchyPath(Transform transform)
        {
            var parts = new Stack<string>();
            while (transform != null)
            {
                parts.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", parts);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private enum SemanticPose
        {
            UprightPalm,
            UprightUmbrella,
            FlatTowel,
            FlatSurfboard,
            UprightFerris
        }

        private sealed class SemanticWrapperContract
        {
            public string WrapperPath { get; }
            public string SourcePath { get; }
            public Quaternion ExpectedModelRotation { get; }
            public SemanticPose Pose { get; }

            public SemanticWrapperContract(string wrapperPath, string sourcePath, Quaternion expectedModelRotation, SemanticPose pose)
            {
                WrapperPath = wrapperPath;
                SourcePath = sourcePath;
                ExpectedModelRotation = expectedModelRotation;
                Pose = pose;
            }
        }

        private sealed class SerializedBuildSettingsScene
        {
            public string Path { get; }
            public string Guid { get; }

            public SerializedBuildSettingsScene(string path, string guid)
            {
                Path = path;
                Guid = guid;
            }
        }

        private readonly struct RectXZ
        {
            private readonly float minX;
            private readonly float maxX;
            private readonly float minZ;
            private readonly float maxZ;

            public string Name { get; }

            public RectXZ(float minX, float maxX, float minZ, float maxZ, string name)
            {
                this.minX = minX;
                this.maxX = maxX;
                this.minZ = minZ;
                this.maxZ = maxZ;
                Name = name;
            }

            public bool Intersects(Bounds worldBounds, Vector3 origin)
            {
                var localMinX = worldBounds.min.x - origin.x;
                var localMaxX = worldBounds.max.x - origin.x;
                var localMinZ = worldBounds.min.z - origin.z;
                var localMaxZ = worldBounds.max.z - origin.z;
                return localMaxX > minX && localMinX < maxX && localMaxZ > minZ && localMinZ < maxZ;
            }
        }
    }
}
