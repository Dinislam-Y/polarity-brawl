using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Generates fixed-camera, fixed-pixels-per-metre evidence for every production definition. Unlike the
    /// normalized source gallery, this runner never changes the camera to fit an individual object.
    /// </summary>
    internal static class ProductionScaleEvidenceRunner
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string OutputFolderRelative =
            "../../docs/release-candidate/evidence/production-body-audit/constant-scale";
        private const string BakeReceiptRelative =
            "../../docs/release-candidate/evidence/production-body-audit/PB_Production_Scale_Bake_Receipt.json";
        private const int ModelLayer = 30;
        private const int GroundLayer = 29;
        private const int ViewWidth = 320;
        private const int ViewHeight = 396;
        private const int MetadataHeight = 48;
        private const int CardWidth = ViewWidth * 2;
        private const int CardHeight = ViewHeight + MetadataHeight;
        private const int SheetColumns = 4;
        private const int SheetRows = 2;
        private const int CardsPerSheet = SheetColumns * SheetRows;
        private const int SheetMargin = 8;
        private const float OrthographicSize = 6.6f;
        private const float CameraTargetY = 5.6f;
        private const float SideYawDegrees = 75f;
        private const float DownwardPitchDegrees = 22.5f;
        private const float PixelsPerMetre = ViewHeight / (OrthographicSize * 2f);
        private const float GroundY = 0f;
        private static readonly Color32 SheetBackground = new Color32(12, 21, 25, 255);
        private static readonly Color32 MetadataBackground = new Color32(6, 13, 17, 255);
        private static readonly Color32 Ink = new Color32(244, 248, 241, 255);
        private static readonly Color32 Accent = new Color32(255, 205, 82, 255);
        private static readonly Color32 Ruler = new Color32(103, 224, 214, 255);

        [MenuItem("Polarity Brawl/Release Candidate/Capture Production Constant-Scale Evidence")]
        public static void CaptureProductionConstantScaleEvidence()
        {
            ReleaseCandidateValidationRunner.ValidateSavedPhase1();
            var sourceScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bodies = sourceScene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray();
            Require(bodies.Length == PolarityArenaSession.ProductionCollectibleBodyCount,
                "Constant-scale evidence requires exactly 215 production bodies.");
            var groups = sourceScene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            var groupByBody = groups.SelectMany(group => group.Bodies.Select(body => new { body, group.ClusterId }))
                .ToDictionary(item => item.body, item => item.ClusterId);
            Require(groupByBody.Count == bodies.Length && bodies.All(groupByBody.ContainsKey),
                "Constant-scale evidence cannot resolve every production body to one saved group.");

            var definitionGroups = bodies.GroupBy(body => body.Collectible.definition)
                .OrderBy(group => group.Key.stableId, StringComparer.Ordinal).ToArray();
            Require(definitionGroups.Length == 170,
                $"Constant-scale evidence expected 170 definition combinations; found {definitionGroups.Length}.");

            var outputFolder = OutputFolder();
            Directory.CreateDirectory(outputFolder);
            foreach (var stale in Directory.GetFiles(outputFolder, "PB_Production_ConstantScale_*")) File.Delete(stale);
            foreach (var stale in Directory.GetFiles(outputFolder, "PB_MovedBody_*")) File.Delete(stale);

            var oldAmbientMode = RenderSettings.ambientMode;
            var oldAmbientLight = RenderSettings.ambientLight;
            var evidenceScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(evidenceScene);
            var cameraObject = new GameObject("PB_ProductionConstantScaleCamera");
            var lightObject = new GameObject("PB_ProductionConstantScaleLight");
            SceneManager.MoveGameObjectToScene(cameraObject, evidenceScene);
            SceneManager.MoveGameObjectToScene(lightObject, evidenceScene);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.055f, 0.09f, 0.105f, 1f);
            camera.allowHDR = false;
            camera.allowMSAA = true;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
            camera.useOcclusionCulling = false;
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.52f, 0.56f, 0.58f, 1f);
            var ground = CreateEvidenceGround(evidenceScene);

            var definitionEntries = new List<DefinitionEvidenceEntry>(definitionGroups.Length);
            var sheetFiles = new List<string>();
            var sheetChecksums = new List<string>();
            ComparisonEvidence comparison = null;
            MovedBodyEvidence[] movedBodies = Array.Empty<MovedBodyEvidence>();
            BodyEvidenceReceipt[] bodyReceipts = Array.Empty<BodyEvidenceReceipt>();
            try
            {
                for (var sheetIndex = 0; sheetIndex * CardsPerSheet < definitionGroups.Length; sheetIndex++)
                {
                    var sheetWidth = SheetMargin + SheetColumns * (CardWidth + SheetMargin);
                    var sheetHeight = SheetMargin + SheetRows * (CardHeight + SheetMargin);
                    var sheet = NewFilledTexture(sheetWidth, sheetHeight, SheetBackground);
                    try
                    {
                        var firstIndex = sheetIndex * CardsPerSheet;
                        var count = Mathf.Min(CardsPerSheet, definitionGroups.Length - firstIndex);
                        var sheetFile = $"PB_Production_ConstantScale_Sheet_{sheetIndex + 1:D2}.png";
                        for (var localIndex = 0; localIndex < count; localIndex++)
                        {
                            var definitionIndex = firstIndex + localIndex;
                            var definitionGroup = definitionGroups[definitionIndex];
                            var definition = definitionGroup.Key;
                            var representative = definitionGroup.First();
                            var sourcePath = ProductionScaleAuditValidator.ResolveSourcePath(definition, definitionGroup);
                            var receiptProviders = definitionGroup
                                .SelectMany(body => body.GetComponentsInChildren<CuratedSourceReceipt>(true))
                                .Select(receipt => receipt.Provider).Distinct(StringComparer.Ordinal).ToArray();
                            Require(receiptProviders.Length <= 1,
                                definition.stableId + " has inconsistent receipt providers.");
                            var provider = receiptProviders.Length == 1
                                ? receiptProviders[0]
                                : ProviderForSourcePath(sourcePath);
                            var clone = PrepareClone(representative, evidenceScene);
                            try
                            {
                                var bounds = CombinedRendererBounds(clone);
                                Require(Mathf.Abs(bounds.min.y - GroundY) <= 0.002f,
                                    definition.stableId + " evidence clone does not meet the common ground.");
                                Require(bounds.size.y <= CameraTargetY + OrthographicSize - 0.20f,
                                    definition.stableId + " exceeds the shared vertical frame.");
                                Require(bounds.size.x <= ViewWidth / PixelsPerMetre - 0.40f &&
                                        bounds.size.z <= ViewWidth / PixelsPerMetre - 0.40f,
                                    definition.stableId + " exceeds the shared horizontal frame.");

                                var front = CaptureFixedView(camera, false, definition.stableId, bounds,
                                    out var frontProjection);
                                var side = CaptureFixedView(camera, true, definition.stableId, bounds,
                                    out var sideProjection);
                                try
                                {
                                    var column = localIndex % SheetColumns;
                                    var rowFromTop = localIndex / SheetColumns;
                                    var cardX = SheetMargin + column * (CardWidth + SheetMargin);
                                    var cardY = sheetHeight - SheetMargin - (rowFromTop + 1) * CardHeight -
                                                rowFromTop * SheetMargin;
                                    FillRect(sheet, cardX, cardY, CardWidth, MetadataHeight, MetadataBackground);
                                    sheet.SetPixels32(cardX, cardY + MetadataHeight,
                                        ViewWidth, ViewHeight, front.GetPixels32());
                                    sheet.SetPixels32(cardX + ViewWidth, cardY + MetadataHeight,
                                        ViewWidth, ViewHeight, side.GetPixels32());
                                    DrawMetadata(sheet, cardX, cardY, definition, bounds);
                                    DrawRectOutline(sheet, cardX, cardY, CardWidth, CardHeight,
                                        new Color32(47, 77, 86, 255), 1);

                                    Require(Mathf.Max(frontProjection.projectedWidthPixels,
                                                frontProjection.projectedHeightPixels) >= 5f &&
                                            Mathf.Max(sideProjection.projectedWidthPixels,
                                                sideProjection.projectedHeightPixels) >= 5f,
                                        definition.stableId + " is not visibly represented at the fixed scale.");
                                    definitionEntries.Add(new DefinitionEvidenceEntry
                                    {
                                        definitionIndex = definitionIndex + 1,
                                        representativeStableInstanceId = representative.StableInstanceId,
                                        definitionId = definition.stableId,
                                        definitionAssetPath = Normalize(AssetDatabase.GetAssetPath(definition)),
                                        wrapperPrefabPath = Normalize(AssetDatabase.GetAssetPath(definition.wrapperPrefab)),
                                        gameplayPrefabPath = Normalize(
                                            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(representative.gameObject)),
                                        sourceAssetPath = sourcePath,
                                        provider = provider,
                                        semanticClass = definition.semanticClass,
                                        targetDimensions = SimpleVector.From(definition.normalizedDimensions),
                                        effectiveSize = definition.effectiveSize,
                                        tier = definition.tier,
                                        mass = definition.mass,
                                        points = definition.value * 0.5f,
                                        requiredCaptureDiameter = definition.requiredCaptureDiameter,
                                        sheetFile = sheetFile,
                                        sheetIndex = sheetIndex + 1,
                                        cardIndex = localIndex + 1,
                                        frontProjection = frontProjection,
                                        sideProjection = sideProjection
                                    });
                                }
                                finally
                                {
                                    UnityEngine.Object.DestroyImmediate(front);
                                    UnityEngine.Object.DestroyImmediate(side);
                                }
                            }
                            finally
                            {
                                DestroyEvidenceClone(clone);
                            }
                        }
                        sheet.Apply(false, false);
                        var checksum = PixelChecksum(sheet.GetPixels32());
                        File.WriteAllBytes(Path.Combine(outputFolder, sheetFile), sheet.EncodeToPNG());
                        VerifySavedPng(Path.Combine(outputFolder, sheetFile), checksum);
                        sheetFiles.Add(sheetFile);
                        sheetChecksums.Add(checksum);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(sheet);
                    }
                }

                comparison = CaptureComparisonFrame(definitionGroups, evidenceScene, camera, ground, outputFolder);
                ground.SetActive(false);
                movedBodies = CaptureMovedBodyContexts(sourceScene, bodies, groupByBody, camera, outputFolder);
                var entryByDefinition = definitionEntries.ToDictionary(entry => entry.definitionId, StringComparer.Ordinal);
                bodyReceipts = bodies.Select(body =>
                {
                    var definitionEntry = entryByDefinition[body.Collectible.definition.stableId];
                    var directReceipt = body.GetComponentsInChildren<CuratedSourceReceipt>(true).SingleOrDefault();
                    return new BodyEvidenceReceipt
                    {
                        stableInstanceId = body.StableInstanceId,
                        groupId = groupByBody[body],
                        definitionId = definitionEntry.definitionId,
                        directCuratedReceipt = directReceipt != null,
                        provider = directReceipt == null ? definitionEntry.provider : directReceipt.Provider,
                        sourceAssetPath = definitionEntry.sourceAssetPath,
                        definitionIndex = definitionEntry.definitionIndex,
                        sheetFile = definitionEntry.sheetFile,
                        sheetIndex = definitionEntry.sheetIndex,
                        cardIndex = definitionEntry.cardIndex
                    };
                }).OrderBy(receipt => receipt.stableInstanceId, StringComparer.Ordinal).ToArray();
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                if (sourceScene.IsValid() && sourceScene.isLoaded) SceneManager.SetActiveScene(sourceScene);
                EditorSceneManager.CloseScene(evidenceScene, true);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Require(definitionEntries.Count == 170 &&
                    definitionEntries.Select(entry => entry.definitionId).Distinct(StringComparer.Ordinal).Count() == 170,
                "Constant-scale definition receipt is not exactly 170 one-to-one rows.");
            Require(bodyReceipts.Length == 215 &&
                    bodyReceipts.Select(receipt => receipt.stableInstanceId).Distinct(StringComparer.Ordinal).Count() == 215,
                "Constant-scale body receipt is not exactly 215 one-to-one rows.");
            Require(bodyReceipts.All(receipt => !string.IsNullOrWhiteSpace(receipt.sourceAssetPath) &&
                                               File.Exists(AssetPathToAbsolute(receipt.sourceAssetPath))),
                "Constant-scale body receipt contains a missing source asset.");
            Require(bodyReceipts.Count(receipt => receipt.directCuratedReceipt) == 155 &&
                    bodyReceipts.Count(receipt => receipt.directCuratedReceipt && receipt.provider == "Quaternius") == 88 &&
                    bodyReceipts.Count(receipt => receipt.directCuratedReceipt && receipt.provider == "Yughues") == 67,
                "Constant-scale receipt changed the direct curated 155 = 88 + 67 split.");
            Require(sheetFiles.Count == 22 && sheetChecksums.Count == 22,
                "Constant-scale evidence did not write the expected 22 sheets.");
            Require(comparison != null && comparison.automatedPass,
                "Constant-scale hierarchy comparison did not pass.");
            Require(movedBodies.Length == 1 && movedBodies.All(entry => entry.automatedPass),
                "Moved-body visual receipt must cover every and only baked placement change.");

            var manifest = new ConstantScaleManifest
            {
                schema = "pb-production-constant-scale-evidence-v1",
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                scene = ScenePath,
                automatedPass = true,
                cameraFitPerObject = false,
                orthographicSize = OrthographicSize,
                viewWidthPixels = ViewWidth,
                viewHeightPixels = ViewHeight,
                pixelsPerMetre = PixelsPerMetre,
                cameraTargetY = CameraTargetY,
                frontYawDegrees = 0f,
                sideYawDegrees = SideYawDegrees,
                sideViewLabel = "FIXED 75 DEG SIDE-OBLIQUE",
                downwardPitchDegrees = DownwardPitchDegrees,
                projectionBoundsMethod = "Eight world AABB corners projected through the fixed evidence camera",
                commonGroundY = GroundY,
                evidenceMaterialMode = "Clone-only two-sided culling; source materials unchanged",
                productionBodyCount = bodyReceipts.Length,
                uniqueDefinitionScaleCombinationCount = definitionEntries.Count,
                frontSideViewCount = definitionEntries.Count * 2,
                directCuratedReceiptCount = bodyReceipts.Count(receipt => receipt.directCuratedReceipt),
                quaterniusDirectReceiptCount = bodyReceipts.Count(receipt => receipt.directCuratedReceipt && receipt.provider == "Quaternius"),
                yughuesDirectReceiptCount = bodyReceipts.Count(receipt => receipt.directCuratedReceipt && receipt.provider == "Yughues"),
                sheetFiles = sheetFiles.ToArray(),
                sheetPixelChecksums = sheetChecksums.ToArray(),
                comparison = comparison,
                movedBodies = movedBodies,
                definitions = definitionEntries.ToArray(),
                bodies = bodyReceipts
            };
            var manifestPath = Path.Combine(outputFolder, "PB_Production_ConstantScale_Manifest.json");
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true));
            var roundTrip = JsonUtility.FromJson<ConstantScaleManifest>(File.ReadAllText(manifestPath));
            Require(roundTrip != null && roundTrip.automatedPass && roundTrip.definitions.Length == 170 &&
                    roundTrip.bodies.Length == 215 && roundTrip.frontSideViewCount == 340,
                "Constant-scale manifest failed its full round trip.");
            Debug.Log($"PB PRODUCTION CONSTANT-SCALE EVIDENCE PASS: 170 definitions, 340 fixed-scale views, " +
                      $"215/215 body receipts, 22 sheets, hierarchy comparison and {movedBodies.Length} moved-body context.");
        }

        private static GameObject PrepareClone(RuntimeCollectibleBody body, Scene evidenceScene)
        {
            var clone = UnityEngine.Object.Instantiate(body.gameObject);
            clone.name = "PB_ConstantScale_" + body.Collectible.definition.stableId;
            SceneManager.MoveGameObjectToScene(clone, evidenceScene);
            clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            clone.transform.localScale = Vector3.one;
            clone.SetActive(true);
            SetLayerRecursively(clone.transform, ModelLayer);
            foreach (var rigidbody in clone.GetComponentsInChildren<Rigidbody>(true))
            {
                rigidbody.linearVelocity = Vector3.zero;
                rigidbody.angularVelocity = Vector3.zero;
                rigidbody.isKinematic = true;
                rigidbody.useGravity = false;
            }
            foreach (var renderer in clone.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = false;
            foreach (var renderer in clone.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials.Select(source =>
                {
                    if (source == null) return null;
                    var copy = new Material(source) { name = "PB_EVIDENCE_TWOSIDED_" + source.name };
                    if (copy.HasProperty("_Cull")) copy.SetFloat("_Cull", 0f);
                    if (copy.HasProperty("_CullMode")) copy.SetFloat("_CullMode", 0f);
                    if (copy.HasProperty("_CullModeForward")) copy.SetFloat("_CullModeForward", 0f);
                    if (copy.HasProperty("_DoubleSidedEnable")) copy.SetFloat("_DoubleSidedEnable", 1f);
                    copy.doubleSidedGI = true;
                    copy.EnableKeyword("_DOUBLESIDED_ON");
                    return copy;
                }).ToArray();
                renderer.sharedMaterials = materials;
            }
            foreach (var lodGroup in clone.GetComponentsInChildren<LODGroup>(true)) lodGroup.ForceLOD(0);
            Physics.SyncTransforms();
            var bounds = CombinedRendererBounds(clone);
            clone.transform.position += Vector3.up * (GroundY - bounds.min.y);
            Physics.SyncTransforms();
            return clone;
        }

        private static void DestroyEvidenceClone(GameObject clone)
        {
            if (clone == null) return;
            var materials = clone.GetComponentsInChildren<Renderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null && material.name.StartsWith("PB_EVIDENCE_TWOSIDED_", StringComparison.Ordinal))
                .Distinct().ToArray();
            UnityEngine.Object.DestroyImmediate(clone);
            foreach (var material in materials) UnityEngine.Object.DestroyImmediate(material);
        }

        private static Texture2D CaptureFixedView(
            Camera camera,
            bool side,
            string definitionId,
            Bounds bounds,
            out ProjectionEvidence projection)
        {
            ConfigureFixedCamera(camera, side, ViewWidth, ViewHeight, OrthographicSize, CameraTargetY);
            var modelOnly = RenderCamera(camera, ViewWidth, ViewHeight, 1 << ModelLayer);
            try
            {
                var foregroundPixels = CountForegroundPixels(modelOnly);
                Require(foregroundPixels > 0,
                    $"{definitionId} {(side ? "side" : "front")} fixed-scale render is blank " +
                    $"({foregroundPixels} foreground pixels). A NullGfx/-nographics capture is invalid.");
                projection = ProjectionEvidence.FromCamera(camera, bounds,
                    ViewWidth, ViewHeight, foregroundPixels, side ? SideYawDegrees : 0f);
                Require(!projection.clipped,
                    $"{definitionId} {(side ? "side-oblique" : "front")} renderer bounds clip the shared camera.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modelOnly);
            }
            var texture = RenderCamera(camera, ViewWidth, ViewHeight,
                (1 << ModelLayer) | (1 << GroundLayer));
            DrawScaleOverlay(texture, camera,
                (side ? "FIXED 75 DEG SIDE-OBLIQUE" : "FIXED 0 DEG FRONT") +
                "  PITCH 22.5 DEG");
            DrawText(texture, 5, 4, Truncate(definitionId, 48), 1, Ink);
            texture.Apply(false, false);
            return texture;
        }

        private static int CountForegroundPixels(Texture2D texture)
        {
            var pixels = texture.GetPixels32();
            var corners = new[]
            {
                pixels[2 * texture.width + 2],
                pixels[2 * texture.width + texture.width - 3],
                pixels[(texture.height - 3) * texture.width + 2],
                pixels[(texture.height - 3) * texture.width + texture.width - 3]
            };
            var background = new Color32(
                (byte)Mathf.RoundToInt((float)corners.Average(pixel => pixel.r)),
                (byte)Mathf.RoundToInt((float)corners.Average(pixel => pixel.g)),
                (byte)Mathf.RoundToInt((float)corners.Average(pixel => pixel.b)), 255);
            var count = 0;
            const int minimumDistanceSquared = 18 * 18;
            foreach (var pixel in pixels)
            {
                var red = pixel.r - background.r;
                var green = pixel.g - background.g;
                var blue = pixel.b - background.b;
                if (red * red + green * green + blue * blue > minimumDistanceSquared) count++;
            }
            return count;
        }

        private static ComparisonEvidence CaptureComparisonFrame(
            IGrouping<CollectibleDefinitionAsset, RuntimeCollectibleBody>[] definitionGroups,
            Scene evidenceScene,
            Camera camera,
            GameObject ground,
            string outputFolder)
        {
            var ids = new[]
            {
                "huge-bench", "huge-house-sa1", "huge-house-sa2", "curated-q-windmill-firstage",
                "curated-q-watchtower-firstage-level1", "curated-q-wonder-secondage-level3", "huge-ferris-wheel"
            };
            var labels = new[]
            {
                "BENCH", "HOUSE SMALL", "HOUSE LARGE", "WINDMILL", "WATCHTOWER", "CASTLE", "FERRIS LANDMARK"
            };
            var groupById = definitionGroups.ToDictionary(group => group.Key.stableId, StringComparer.Ordinal);
            Require(ids.All(groupById.ContainsKey), "Hierarchy comparison is missing an exact anchor definition.");
            var clones = new List<GameObject>();
            var bounds = new List<Bounds>();
            try
            {
                foreach (var id in ids)
                {
                    var clone = PrepareClone(groupById[id].First(), evidenceScene);
                    clones.Add(clone);
                    bounds.Add(CombinedRendererBounds(clone));
                }
                const float gap = 1.20f;
                var totalWidth = bounds.Sum(item => item.size.x) + gap * (bounds.Count - 1);
                Require(totalWidth <= 33f, $"Hierarchy comparison width {totalWidth:F2}m exceeds fixed frame.");
                var cursor = -totalWidth * 0.5f;
                for (var index = 0; index < clones.Count; index++)
                {
                    clones[index].transform.position += Vector3.right * (cursor - bounds[index].min.x);
                    Physics.SyncTransforms();
                    bounds[index] = CombinedRendererBounds(clones[index]);
                    cursor = bounds[index].max.x + gap;
                }

                const int width = 1920;
                const int height = 900;
                const float ortho = 8f;
                const float targetY = 6f;
                ConfigureFixedCamera(camera, false, width, height, ortho, targetY);
                var texture = RenderCamera(camera, width, height, (1 << ModelLayer) | (1 << GroundLayer));
                try
                {
                    DrawScaleOverlay(texture, camera,
                        "ONE CAMERA  56.25 PX PER M  BENCH TO LANDMARK HIERARCHY");
                    for (var index = 0; index < clones.Count; index++)
                    {
                        var centerViewport = camera.WorldToViewportPoint(bounds[index].center);
                        var x = Mathf.RoundToInt(centerViewport.x * width);
                        var label = labels[index] + " " + groupById[ids[index]].Key.effectiveSize.ToString("F2") + "M";
                        DrawTextCentered(texture, x, 52 + (index % 2) * 11, label, 1, Accent);
                        if (index < clones.Count - 1) DrawArrow(texture,
                            Mathf.RoundToInt(camera.WorldToViewportPoint(new Vector3(
                                (bounds[index].max.x + bounds[index + 1].min.x) * 0.5f, 0.35f, 0f)).x * width), 93);
                    }
                    texture.Apply(false, false);
                    var file = "PB_Production_ConstantScale_Hierarchy_Comparison.png";
                    var checksum = PixelChecksum(texture.GetPixels32());
                    File.WriteAllBytes(Path.Combine(outputFolder, file), texture.EncodeToPNG());
                    VerifySavedPng(Path.Combine(outputFolder, file), checksum);

                    var sizes = ids.Select(id => groupById[id].Key.effectiveSize).ToArray();
                    Require(sizes[0] < sizes[1] && sizes[2] / sizes[1] >= 1.25f - 0.0001f &&
                            Mathf.Min(sizes[3], sizes[4]) / sizes[2] >= 1.25f - 0.0001f &&
                            sizes[5] > sizes[4] && sizes[6] > sizes[2],
                        "Exact hierarchy anchors do not meet the comparison-frame contract.");
                    return new ComparisonEvidence
                    {
                        automatedPass = true,
                        file = file,
                        pixelChecksum = checksum,
                        orthographicSize = ortho,
                        pixelsPerMetre = height / (ortho * 2f),
                        commonGroundY = GroundY,
                        definitionIds = ids,
                        labels = labels,
                        effectiveSizes = sizes
                    };
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                }
            }
            finally
            {
                foreach (var clone in clones) DestroyEvidenceClone(clone);
                ground.SetActive(true);
            }
        }

        private static MovedBodyEvidence[] CaptureMovedBodyContexts(
            Scene sourceScene,
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyDictionary<RuntimeCollectibleBody, string> groupByBody,
            Camera camera,
            string outputFolder)
        {
            var bakePath = Path.GetFullPath(Path.Combine(Application.dataPath, BakeReceiptRelative));
            Require(File.Exists(bakePath), "Scale bake placement receipt is missing: " + bakePath);
            var bake = JsonUtility.FromJson<BakeReceipt>(File.ReadAllText(bakePath));
            Require(bake != null && bake.placements != null && bake.movedBodyCount == bake.placements.Length,
                "Scale bake moved-body receipt is inconsistent.");
            SceneManager.SetActiveScene(sourceScene);
            var bodyById = bodies.ToDictionary(body => body.StableInstanceId, StringComparer.Ordinal);
            var results = new List<MovedBodyEvidence>();
            foreach (var placement in bake.placements)
            {
                Require(bodyById.TryGetValue(placement.stableInstanceId, out var body),
                    placement.stableInstanceId + " moved-body receipt is not in the saved scene.");
                Require(groupByBody[body] == placement.groupId,
                    placement.stableInstanceId + " moved across its saved group context.");
                Require(Vector3.Distance(body.transform.position, placement.after.ToVector3()) <= 0.002f,
                    placement.stableInstanceId + " saved position differs from the bake receipt.");
                const int width = 1280;
                const int height = 720;
                var bounds = CombinedRendererBounds(body.gameObject);
                var focus = bounds.center;
                camera.orthographic = true;
                camera.orthographicSize = 7f;
                camera.aspect = width / (float)height;
                camera.transform.position = focus + new Vector3(8f, 10f, -8f);
                camera.transform.rotation = Quaternion.LookRotation(focus - camera.transform.position, Vector3.up);
                camera.cullingMask = ~0;
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.farClipPlane = 300f;
                var texture = RenderCamera(camera, width, height, ~0);
                try
                {
                    var screenBounds = ProjectBounds(camera, bounds, width, height);
                    DrawRectOutline(texture, screenBounds.xMin, screenBounds.yMin,
                        screenBounds.width, screenBounds.height, Accent, 3);
                    var beforeViewport = camera.WorldToViewportPoint(placement.before.ToVector3());
                    DrawCross(texture, Mathf.RoundToInt(beforeViewport.x * width),
                        Mathf.RoundToInt(beforeViewport.y * height), 10, Ruler);
                    DrawText(texture, 18, height - 22,
                        Truncate(placement.stableInstanceId + " SAVED GROUP " + placement.groupId, 96), 2, Ink);
                    DrawText(texture, 18, height - 43,
                        "YELLOW CURRENT  CYAN BEFORE  LOCAL MOVE " + placement.displacement.ToString("F2") + "M", 1, Accent);
                    texture.Apply(false, false);
                    var file = "PB_MovedBody_" + SafeFileName(placement.stableInstanceId) + "_GroupContext.png";
                    var checksum = PixelChecksum(texture.GetPixels32());
                    File.WriteAllBytes(Path.Combine(outputFolder, file), texture.EncodeToPNG());
                    VerifySavedPng(Path.Combine(outputFolder, file), checksum);
                    results.Add(new MovedBodyEvidence
                    {
                        automatedPass = true,
                        stableInstanceId = placement.stableInstanceId,
                        groupId = placement.groupId,
                        before = placement.before,
                        after = placement.after,
                        displacement = placement.displacement,
                        file = file,
                        pixelChecksum = checksum,
                        currentBodyScreenBounds = SimpleRect.From(screenBounds)
                    });
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(texture);
                }
            }
            return results.ToArray();
        }

        private static GameObject CreateEvidenceGround(Scene evidenceScene)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "PB_ConstantScale_CommonGround";
            SceneManager.MoveGameObjectToScene(ground, evidenceScene);
            ground.layer = GroundLayer;
            ground.transform.position = new Vector3(0f, -0.05f, 0f);
            ground.transform.localScale = new Vector3(60f, 0.10f, 60f);
            var collider = ground.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.DestroyImmediate(collider);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Unlit/Color");
            Require(shader != null, "No shader is available for the constant-scale common ground.");
            var material = new Material(shader) { name = "PB_ConstantScale_CommonGround_Material" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", new Color(0.28f, 0.34f, 0.34f));
            if (material.HasProperty("_Color")) material.SetColor("_Color", new Color(0.28f, 0.34f, 0.34f));
            ground.GetComponent<MeshRenderer>().sharedMaterial = material;
            return ground;
        }

        private static void ConfigureFixedCamera(
            Camera camera,
            bool side,
            int width,
            int height,
            float orthographicSize,
            float targetY)
        {
            camera.orthographic = true;
            camera.orthographicSize = orthographicSize;
            camera.aspect = width / (float)height;
            camera.cullingMask = (1 << ModelLayer) | (1 << GroundLayer);
            camera.clearFlags = CameraClearFlags.SolidColor;
            var viewDirection = Quaternion.Euler(DownwardPitchDegrees,
                side ? SideYawDegrees : 0f, 0f) * Vector3.forward;
            camera.transform.position = new Vector3(0f, targetY, 0f) - viewDirection * 20f;
            camera.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
        }

        private static Texture2D RenderCamera(Camera camera, int width, int height, int cullingMask)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousMask = camera.cullingMask;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB) { antiAliasing = 2, name = "PB_ConstantScale_Render" };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                Require(target.Create() && target.IsCreated(), "Constant-scale RenderTexture creation failed.");
                camera.cullingMask = cullingMask;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.cullingMask = previousMask;
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static Bounds CombinedRendererBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            Require(renderers.Length > 0, root.name + " has no enabled renderer.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static RectInt ProjectBounds(Camera camera, Bounds bounds, int width, int height)
        {
            var minX = width;
            var minY = height;
            var maxX = 0;
            var maxY = 0;
            foreach (var corner in BoundsCorners(bounds))
            {
                var viewport = camera.WorldToViewportPoint(corner);
                minX = Mathf.Min(minX, Mathf.RoundToInt(viewport.x * width));
                minY = Mathf.Min(minY, Mathf.RoundToInt(viewport.y * height));
                maxX = Mathf.Max(maxX, Mathf.RoundToInt(viewport.x * width));
                maxY = Mathf.Max(maxY, Mathf.RoundToInt(viewport.y * height));
            }
            return new RectInt(Mathf.Clamp(minX, 0, width - 1), Mathf.Clamp(minY, 0, height - 1),
                Mathf.Max(1, Mathf.Clamp(maxX, 0, width - 1) - Mathf.Clamp(minX, 0, width - 1)),
                Mathf.Max(1, Mathf.Clamp(maxY, 0, height - 1) - Mathf.Clamp(minY, 0, height - 1)));
        }

        private static IEnumerable<Vector3> BoundsCorners(Bounds bounds)
        {
            for (var corner = 0; corner < 8; corner++)
                yield return new Vector3(
                    (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
        }

        private static void DrawScaleOverlay(Texture2D texture, Camera camera, string title)
        {
            var groundViewport = camera.WorldToViewportPoint(new Vector3(0f, GroundY, 0f));
            var groundPixel = Mathf.RoundToInt(groundViewport.y * texture.height);
            DrawLine(texture, 0, groundPixel, texture.width - 1, groundPixel, Ruler, 2);
            DrawLine(texture, 13, groundPixel, 13, texture.height - 1, Ruler, 1);
            for (var metre = 0; metre <= 11; metre++)
            {
                var viewport = camera.WorldToViewportPoint(new Vector3(0f, GroundY + metre, 0f));
                var y = Mathf.RoundToInt(viewport.y * texture.height);
                if (y >= texture.height) break;
                DrawLine(texture, 8, y, 18 + (metre % 2) * 3, y, Ruler, metre % 2 == 0 ? 2 : 1);
                if (metre % 2 == 0) DrawText(texture, 21, y - 3, metre + "M", 1, Ruler);
            }
            for (var metre = -5; metre <= 5; metre++)
            {
                var world = new Vector3(0f, GroundY, 0f) + camera.transform.right * metre;
                var x = Mathf.RoundToInt(camera.WorldToViewportPoint(world).x * texture.width);
                if (x < 0 || x >= texture.width) continue;
                DrawLine(texture, x, groundPixel - 4, x, groundPixel + 5, Ruler, metre == 0 ? 2 : 1);
            }
            DrawText(texture, 5, texture.height - 10, Truncate(title, 49), 1, Accent);
        }

        private static void DrawMetadata(Texture2D texture, int x, int y,
            CollectibleDefinitionAsset definition, Bounds bounds)
        {
            DrawText(texture, x + 5, y + 35, Truncate(definition.stableId, 102), 1, Ink);
            DrawText(texture, x + 5, y + 22, Truncate(definition.semanticClass, 102), 1, Accent);
            var dimensions = $"W {bounds.size.x:F2} H {bounds.size.y:F2} D {bounds.size.z:F2}  " +
                             $"E {definition.effectiveSize:F2} T {definition.tier} M {definition.mass:F1} " +
                             $"P {definition.value * 0.5f:F1} C {definition.requiredCaptureDiameter:F2}";
            DrawText(texture, x + 5, y + 8, Truncate(dimensions, 102), 1, Ink);
        }

        private static Texture2D NewFilledTexture(int width, int height, Color32 color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            texture.SetPixels32(Enumerable.Repeat(color, width * height).ToArray());
            return texture;
        }

        private static void FillRect(Texture2D texture, int x, int y, int width, int height, Color32 color)
        {
            var pixels = texture.GetPixels32();
            for (var py = Mathf.Max(0, y); py < Mathf.Min(texture.height, y + height); py++)
            for (var px = Mathf.Max(0, x); px < Mathf.Min(texture.width, x + width); px++)
                pixels[py * texture.width + px] = color;
            texture.SetPixels32(pixels);
        }

        private static void DrawLine(Texture2D texture, int x0, int y0, int x1, int y1, Color32 color, int thickness)
        {
            var steps = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0));
            if (steps == 0) steps = 1;
            for (var step = 0; step <= steps; step++)
            {
                var t = step / (float)steps;
                var x = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
                var y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
                for (var oy = -thickness / 2; oy <= thickness / 2; oy++)
                for (var ox = -thickness / 2; ox <= thickness / 2; ox++)
                    if (x + ox >= 0 && x + ox < texture.width && y + oy >= 0 && y + oy < texture.height)
                        texture.SetPixel(x + ox, y + oy, color);
            }
        }

        private static void DrawRectOutline(Texture2D texture, int x, int y, int width, int height,
            Color32 color, int thickness)
        {
            DrawLine(texture, x, y, x + width, y, color, thickness);
            DrawLine(texture, x, y + height, x + width, y + height, color, thickness);
            DrawLine(texture, x, y, x, y + height, color, thickness);
            DrawLine(texture, x + width, y, x + width, y + height, color, thickness);
        }

        private static void DrawCross(Texture2D texture, int x, int y, int radius, Color32 color)
        {
            DrawLine(texture, x - radius, y, x + radius, y, color, 3);
            DrawLine(texture, x, y - radius, x, y + radius, color, 3);
        }

        private static void DrawArrow(Texture2D texture, int x, int y)
        {
            DrawLine(texture, x - 18, y, x + 16, y, Accent, 2);
            DrawLine(texture, x + 16, y, x + 8, y + 6, Accent, 2);
            DrawLine(texture, x + 16, y, x + 8, y - 6, Accent, 2);
        }

        private static void DrawTextCentered(Texture2D texture, int centerX, int y, string text, int scale, Color32 color)
        {
            DrawText(texture, centerX - (text.Length * 6 * scale - scale) / 2, y, text, scale, color);
        }

        private static void DrawText(Texture2D texture, int x, int y, string text, int scale, Color32 color)
        {
            var normalized = Sanitize(text.ToUpperInvariant());
            for (var index = 0; index < normalized.Length; index++)
            {
                var glyph = BitmapGlyph(normalized[index]);
                for (var row = 0; row < 7; row++)
                for (var column = 0; column < 5; column++)
                {
                    if (glyph[row * 5 + column] != '1') continue;
                    for (var oy = 0; oy < scale; oy++)
                    for (var ox = 0; ox < scale; ox++)
                    {
                        var px = x + index * 6 * scale + column * scale + ox;
                        var py = y + (6 - row) * scale + oy;
                        if (px >= 0 && px < texture.width && py >= 0 && py < texture.height)
                            texture.SetPixel(px, py, color);
                    }
                }
            }
        }

        private static string Sanitize(string value)
        {
            return new string(value.Select(character => BitmapGlyph(character) == null ? ' ' : character).ToArray());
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
                case '9': return "01110100011000101111000010000101110";
                case '_': return "00000000000000000000000000000011111";
                case '-': return "00000000000000011111000000000000000";
                case '+': return "00000001000010011111001000010000000";
                case '.': return "00000000000000000000000000010000100";
                case ' ': return "00000000000000000000000000000000000";
                default: return null;
            }
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayerRecursively(child, layer);
        }

        private static string ProviderForSourcePath(string path)
        {
            if (path.Contains("QuaterniusFantasyRTS", StringComparison.Ordinal)) return "Quaternius";
            if (path.Contains("YughuesPlants2", StringComparison.Ordinal)) return "Yughues";
            if (path.Contains("GuardianBeachProps", StringComparison.Ordinal)) return "Guardian Beach Props";
            if (path.Contains("/VNB/", StringComparison.Ordinal)) return "VNB";
            if (path.Contains("/PolyPizza/", StringComparison.Ordinal)) return "PolyPizza";
            return "Project/Legacy";
        }

        private static string PixelChecksum(IEnumerable<Color32> pixels)
        {
            const ulong offset = 1469598103934665603ul;
            const ulong prime = 1099511628211ul;
            var hash = offset;
            foreach (var pixel in pixels)
            {
                hash = (hash ^ pixel.r) * prime;
                hash = (hash ^ pixel.g) * prime;
                hash = (hash ^ pixel.b) * prime;
                hash = (hash ^ pixel.a) * prime;
            }
            return hash.ToString("X16");
        }

        private static void VerifySavedPng(string path, string expectedChecksum)
        {
            var decoded = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
            try
            {
                Require(ImageConversion.LoadImage(decoded, File.ReadAllBytes(path), false),
                    "Cannot decode saved evidence PNG: " + path);
                Require(PixelChecksum(decoded.GetPixels32()) == expectedChecksum,
                    "Saved evidence PNG checksum changed: " + path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decoded);
            }
        }

        private static string Normalize(string path) =>
            string.IsNullOrWhiteSpace(path) ? string.Empty : path.Replace('\\', '/');
        private static string AssetPathToAbsolute(string path) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", path));
        private static string OutputFolder() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, OutputFolderRelative));
        private static string SafeFileName(string value) =>
            new string(value.Select(character => char.IsLetterOrDigit(character) || character == '-' ? character : '_').ToArray());
        private static string Truncate(string value, int length) =>
            string.IsNullOrEmpty(value) || value.Length <= length ? value ?? string.Empty : value.Substring(0, length - 1) + "-";
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class ConstantScaleManifest
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public bool automatedPass;
            public bool cameraFitPerObject;
            public float orthographicSize;
            public int viewWidthPixels;
            public int viewHeightPixels;
            public float pixelsPerMetre;
            public float cameraTargetY;
            public float frontYawDegrees;
            public float sideYawDegrees;
            public string sideViewLabel;
            public float downwardPitchDegrees;
            public string projectionBoundsMethod;
            public float commonGroundY;
            public string evidenceMaterialMode;
            public int productionBodyCount;
            public int uniqueDefinitionScaleCombinationCount;
            public int frontSideViewCount;
            public int directCuratedReceiptCount;
            public int quaterniusDirectReceiptCount;
            public int yughuesDirectReceiptCount;
            public string[] sheetFiles;
            public string[] sheetPixelChecksums;
            public ComparisonEvidence comparison;
            public MovedBodyEvidence[] movedBodies;
            public DefinitionEvidenceEntry[] definitions;
            public BodyEvidenceReceipt[] bodies;
        }

        [Serializable]
        private sealed class DefinitionEvidenceEntry
        {
            public int definitionIndex;
            public string representativeStableInstanceId;
            public string definitionId;
            public string definitionAssetPath;
            public string wrapperPrefabPath;
            public string gameplayPrefabPath;
            public string sourceAssetPath;
            public string provider;
            public string semanticClass;
            public SimpleVector targetDimensions;
            public float effectiveSize;
            public int tier;
            public float mass;
            public float points;
            public float requiredCaptureDiameter;
            public string sheetFile;
            public int sheetIndex;
            public int cardIndex;
            public ProjectionEvidence frontProjection;
            public ProjectionEvidence sideProjection;
        }

        [Serializable]
        private sealed class BodyEvidenceReceipt
        {
            public string stableInstanceId;
            public string groupId;
            public string definitionId;
            public bool directCuratedReceipt;
            public string provider;
            public string sourceAssetPath;
            public int definitionIndex;
            public string sheetFile;
            public int sheetIndex;
            public int cardIndex;
        }

        [Serializable]
        private sealed class ProjectionEvidence
        {
            public float projectedWidthPixels;
            public float projectedHeightPixels;
            public float projectedMinXPixel;
            public float projectedMinYPixel;
            public float projectedMaxXPixel;
            public float projectedMaxYPixel;
            public float azimuthDegrees;
            public float downwardPitchDegrees;
            public int renderedForegroundPixelCount;
            public bool clipped;

            internal static ProjectionEvidence FromCamera(
                Camera camera,
                Bounds bounds,
                int widthPixels,
                int heightPixels,
                int foregroundPixels,
                float azimuthDegrees)
            {
                var minimumX = float.PositiveInfinity;
                var minimumY = float.PositiveInfinity;
                var maximumX = float.NegativeInfinity;
                var maximumY = float.NegativeInfinity;
                foreach (var corner in BoundsCorners(bounds))
                {
                    var viewport = camera.WorldToViewportPoint(corner);
                    minimumX = Mathf.Min(minimumX, viewport.x);
                    minimumY = Mathf.Min(minimumY, viewport.y);
                    maximumX = Mathf.Max(maximumX, viewport.x);
                    maximumY = Mathf.Max(maximumY, viewport.y);
                }
                return new ProjectionEvidence
                {
                    projectedWidthPixels = (maximumX - minimumX) * widthPixels,
                    projectedHeightPixels = (maximumY - minimumY) * heightPixels,
                    projectedMinXPixel = minimumX * widthPixels,
                    projectedMinYPixel = minimumY * heightPixels,
                    projectedMaxXPixel = maximumX * widthPixels,
                    projectedMaxYPixel = maximumY * heightPixels,
                    azimuthDegrees = azimuthDegrees,
                    downwardPitchDegrees = DownwardPitchDegrees,
                    renderedForegroundPixelCount = foregroundPixels,
                    clipped = minimumX < 0f || minimumY < 0f || maximumX > 1f || maximumY > 1f
                };
            }
        }

        [Serializable]
        private sealed class ComparisonEvidence
        {
            public bool automatedPass;
            public string file;
            public string pixelChecksum;
            public float orthographicSize;
            public float pixelsPerMetre;
            public float commonGroundY;
            public string[] definitionIds;
            public string[] labels;
            public float[] effectiveSizes;
        }

        [Serializable]
        private sealed class MovedBodyEvidence
        {
            public bool automatedPass;
            public string stableInstanceId;
            public string groupId;
            public SimpleVector before;
            public SimpleVector after;
            public float displacement;
            public string file;
            public string pixelChecksum;
            public SimpleRect currentBodyScreenBounds;
        }

        [Serializable]
        private sealed class BakeReceipt
        {
            public int movedBodyCount;
            public PlacementReceipt[] placements;
        }

        [Serializable]
        private sealed class PlacementReceipt
        {
            public string stableInstanceId;
            public string groupId;
            public SimpleVector before;
            public SimpleVector after;
            public float displacement;
        }

        [Serializable]
        private sealed class SimpleVector
        {
            public float x;
            public float y;
            public float z;

            internal static SimpleVector From(Vector3 value) =>
                new SimpleVector { x = value.x, y = value.y, z = value.z };
            internal Vector3 ToVector3() => new Vector3(x, y, z);
        }

        [Serializable]
        private sealed class SimpleRect
        {
            public int x;
            public int y;
            public int width;
            public int height;

            internal static SimpleRect From(RectInt value) =>
                new SimpleRect { x = value.x, y = value.y, width = value.width, height = value.height };
        }
    }
}
