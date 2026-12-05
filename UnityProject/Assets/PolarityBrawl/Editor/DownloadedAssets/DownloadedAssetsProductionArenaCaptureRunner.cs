using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Reproducible, editor-only evidence renderer. It never saves its temporary cameras, floor, layer
    /// changes, or collider wires. Every item frame is a source/saved-instance/collider triptych.
    /// </summary>
    public static class DownloadedAssetsProductionArenaCaptureRunner
    {
        private const int EvidenceLayer = 30;
        private const int PanelWidth = 600;
        private const int PanelHeight = 600;
        private const float SupportTopY = 0.12f;
        private static readonly Color SceneBackground = new Color32(166, 202, 222, 255);
        private static readonly Color SourceBackground = new Color32(222, 232, 224, 255);
        private static readonly Color GroundColor = new Color32(168, 201, 218, 255);
        private static readonly Color WireColor = new Color32(255, 67, 113, 255);
        private static readonly string[] PackageIds =
            { "PKG-SKYDEN", "PKG-PALMOV", "PKG-VEN", "PKG-AWBM", "PKG-FLORESWA" };

        [MenuItem("Polarity Brawl/Downloaded Assets/Capture Production Arena Survey")]
        public static void CaptureSurvey() => Capture(false);

        [MenuItem("Polarity Brawl/Downloaded Assets/Capture Full 421-Item Evidence")]
        public static void CaptureFullEvidence() => Capture(true);

        [MenuItem("Polarity Brawl/Downloaded Assets/Finalize Browser Runtime Evidence")]
        public static void FinalizeBrowserRuntimeEvidence()
        {
            var root = OutputRoot();
            var manifestPath = Path.Combine(root, "DAPA_CaptureManifest.json");
            Require(File.Exists(manifestPath), "Full capture manifest is missing.");
            var manifest = JsonUtility.FromJson<CaptureManifest>(
                File.ReadAllText(manifestPath, Encoding.UTF8));
            Require(manifest != null && manifest.scope == "full-421-item-evidence" &&
                    manifest.itemFrameCount == 421 && manifest.items != null && manifest.items.Length == 421,
                "Browser finalization requires the complete 421-item capture manifest.");

            var branch = Git("rev-parse", "--abbrev-ref", "HEAD");
            var head = Git("rev-parse", "HEAD");
            Require(string.IsNullOrEmpty(Git("status", "--porcelain")),
                "Browser evidence must be finalized from a clean immutable candidate.");
            Require(manifest.branch == branch && manifest.candidateHead == head && manifest.workingTreeClean,
                "Full editor capture provenance does not match the current clean candidate.");

            var buildReceiptPath = BuildReceiptPath();
            Require(File.Exists(buildReceiptPath), "Normal WebGL build receipt is missing.");
            var build = JsonUtility.FromJson<BuildProvenance>(
                File.ReadAllText(buildReceiptPath, Encoding.UTF8));
            Require(build != null && build.result == "Succeeded" && !build.developmentBuild &&
                    build.debugParameters == "NONE" && build.acceptanceParameters == "NONE" &&
                    build.branch == branch && build.candidateHead == head && build.workingTreeCleanAtBuildStart,
                "Normal WebGL receipt is not bound to the current clean immutable candidate.");

            var runtimeFolder = Path.Combine(root, "runtime");
            Require(Directory.Exists(runtimeFolder), "Browser runtime evidence folder is missing.");
            foreach (var requirement in RuntimeFrameRequirements)
            {
                var path = Path.Combine(runtimeFolder, requirement.fileName);
                Require(File.Exists(path), "Required browser frame is missing: " + requirement.fileName);
                RequirePngDimensions(path, requirement.width, requirement.height);
            }

            var runtimePaths = Directory.GetFiles(runtimeFolder, "*", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(".DS_Store", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Require(runtimePaths.Length >= RuntimeFrameRequirements.Length &&
                    runtimePaths.All(path => new FileInfo(path).Length > 0),
                "Browser runtime evidence contains missing or empty files.");
            var files = (manifest.files ?? Array.Empty<CaptureFile>())
                .Where(item => item.kind != "browser-runtime").ToList();
            files.AddRange(runtimePaths.Select(path => new CaptureFile
            {
                relativePath = Path.GetRelativePath(root, path).Replace('\\', '/'),
                sizeBytes = new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture),
                sha256 = Sha256(path),
                kind = "browser-runtime"
            }));

            manifest.generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            manifest.buildReceipt = buildReceiptPath;
            manifest.buildReceiptSha256 = Sha256(buildReceiptPath);
            manifest.runtimeEvidenceFileCount = runtimePaths.Length;
            manifest.runtimeFrameCount = runtimePaths.Count(path =>
                path.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
            manifest.ordinaryProductionControlsOnly = true;
            manifest.debugOrAcceptanceParametersUsed = false;
            manifest.files = files.ToArray();
            Require(manifest.files.All(item =>
                    File.Exists(Path.Combine(root, item.relativePath)) &&
                    Sha256(Path.Combine(root, item.relativePath)) == item.sha256),
                "Capture manifest contains a missing file or stale SHA-256.");
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
            var manifestSha = Sha256(manifestPath);
            File.WriteAllText(manifestPath + ".sha256",
                manifestSha + "  DAPA_CaptureManifest.json\n", new UTF8Encoding(false));
            Debug.Log("PB DAPA BROWSER RUNTIME EVIDENCE FINALIZE PASS\n" +
                      $"branch={branch}\ncandidateHead={head}\nruntimeFiles={runtimePaths.Length}" +
                      $"\nruntimeFrames={manifest.runtimeFrameCount}\nmanifestSha256={manifestSha}");
        }

        private static readonly RuntimeFrameRequirement[] RuntimeFrameRequirements =
        {
            new RuntimeFrameRequirement("DAPA_Runtime_Home_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_SoloHud_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_PauseMenu_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_Controls_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_GhostHud_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_Home_TabletViewport_1024x1366.png", 1024, 1366),
            new RuntimeFrameRequirement("DAPA_Runtime_SoloHud_TabletViewport_1024x1366.png", 1024, 1366),
            new RuntimeFrameRequirement("DAPA_Runtime_PauseMenu_TabletViewport_1024x1366.png", 1024, 1366),
            new RuntimeFrameRequirement("DAPA_Runtime_Controls_TabletViewport_1024x1366.png", 1024, 1366),
            new RuntimeFrameRequirement("DAPA_Runtime_GhostHud_TabletViewport_1024x1366.png", 1024, 1366),
            new RuntimeFrameRequirement("DAPA_Runtime_Home_MobileViewport_390x844.png", 390, 844),
            new RuntimeFrameRequirement("DAPA_Runtime_SoloHud_MobileViewport_390x844.png", 390, 844),
            new RuntimeFrameRequirement("DAPA_Runtime_PauseMenu_MobileViewport_390x844.png", 390, 844),
            new RuntimeFrameRequirement("DAPA_Runtime_Controls_MobileViewport_390x844.png", 390, 844),
            new RuntimeFrameRequirement("DAPA_Runtime_GhostHud_MobileViewport_390x844.png", 390, 844),
            new RuntimeFrameRequirement("DAPA_Runtime_EdgeWest_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_EdgeNorth_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_EdgeEast_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_EdgeSouth_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_IMP01_Before_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_IMP01_AfterClear_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_IMP01_Replenished_Desktop_1440x900.png", 1440, 900),
            new RuntimeFrameRequirement("DAPA_Runtime_IMP01_Recapture_Desktop_1440x900.png", 1440, 900)
        };

        private static void RequirePngDimensions(string path, int expectedWidth, int expectedHeight)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Require(ImageConversion.LoadImage(texture, File.ReadAllBytes(path), true),
                    "Unable to decode browser PNG: " + path);
                Require(texture.width == expectedWidth && texture.height == expectedHeight,
                    $"Browser frame {Path.GetFileName(path)} is {texture.width}x{texture.height}; " +
                    $"expected {expectedWidth}x{expectedHeight}.");
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static void Capture(bool includeItems)
        {
            DownloadedAssetsProductionArenaValidationRunner.ValidateSavedProductionArenaInternal(false);
            var scenePath = DownloadedAssetsProductionArenaBaker.ScenePath;
            var diskScenePath = AbsoluteAssetPath(scenePath);
            var sceneShaBefore = Sha256(diskScenePath);
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded && !scene.isDirty,
                "Capture requires the clean saved production scene.");
            var generatedRoot = scene.GetRootGameObjects().Single(item =>
                item.name == DownloadedAssetsProductionArenaBaker.GeneratedRootName);
            var markers = generatedRoot.GetComponentsInChildren<DownloadedAssetPlacementMarker>(true)
                .OrderBy(item => item.Ordinal).ToArray();
            Require(markers.Length == 421 && markers.Select(item => item.Ordinal)
                    .SequenceEqual(Enumerable.Range(1, 421)),
                "Capture requires the exact 421 marker sequence.");

            var receipt = ReadProductionReceipt();
            Require(receipt.placements.Length == 421,
                "Capture requires the exact 421-row production receipt.");
            var priorities = ReadProofPriorities();
            var root = OutputRoot();
            CleanOutputRoot(root);
            var surveyFolder = Path.Combine(root, "survey");
            var itemFolder = Path.Combine(root, "items");
            Directory.CreateDirectory(surveyFolder);
            if (includeItems) Directory.CreateDirectory(itemFolder);

            var files = new List<CaptureFile>();
            var itemRows = new List<ItemMapping>(421);
            var actualCamera = CreateCamera(scene, ~0, SceneBackground, "DAPA_EvidenceCamera");
            var groundMaterial = NewMaterial("Universal Render Pipeline/Lit", GroundColor);
            var wireMaterial = NewWireMaterial();
            var ground = CreateGround(scene, groundMaterial, "DAPA_EvidenceGround");
            ground.SetActive(false);
            Scene previewScene = default;
            Camera previewCamera = null;
            GameObject previewGround = null;
            Material previewGroundMaterial = null;
            GameObject previewLight = null;
            try
            {
                var importedBounds = RendererBounds(markers.SelectMany(MarkerRenderers));
                PrimeHighCardinalitySrpBatches(actualCamera, importedBounds);
                var overviewPath = Path.Combine(surveyFolder, "DAPA_Overview_1440x900.png");
                var overview = CaptureTexture(actualCamera, 1440, 900);
                try
                {
                    AnnotateSingle(overview,
                        "SAVED PRODUCTION ARENA 421 IMPORTED PLUS 58 PRESERVED",
                        "34 SEMANTIC CLUSTERS 20 ROUTES SPAWN CORRIDOR CLEAR");
                    WritePng(overview, overviewPath, root, "overview", files);
                }
                finally { Object.DestroyImmediate(overview); }

                CaptureSavedGameplayCamera(scene, surveyFolder, root, files);

                CaptureOverviewLayers(actualCamera, ground, markers, importedBounds, surveyFolder,
                    root, files);

                foreach (var package in PackageIds)
                {
                    CapturePackageWithSupport(actualCamera, markers, importedBounds, package,
                        surveyFolder, root, files);
                }

                actualCamera.cullingMask = 1 << EvidenceLayer;
                foreach (var package in PackageIds)
                {
                    var selection = markers.Where(item => item.PackageId == package).ToArray();
                    var path = Path.Combine(surveyFolder, $"DAPA_Package_{package}_1440x900.png");
                    CaptureSelection(actualCamera, ground, selection, path, root,
                        $"SAVED PACKAGE {package}  DIRECT CONNECTED PREFABS {selection.Length}", files);
                }
                for (var routeIndex = 1; routeIndex <= 20; routeIndex++)
                {
                    var route = $"IMP-{routeIndex:00}";
                    var selection = markers.Where(item => item.RouteMicroScene == route).ToArray();
                    var path = Path.Combine(surveyFolder, $"DAPA_Route_{route}_1440x900.png");
                    if (routeIndex == 10)
                    {
                        CaptureSplitRoute(actualCamera, ground, selection, path, root,
                            $"SAVED ROUTE {route}  EXACT INSTANCES {selection.Length}", files);
                    }
                    else
                    {
                        CaptureSelection(actualCamera, ground, selection, path, root,
                            $"SAVED ROUTE {route}  EXACT INSTANCES {selection.Length}", files);
                    }
                }

                if (includeItems)
                {
                    var buildReceipt = BuildReceiptPath();
                    Require(File.Exists(buildReceipt),
                        "Full evidence requires the normal production WebGL build receipt first.");
                    // Camera.Render under URP/Metal does not submit PreviewScene renderers in
                    // batch mode, producing a misleading empty source panel. A temporary additive
                    // scene is still fully isolated and unsaved, while participating in the normal
                    // SRP render loop used by the saved-scene panels.
                    previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                        NewSceneMode.Additive);
                    previewCamera = CreateCamera(previewScene, 1 << EvidenceLayer,
                        SourceBackground, "DAPA_SourceEvidenceCamera");
                    previewGroundMaterial = NewMaterial("Universal Render Pipeline/Lit", GroundColor);
                    previewGround = CreateGround(previewScene, previewGroundMaterial, "DAPA_SourceGround");
                    previewLight = CreatePreviewLight(previewScene);

                    foreach (var marker in markers)
                    {
                        var production = receipt.placements[marker.Ordinal - 1];
                        Require(production.ordinal == marker.Ordinal &&
                                production.sourceGuid == marker.SourceGuid &&
                                production.sourcePath == marker.SourceAssetPath,
                            "Capture marker/receipt identity mismatch at DAPA-" + marker.Ordinal);
                        var sourcePanel = CaptureSourcePanel(marker, previewScene, previewCamera, previewGround);
                        Texture2D currentPanel = null;
                        Texture2D colliderPanel = null;
                        try
                        {
                            CaptureCurrentPanels(marker, actualCamera, ground, wireMaterial,
                                out currentPanel, out colliderPanel);
                            var triptych = Combine(sourcePanel, currentPanel, colliderPanel);
                            try
                            {
                                AnnotateTriptych(triptych, marker, production, priorities[marker.Ordinal]);
                                var name = $"DAPA-{marker.Ordinal:000}_{marker.PackageId}_{marker.SourceGuid.Substring(0, 8)}_" +
                                           "Source_Current_Collider_1800x600.png";
                                var path = Path.Combine(itemFolder, name);
                                var file = WritePng(triptych, path, root, "item-triptych", files);
                                var box = marker.GetComponent<BoxCollider>();
                                var visualBounds = RendererBounds(MarkerRenderers(marker));
                                itemRows.Add(new ItemMapping
                                {
                                    ordinal = marker.Ordinal,
                                    dapaId = $"DAPA-{marker.Ordinal:000}",
                                    stableInstanceId = marker.GetComponent<RuntimeCollectibleBody>().StableInstanceId,
                                    packageId = marker.PackageId,
                                    sourceGuid = marker.SourceGuid,
                                    sourceFile = marker.SourceAssetPath,
                                    connectedSceneInstance = HierarchyPath(marker.transform.Find("VisualPivot/SourceVisual")),
                                    wrapperPath = HierarchyPath(marker.transform),
                                    groupId = marker.RouteMicroScene,
                                    semanticCluster = marker.SemanticCluster,
                                    compositionLayer = marker.CompositionLayer,
                                    proofPriority = priorities[marker.Ordinal],
                                    screenshot = file.relativePath,
                                    screenshotSha256 = file.sha256,
                                    sourceVisualLocalEuler = marker.SourceVisualLocalEuler,
                                    visualLiftMetres = marker.VisualLift,
                                    rendererBounds = marker.NormalizedRendererDimensions,
                                    colliderBounds = box.size,
                                    colliderBottomWorldY = box.bounds.min.y,
                                    visualBottomWorldY = visualBounds.min.y,
                                    connectedPrefab = PrefabUtility.GetPrefabInstanceStatus(
                                        marker.transform.Find("VisualPivot/SourceVisual").gameObject) ==
                                        PrefabInstanceStatus.Connected,
                                    sourcePanel = "left",
                                    savedInstancePanel = "center",
                                    colliderOverlayPanel = "right"
                                });
                            }
                            finally { Object.DestroyImmediate(triptych); }
                        }
                        finally
                        {
                            Object.DestroyImmediate(sourcePanel);
                            if (currentPanel != null) Object.DestroyImmediate(currentPanel);
                            if (colliderPanel != null) Object.DestroyImmediate(colliderPanel);
                        }
                    }
                }

                var gitBranch = Git("rev-parse", "--abbrev-ref", "HEAD");
                var gitHead = Git("rev-parse", "HEAD");
                var gitStatus = Git("status", "--porcelain");
                var buildReceiptPath = BuildReceiptPath();
                var manifest = new CaptureManifest
                {
                    schema = "pb-dapa-correction-capture-v2",
                    generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    scope = includeItems ? "full-421-item-evidence" : "survey",
                    branch = gitBranch,
                    candidateHead = gitHead,
                    workingTreeClean = string.IsNullOrEmpty(gitStatus),
                    scene = scenePath,
                    sceneSha256 = sceneShaBefore,
                    productionReceiptSha256 = Sha256(AbsoluteAssetPath(
                        DownloadedAssetsProductionArenaBaker.ReceiptPath)),
                    mappingSha256 = receipt.mappingSha256,
                    correctionLevelPlanSha256 = DownloadedAssetsProductionArenaBaker.CorrectionLevelPlanSha256,
                    correctionAssetPlanSha256 = DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanSha256,
                    buildReceipt = File.Exists(buildReceiptPath) ? buildReceiptPath : string.Empty,
                    buildReceiptSha256 = File.Exists(buildReceiptPath) ? Sha256(buildReceiptPath) : string.Empty,
                    itemFrameCount = itemRows.Count,
                    majorItemFrameCount = itemRows.Count(item => item.proofPriority == "P0" ||
                                                                 item.proofPriority == "P1"),
                    surveyFrameCount = files.Count(item => item.kind != "item-triptych"),
                    tabletAndMobileAreBrowserViewportsNotSimulators = true,
                    vendorPackages = receipt.vendorPackages.Select(item => new PackageHash
                    {
                        packageId = item.packageId,
                        sourceRoot = item.sourceRoot,
                        sourcePrefabCount = item.sourcePrefabCount,
                        vendorTreeSha256 = item.vendorTreeSha256,
                        byteIdenticalToDonorCandidate = item.byteIdenticalToDonorCandidate
                    }).ToArray(),
                    items = itemRows.ToArray(),
                    files = files.ToArray()
                };
                Require(!includeItems || manifest.itemFrameCount == 421 &&
                        manifest.majorItemFrameCount == 170 && manifest.files.All(item =>
                            File.Exists(Path.Combine(root, item.relativePath)) &&
                            Sha256(Path.Combine(root, item.relativePath)) == item.sha256),
                    "Full capture mapping/file hash coverage is incomplete.");
                var manifestPath = Path.Combine(root, "DAPA_CaptureManifest.json");
                File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
                var manifestSha = Sha256(manifestPath);
                File.WriteAllText(manifestPath + ".sha256",
                    manifestSha + "  DAPA_CaptureManifest.json\n", new UTF8Encoding(false));
            }
            finally
            {
                if (previewScene.IsValid()) EditorSceneManager.CloseScene(previewScene, true);
                if (previewCamera != null) Object.DestroyImmediate(previewCamera.gameObject);
                if (previewGround != null) Object.DestroyImmediate(previewGround);
                if (previewLight != null) Object.DestroyImmediate(previewLight);
                if (previewGroundMaterial != null) Object.DestroyImmediate(previewGroundMaterial);
                Object.DestroyImmediate(actualCamera.gameObject);
                Object.DestroyImmediate(ground);
                Object.DestroyImmediate(groundMaterial);
                Object.DestroyImmediate(wireMaterial);
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                Require(scene.IsValid() && scene.isLoaded && !scene.isDirty &&
                        Sha256(diskScenePath) == sceneShaBefore,
                    "Evidence capture changed the saved production scene.");
            }
            Debug.Log($"PB DAPA {(includeItems ? "FULL 421-ITEM" : "SURVEY")} CAPTURE PASS\n" +
                      $"output={root}\nsceneSha256={sceneShaBefore}\nfiles={files.Count}\nitems={itemRows.Count}");
        }

        private static void CaptureSavedGameplayCamera(Scene scene, string surveyFolder, string root,
            ICollection<CaptureFile> files)
        {
            var bindings = scene.GetRootGameObjects().SelectMany(item =>
                item.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            Require(bindings.gameplayCamera != null, "Saved gameplay camera is missing.");
            CaptureAnnotated(bindings.gameplayCamera, 1440, 900,
                Path.Combine(surveyFolder, "DAPA_SavedGameplayCamera_1440x900.png"), root,
                "SAVED GAMEPLAY CAMERA AT PRODUCTION SPAWN",
                "EDITOR STOPPED FRAME  UI CAPTURED SEPARATELY IN ORDINARY WEBGL", "survey", files);
        }

        private static void CapturePackageWithSupport(Camera camera,
            IReadOnlyCollection<DownloadedAssetPlacementMarker> markers, Bounds importedBounds,
            string packageId, string surveyFolder, string root, ICollection<CaptureFile> files)
        {
            var hidden = markers.Where(item => item.PackageId != packageId).ToArray();
            var states = SetEvidenceLayer(hidden);
            try
            {
                camera.cullingMask = ~(1 << EvidenceLayer);
                FrameCamera(camera, importedBounds, 1440f / 900f,
                    new Vector3(-1f, 1.08f, -1f), 1.18f);
                CaptureAnnotated(camera, 1440, 900,
                    Path.Combine(surveyFolder, $"DAPA_Composition_{packageId}_1440x900.png"), root,
                    $"PRODUCTION SUPPORT PLUS {packageId}",
                    "OTHER IMPORTED PACKAGES HIDDEN ONLY BY EVIDENCE CAMERA LAYER", "survey", files);
            }
            finally
            {
                camera.cullingMask = ~0;
                RestoreLayers(states);
            }
        }

        private static void CaptureOverviewLayers(Camera camera, GameObject ground,
            IReadOnlyCollection<DownloadedAssetPlacementMarker> markers, Bounds importedBounds,
            string surveyFolder, string root, ICollection<CaptureFile> files)
        {
            var states = SetEvidenceLayer(markers);
            try
            {
                camera.cullingMask = 1 << EvidenceLayer;
                PositionGround(ground, importedBounds);
                ground.SetActive(true);
                FrameCamera(camera, importedBounds, 1440f / 900f,
                    new Vector3(-1f, 1.08f, -1f), 1.18f);
                CaptureAnnotated(camera, 1440, 900,
                    Path.Combine(surveyFolder, "DAPA_ImportedLayout_1440x900.png"), root,
                    "SAVED IMPORTED LAYOUT 421 DIRECT PREFAB INSTANCES",
                    "PRODUCTION POSITIONS WITH ARENA SUPPORT HIDDEN", "survey", files);

                ground.SetActive(false);
                camera.cullingMask = ~(1 << EvidenceLayer);
                CaptureAnnotated(camera, 1440, 900,
                    Path.Combine(surveyFolder, "DAPA_ArenaSupportOnly_1440x900.png"), root,
                    "PRESERVED PRODUCTION ARENA SUPPORT",
                    "IMPORTED PREFABS HIDDEN ONLY BY EVIDENCE CAMERA LAYER", "survey", files);
            }
            finally
            {
                ground.SetActive(false);
                camera.cullingMask = ~0;
                RestoreLayers(states);
            }
        }

        private static void CaptureAnnotated(Camera camera, int width, int height, string path,
            string root, string title, string detail, string kind,
            ICollection<CaptureFile> files)
        {
            var texture = CaptureTexture(camera, width, height);
            try
            {
                AnnotateSingle(texture, title, detail);
                WritePng(texture, path, root, kind, files);
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static void CaptureSelection(Camera camera, GameObject ground,
            IReadOnlyCollection<DownloadedAssetPlacementMarker> markers, string path, string root,
            string label, ICollection<CaptureFile> files)
        {
            Require(markers.Count > 0, "Capture selection is empty: " + label);
            var states = SetEvidenceLayer(markers);
            try
            {
                var bounds = RendererBounds(markers.SelectMany(MarkerRenderers));
                PositionGround(ground, bounds);
                ground.SetActive(true);
                FrameCamera(camera, bounds, 1440f / 900f, new Vector3(-1f, 0.86f, -1f), 1.28f);
                var texture = CaptureTexture(camera, 1440, 900);
                try
                {
                    AnnotateSingle(texture, label,
                        "ACTUAL SAVED INSTANCES  NEIGHBORS HIDDEN ONLY BY EVIDENCE CAMERA LAYER");
                    WritePng(texture, path, root, "survey", files);
                }
                finally { Object.DestroyImmediate(texture); }
            }
            finally
            {
                ground.SetActive(false);
                RestoreLayers(states);
            }
        }

        private static void CaptureSplitRoute(Camera camera, GameObject ground,
            IReadOnlyCollection<DownloadedAssetPlacementMarker> markers, string path, string root,
            string label, ICollection<CaptureFile> files)
        {
            var launchAnchor = markers.Where(item => item.Ordinal == 193).ToArray();
            var mainCluster = markers.Where(item => item.Ordinal != 193).ToArray();
            Require(launchAnchor.Length == 1 && mainCluster.Length == markers.Count - 1,
                "IMP-10 split evidence requires the intact DAPA-193 launch anchor.");
            var left = CaptureSelectionTexture(camera, ground, mainCluster, 720, 900);
            var right = CaptureSelectionTexture(camera, ground, launchAnchor, 720, 900);
            try
            {
                var combined = CombineHorizontal(left, right);
                try
                {
                    AnnotateSingle(combined, label,
                        "WEST CLUSTER AT LEFT  DAPA-193 LAUNCH ANCHOR AT RIGHT  SAME SAVED ROUTE");
                    WritePng(combined, path, root, "survey", files);
                }
                finally { Object.DestroyImmediate(combined); }
            }
            finally
            {
                Object.DestroyImmediate(left);
                Object.DestroyImmediate(right);
            }
        }

        private static Texture2D CaptureSelectionTexture(Camera camera, GameObject ground,
            IReadOnlyCollection<DownloadedAssetPlacementMarker> markers, int width, int height)
        {
            Require(markers.Count > 0, "Split capture selection is empty.");
            var states = SetEvidenceLayer(markers);
            try
            {
                var bounds = RendererBounds(markers.SelectMany(MarkerRenderers));
                PositionGround(ground, bounds);
                ground.SetActive(true);
                FrameCamera(camera, bounds, (float)width / height,
                    new Vector3(-1f, 0.86f, -1f), 1.28f);
                return CaptureTexture(camera, width, height);
            }
            finally
            {
                ground.SetActive(false);
                RestoreLayers(states);
            }
        }

        private static Texture2D CaptureSourcePanel(DownloadedAssetPlacementMarker marker,
            Scene previewScene, Camera camera, GameObject ground)
        {
            var source = PrefabUtility.InstantiatePrefab(marker.SourcePrefab, previewScene) as GameObject;
            Require(source != null, "Unable to instantiate source proof for " + marker.SourceAssetPath);
            try
            {
                source.name = "SourcePrefabEvidence";
                source.transform.SetPositionAndRotation(Vector3.zero,
                    Quaternion.Euler(marker.SourceVisualLocalEuler));
                source.transform.localScale = Vector3.one;
                CopyProductionMaterials(marker, source);
                SetLayerRecursively(source.transform, EvidenceLayer);
                Physics.SyncTransforms();
                var bounds = RendererBounds(source.GetComponentsInChildren<Renderer>(true)
                    .Where(IsEvidenceRenderer));
                source.transform.position += new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
                Physics.SyncTransforms();
                bounds = RendererBounds(source.GetComponentsInChildren<Renderer>(true)
                    .Where(IsEvidenceRenderer));
                PositionGround(ground, bounds);
                ground.SetActive(true);
                FrameCamera(camera, bounds, 1f, new Vector3(-1f, 0.72f, -1f), 1.38f);
                return CaptureTexture(camera, PanelWidth, PanelHeight);
            }
            finally
            {
                ground.SetActive(false);
                Object.DestroyImmediate(source);
            }
        }

        private static void CaptureCurrentPanels(DownloadedAssetPlacementMarker marker,
            Camera camera, GameObject ground, Material wireMaterial,
            out Texture2D current, out Texture2D collider)
        {
            var states = SetEvidenceLayer(new[] { marker });
            GameObject wire = null;
            try
            {
                var bounds = RendererBounds(MarkerRenderers(marker));
                PositionGround(ground, bounds);
                ground.SetActive(true);
                FrameCamera(camera, bounds, 1f, new Vector3(-1f, 0.72f, -1f), 1.38f);
                current = CaptureTexture(camera, PanelWidth, PanelHeight);
                wire = CreateColliderWire(marker.GetComponent<BoxCollider>(), wireMaterial);
                collider = CaptureTexture(camera, PanelWidth, PanelHeight);
            }
            finally
            {
                if (wire != null) Object.DestroyImmediate(wire);
                ground.SetActive(false);
                RestoreLayers(states);
            }
        }

        private static void CopyProductionMaterials(DownloadedAssetPlacementMarker marker, GameObject preview)
        {
            var actual = marker.transform.Find("VisualPivot/SourceVisual");
            Require(actual != null, "Saved SourceVisual is missing for DAPA-" + marker.Ordinal);
            var bySource = actual.GetComponentsInChildren<Renderer>(true).Where(IsEvidenceRenderer)
                .ToDictionary(item => PrefabUtility.GetCorrespondingObjectFromSource(item).GetInstanceID(),
                    item => item.sharedMaterials);
            foreach (var renderer in preview.GetComponentsInChildren<Renderer>(true).Where(IsEvidenceRenderer))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(renderer);
                Material[] materials = null;
                Require(source != null && bySource.TryGetValue(source.GetInstanceID(), out materials),
                    "Preview renderer cannot resolve production material slots: " + renderer.name);
                renderer.sharedMaterials = materials;
            }
        }

        private static LayerState[] SetEvidenceLayer(
            IEnumerable<DownloadedAssetPlacementMarker> markers)
        {
            var transforms = markers.SelectMany(item => item.GetComponentsInChildren<Transform>(true))
                .Distinct().ToArray();
            var states = transforms.Select(item => new LayerState(item, item.gameObject.layer)).ToArray();
            foreach (var transform in transforms) transform.gameObject.layer = EvidenceLayer;
            return states;
        }

        private static void RestoreLayers(IEnumerable<LayerState> states)
        {
            foreach (var state in states)
                if (state.transform != null) state.transform.gameObject.layer = state.layer;
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                transform.gameObject.layer = layer;
        }

        private static IEnumerable<Renderer> MarkerRenderers(DownloadedAssetPlacementMarker marker) =>
            marker.transform.Find("VisualPivot/SourceVisual").GetComponentsInChildren<Renderer>(true)
                .Where(IsEvidenceRenderer);

        private static bool IsEvidenceRenderer(Renderer renderer) =>
            renderer != null && !(renderer is ParticleSystemRenderer) && renderer.enabled &&
            renderer.gameObject.activeInHierarchy;

        private static Bounds RendererBounds(IEnumerable<Renderer> source)
        {
            var renderers = source.ToArray();
            Require(renderers.Length > 0, "Evidence subject has no active renderer.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static Camera CreateCamera(Scene scene, int cullingMask, Color background, string name)
        {
            var cameraObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            cameraObject.layer = EvidenceLayer;
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = background;
            camera.cullingMask = cullingMask;
            camera.allowHDR = false;
            // Evidence fidelity comes from the fixed 600/900 px outputs, not multisampling.
            // Disabling camera MSAA keeps URP's requested sample count identical to the
            // off-screen attachment on Metal during hundreds of consecutive renders.
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 500f;
            return camera;
        }

        private static GameObject CreatePreviewLight(Scene scene)
        {
            var lightObject = new GameObject("DAPA_SourceKeyLight");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            lightObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.05f;
            light.colorTemperature = 5200f;
            light.useColorTemperature = true;
            light.shadows = LightShadows.Soft;
            light.cullingMask = 1 << EvidenceLayer;
            return lightObject;
        }

        private static GameObject CreateGround(Scene scene, Material material, string name)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = name;
            SceneManager.MoveGameObjectToScene(ground, scene);
            ground.layer = EvidenceLayer;
            var collider = ground.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);
            ground.GetComponent<Renderer>().sharedMaterial = material;
            return ground;
        }

        private static void PositionGround(GameObject ground, Bounds subject)
        {
            var horizontal = Mathf.Max(subject.size.x, subject.size.z);
            var size = Mathf.Max(7f, horizontal * 4.2f);
            ground.transform.position = new Vector3(subject.center.x, SupportTopY - 0.04f, subject.center.z);
            ground.transform.rotation = Quaternion.identity;
            ground.transform.localScale = new Vector3(size, 0.08f, size);
        }

        private static void FrameCamera(Camera camera, Bounds bounds, float aspect,
            Vector3 cameraDirection, float padding)
        {
            var focus = new Vector3(bounds.center.x,
                Mathf.Lerp(bounds.min.y, bounds.max.y, 0.46f), bounds.center.z);
            var direction = cameraDirection.normalized;
            camera.transform.position = focus + direction * 120f;
            camera.transform.rotation = Quaternion.LookRotation(focus - camera.transform.position, Vector3.up);
            var right = camera.transform.right;
            var up = camera.transform.up;
            var vertical = 0f;
            var horizontal = 0f;
            foreach (var corner in BoundsCorners(bounds))
            {
                var delta = corner - focus;
                vertical = Mathf.Max(vertical, Mathf.Abs(Vector3.Dot(delta, up)));
                horizontal = Mathf.Max(horizontal, Mathf.Abs(Vector3.Dot(delta, right)));
            }
            camera.aspect = aspect;
            camera.orthographicSize = Mathf.Max(0.45f,
                Mathf.Max(vertical, horizontal / Mathf.Max(0.01f, aspect)) * padding +
                Mathf.Max(0.18f, bounds.size.magnitude * 0.025f));
        }

        private static IEnumerable<Vector3> BoundsCorners(Bounds bounds)
        {
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
                yield return bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
        }

        private static GameObject CreateColliderWire(BoxCollider box, Material material)
        {
            var root = new GameObject("DAPA_ColliderEvidenceWire");
            SceneManager.MoveGameObjectToScene(root, box.gameObject.scene);
            root.layer = EvidenceLayer;
            var corners = new Vector3[8];
            var index = 0;
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
                corners[index++] = box.transform.TransformPoint(box.center +
                    Vector3.Scale(box.size * 0.5f, new Vector3(x, y, z)));
            var edges = new[]
            {
                0,1, 0,2, 0,4, 1,3, 1,5, 2,3, 2,6,
                3,7, 4,5, 4,6, 5,7, 6,7
            };
            var width = Mathf.Max(0.012f, box.bounds.size.magnitude * 0.006f);
            for (var edge = 0; edge < edges.Length; edge += 2)
            {
                var child = new GameObject("Edge");
                child.transform.SetParent(root.transform, false);
                child.layer = EvidenceLayer;
                var line = child.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.SetPosition(0, corners[edges[edge]]);
                line.SetPosition(1, corners[edges[edge + 1]]);
                line.startWidth = width;
                line.endWidth = width;
                line.numCapVertices = 2;
                line.sharedMaterial = material;
                line.startColor = WireColor;
                line.endColor = WireColor;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
            }
            return root;
        }

        private static Material NewMaterial(string shaderName, Color color)
        {
            var shader = Shader.Find(shaderName);
            Require(shader != null && shader.isSupported, "Evidence shader is unavailable: " + shaderName);
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }

        private static Material NewWireMaterial()
        {
            var material = NewMaterial("Universal Render Pipeline/Unlit", WireColor);
            material.renderQueue = (int)RenderQueue.Overlay;
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            if (material.HasProperty("_ZTest")) material.SetFloat("_ZTest", (float)CompareFunction.Always);
            return material;
        }

        private static Texture2D CaptureTexture(Camera camera, int width, int height)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                renderTexture.Release();
                Object.DestroyImmediate(renderTexture);
            }
        }

        private static void PrimeHighCardinalitySrpBatches(Camera camera, Bounds importedBounds)
        {
            FrameCamera(camera, importedBounds, 1440f / 900f,
                new Vector3(-1f, 1.08f, -1f), 1.18f);
            var srpBatcherWasEnabled = GraphicsSettings.useScriptableRenderPipelineBatching;
            try
            {
                if (srpBatcherWasEnabled)
                {
                    // On Metal, the first 421-instance off-screen camera render after a batch scene
                    // load can expose an unprimed SRP constant-buffer page. A non-SRP prepass fills
                    // the material state; the evidence itself is then rendered with the original
                    // project setting restored.
                    GraphicsSettings.useScriptableRenderPipelineBatching = false;
                    var materialWarmup = CaptureTexture(camera, 1440, 900);
                    Object.DestroyImmediate(materialWarmup);
                    GraphicsSettings.useScriptableRenderPipelineBatching = true;
                }
                var productionWarmup = CaptureTexture(camera, 1440, 900);
                Object.DestroyImmediate(productionWarmup);
            }
            finally
            {
                GraphicsSettings.useScriptableRenderPipelineBatching = srpBatcherWasEnabled;
            }
        }

        private static Texture2D Combine(params Texture2D[] panels)
        {
            Require(panels.Length == 3 && panels.All(item => item.width == PanelWidth &&
                                                       item.height == PanelHeight),
                "Triptych panels have invalid dimensions.");
            var result = new Texture2D(PanelWidth * 3, PanelHeight, TextureFormat.RGBA32, false, false);
            for (var index = 0; index < panels.Length; index++)
                result.SetPixels32(index * PanelWidth, 0, PanelWidth, PanelHeight, panels[index].GetPixels32());
            result.Apply(false, false);
            return result;
        }

        private static Texture2D CombineHorizontal(Texture2D left, Texture2D right)
        {
            Require(left.height == right.height,
                "Horizontal evidence panels require equal heights.");
            var result = new Texture2D(left.width + right.width, left.height,
                TextureFormat.RGBA32, false, false);
            result.SetPixels32(0, 0, left.width, left.height, left.GetPixels32());
            result.SetPixels32(left.width, 0, right.width, right.height, right.GetPixels32());
            result.Apply(false, false);
            return result;
        }

        private static void AnnotateTriptych(Texture2D texture, DownloadedAssetPlacementMarker marker,
            DownloadedAssetsProductionArenaBaker.ProductionPlacementReceipt receipt, string priority)
        {
            var dark = new Color32(20, 35, 42, 232);
            var white = new Color32(246, 250, 247, 255);
            for (var panel = 0; panel < 3; panel++)
            {
                var x = panel * PanelWidth;
                FillRect(texture, x, PanelHeight - 42, PanelWidth, 42, dark);
                FillRect(texture, x, 0, PanelWidth, 76, dark);
            }
            var id = $"DAPA-{marker.Ordinal:000}";
            DrawText(texture, 12, PanelHeight - 30, $"SOURCE PREFAB  {id}  {priority}", white, 2);
            DrawText(texture, PanelWidth + 12, PanelHeight - 30,
                $"ACTUAL SAVED INSTANCE  {marker.RouteMicroScene}", white, 2);
            DrawText(texture, PanelWidth * 2 + 12, PanelHeight - 30,
                "PROJECT BOXCOLLIDER OVERLAY", white, 2);
            DrawText(texture, 12, 50, "GUID " + marker.SourceGuid.Substring(0, 16), white, 2);
            DrawText(texture, 12, 26, "EULER " + ShortVector(marker.SourceVisualLocalEuler), white, 2);
            DrawText(texture, PanelWidth + 12, 50,
                Truncate(marker.SemanticCluster, 42), white, 2);
            DrawText(texture, PanelWidth + 12, 26,
                "POS " + ShortVector(marker.transform.position) + " LIFT " +
                marker.VisualLift.ToString("F3", CultureInfo.InvariantCulture), white, 2);
            DrawText(texture, PanelWidth * 2 + 12, 50,
                "RENDER " + ShortVector(receipt.rendererDimensions), white, 2);
            DrawText(texture, PanelWidth * 2 + 12, 26,
                "BOX " + ShortVector(receipt.colliderDimensions) + " BOTTOM 0.120", white, 2);
            texture.Apply(false, false);
        }

        private static void AnnotateSingle(Texture2D texture, string title, string detail)
        {
            var dark = new Color32(20, 35, 42, 224);
            var white = new Color32(246, 250, 247, 255);
            FillRect(texture, 0, texture.height - 58, texture.width, 58, dark);
            DrawText(texture, 18, texture.height - 32, Truncate(title, 85), white, 3);
            FillRect(texture, 0, 0, texture.width, 42, dark);
            DrawText(texture, 18, 14, Truncate(detail, 105), white, 2);
            texture.Apply(false, false);
        }

        private static void FillRect(Texture2D texture, int x, int y, int width, int height, Color32 color)
        {
            texture.SetPixels32(x, y, width, height,
                Enumerable.Repeat(color, width * height).ToArray());
        }

        private static void DrawText(Texture2D texture, int x, int y, string text, Color32 color, int scale)
        {
            var normalized = text.ToUpperInvariant();
            for (var index = 0; index < normalized.Length; index++)
            {
                var glyph = BitmapGlyph(normalized[index]) ?? BitmapGlyph(' ');
                for (var row = 0; row < 7; row++)
                for (var column = 0; column < 5; column++)
                {
                    if (glyph[row * 5 + column] != '1') continue;
                    for (var sx = 0; sx < scale; sx++)
                    for (var sy = 0; sy < scale; sy++)
                    {
                        var px = x + index * 6 * scale + column * scale + sx;
                        var py = y + (6 - row) * scale + sy;
                        if (px >= 0 && px < texture.width && py >= 0 && py < texture.height)
                            texture.SetPixel(px, py, color);
                    }
                }
            }
        }

        private static string BitmapGlyph(char value)
        {
            switch (value)
            {
                case 'A': return "01110100011000111111100011000110001";
                case 'B': return "11110100011000111110100011000111110";
                case 'C': return "01111100001000010000100001000001111";
                case 'D': return "11110100011000110001100011000111110";
                case 'E': return "11111100001000011110100001000011111";
                case 'F': return "11111100001000011110100001000010000";
                case 'G': return "01111100001000010111100011000101111";
                case 'H': return "10001100011000111111100011000110001";
                case 'I': return "11111001000010000100001000010011111";
                case 'J': return "00111000100001000010100101001001100";
                case 'K': return "10001100101010011000101001001010001";
                case 'L': return "10000100001000010000100001000011111";
                case 'M': return "10001110111010110101100011000110001";
                case 'N': return "10001110011010110011100011000110001";
                case 'O': return "01110100011000110001100011000101110";
                case 'P': return "11110100011000111110100001000010000";
                case 'Q': return "01110100011000110001101011001001101";
                case 'R': return "11110100011000111110101001001010001";
                case 'S': return "01111100001000001110000010000111110";
                case 'T': return "11111001000010000100001000010000100";
                case 'U': return "10001100011000110001100011000101110";
                case 'V': return "10001100011000110001100010101000100";
                case 'W': return "10001100011000110101101011101110001";
                case 'X': return "10001100010101000100010101000110001";
                case 'Y': return "10001100010101000100001000010000100";
                case 'Z': return "11111000010001000100010001000011111";
                case '0': return "01110100011001110101110011000101110";
                case '1': return "00100011000010000100001000010001110";
                case '2': return "01110100010000100010001000100011111";
                case '3': return "11110000010000101110000010000111110";
                case '4': return "00010001100101010010111110001000010";
                case '5': return "11111100001000011110000010000111110";
                case '6': return "01110100001000011110100011000101110";
                case '7': return "11111000010001000100010000100001000";
                case '8': return "01110100011000101110100011000101110";
                case '9': return "01110100011000101111000010000111110";
                case '_': return "00000000000000000000000000000011111";
                case '-': return "00000000000000011111000000000000000";
                case '.': return "00000000000000000000000000000000100";
                case ':': return "00000001000000000000001000000000000";
                case '+': return "00000001000010011111001000010000000";
                case '/': return "00001000100010001000100001000000000";
                case ' ': return "00000000000000000000000000000000000";
                default: return null;
            }
        }

        private static string ShortVector(Vector3 value) =>
            value.x.ToString("F3", CultureInfo.InvariantCulture) + " " +
            value.y.ToString("F3", CultureInfo.InvariantCulture) + " " +
            value.z.ToString("F3", CultureInfo.InvariantCulture);

        private static CaptureFile WritePng(Texture2D texture, string path, string root, string kind,
            ICollection<CaptureFile> files)
        {
            File.WriteAllBytes(path, texture.EncodeToPNG());
            var record = new CaptureFile
            {
                relativePath = Path.GetRelativePath(root, path).Replace('\\', '/'),
                sizeBytes = new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture),
                sha256 = Sha256(path),
                kind = kind
            };
            files.Add(record);
            return record;
        }

        private static Dictionary<int, string> ReadProofPriorities()
        {
            var rows = ParseCsv(File.ReadAllText(AbsoluteAssetPath(
                DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanPath), Encoding.UTF8));
            var header = rows[0].Select((value, index) => new { value, index })
                .ToDictionary(item => item.value, item => item.index, StringComparer.Ordinal);
            var ordinalIndex = header["ordinal"];
            var priorityIndex = header["proof_priority"];
            var result = rows.Skip(1).ToDictionary(
                item => int.Parse(item[ordinalIndex], CultureInfo.InvariantCulture),
                item => item[priorityIndex]);
            Require(result.Count == 421 && result.Count(item => item.Value == "P0") == 78 &&
                    result.Count(item => item.Value == "P1") == 92,
                "Capture proof-priority mapping drifted.");
            return result;
        }

        private static List<List<string>> ParseCsv(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            for (var index = 0; index < text.Length; index++)
            {
                var character = text[index];
                if (quoted)
                {
                    if (character == '"' && index + 1 < text.Length && text[index + 1] == '"')
                    {
                        cell.Append('"');
                        index++;
                    }
                    else if (character == '"') quoted = false;
                    else cell.Append(character);
                    continue;
                }
                if (character == '"') quoted = true;
                else if (character == ',')
                {
                    row.Add(cell.ToString());
                    cell.Clear();
                }
                else if (character == '\n' || character == '\r')
                {
                    if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                    row.Add(cell.ToString());
                    cell.Clear();
                    if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                    row = new List<string>();
                }
                else cell.Append(character);
            }
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                rows.Add(row);
            }
            Require(!quoted && rows.Count == 422, "Capture asset CSV is malformed.");
            return rows;
        }

        private static DownloadedAssetsProductionArenaBaker.ProductionReceipt ReadProductionReceipt()
        {
            var text = File.ReadAllText(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ReceiptPath),
                Encoding.UTF8);
            var receipt = JsonUtility.FromJson<DownloadedAssetsProductionArenaBaker.ProductionReceipt>(text);
            Require(receipt != null && receipt.placements != null && receipt.vendorPackages != null,
                "Capture cannot read the production receipt.");
            return receipt;
        }

        private static string HierarchyPath(Transform transform)
        {
            var parts = new Stack<string>();
            while (transform != null)
            {
                parts.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", parts);
        }

        private static string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = "/usr/bin/git",
                WorkingDirectory = WorktreeRoot(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            Require(process != null, "Unable to start git for capture provenance.");
            var output = process.StandardOutput.ReadToEnd().Trim();
            var error = process.StandardError.ReadToEnd().Trim();
            process.WaitForExit();
            Require(process.ExitCode == 0, "Git capture provenance failed: " + error);
            return output;
        }

        private static void CleanOutputRoot(string root)
        {
            var expected = Path.GetFullPath(Path.Combine(WorktreeRoot(), ".codex-tmp",
                "dapa-correction-evidence"));
            Require(root == expected, "Refusing to clean an unexpected evidence root: " + root);
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
        }

        private static string OutputRoot() => Path.GetFullPath(Path.Combine(WorktreeRoot(),
            ".codex-tmp", "dapa-correction-evidence"));
        private static string BuildReceiptPath() => Path.GetFullPath(Path.Combine(WorktreeRoot(),
            ".codex-tmp", "dapa-webgl", "build-receipt.json"));
        private static string WorktreeRoot() => Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        private static string AbsoluteAssetPath(string assetPath) => Path.GetFullPath(Path.Combine(
            Application.dataPath, "..", assetPath));
        private static string Truncate(string value, int length) =>
            value.Length <= length ? value : value.Substring(0, length);

        private static string Sha256(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct LayerState
        {
            public readonly Transform transform;
            public readonly int layer;
            public LayerState(Transform transform, int layer)
            {
                this.transform = transform;
                this.layer = layer;
            }
        }

        [Serializable]
        private sealed class CaptureManifest
        {
            public string schema;
            public string generatedUtc;
            public string scope;
            public string branch;
            public string candidateHead;
            public bool workingTreeClean;
            public string scene;
            public string sceneSha256;
            public string productionReceiptSha256;
            public string mappingSha256;
            public string correctionLevelPlanSha256;
            public string correctionAssetPlanSha256;
            public string buildReceipt;
            public string buildReceiptSha256;
            public int itemFrameCount;
            public int majorItemFrameCount;
            public int surveyFrameCount;
            public int runtimeEvidenceFileCount;
            public int runtimeFrameCount;
            public bool tabletAndMobileAreBrowserViewportsNotSimulators;
            public bool ordinaryProductionControlsOnly;
            public bool debugOrAcceptanceParametersUsed;
            public PackageHash[] vendorPackages;
            public ItemMapping[] items;
            public CaptureFile[] files;
        }

        [Serializable]
        private sealed class BuildProvenance
        {
            public string result;
            public string branch;
            public string candidateHead;
            public bool workingTreeCleanAtBuildStart;
            public bool developmentBuild;
            public string debugParameters;
            public string acceptanceParameters;
        }

        private readonly struct RuntimeFrameRequirement
        {
            public readonly string fileName;
            public readonly int width;
            public readonly int height;

            public RuntimeFrameRequirement(string fileName, int width, int height)
            {
                this.fileName = fileName;
                this.width = width;
                this.height = height;
            }
        }

        [Serializable]
        private sealed class PackageHash
        {
            public string packageId;
            public string sourceRoot;
            public int sourcePrefabCount;
            public string vendorTreeSha256;
            public bool byteIdenticalToDonorCandidate;
        }

        [Serializable]
        private sealed class ItemMapping
        {
            public int ordinal;
            public string dapaId;
            public string stableInstanceId;
            public string packageId;
            public string sourceGuid;
            public string sourceFile;
            public string connectedSceneInstance;
            public string wrapperPath;
            public string groupId;
            public string semanticCluster;
            public string compositionLayer;
            public string proofPriority;
            public string screenshot;
            public string screenshotSha256;
            public Vector3 sourceVisualLocalEuler;
            public float visualLiftMetres;
            public Vector3 rendererBounds;
            public Vector3 colliderBounds;
            public float colliderBottomWorldY;
            public float visualBottomWorldY;
            public bool connectedPrefab;
            public string sourcePanel;
            public string savedInstancePanel;
            public string colliderOverlayPanel;
        }

        [Serializable]
        private sealed class CaptureFile
        {
            public string relativePath;
            public string sizeBytes;
            public string sha256;
            public string kind;
        }
    }

    /// <summary>
    /// Read-only editor observer for an ordinary player-controlled run. It records what the production
    /// state machines actually did; it never calls validation setters, Rigidbody mutators, WakeUp,
    /// lifecycle transitions, pooling, or replenishment APIs.
    /// </summary>
    [InitializeOnLoad]
    internal static class DownloadedAssetsProductionArenaLiveEvidenceObserver
    {
        private const double PositionSampleSeconds = 0.25;
        private static readonly Dictionary<string, BodyObservation> BodyObservations =
            new Dictionary<string, BodyObservation>(StringComparer.Ordinal);
        private static StreamWriter writer;
        private static PolarityArenaSession session;
        private static int lastScoreHalfUnits = int.MinValue;
        private static int lastScoreEvents = int.MinValue;
        private static string lastImp01Summary = string.Empty;
        private static string lastImp19Summary = string.Empty;
        private static double nextPositionSample;

        static DownloadedAssetsProductionArenaLiveEvidenceObserver()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update += Observe;
            AssemblyReloadEvents.beforeAssemblyReload += Close;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode) Start();
            else if (change == PlayModeStateChange.ExitingPlayMode) Close();
        }

        private static void Start()
        {
            Close();
            var worktreeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            var folder = Path.Combine(worktreeRoot, ".codex-tmp", "dapa-runtime-trace");
            Directory.CreateDirectory(folder);
            writer = new StreamWriter(Path.Combine(folder, "DAPA_OrdinaryLatest.log"), false,
                new UTF8Encoding(false)) { AutoFlush = true };
            BodyObservations.Clear();
            session = null;
            lastScoreHalfUnits = int.MinValue;
            lastScoreEvents = int.MinValue;
            lastImp01Summary = string.Empty;
            lastImp19Summary = string.Empty;
            nextPositionSample = 0d;
            Write("TRACE_START utc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) +
                  " scene=" + SceneManager.GetActiveScene().path);
        }

        private static void Observe()
        {
            if (!EditorApplication.isPlaying || writer == null) return;
            if (session == null)
            {
                session = Object.FindFirstObjectByType<PolarityArenaSession>(FindObjectsInactive.Include);
                if (session == null) return;
                Write("SESSION_READY frame=" + Time.frameCount + " spawn=" + V3(session.AperturePosition) +
                      " bodies=" + session.CollectibleBodies.Count + " groups=" + session.MicroScenes.Count);
            }

            var markers = Object.FindObjectsByType<DownloadedAssetPlacementMarker>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (markers.Length != 421) return;

            foreach (var marker in markers.OrderBy(item => item.Ordinal))
            {
                var body = marker.GetComponent<RuntimeCollectibleBody>();
                if (body == null) continue;
                var sleeping = body.gameObject.activeSelf && body.Body.IsSleeping();
                if (!BodyObservations.TryGetValue(body.StableInstanceId, out var previous))
                {
                    BodyObservations.Add(body.StableInstanceId,
                        new BodyObservation(body.State, sleeping, body.Generation));
                    WriteBody("BODY_BASELINE", marker, body, sleeping);
                    continue;
                }

                if (previous.state != body.State)
                    WriteBody("BODY_STATE " + previous.state + "->" + body.State, marker, body, sleeping);
                if (previous.sleeping != sleeping && body.State == CaptureLifecycleState.Grounded)
                    WriteBody(sleeping ? "BODY_SLEEP" : "BODY_NATURAL_WAKE", marker, body, sleeping);
                if (previous.generation != body.Generation)
                    WriteBody("BODY_GENERATION " + previous.generation + "->" + body.Generation,
                        marker, body, sleeping);
                BodyObservations[body.StableInstanceId] =
                    new BodyObservation(body.State, sleeping, body.Generation);
            }

            if (lastScoreHalfUnits != session.ScoreHalfUnits || lastScoreEvents != session.ScoreEventCount)
            {
                Write("SCORE frame=" + Time.frameCount + " time=" + F(Time.time) +
                      " halfUnits=" + session.ScoreHalfUnits + " events=" + session.ScoreEventCount +
                      " unique=" + session.SuccessfulScoreCommitCount +
                      " level=" + GrowthCurve.LevelFor(session.ScoreHalfUnits) +
                      " diameter=" + F(session.VisualDiameter));
                lastScoreHalfUnits = session.ScoreHalfUnits;
                lastScoreEvents = session.ScoreEventCount;
            }

            var imp01 = RouteSummary(markers, "IMP-01");
            var imp19 = RouteSummary(markers, "IMP-19");
            if (imp01 != lastImp01Summary)
            {
                Write("ROUTE IMP-01 " + imp01);
                lastImp01Summary = imp01;
            }
            if (imp19 != lastImp19Summary)
            {
                Write("ROUTE IMP-19 " + imp19);
                lastImp19Summary = imp19;
            }

            if (EditorApplication.timeSinceStartup < nextPositionSample) return;
            nextPositionSample = EditorApplication.timeSinceStartup + PositionSampleSeconds;
            Write("PLAYER frame=" + Time.frameCount + " time=" + F(Time.time) +
                  " position=" + V3(session.AperturePosition) + " intent=" + V2(session.MoveIntent) +
                  " active=" + session.GameplaySimulationActive + " scoreEvents=" + session.ScoreEventCount);
        }

        private static string RouteSummary(IEnumerable<DownloadedAssetPlacementMarker> markers, string route)
        {
            var bodies = markers.Where(item => item.RouteMicroScene == route)
                .Select(item => item.GetComponent<RuntimeCollectibleBody>()).Where(item => item != null).ToArray();
            var states = bodies.GroupBy(item => item.State).OrderBy(item => item.Key)
                .Select(item => item.Key + "=" + item.Count());
            return "count=" + bodies.Length + " active=" + bodies.Count(item => item.gameObject.activeSelf) +
                   " generations=" + string.Join(",", bodies.OrderBy(item => item.StableInstanceId)
                       .Select(item => item.Generation)) + " states=" + string.Join(",", states);
        }

        private static void WriteBody(string kind, DownloadedAssetPlacementMarker marker,
            RuntimeCollectibleBody body, bool sleeping)
        {
            var position = body.Body.position;
            Write(kind + " frame=" + Time.frameCount + " time=" + F(Time.time) +
                  " ordinal=" + marker.Ordinal.ToString("000", CultureInfo.InvariantCulture) +
                  " route=" + marker.RouteMicroScene + " id=" + body.StableInstanceId +
                  " state=" + body.State + " active=" + body.gameObject.activeSelf +
                  " sleeping=" + sleeping + " generation=" + body.Generation +
                  " position=" + V3(position) + " spawn=" + V3(body.SpawnPosition) +
                  " verticalDrop=" + F(body.SpawnPosition.y - position.y) +
                  " velocity=" + V3(body.Body.linearVelocity));
        }

        private static void Close()
        {
            if (writer == null) return;
            if (session != null)
                Write("TRACE_END utc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) +
                      " scoreHalfUnits=" + session.ScoreHalfUnits + " scoreEvents=" + session.ScoreEventCount +
                      " unique=" + session.SuccessfulScoreCommitCount +
                      " player=" + V3(session.AperturePosition));
            writer.Dispose();
            writer = null;
            session = null;
            BodyObservations.Clear();
        }

        private static void Write(string value)
        {
            writer?.WriteLine(value);
        }

        private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
        private static string V2(Vector2 value) => "(" + F(value.x) + "," + F(value.y) + ")";
        private static string V3(Vector3 value) => "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";

        private readonly struct BodyObservation
        {
            public readonly CaptureLifecycleState state;
            public readonly bool sleeping;
            public readonly int generation;

            public BodyObservation(CaptureLifecycleState state, bool sleeping, int generation)
            {
                this.state = state;
                this.sleeping = sleeping;
                this.generation = generation;
            }
        }
    }
}
