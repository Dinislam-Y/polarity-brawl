using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Shared scene identities for the editor baker, player catalog, and build entry.</summary>
    public static class CityMapSceneCatalog
    {
        public const string LoadingScenePath = "Assets/PolarityBrawl/Scenes/PolarityLoading.unity";
        public const string OriginalScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string DowntownScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        public const string HarborScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityHarbor.unity";
        public const string GardensScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityGardens.unity";
        public const string GrandDistrictsScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityGrandDistricts.unity";

        private static readonly MapDefinition[] Definitions =
        {
            new MapDefinition("downtown", DowntownScenePath, "CityMaps/Downtown",
                "Центральные кварталы", "Central Blocks", "Улицы, площади и короткие погони",
                "City blocks, pocket plazas and quick chases", new Color32(241, 174, 85, 255), true),
            new MapDefinition("harbor", HarborScenePath, "CityMaps/Harbor",
                "Портовый район", "Harbor Run", "Склады, причалы и простор для разгона",
                "Warehouses, waterfronts and room to boost", new Color32(78, 183, 203, 255), true),
            new MapDefinition("gardens", GardensScenePath, "CityMaps/Gardens",
                "Фестивальный парк", "Festival Gardens", "Зелёные аллеи, ярмарка и большие цели",
                "Green paths, fairground finds and big targets", new Color32(120, 191, 117, 255), true),
            new MapDefinition("grand-districts", GrandDistrictsScenePath, "CityMaps/GrandDistricts",
                "Четыре района", "Grand Districts", "Город, пустыня и четыре поезда",
                "City, desert and four trains", new Color32(107, 169, 94, 255), true)
        };

        /// <summary>
        /// The exact release roster in deterministic build order: loading entry, the original
        /// frontend/menu support scene, then the four first-release cities. The original arena is
        /// a required support scene — it hosts Home and is never a selectable fifth map.
        /// </summary>
        public static readonly string[] ReleaseBuildScenePaths =
        {
            LoadingScenePath,
            OriginalScenePath,
            DowntownScenePath,
            HarborScenePath,
            GardensScenePath,
            GrandDistrictsScenePath
        };

        public static IReadOnlyList<MapDefinition> Maps { get; } = Array.AsReadOnly(Definitions);

        public static MapDefinition FindById(string id)
        {
            foreach (var map in Definitions)
                if (string.Equals(map.Id, id, StringComparison.Ordinal)) return map;
            return null;
        }

        public static MapDefinition FindByScenePath(string path)
        {
            foreach (var map in Definitions)
                if (string.Equals(map.ScenePath, path, StringComparison.Ordinal)) return map;
            return null;
        }

        public static bool IsCatalogScene(string path) =>
            string.Equals(path, OriginalScenePath, StringComparison.Ordinal) || FindByScenePath(path) != null ||
            SourceCampaign.SourceCampaignCatalog.IsScene(path);

        /// <summary>
        /// Editor and Development builds additionally expose the original support arena as a
        /// diagnostic start target. Product policy never depends on this flag: all four release
        /// cities are playable in every build type.
        /// </summary>
        public static bool ExtendedMapsAvailable => Application.isEditor || Debug.isDebugBuild;

        /// <summary>
        /// Scene the fresh Home Start auto-loads when no saved map selection exists. The release
        /// default is Downtown; the owner debug convention keeps Grand Districts in Editor and
        /// development builds.
        /// </summary>
        public static string DefaultStartScenePath => DefaultStartScenePathFor(ExtendedMapsAvailable);

        internal static string DefaultStartScenePathFor(bool extendedMaps) =>
            extendedMaps ? GrandDistrictsScenePath : DowntownScenePath;

        /// <summary>
        /// Selection policy: which scene may be chosen or started. All four release cities are
        /// playable everywhere; the original arena stays a support scene and is selectable only
        /// as an Editor/development diagnostic.
        /// </summary>
        public static bool IsPlayableScene(string path) => IsPlayableScene(path, ExtendedMapsAvailable);

        internal static bool IsPlayableScene(string path, bool extendedMaps)
        {
            if (string.Equals(path, OriginalScenePath, StringComparison.Ordinal)) return extendedMaps;
            if (SourceCampaign.SourceCampaignCatalog.IsScene(path)) return true;
            var definition = FindByScenePath(path);
            return definition != null && definition.IsPlayable;
        }

        /// <summary>
        /// Catalog card policy: every visible card is offered in every build type; there is no
        /// release-only subset of the four first-release cities.
        /// </summary>
        internal static bool IsCardOffered(MapDefinition definition) =>
            definition != null && definition.IsVisibleInCatalog;

        /// <summary>
        /// Release player scene set: the canonical six-scene roster. Every entry must exist as a
        /// saved imported scene or the build fails closed.
        /// </summary>
        public static string[] GetAvailableBuildScenePaths(Func<string, bool> sceneExists)
        {
            if (sceneExists == null) throw new ArgumentNullException(nameof(sceneExists));
            foreach (var path in ReleaseBuildScenePaths)
                if (!sceneExists(path))
                    throw new InvalidOperationException("The release scene is missing: " + path);
            return (string[])ReleaseBuildScenePaths.Clone();
        }

        public sealed class MapDefinition
        {
            internal MapDefinition(string id, string scenePath, string previewResourcePath,
                string russianName, string englishName, string russianDescription,
                string englishDescription, Color accent, bool isPlayable, bool isVisibleInCatalog = true)
            {
                Id = id;
                ScenePath = scenePath;
                PreviewResourcePath = previewResourcePath;
                RussianName = russianName;
                EnglishName = englishName;
                RussianDescription = russianDescription;
                EnglishDescription = englishDescription;
                Accent = accent;
                IsPlayable = isPlayable;
                IsVisibleInCatalog = isVisibleInCatalog;
            }

            public string Id { get; }
            public string ScenePath { get; }
            public string PreviewResourcePath { get; }
            public string RussianName { get; }
            public string EnglishName { get; }
            public string RussianDescription { get; }
            public string EnglishDescription { get; }
            public Color Accent { get; }
            public bool IsPlayable { get; }
            public bool IsVisibleInCatalog { get; }
            public string Name(bool russian) => russian ? RussianName : EnglishName;
            public string Description(bool russian) => russian ? RussianDescription : EnglishDescription;
        }
    }

    /// <summary>
    /// Optional explicit seam for a completed Home implementation. Components beside FrontendFlowController
    /// can export confirmed, transient Home state (name/session counters/appearance) before scene navigation
    /// and restore it after the destination Home has started. Runtime never inspects private fields.
    /// Implementers should use a stable unique key and validate their own serialized state.
    /// </summary>
    public interface ICityMapHomeStateParticipant
    {
        string CityMapStateKey { get; }
        string CaptureCityMapHomeState();
        void RestoreCityMapHomeState(string state);
    }
}
