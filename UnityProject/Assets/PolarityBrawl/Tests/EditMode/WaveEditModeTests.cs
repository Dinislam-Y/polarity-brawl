using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class WaveEditModeTests
    {
        [Test]
        public void StableIdsAndGridValidationAreDeterministic()
        {
            Assert.That(new StableId("micro-drink").ToString(), Is.EqualTo("micro-drink"));
            Assert.Throws<ArgumentException>(() => new StableId("Invalid ID"));
            Assert.That(new GridCoordinate(-1, 1).ToString(), Is.EqualTo("(-1,1)"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GridCoordinate(2, 0));
        }

        [Test]
        public void DefinitionsMapToPureCoreDtos()
        {
            var guids = AssetDatabase.FindAssets("t:CollectibleDefinitionAsset", new[] { "Assets/PolarityBrawl/Settings/Collectibles" });
            Assert.That(guids.Length, Is.GreaterThanOrEqualTo(12));
            var definitions = guids.Select(guid => AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
            Assert.DoesNotThrow(() => DomainValidator.RequireUniqueIds(definitions, definition => definition.ToCore().Id));
            Assert.That(definitions.Select(definition => definition.collectibleClass).Distinct().Count(), Is.EqualTo(3));
            Assert.That(definitions.All(definition => definition.wrapperPrefab != null), Is.True);
        }

        [Test]
        public void NineChunkDefinitionsAreSavedAndValid()
        {
            var guids = AssetDatabase.FindAssets("t:WorldChunkDefinitionAsset", new[] { "Assets/PolarityBrawl/Settings/WorldChunks" });
            Assert.That(guids.Length, Is.EqualTo(9));
            foreach (var guid in guids)
            {
                var definition = AssetDatabase.LoadAssetAtPath<WorldChunkDefinitionAsset>(AssetDatabase.GUIDToAssetPath(guid));
                Assert.DoesNotThrow(() => definition.ToCore());
                Assert.That(definition.savedChunkPrefab, Is.Not.Null);
            }
        }

        [Test]
        public void BothScenesPassPermanentAssetValidation()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateScene(WaveValidationRunner.GalleryScene, false));
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateScene(WaveValidationRunner.ProductionScene, true));
        }

        [Test]
        public void BuildSettingsSceneGuidsMatchImportedSceneMetadata()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateBuildSettingsSceneGuids());
        }

        [Test]
        public void LoadingEntryBuildKeepsTheFrontendAndShipsAllFourCities()
        {
            var scenes = Runtime.CityMaps.CityMapSceneCatalog.GetAvailableBuildScenePaths(
                path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null);
            Assert.That(scenes[0], Is.EqualTo(Runtime.CityMaps.CityMapSceneCatalog.LoadingScenePath));
            Assert.That(EditorBuildSettings.scenes[0].path, Is.EqualTo(scenes[0]));
            Assert.That(EditorBuildSettings.scenes[0].enabled, Is.True);
            Assert.That(scenes, Is.EqualTo(Runtime.CityMaps.CityMapSceneCatalog.ReleaseBuildScenePaths));
            Assert.That(Runtime.CityMaps.CityMapSceneCatalog.IsPlayableScene(scenes[0]), Is.False);
            Assert.That(Runtime.CityMaps.CityMapSceneCatalog.IsCatalogScene(scenes[0]), Is.False);
        }

        [Test]
        public void LoadingEntryBuildRejectsAMissingBootScene()
        {
            Assert.Throws<InvalidOperationException>(() => Runtime.CityMaps.CityMapSceneCatalog
                .GetAvailableBuildScenePaths(path => path != Runtime.CityMaps.CityMapSceneCatalog.LoadingScenePath));
            Assert.Throws<InvalidOperationException>(() => Runtime.CityMaps.CityMapSceneCatalog
                .GetAvailableBuildScenePaths(path => path != Runtime.CityMaps.CityMapSceneCatalog.HarborScenePath));
        }

        [Test]
        public void EveryInstantiatedWrapperRootUsesIdentityScaleInBothScenes()
        {
            Assert.That(WaveValidationRunner.ValidateWrapperInstanceRootScales(WaveValidationRunner.GalleryScene), Is.EqualTo(41));
            Assert.That(WaveValidationRunner.ValidateWrapperInstanceRootScales(WaveValidationRunner.ProductionScene), Is.EqualTo(106));
        }

        [Test]
        public void ProductionCentralClearanceStructuralRingAndSavedPortraitCompositionPass()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateProductionLayout());
        }

        [Test]
        public void CorrectedBeachAndFerrisWrappersKeepSemanticOrientationGroundContactAndAlignedColliders()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateSemanticOrientationAndContact());
        }

        [Test]
        public void EditorBakedGroundMeshesKeepOneUvUnitPerWorldMetre()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidateGroundUvDensity());
        }

        [Test]
        public void Phase3GroundAbAndCuratedVegetationRemainSelectiveEditableAndWithinBudgets()
        {
            Assert.DoesNotThrow(() => WaveValidationRunner.ValidatePhase3AbAndVegetation());
        }

        [Test]
        public void GeneratorIsRetiredAndForbiddenHooksAreAbsent()
        {
            var bakeDirectory = Path.GetFullPath("Assets/PolarityBrawl/Editor/Bake");
            Assert.That(!Directory.Exists(bakeDirectory) || Directory.GetFiles(bakeDirectory, "*", SearchOption.AllDirectories).Length == 0, Is.True);
            // The contract guards the shipping game and its production bake/validation
            // pipeline. Self-contained tooling subtrees (workshop, visual map admin,
            // download migration) are governed by their own task slices and excluded.
            var toolingRoots = new[]
                { "/Editor/Workshop/", "/Editor/VisualMapAdmin", "/Editor/DownloadedAssets/" };
            var scripts = Directory.GetFiles(Path.GetFullPath("Assets/PolarityBrawl"), "*.cs", SearchOption.AllDirectories)
                .Select(path => path.Replace('\\', '/'))
                .Where(path => !path.Contains("/Tests/", StringComparison.Ordinal) &&
                               toolingRoots.All(root => !path.Contains(root, StringComparison.Ordinal)))
                .Select(path => (path, source: File.ReadAllText(path)))
                .ToArray();
            foreach (var script in scripts)
            {
                var forbidden = FindForbiddenAutomaticHooks(script.source);
                Assert.That(forbidden, Is.Empty,
                    $"Forbidden automatic/permanent-world hook in {script.path}: {string.Join(", ", forbidden)}");
            }

            Assert.That(FindForbiddenAutomaticHooks(
                    "[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void StartAcceptanceFromQuery() {}"),
                Is.Empty,
                "A query-gated runtime acceptance bootstrap is not an editor auto-bake hook.");
            Assert.That(FindForbiddenAutomaticHooks("[InitializeOnLoad] static class AutoBake {}"),
                Does.Contain("InitializeOnLoad attribute"));
            Assert.That(FindForbiddenAutomaticHooks("[InitializeOnLoadMethod] static void AutoBake() {}"),
                Does.Contain("InitializeOnLoadMethod attribute"));
            Assert.That(FindForbiddenAutomaticHooks("[DidReloadScripts] static void Reload() {}"),
                Does.Contain("DidReloadScripts attribute"));
            Assert.That(FindForbiddenAutomaticHooks("sealed class Importer : AssetPostprocessor {}"),
                Does.Contain("AssetPostprocessor subclass"));
            Assert.That(FindForbiddenAutomaticHooks("[ExecuteAlways] sealed class SceneGenerator {}"),
                Does.Contain("ExecuteAlways attribute"));
            Assert.That(FindForbiddenAutomaticHooks("var prefab = Resources.Load<GameObject>(\"PermanentWorld\");"),
                Does.Contain("Resources.Load call"));
            Assert.That(FindForbiddenAutomaticHooks("var root = GameObject.Find(\"PermanentWorld\");"),
                Does.Contain("GameObject.Find call"));
            Assert.That(FindForbiddenAutomaticHooks(
                    "[RuntimeInitializeOnLoadMethod] static void BuildPermanentWorld() {}"),
                Does.Contain("runtime permanent-world builder hook"));

            var ordinaryPlayModeSourcePath = Path.GetFullPath(
                "Assets/PolarityBrawl/Tests/PlayMode/WavePlayModeTests.cs");
            var ordinaryPlayModeSource = File.ReadAllText(ordinaryPlayModeSourcePath);
            Assert.That(ordinaryPlayModeSource, Does.Contain("Application.temporaryCachePath"),
                "Ordinary Wave PlayMode captures must use the application temporary cache.");
            Assert.That(ordinaryPlayModeSource, Does.Not.Contain("docs/unity-migration/evidence"),
                "Ordinary Wave PlayMode source must not target tracked docs evidence.");
            Assert.That(ordinaryPlayModeSource, Does.Contain("ValidateOrdinaryTestOutputDirectory"),
                "Ordinary Wave PlayMode capture requires an exact outside-repository path guard.");
        }

        private static string[] FindForbiddenAutomaticHooks(string source)
        {
            var forbidden = new System.Collections.Generic.List<string>();
            if (Regex.IsMatch(source, @"\[\s*(?:UnityEditor\.)?InitializeOnLoad(?:Attribute)?\s*\]",
                    RegexOptions.CultureInvariant))
                forbidden.Add("InitializeOnLoad attribute");
            if (Regex.IsMatch(source, @"\[\s*(?:UnityEditor\.)?InitializeOnLoadMethod(?:Attribute)?\s*\]",
                    RegexOptions.CultureInvariant))
                forbidden.Add("InitializeOnLoadMethod attribute");
            if (Regex.IsMatch(source,
                    @"\[\s*(?:UnityEditor\.Callbacks\.)?DidReloadScripts(?:Attribute)?(?:\s*\([^\]]*\))?\s*\]",
                    RegexOptions.CultureInvariant))
                forbidden.Add("DidReloadScripts attribute");
            if (Regex.IsMatch(source, @":\s*(?:UnityEditor\.)?AssetPostprocessor\b",
                    RegexOptions.CultureInvariant))
                forbidden.Add("AssetPostprocessor subclass");
            if (Regex.IsMatch(source, @"\[\s*(?:UnityEngine\.)?ExecuteAlways(?:Attribute)?\s*\]",
                    RegexOptions.CultureInvariant))
                forbidden.Add("ExecuteAlways attribute");
            // The forbidden idiom is resurrecting the retired generator's permanent world
            // by name — not ordinary resource/UI lookups, which are legitimate Unity API.
            if (Regex.IsMatch(source,
                    @"\bResources\s*\.\s*Load(?:Async)?\s*<\s*GameObject\s*>\s*\(\s*""[^""]*(?:World|Arena|Scene|Permanent|Generator)",
                    RegexOptions.CultureInvariant))
                forbidden.Add("Resources.Load call");
            if (Regex.IsMatch(source,
                    @"\bGameObject\s*\.\s*Find\s*\(\s*""[^""]*(?:World|Arena|Scene|Permanent|Generator)",
                    RegexOptions.CultureInvariant))
                forbidden.Add("GameObject.Find call");

            var hasRuntimeBootstrap = Regex.IsMatch(source,
                @"\[\s*(?:UnityEngine\.)?RuntimeInitializeOnLoadMethod(?:Attribute)?(?:\s*\([^\]]*\))?\s*\]",
                RegexOptions.CultureInvariant);
            var hasPermanentBuilderMethod = Regex.IsMatch(source,
                @"\b(?:Build|Bake|Generate|Construct|Create)(?:Permanent)?(?:World|Scene|Arena|UI)\s*\(",
                RegexOptions.CultureInvariant);
            if (hasRuntimeBootstrap && hasPermanentBuilderMethod)
                forbidden.Add("runtime permanent-world builder hook");
            return forbidden.ToArray();
        }
    }
}
