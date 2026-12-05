using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ReleaseCandidateEditModeTests
    {
        private const string ResponsiveWebGlTemplate = "PROJECT:PolarityBrawlResponsive";

        private static readonly Float2[] BoundaryVertices =
        {
            new Float2(-52f, -56f), new Float2(52f, -56f), new Float2(56f, -52f), new Float2(56f, 52f),
            new Float2(52f, 56f), new Float2(-52f, 56f), new Float2(-56f, 52f), new Float2(-56f, -52f)
        };

        [Test]
        public void WebGlTemplateAlwaysFitsTheBrowserViewport()
        {
            Assert.That(PlayerSettings.WebGL.template, Is.EqualTo(ResponsiveWebGlTemplate));
            var templatePath = Path.Combine(Application.dataPath,
                "WebGLTemplates/PolarityBrawlResponsive/index.html");
            Assert.That(File.Exists(templatePath), Is.True);
            var source = File.ReadAllText(templatePath);
            Assert.That(source, Does.Contain("name=\"viewport\""));
            Assert.That(source, Does.Contain("viewport-fit=cover"));
            Assert.That(source, Does.Contain("width: 100dvw"));
            Assert.That(source, Does.Contain("height: 100dvh"));
            Assert.That(source, Does.Contain("#unity-canvas"));
            Assert.That(source, Does.Contain("width: 100%"));
            Assert.That(source, Does.Contain("height: 100%"));
            Assert.That(source, Does.Not.Contain("/iPhone|iPad|iPod|Android/i"),
                "Viewport fitting must not depend on the user-agent string.");
            Assert.That(source, Does.Not.Contain("canvas.style.width = \"{{{ WIDTH }}}px\""));
            Assert.That(source, Does.Not.Contain("canvas.style.height = \"{{{ HEIGHT }}}px\""));
        }

        [TestCase("PolarityArena_RC")]
        [TestCase("CityHarbor")]
        [TestCase("CityGardens")]
        public void SharedCavityRendersThroughSavedSurfaceLayers(string sceneName)
        {
            // Editor render proof of shared materials, deliberately not gameplay
            // startup evidence for these untouched maps.
            var path = sceneName == "PolarityArena_RC" ? "Assets/PolarityBrawl/Scenes/" + sceneName + ".unity" :
                "Assets/PolarityBrawl/Scenes/CityMaps/" + sceneName + ".unity";
            var previousCut = Shader.GetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName);
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
                var stencil = bindings.aperture.GetComponent<ApertureSurfaceStencilController>();
                stencil.Bind(bindings.supportCollider, scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray());
                typeof(ApertureSurfaceStencilController).GetMethod("UpdateShadowCutShaderProperty",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(stencil, null);
                var camera = bindings.gameplayCamera;
                camera.scene = scene;
                bindings.followCamera.ApplyResponsiveFraming(1440, 900, true);
                var old = camera.targetTexture;
                var active = RenderTexture.active;
                var aspect = camera.aspect;
                var rt = RenderTexture.GetTemporary(1440, 900, 24);
                var pixels = new Texture2D(1440, 900, TextureFormat.RGB24, false);
                try
                {
                    camera.targetTexture = rt;
                    camera.aspect = 1.6f;
                    camera.Render();
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0);
                    pixels.Apply();
                    var output = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
                    if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); File.WriteAllBytes(Path.Combine(output, sceneName + "-surface-editor-1440x900.png"), pixels.EncodeToPNG()); }
                    var p = bindings.aperture.position;
                    var uv = camera.WorldToViewportPoint(new Vector3(p.x, .12f, p.z));
                    var colour = pixels.GetPixel(Mathf.RoundToInt(uv.x * 1440), Mathf.RoundToInt(uv.y * 900));
                    Assert.That(Mathf.Max(colour.r, colour.g, colour.b), Is.LessThan(.2f), sceneName + " has an unmasked overlay above the cavity.");
                }
                finally
                {
                    camera.targetTexture = old;
                    camera.aspect = aspect;
                    RenderTexture.active = active;
                    UnityEngine.Object.DestroyImmediate(pixels);
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Shader.SetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName, previousCut);
            }
        }

        [Test]
        public void AperturePrefabAuthorsAVisibleColliderlessCavity()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_Aperture.prefab");
            Assert.That(prefab, Is.Not.Null);
            var visual = prefab.transform.Find("Visual");
            var cavity = visual == null ? null : visual.Find("CavityInnerWall");
            var bottom = visual == null ? null : visual.Find("DarkOpening");
            var rim = visual == null ? null : visual.Find("WarmWhiteRim");
            Assert.That(cavity, Is.Not.Null);
            Assert.That(bottom, Is.Not.Null);
            Assert.That(rim, Is.Not.Null);
            var mesh = cavity.GetComponent<MeshFilter>()?.sharedMesh;
            var renderer = cavity.GetComponent<MeshRenderer>();
            Assert.That(mesh, Is.Not.Null);
            Assert.That(renderer, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(mesh),
                Is.EqualTo("Assets/PolarityBrawl/Art/Project/ArenaMeshes/PB_MESH_ApertureCavity.asset"));
            Assert.That(AssetDatabase.GetAssetPath(renderer.sharedMaterial),
                Is.EqualTo(ApertureVisualContract.WallMaterialPath));
            Assert.That(mesh.vertexCount, Is.EqualTo(130));
            Assert.That(mesh.triangles.Length, Is.EqualTo(384));
            Assert.That(mesh.bounds.size.x, Is.EqualTo(ApertureVisualContract.OuterRadius * 2f).Within(0.001f));
            Assert.That(mesh.bounds.size.z, Is.EqualTo(ApertureVisualContract.OuterRadius * 2f).Within(0.001f));
            Assert.That(mesh.bounds.size.y,
                Is.EqualTo(ApertureVisualContract.WallTopY - ApertureVisualContract.BowlBottomY).Within(0.001f));
            var radialRun = ApertureVisualContract.OuterRadius - ApertureVisualContract.InnerRadius;
            var expectedNormalY = radialRun /
                                  Mathf.Sqrt(radialRun * radialRun +
                                             ApertureVisualContract.BowlDepth * ApertureVisualContract.BowlDepth);
            Assert.That(mesh.normals.Average(normal => normal.y),
                Is.EqualTo(expectedNormalY).Within(0.01f));
            // 6817295f deliberately collapsed InnerRadius to OuterRadius so absorption matches the
            // visible opening: the cavity walls are authored vertical, not a sloped bowl.
            Assert.That(expectedNormalY, Is.LessThanOrEqualTo(0.01f),
                "The saved cavity walls must stay vertical (InnerRadius == OuterRadius).");
            Assert.That(mesh.bounds.size.y, Is.GreaterThanOrEqualTo(0.45f),
                "The saved cavity must have visible physical depth.");
            Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("PolarityBrawl/Aperture Cavity Wall"));
            Assert.That(cavity.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(cavity.localRotation, Is.EqualTo(Quaternion.identity));
            Assert.That(cavity.localScale, Is.EqualTo(Vector3.one));
            Assert.That(bottom.localPosition.y, Is.EqualTo(ApertureVisualContract.BowlBottomY).Within(0.0001f));
            Assert.That(rim.localPosition.y - bottom.localPosition.y, Is.GreaterThanOrEqualTo(0.055f));
            Assert.That(bottom.localScale.x, Is.EqualTo(ApertureVisualContract.BottomDiscScale).Within(0.001f));
            var bottomRenderer = bottom.GetComponent<MeshRenderer>();
            Assert.That(bottomRenderer, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(bottomRenderer.sharedMaterial),
                Is.EqualTo(ApertureVisualContract.VoidMaterialPath));
            Assert.That(bottomRenderer.sharedMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/Unlit"));
            Assert.That(bottomRenderer.sharedMaterial.GetColor("_BaseColor"), Is.EqualTo(Color.black));
            Assert.That(bottomRenderer.sharedMaterial.GetFloat("_Surface"), Is.Zero);
            Assert.That(bottomRenderer.sharedMaterial.GetFloat("_ZWrite"), Is.EqualTo(1f));
            Assert.That(bottomRenderer.sharedMaterial.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
            Assert.That(renderer.enabled && bottomRenderer.enabled, Is.True);
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(bottomRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            Assert.That(renderer.receiveShadows || bottomRenderer.receiveShadows, Is.False);
            Assert.That(prefab.GetComponentsInChildren<Collider>(true), Is.Empty,
                "Visual bowl geometry must not block physical fall-through.");
        }

        [Test]
        public void VisibleBlackOpeningIsTheOnlyPhysicalContactRadius()
        {
            for (var level = 1; level <= GrowthCurve.ThresholdHalfUnits.Count; level++)
            {
                var nominalDiameter = GrowthCurve.DiameterForLevel(level);
                var visibleDiameter = ApertureVisualContract.OuterRadius * 2f *
                                      (nominalDiameter / GrowthCurve.BaseDiameter);
                var rimDiameter = ApertureVisualContract.RimOuterRadius * 2f *
                                  (nominalDiameter / GrowthCurve.BaseDiameter);
                Assert.That(visibleDiameter, Is.LessThan(rimDiameter));
                Assert.That(rimDiameter, Is.EqualTo(nominalDiameter).Within(0.0001f));
            }
        }

        [Test]
        public void ReferenceCollectiblesUseSavedSegmentedPrimitiveCaptureProfiles()
        {
            var paths = new[]
            {
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/PB_COL_Curated_Q_Mine_Tier05.prefab",
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/PB_COL_Curated_Q_Resource_Tree1_Tier04.prefab",
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/PB_COL_Curated_Q_WatchTower_FirstAge_Level3_Tier06.prefab",
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/PB_COL_Curated_Y_HP3_pine1_Tier04.prefab",
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/PB_COL_Curated_Y_HP3_pineBig2_Tier05.prefab"
            };

            foreach (var path in paths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path);
                var profile = prefab.transform.Find("CaptureColliderProfile");
                Assert.That(profile, Is.Not.Null, path);
                var colliders = prefab.GetComponentsInChildren<Collider>(true);
                Assert.That(colliders.Length, Is.GreaterThanOrEqualTo(5), path);
                Assert.That(colliders.All(collider => !collider.isTrigger &&
                                                      collider.transform.IsChildOf(profile)), Is.True, path);
                Assert.That(prefab.GetComponents<Collider>(), Is.Empty, path);
            }

            // The authored capture window is geometry-driven (6817295f): a collectible is
            // eligible exactly when the opening diameter reaches requiredCaptureDiameter.
            // Collider bands are locomotion proxies, not the capture surface. These roster
            // prefabs ship non-readable meshes and are placed in no playable scene, so the
            // contract is asserted on the authored definition data.
            foreach (var path in paths)
                AssertAuthoredCaptureWindow(AssetDatabase.LoadAssetAtPath<GameObject>(path));

            var tree = AssetDatabase.LoadAssetAtPath<GameObject>(paths[1]);
            var treeBands = tree.transform.Find("CaptureColliderProfile").GetComponentsInChildren<BoxCollider>();
            var treeBottom = treeBands.Single(collider => collider.name == "CaptureBand_01");
            Assert.That(treeBottom.size.x, Is.LessThan(treeBands.Max(collider => collider.size.x) * 0.25f));
            Assert.That(treeBottom.size.z, Is.LessThan(treeBands.Max(collider => collider.size.z) * 0.25f));

            var tower = AssetDatabase.LoadAssetAtPath<GameObject>(paths[2]);
            var towerBands = tower.transform.Find("CaptureColliderProfile").GetComponentsInChildren<BoxCollider>();
            var towerBottom = towerBands.Single(collider => collider.name == "CaptureBand_01");
            Assert.That(towerBands.Max(collider => collider.size.x), Is.GreaterThan(towerBottom.size.x * 1.25f));

            var mine = AssetDatabase.LoadAssetAtPath<GameObject>(paths[0]);
            var mineHulls = mine.GetComponentsInChildren<MeshCollider>();
            Assert.That(mine.GetComponentsInChildren<BoxCollider>(), Is.Empty,
                "Mine must not retain rectangular AABB corners outside its visible rock silhouette.");
            Assert.That(mineHulls, Has.Length.EqualTo(5));
            Assert.That(mineHulls.All(collider => collider.convex && collider.sharedMesh != null), Is.True);

            var flatPine = AssetDatabase.LoadAssetAtPath<GameObject>(paths[3]);
            var pineBands = flatPine.GetComponentsInChildren<BoxCollider>();
            var pineBottom = pineBands.Single(collider => collider.name == "CaptureBand_01");
            Assert.That(pineBottom.size.x, Is.LessThan(pineBands.Max(collider => collider.size.x) * 0.5f),
                "Transparent card texels must not widen the saved lower-trunk collider.");
            Assert.That(pineBands.Min(collider => collider.size.z),
                Is.GreaterThanOrEqualTo(0.349f));
        }

        private static void AssertAuthoredCaptureWindow(GameObject prefab)
        {
            var authoring = prefab.GetComponentInChildren<CollectibleAuthoring>(true);
            Assert.That(authoring, Is.Not.Null, prefab.name + " must carry collectible authoring.");
            var definition = authoring.definition;
            Assert.That(definition, Is.Not.Null, prefab.name);

            // Geometry-driven capture (6817295f): eligibility fires when the opening
            // diameter reaches requiredCaptureDiameter, which must cover the authored
            // silhouette (effectiveSize) with a small bounded margin — loose enough to
            // admit contact, never so large the object waits a full tier too long.
            // The roster prefabs' painted meshes ship non-readable and unbaked into the
            // capture library because none are placed in the playable scenes, so the
            // contract is asserted on the authored definition data, not mesh reads.
            Assert.That(definition.requiredCaptureDiameter,
                Is.GreaterThanOrEqualTo(definition.effectiveSize - 0.0001f),
                prefab.name + " required diameter must cover the authored silhouette.");
            Assert.That(definition.requiredCaptureDiameter,
                Is.LessThanOrEqualTo(definition.effectiveSize * 1.12f),
                prefab.name + " required diameter must stay tight to the authored silhouette.");
        }

        [Test]
        public void SavedProductionValidationPreservesAuthoredRigidbodyPolicies()
        {
            var scene = EditorSceneManager.OpenScene(ReferenceAtlasValidationRunner.ScenePath);
            var before = SavedBodyPhysicsPolicies(scene);
            Assert.That(before, Has.Length.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));

            var validation = typeof(ReferenceAtlasValidationRunner).GetMethod(
                "ValidateSavedProductionArenaInternal",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(validation, Is.Not.Null);
            validation.Invoke(null, new object[] { false });

            scene = SceneManager.GetActiveScene();
            CollectionAssert.AreEqual(before, SavedBodyPhysicsPolicies(scene));
            Assert.That(scene.isDirty, Is.False);
        }

        [Test]
        public void SavedSceneHidesAllMisleadingSurfacePatches()
        {
            var scene = EditorSceneManager.OpenScene(ReleaseCandidateValidationRunner.ScenePath);
            var groups = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            Assert.That(groups, Has.Length.GreaterThanOrEqualTo(6),
                "The six curated hubs must remain; import clusters may add more atomic receipts.");
            foreach (var group in groups)
            {
                Assert.That(group.SurfacePatch, Is.Not.Null, group.ClusterId);
                var renderers = group.SurfacePatch.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.Where(item => item.enabled), Is.Empty, group.ClusterId);
                Assert.That(group.SurfacePatch.gameObject.activeSelf, Is.True, group.ClusterId);
                Assert.That(group.SurfacePatch.GetComponentsInChildren<Collider>(true), Is.Empty, group.ClusterId);
            }
            var coastalRoot = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(transform => transform.name == "CoastalToybox_VisualOnly");
            Assert.That(coastalRoot.GetComponentsInChildren<Renderer>(true), Is.Empty);
            Assert.That(coastalRoot.GetComponentsInChildren<Collider>(true), Is.Empty);
        }

        [Test]
        public void Ac01_MoveIntentDeadZoneAndDiagonalCapAreDeterministic()
        {
            Assert.That(MoveIntentMath.Normalize(0.08f, 0.08f), Is.EqualTo(new Float2(0f, 0f)));
            var diagonal = MoveIntentMath.Normalize(1f, 1f);
            Assert.That(diagonal.Magnitude, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(diagonal.X, Is.EqualTo(diagonal.Y).Within(0.0001f));
            Assert.That(diagonal.Magnitude, Is.LessThanOrEqualTo(1.01f), "Diagonal input exceeds the 1% movement budget.");
            Assert.That(MoveIntentMath.Normalize(0.6f, 0.8f).Magnitude, Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void Ac02_FiniteChamferedBoundaryClampsAndRetainsTangentialMotion()
        {
            var boundary = new ConvexArenaBoundary(BoundaryVertices);
            Assert.That(boundary.Contains(new Float2(0f, 0f)), Is.True);
            Assert.That(boundary.Contains(new Float2(56.01f, 0f)), Is.False);

            var result = boundary.ResolveMotion(new Float2(55.6f, 5f), new Float2(4f, 3f), 0.5f);
            Assert.That(result.TouchedBoundary, Is.True);
            Assert.That(boundary.Contains(result.Position, 0.0001f), Is.True);
            Assert.That(float.IsFinite(result.Position.X) && float.IsFinite(result.Position.Y), Is.True);
            Assert.That(Mathf.Abs(result.Velocity.Y), Is.GreaterThan(0.25f), "Boundary response discarded tangential velocity.");
            Assert.That(result.Position.X, Is.LessThanOrEqualTo(56.0001f));
        }

        [Test]
        public void Ac09Ac10_GrowthStartsAtFormerSecondSizeAndRebasesRemainingThresholds()
        {
            CollectionAssert.AreEqual(new[] { 0, 60, 150, 270, 420, 600 }, GrowthCurve.ThresholdHalfUnits);
            CollectionAssert.AreEqual(new[]
            {
                1.357142857f, 1.785714286f, 2.392857143f,
                3.178571429f, 4.142857143f, 5.285714286f
            }, GrowthCurve.DiameterRatios);
            for (var index = 0; index < GrowthCurve.ThresholdHalfUnits.Count; index++)
            {
                var threshold = GrowthCurve.ThresholdHalfUnits[index];
                Assert.That(GrowthCurve.LevelFor(threshold), Is.EqualTo(index + 1));
                Assert.That(GrowthCurve.DiameterForLevel(index + 1),
                    Is.EqualTo(GrowthCurve.BaseDiameter * GrowthCurve.DiameterRatios[index]).Within(0.0001f));
                if (index > 0) Assert.That(GrowthCurve.LevelFor(threshold - 1), Is.EqualTo(index));
            }

            var snapshot = new GameplaySnapshot(91, GrowthCurve.DiameterForLevel(3), GrowthCurve.DiameterForLevel(3));
            Assert.That(snapshot.scoreHalfUnits, Is.EqualTo(91));
            Assert.That(snapshot.rawScore, Is.EqualTo(45.5f));
            Assert.That(snapshot.displayScore, Is.EqualTo(45));
            Assert.That(snapshot.level, Is.EqualTo(2));
            Assert.That(Mathf.Abs(snapshot.visualDiameter - snapshot.captureDiameter) / snapshot.visualDiameter,
                Is.LessThanOrEqualTo(0.02f));
        }

        [Test]
        public void GrowthCityRetainsAllLaterSizesAndCapsAtFormerMaximum()
        {
            var thresholds = new[] { 0, 60, 150, 270, 420, 600, 820, 1090, 1430, 1870, 2450 };
            var diameters = new[] { 1.9f, 2.5f, 3.35f, 4.45f, 5.8f, 7.4f, 9.2f, 11.5f, 14.5f, 18f, 24f };
            CollectionAssert.AreEqual(thresholds, GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.City));
            for (var i = 0; i < thresholds.Length; i++)
            {
                Assert.That(GrowthCurve.DiameterForLevel(i + 1, GrowthProfileId.City), Is.EqualTo(diameters[i]).Within(.0001f));
                Assert.That(GrowthCurve.LevelFor(thresholds[i], GrowthProfileId.City), Is.EqualTo(i + 1));
                Assert.That(GrowthCurve.Progress01(thresholds[i], GrowthProfileId.City), Is.EqualTo(i == thresholds.Length - 1 ? 1 : 0));
                if (i > 0) Assert.That(GrowthCurve.LevelFor(thresholds[i] - 1, GrowthProfileId.City), Is.EqualTo(i));
            }
            Assert.That(GrowthCurve.LevelFor(int.MaxValue, GrowthProfileId.City), Is.EqualTo(11));
            Assert.That(GrowthCurve.DiameterForLevel(1), Is.EqualTo(1.9f).Within(.0001f));
            Assert.That(GrowthCurve.LevelFor(0), Is.EqualTo(1));
            Assert.That(GrowthCurve.Progress01(0), Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => GrowthCurve.DiameterForLevel(12, GrowthProfileId.City));
        }

        [Test]
        public void GrowthAuthoredTiersKeepSavedFitAndRewardCategories()
        {
            var savedDiameters = new[] { 1.4f, 1.9f, 2.5f, 3.35f, 4.45f, 5.8f, 7.4f, 9.2f, 11.5f, 14.5f, 18f, 24f };
            for (var i = 0; i < savedDiameters.Length; i++)
            {
                Assert.That(GrowthCurve.DiameterForAuthoredTier(i + 1, GrowthProfileId.City), Is.EqualTo(savedDiameters[i]).Within(.0001f));
                if (i < 7) Assert.That(GrowthCurve.DiameterForAuthoredTier(i + 1), Is.EqualTo(savedDiameters[i]).Within(.0001f));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => GrowthCurve.DiameterForAuthoredTier(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => GrowthCurve.DiameterForAuthoredTier(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => GrowthCurve.DiameterForAuthoredTier(13, GrowthProfileId.City));
        }

        [Test]
        public void Ac09_ScoreLedgerUsesSavedDefinitionValuesAndRejectsDuplicateCommit()
        {
            var soda = LoadDefinition("micro-soda-can");
            var bucket = LoadDefinition("micro-bucket");
            var ledger = new ScoreLedger();
            Assert.That(ledger.TryCommit("real-soda", soda.value), Is.True);
            Assert.That(ledger.TryCommit("real-soda", soda.value), Is.False);
            Assert.That(ledger.TryCommit("real-bucket", bucket.value), Is.True);
            Assert.That(ledger.ScoreHalfUnits, Is.EqualTo(soda.value + bucket.value));
            Assert.That(ledger.UniqueCommitCount, Is.EqualTo(2));
            ledger.Restart();
            Assert.That(ledger.ScoreHalfUnits, Is.Zero);
            Assert.That(ledger.UniqueCommitCount, Is.Zero);
            Assert.That(ledger.TryCommit("real-soda", soda.value), Is.True, "Restart did not deterministically clear commit ids.");
        }

        [Test]
        public void Ac03Ac11Ac17_SavedRcScenePrefabsAndFixedTimestepPassPermanentValidation()
        {
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(1f / 60f).Within(0.000001f));
            Assert.DoesNotThrow(() => ReleaseCandidateValidationRunner.ValidateSavedPhase1());
            var scene = EditorSceneManager.GetActiveScene();
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            Assert.That(bindings.collectibleBodies.Count, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(bindings.collectibleBodies.All(body => body.gameObject.activeSelf), Is.True);
            var accessibleHalfUnits = Enumerable.Range(1, GrowthCurve.ThresholdHalfUnits.Count).Select(level =>
                    bindings.collectibleBodies
                        .Where(body => body.RequiredCaptureDiameter <= GrowthCurve.DiameterForLevel(level) * 1.02f)
                        .Sum(body => body.ValueHalfUnits))
                .ToArray();
            Assert.That(accessibleHalfUnits, Is.All.GreaterThan(0));
            for (var index = 1; index < accessibleHalfUnits.Length; index++)
                Assert.That(accessibleHalfUnits[index], Is.GreaterThanOrEqualTo(accessibleHalfUnits[index - 1]));
            for (var level = 1; level < GrowthCurve.ThresholdHalfUnits.Count; level++)
                Assert.That(accessibleHalfUnits[level - 1], Is.GreaterThanOrEqualTo(GrowthCurve.ThresholdHalfUnits[level]),
                    $"First-fill level {level} cannot unlock level {level + 1}.");
            // Exactly one provenance channel per body: the curated hub bodies are connected
            // instances of the curated gameplay prefabs, while imported bodies carry a
            // DownloadedAssetPlacementMarker receipt (CuratedSourceReceipt components were
            // retired by the hub-and-halo rebuild).
            var placementMarkers = bindings.collectibleBodies
                .Select(body => body.GetComponent<DownloadedAssetPlacementMarker>()).ToArray();
            var curatedBodies = bindings.collectibleBodies
                .Where((body, index) => placementMarkers[index] == null).ToArray();
            Assert.That(curatedBodies, Has.Length.EqualTo(58));
            Assert.That(placementMarkers.Count(marker => marker != null),
                Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount - 58));
            Assert.That(curatedBodies.All(body =>
                    PrefabUtility.GetPrefabInstanceStatus(body.gameObject) ==
                    PrefabInstanceStatus.Connected), Is.True,
                "A curated body must remain a connected gameplay prefab instance.");
            Assert.That(placementMarkers.Where(marker => marker != null).All(marker =>
                    !string.IsNullOrWhiteSpace(marker.PackageId) &&
                    !string.IsNullOrWhiteSpace(marker.SourceAssetPath) &&
                    marker.SourcePrefab != null), Is.True,
                "An imported body must retain its placement receipt provenance.");
            Assert.That(bindings.contactModifier.SupportCollider, Is.SameAs(bindings.supportCollider));
        }

        [TestCase(360, 640)]
        [TestCase(390, 844)]
        [TestCase(1080, 1920)]
        [TestCase(1920, 1080)]
        [TestCase(1520, 852)]
        public void Ac04Ac12_CameraRestAnchorAndHudMetricsDoNotZoomWithGrowth(int width, int height)
        {
            var scene = EditorSceneManager.OpenScene(ReleaseCandidateValidationRunner.ScenePath);
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            // ApplyResponsiveMetrics reparents result-modal content, which Unity forbids on
            // prefab-instance children in Edit Mode; runtime always sees the unpacked state.
            var hudInstance = PrefabUtility.GetNearestPrefabInstanceRoot(bindings.hud.gameObject);
            if (hudInstance != null)
                PrefabUtility.UnpackPrefabInstance(hudInstance, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
            var camera = bindings.gameplayCamera;
            var originalAspect = camera.aspect;
            try
            {
                camera.aspect = width / (float)height;
                bindings.followCamera.ApplyResponsiveFraming(width, height, true);
                var landscape = width > height;
                var expectedOrthographicSize = landscape ? 15f : 17.5f;
                var expectedOffset = new Vector3(-30f, 29.862f, -18f);
                var viewport = camera.WorldToViewportPoint(bindings.aperture.position);
                Assert.That(viewport.x, Is.EqualTo(0.5f).Within(0.002f));
                Assert.That(viewport.y, Is.EqualTo(0.46f).Within(0.002f));
                Assert.That(bindings.followCamera.RestViewportY, Is.EqualTo(0.46f).Within(0.0001f));
                Assert.That(camera.orthographicSize, Is.EqualTo(expectedOrthographicSize).Within(0.0001f));
                Assert.That(Vector3.Distance(bindings.followCamera.RelativeOffset, expectedOffset), Is.LessThanOrEqualTo(0.001f));

                bindings.hud.ApplyResponsiveMetrics(width, height);
                bindings.hud.ApplySnapshot(new GameplaySnapshot(630, GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count), GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count)));
                Assert.That(camera.orthographicSize, Is.EqualTo(expectedOrthographicSize).Within(0.0001f), "Growth changed camera zoom.");
                var scaler = bindings.hud.CanvasScaler;
                Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
                Assert.That(scaler.referenceResolution, Is.EqualTo(GameplayHudPresenter.ReferenceResolution));
                Assert.That(scaler.screenMatchMode, Is.EqualTo(CanvasScaler.ScreenMatchMode.MatchWidthOrHeight));
                Assert.That(scaler.matchWidthOrHeight,
                    Is.EqualTo(width > height ? GameplayHudPresenter.RuntimeLandscapeMatchWidthOrHeight : 0f)
                        .Within(0.0001f));
                var expectedScale = GameplayHudPresenter.ExpectedCanvasScale(width, height);

                // Warm app bar contract (ApplyWarmAppBarLayout): the capsule is the top bar
                // spanning the safe area minus margins — not the retired compact capsule.
                var capsuleLandscape = width > height;
                var capsuleTabletPortrait = !capsuleLandscape && width >= 700f && height >= 900f;
                var capsuleMargin = capsuleTabletPortrait || capsuleLandscape ? 24f : 16f;
                var capsuleBarPixels = capsuleLandscape ? 84f : capsuleTabletPortrait ? 74f : 64f;
                var capsule = bindings.hud.ScoreCapsule;
                Assert.That(capsule.anchorMin, Is.EqualTo(new Vector2(0.5f, 1f)));
                Assert.That(capsule.anchorMax, Is.EqualTo(new Vector2(0.5f, 1f)));
                Assert.That(capsule.pivot, Is.EqualTo(new Vector2(0.5f, 1f)));
                Assert.That(capsule.sizeDelta.y * expectedScale,
                    Is.EqualTo(capsuleBarPixels).Within(0.2f),
                    "App bar height drifted from the authored physical height.");
                Assert.That(capsule.sizeDelta.x * expectedScale,
                    Is.EqualTo(Mathf.Max(180f, width - capsuleMargin * 2f)).Within(0.5f),
                    "App bar must span the safe area minus margins.");
                Assert.That(capsule.anchoredPosition.y * expectedScale,
                    Is.LessThanOrEqualTo(-capsuleMargin + 0.5f),
                    "App bar must hang below the top margin.");

                var pauseLogical = ((RectTransform)bindings.hud.PauseButton.transform).sizeDelta;
                Assert.That(pauseLogical.x * expectedScale, Is.GreaterThanOrEqualTo(44f));
                Assert.That(pauseLogical.y * expectedScale, Is.GreaterThanOrEqualTo(44f));
                if (width == 1080 && height == 1920)
                {
                    // The approved modal contract floors each action's *hit* area at
                    // MinimumHitCss CSS px — the painted rect is owned by the selected
                    // ApprovedUiLayout variant, so measure the generated hit area when present.
                    foreach (var button in new[] { bindings.hud.ResumeButton,
                                 bindings.hud.ResultRestartButton, bindings.hud.ResultResumeButton })
                    {
                        Assert.That(button, Is.Not.Null);
                        var hit = button.GetComponentsInChildren<RectTransform>(true)
                            .FirstOrDefault(child => child.name == ApprovedModalPresentation.HitAreaName);
                        var target = hit != null ? hit : (RectTransform)button.transform;
                        Assert.That(target.rect.height * expectedScale,
                            Is.GreaterThanOrEqualTo(ApprovedModalPresentation.MinimumHitCss),
                            button.name + " modal action hit does not keep the approved 44 CSS px floor.");
                    }
                }
            }
            finally
            {
                camera.aspect = originalAspect;
            }
        }

        [Test]
        public void Ac12_HudStressValuesRemainInsideSavedTextRects()
        {
            var scene = EditorSceneManager.OpenScene(ReleaseCandidateValidationRunner.ScenePath);
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            // Same Edit Mode restriction as Ac04Ac12: the approved modal presentation
            // reparents controls, which prefab-instance children disallow outside Play Mode.
            var hudInstance = PrefabUtility.GetNearestPrefabInstanceRoot(bindings.hud.gameObject);
            if (hudInstance != null)
                PrefabUtility.UnpackPrefabInstance(hudInstance, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
            bindings.hud.ApplyQaLayoutFixture(9999999, "L999", 0.99f);
            bindings.hud.ApplyResponsiveMetrics(360, 640);
            Assert.That(bindings.hud.ScoreValue.resizeTextForBestFit, Is.True);
            // Authored floor is 15 *physical* px at mobile portrait (SetTextPhysical), not 20
            // logical units — assert the physical floor the layout actually guarantees.
            var canvasScale = GameplayHudPresenter.ExpectedCanvasScale(360, 640);
            Assert.That(bindings.hud.ScoreValue.resizeTextMinSize * canvasScale,
                Is.GreaterThanOrEqualTo(14.5f),
                "Score digits must keep the authored 15 px physical floor under stress text.");
            // The warm app bar assigns the score column a weighted share of the bar; the
            // stress value field must stay inside that column, uncollapsed.
            var scoreValueRect = bindings.hud.ScoreValue.rectTransform;
            var scoreColumn = scoreValueRect.parent as RectTransform;
            Assert.That(scoreColumn, Is.Not.Null);
            Assert.That(scoreValueRect.rect.width, Is.GreaterThanOrEqualTo(40f),
                "Stress score field must retain a readable width inside the app bar.");
            Assert.That(scoreValueRect.rect.width,
                Is.LessThanOrEqualTo(scoreColumn.rect.width + 0.01f),
                "Stress score field must remain inside its app-bar column.");
            // The retired fixed 52-unit stress rect is gone: the warm app bar widens the
            // level badge by a bounded stress allowance (badgeExtra) and the value field
            // must simply stay inside it at a readable width.
            var levelValueRect = bindings.hud.LevelValue.rectTransform;
            var levelBadgeWidth = bindings.hud.LevelBadge.rect.width;
            Assert.That(levelValueRect.rect.width, Is.GreaterThan(0f));
            Assert.That(levelValueRect.rect.width,
                Is.LessThanOrEqualTo(levelBadgeWidth + 0.01f),
                "Stress level field must remain inside its badge.");
            Assert.That(levelValueRect.rect.width * canvasScale, Is.GreaterThanOrEqualTo(30f),
                "Stress level field must retain a readable physical width.");
            Assert.That(bindings.hud.PausedPanel, Is.Not.Null);
            Assert.That(bindings.hud.ResultPanel, Is.Not.Null);

            var expectedForeground = (Color)FriendlyPauseMenuController.PauseMenuForeground;
            var levelBackground = bindings.hud.LevelBadge.GetComponent<Image>();
            var resultActionLabel = bindings.hud.ResultRestartButton.GetComponentInChildren<Text>(true);
            // ApprovedGenericResultPresentation skins the primary action with a sliced
            // ApprovedWindowFace (white tint over the approved primary sprite) and disables
            // the retired warm decoration images; the label is restyled to white.
            var resultActionFace = bindings.hud.ResultRestartButton.transform
                .Find("ApprovedWindowFace")?.GetComponent<Image>();
            Assert.That(bindings.hud.LevelValue.color, Is.EqualTo(expectedForeground));
            Assert.That(resultActionLabel, Is.Not.Null);
            Assert.That(resultActionFace, Is.Not.Null,
                "Result primary action lost its approved window face.");
            Assert.That(resultActionFace.enabled && resultActionFace.sprite != null &&
                        resultActionFace.type == Image.Type.Sliced, Is.True,
                "Result primary action face is not the approved sliced sprite.");
            Assert.That(ContrastRatio(bindings.hud.LevelValue.color, levelBackground.color), Is.GreaterThanOrEqualTo(4.5f));
            Assert.That(resultActionLabel.color, Is.EqualTo(Color.white),
                "Approved primary result label must stay white on its navy face sprite.");
            // pausedRestartButton is retired (unbound in the saved prefab): the friendly pause
            // menu renders through ApprovedModalPresentation, which generates its labels from
            // the selected ApprovedUiLayout variant. Assert the generated pause labels exist
            // and keep their authored copy colors.
            var pauseLayer = bindings.hud.PauseMenuView == null
                ? null : bindings.hud.PauseMenuView.transform.Find("ApprovedPause");
            Assert.That(pauseLayer, Is.Not.Null,
                "ApplyResponsiveMetrics must generate the approved pause layer.");
            var pauseVariant = ApprovedUiLayout.Select(360, 640, "en");
            Assert.That(pauseVariant, Is.Not.Null);
            foreach (var id in new[] { "pause-title", "pause-resume-label", "pause-settings-label", "pause-home-label" })
            {
                var copy = pauseVariant.Text(id);
                Assert.That(copy != null && copy.color != null && copy.color.Length >= 3, Is.True,
                    id + " is missing authored copy color in the selected variant.");
                var label = pauseLayer.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .FirstOrDefault(candidate => candidate.name == id);
                Assert.That(label, Is.Not.Null,
                    id + " was not generated by the approved pause presentation.");
                Assert.That(label.color.r, Is.EqualTo(copy.color[0]).Within(0.002f), id);
                Assert.That(label.color.g, Is.EqualTo(copy.color[1]).Within(0.002f), id);
                Assert.That(label.color.b, Is.EqualTo(copy.color[2]).Within(0.002f), id);
            }

            // The pause state keeps its serialized dark dimmer scrim; the result state's
            // painted sprite/color are cleared at runtime in favour of the live blurred
            // ApprovedResultBackdrop (its serialized sliced type is inert once cleared).
            var pauseScrim = bindings.hud.PausedPanel.GetComponent<Image>();
            Assert.That(pauseScrim, Is.Not.Null);
            Assert.That(pauseScrim.sprite, Is.Null, "PausedState retained a rounded/sliced sprite.");
            Assert.That(pauseScrim.color.a, Is.GreaterThan(0.5f),
                "PausedState lost its authored dimming scrim.");

            var resultScrim = bindings.hud.ResultPanel.GetComponent<Image>();
            Assert.That(resultScrim, Is.Not.Null);
            Assert.That(resultScrim.sprite, Is.Null,
                "ResultState retained a rounded/sliced sprite.");
            Assert.That(resultScrim.color.a, Is.LessThanOrEqualTo(0.01f),
                "ResultState must stay transparent under the approved live backdrop.");

            Assert.That(bindings.hud.UnicodeQaProbe, Is.Not.Null);
            Assert.That(bindings.hud.UnicodeQaProbe.activeSelf, Is.False, "QA Unicode probe must remain saved inactive.");
            var unicode = bindings.hud.UnicodeQaText;
            Assert.That(unicode, Is.Not.Null);
            Assert.That(unicode.text, Is.EqualTo(GameplayHudPresenter.UnicodeQaFixture));
            Assert.That(UnicodeScalarCount(unicode.text), Is.EqualTo(24));
            Assert.That(unicode.font, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(unicode.font), Does.StartWith("Assets/PolarityBrawl/Art/Project/Fonts/"));
            Assert.That(unicode.font.fallbackFontAssetTable, Is.Not.Null.And.Not.Empty);
            Assert.That(EnumerateUnicodeScalars(unicode.text)
                .All(scalar => scalar <= char.MaxValue && unicode.font.HasCharacter((char)scalar, true, false)), Is.True,
                "Validation must resolve shipped/saved glyphs without mutating the dynamic atlas.");
            bindings.hud.SetUnicodeQaProbeActive(true);
            try
            {
                unicode.ForceMeshUpdate(true, true);
                Assert.That(unicode.textInfo.characterCount, Is.EqualTo(24));
                Assert.That(unicode.textInfo.characterInfo.Take(unicode.textInfo.characterCount)
                    .All(character => character.textElement != null && character.character != '\u25A1' && character.character != '\uFFFD'), Is.True);
                Assert.That(unicode.isTextOverflowing, Is.False);
                Assert.That(unicode.preferredWidth, Is.LessThanOrEqualTo(unicode.rectTransform.rect.width + 0.01f));
                Assert.That(unicode.preferredHeight, Is.LessThanOrEqualTo(unicode.rectTransform.rect.height + 0.01f));
            }
            finally
            {
                bindings.hud.SetUnicodeQaProbeActive(false);
            }
        }

        [Test]
        public void Ac17_SnapshotContractHasExactlySevenReadonlyPrimitiveFieldsAndNoOptionalOrUnityUiSurface()
        {
            var snapshotType = typeof(GameplaySnapshot);
            var publicFields = snapshotType.GetFields(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            var expectedFields = new[]
            {
                ("scoreHalfUnits", typeof(int)),
                ("rawScore", typeof(float)),
                ("displayScore", typeof(int)),
                ("level", typeof(int)),
                ("levelProgress01", typeof(float)),
                ("visualDiameter", typeof(float)),
                ("captureDiameter", typeof(float))
            };

            Assert.That(publicFields.Length, Is.EqualTo(expectedFields.Length));
            foreach (var expected in expectedFields)
            {
                var field = publicFields.SingleOrDefault(candidate => candidate.Name == expected.Item1);
                Assert.That(field, Is.Not.Null, "Missing snapshot field " + expected.Item1);
                Assert.That(field.FieldType, Is.EqualTo(expected.Item2));
                Assert.That(field.IsInitOnly, Is.True, expected.Item1 + " must remain readonly.");
            }
            Assert.That(snapshotType.GetProperties(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public), Is.Empty);

            var publicSurfaceNames = publicFields.Select(field => field.Name)
                .Concat(snapshotType.GetProperties(
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                    .Select(property => property.Name))
                .Select(name => name.ToLowerInvariant())
                .ToArray();
            foreach (var forbidden in new[] { "rank", "secondary", "boost" })
                Assert.That(publicSurfaceNames.Any(name => name.Contains(forbidden)), Is.False,
                    "Unsupported optional snapshot field leaked into the runtime contract: " + forbidden);

            var coreAssemblyReferences = snapshotType.Assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name)
                .ToArray();
            Assert.That(coreAssemblyReferences.Any(name =>
                    name.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                    name.StartsWith("UnityEditor", StringComparison.Ordinal)),
                Is.False,
                "PolarityBrawl.Core must remain independent from Unity UI/layout/color assemblies.");
            Assert.That(publicFields.All(field => field.FieldType == typeof(int) || field.FieldType == typeof(float)), Is.True);
            TestContext.Out.WriteLine(
                $"PB RC AC17 EDIT METRICS PASS: fields=[{string.Join(",", publicFields.Select(field => field.Name + ":" + field.FieldType.Name))}]; " +
                $"readonly={publicFields.Count(field => field.IsInitOnly)}/{publicFields.Length}; optionalRankSecondaryBoost=absent; " +
                $"coreAssemblyReferences=[{string.Join(",", coreAssemblyReferences)}]; unityUiLayoutColorDependencies=0");
        }

        private static CollectibleDefinitionAsset LoadDefinition(string stableId)
        {
            return AssetDatabase.FindAssets("t:CollectibleDefinitionAsset", new[] { "Assets/PolarityBrawl/Settings/Collectibles" })
                .Select(guid => AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(AssetDatabase.GUIDToAssetPath(guid)))
                .Single(definition => definition.stableId == stableId);
        }

        private static string[] SavedBodyPhysicsPolicies(Scene scene)
        {
            return scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Select(body => $"{body.StableInstanceId}|{body.Body.collisionDetectionMode}|{body.Body.interpolation}")
                .ToArray();
        }

        private static int UnicodeScalarCount(string value)
        {
            return EnumerateUnicodeScalars(value).Count();
        }

        private static System.Collections.Generic.IEnumerable<int> EnumerateUnicodeScalars(string value)
        {
            for (var index = 0; index < value.Length; index++)
            {
                var first = value[index];
                if (char.IsHighSurrogate(first) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                {
                    yield return char.ConvertToUtf32(first, value[++index]);
                    continue;
                }
                yield return first;
            }
        }

        private static float ContrastRatio(Color foreground, Color background)
        {
            var first = RelativeLuminance(foreground);
            var second = RelativeLuminance(background);
            return (Mathf.Max(first, second) + 0.05f) / (Mathf.Min(first, second) + 0.05f);
        }

        private static float RelativeLuminance(Color color)
        {
            return 0.2126f * Linear(color.r) + 0.7152f * Linear(color.g) + 0.0722f * Linear(color.b);
        }

        private static float Linear(float channel)
        {
            return channel <= 0.03928f ? channel / 12.92f : Mathf.Pow((channel + 0.055f) / 1.055f, 2.4f);
        }
    }
}
