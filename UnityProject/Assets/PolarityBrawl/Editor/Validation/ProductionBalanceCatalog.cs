using System;
using System.IO;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// The authored production scale contract.  It deliberately classifies by meaning first and uses the
    /// source footprint only to preserve aspect ratio during the one-shot bake.
    /// </summary>
    internal static class ProductionBalanceCatalog
    {
        internal const float CaptureMargin = 0.12f;
        internal const float PlacementMargin = 0.05f;
        internal const float MinimumDevelopmentRatio = 1.25f;

        internal static ProductionBalanceProfile Resolve(string stableId, string sourceAssetPath)
        {
            if (string.IsNullOrWhiteSpace(stableId))
                throw new InvalidOperationException("Cannot balance a definition without a stable id.");

            switch (stableId)
            {
                case "huge-bbq": return Profile("Barbecue grill", 1.72f, "Large cooking prop; above a table but below a shed.");
                case "huge-bench": return Profile("Park bench", 1.08f, "Human-scale seat; deliberately far below any building.");
                case "huge-ferris-wheel": return Profile("Ferris-wheel landmark", 6.89f, "Largest carnival landmark, capped just below the level-seven aperture fit limit.");
                case "huge-palm-large": return Profile("Large palm", 3.15f, "Tall mature tree with a moderate physical footprint.");
                case "huge-picnic-table": return Profile("Picnic table", 1.58f, "Full table footprint; clearly above a bench and below a hut.");
                case "micro-bucket": return Profile("Small bucket", 0.64f, "Portable container in the small-prop band.");
                case "micro-burger": return Profile("Burger", 0.36f, "Hand-sized food prop.");
                case "micro-drink": return Profile("Drink cup", 0.24f, "Tiny handheld refreshment.");
                case "micro-plate": return Profile("Plate", 0.44f, "Flat handheld food prop.");
                case "micro-soda-can": return Profile("Soda can", 0.20f, "Smallest handheld production prop.");
                case "micro-toy-shovel": return Profile("Toy shovel", 0.58f, "Long but lightweight handheld toy.");
                case "micro-barrel": return Profile("Small barrel", 0.84f, "Small storage prop in the seat/crate band.");
                case "micro-crate": return Profile("Small crate", 0.80f, "Single carryable crate; below a bench.");
                case "micro-flower": return Profile("Small flower", 0.40f, "Flower decoration, still far below furniture.");
                case "structural-bush": return Profile("Small bush", 0.72f, "Low vegetation in the portable-prop band.");
                case "structural-palm-small": return Profile("Small palm", 2.20f, "Young tree: above furniture, below an ordinary house.");
                case "structural-picnic-basket": return Profile("Picnic basket", 0.90f, "Portable container, below a bench and table.");
                case "structural-surfboard": return Profile("Surfboard", 1.28f, "Long slender sports prop; footprint governs capture.");
                case "structural-towel": return Profile("Beach towel", 1.20f, "Flat ground prop with a larger footprint but low complexity.");
                case "structural-umbrella":
                    return Profile("Beach umbrella", 3.61f,
                        "Wide canopy governs physical capture; normalized above furniture and below civic landmarks.");
                case "structural-bicycle":
                    return Profile("Park bicycle", 2.33f,
                        "Long narrow rideable prop; full wheelbase governs physical capture and clearance.");
                case "huge-slide":
                    return Profile("Playground slide", 4.32f,
                        "Long playground structure; full slide footprint governs capture rather than its narrow ladder.");
                case "structural-pavilion":
                    return Profile("Small pavilion hut", 2.10f, "Small shelter anchor between furniture and an ordinary house.",
                        "Houses_FirstAge_2", 1);
                case "huge-house-sa1":
                    return Profile("Ordinary small house", 2.70f, "Exact HouseSmall gameplay anchor, clearly above a hut and below HouseLarge.",
                        "Houses_SecondAge_1", 1);
                case "huge-house-sa2":
                    return Profile("Large house", 3.40f, "Exact HouseLarge gameplay anchor, at least 25% above HouseSmall.",
                        "Houses_SecondAge_2", 1);
                case "huge-market":
                    return Profile("Market level 1", 4.22f, "First developed market hall; above the large-house anchor.",
                        "Market_FirstAge", 1);
            }

            var fileName = Path.GetFileName(sourceAssetPath ?? string.Empty);
            if (fileName.StartsWith("HP3_", StringComparison.Ordinal))
                return YughuesProfile(fileName);
            if (string.IsNullOrEmpty(fileName))
                throw new InvalidOperationException("No production balance rule for non-curated definition: " + stableId);

            if (fileName == "Barrel.fbx")
                return Profile("Small barrel", 0.84f, "Small storage prop in the seat/crate band.");
            if (fileName == "Crate.fbx")
                return Profile("Small crate", 0.80f, "Single carryable crate; below a bench.");
            if (fileName.StartsWith("Crate_Stack", StringComparison.Ordinal))
                return Profile("Crate stack", 1.15f, "Stacked small crates; above a single crate and bench.");
            if (fileName == "Crate_Big_Stack2.fbx")
                return Profile("Large crate stack", 1.48f, "Large stacked cargo; just below a full table.");
            if (fileName == "Resource_PineTree.fbx")
                return Profile("Pine tree", 2.58f, "Mature single tree with a house-adjacent height and smaller footprint.");
            if (fileName == "Resource_Tree1.fbx")
                return Profile("Broadleaf tree 1", 2.62f, "Mature single broadleaf tree.");
            if (fileName == "Resource_Tree2.fbx")
                return Profile("Broadleaf tree 2", 2.66f, "Larger mature broadleaf tree variant.");
            if (fileName == "Resource_PineTree_Group.fbx")
                return Profile("Pine grove", 3.28f, "Multi-tree grove with a larger capture footprint.");
            if (fileName == "Resource_Tree_Group.fbx")
                return Profile("Broadleaf grove", 3.34f, "Multi-tree grove, distinct from the pine group.");
            if (fileName == "Dock_FirstAge.fbx")
                return Profile("Working dock", 4.08f, "Long civic waterfront structure above a large house.");
            if (fileName == "Mine.fbx")
                return Profile("Small mine", 2.55f, "Industrial shed footprint below an ordinary house.");
            if (fileName == "TowerHouse_FirstAge.fbx")
                return Profile("Tower house first age", 4.02f, "Fortified tall house above ordinary residential buildings.");
            if (fileName == "TowerHouse_SecondAge.fbx")
                return Profile("Tower house second age", 5.08f, "Developed tower house, at least 25% above its first-age form.");
            if (fileName == "Windmill_FirstAge.fbx")
                return Profile("Windmill first age", 4.38f, "Working windmill, visibly and physically above the ordinary and large-house anchors.",
                    "Windmill", 1);
            if (fileName == "Windmill_SecondAge.fbx")
                return Profile("Windmill second age", 5.52f, "Developed windmill, over 25% above the first-age footprint.",
                    "Windmill", 2);

            // The reference-atlas production scene uses the complete 128-model Quaternius pack.
            // These profiles are authored visual/gameplay sizes for the forty source files that were
            // previously omitted from the production allow-list.
            if (fileName.StartsWith("Farm_Dirt_", StringComparison.Ordinal))
                return Developed("Dirt farm", "Farm_Dirt", DevelopmentLevel(fileName),
                    3.40f, 4.30f, 5.40f, "Bare field progression shown in the upper reference farm rows.");
            if (fileName.StartsWith("Farm_FirstAge_", StringComparison.Ordinal))
                return Developed(fileName.Contains("_Wheat", StringComparison.Ordinal) ? "First-age wheat farm" : "First-age farm",
                    "Farm_FirstAge", DevelopmentLevel(fileName), 3.60f, 4.50f, 5.60f,
                    "First-age farm progression, including the authored wheat variants.");
            if (fileName.StartsWith("Farm_SecondAge_", StringComparison.Ordinal))
                return Developed(fileName.Contains("_Wheat", StringComparison.Ordinal) ? "Second-age wheat farm" : "Second-age farm",
                    "Farm_SecondAge", DevelopmentLevel(fileName), 3.60f, 4.50f, 5.60f,
                    "Second-age farm progression, including the authored wheat variants.");
            if (fileName == "Logs.fbx")
                return Profile("Cut timber", 1.40f, "Small lumber resource row beside the reference forests.");
            if (fileName == "Mountain_Single.fbx")
                return Profile("Mountain", 4.60f, "Single perimeter mountain landmark.");
            if (fileName == "MountainLarge_Single.fbx")
                return Profile("Large mountain", 5.80f, "Large perimeter mountain landmark.");
            if (fileName == "Mountain_Group_1.fbx")
                return Profile("Mountain group 1", 6.20f, "Authored multi-peak perimeter landmark.");
            if (fileName == "Mountain_Group_2.fbx")
                return Profile("Mountain group 2", 6.80f, "Largest authored multi-peak perimeter landmark.");
            if (fileName.StartsWith("Resource_Gold_", StringComparison.Ordinal))
                return Profile("Gold resource " + DevelopmentLevelFromSuffix(fileName),
                    SizeFromNumericSuffix(fileName, 0.90f, 1.20f, 1.60f), "Gold resource progression beside the mine.");
            if (fileName.StartsWith("Resource_Rock_", StringComparison.Ordinal))
                return Profile("Stone resource " + DevelopmentLevelFromSuffix(fileName),
                    SizeFromNumericSuffix(fileName, 0.90f, 1.20f, 1.60f), "Stone resource progression used as sparse authored cues.");
            if (fileName == "Resource_PineTree_Group_Cut.fbx")
                return Profile("Cut pine grove", 3.10f, "Authored harvested pine cluster beside the timber resource.");
            if (fileName == "Resource_Tree_Group_Cut.fbx")
                return Profile("Cut broadleaf grove", 3.20f, "Authored harvested broadleaf cluster beside the timber resource.");
            if (fileName == "Rock.fbx")
                return Profile("Small rock", 0.75f, "Sparse perimeter stone cue.");
            if (fileName == "Rock_Group.fbx")
                return Profile("Rock group", 1.65f, "Authored rock cluster; kept as one composition unit.");
            if (fileName == "Wall_FirstAge.fbx" || fileName == "Wall_SecondAge.fbx")
                return Profile(fileName.StartsWith("Wall_FirstAge", StringComparison.Ordinal) ? "Wood wall" : "Stone wall",
                    3.80f, "Straight modular wall segment in the upper defensive rows.");
            if (fileName.StartsWith("WallTowers_", StringComparison.Ordinal))
                return Profile(fileName.Contains("SecondAge", StringComparison.Ordinal) ? "Stone wall gate" : "Wood wall gate",
                    fileName.Contains("Door", StringComparison.Ordinal) ? 5.20f : 4.80f,
                    "Compound wall-and-tower module in the upper defensive rows.");
            if (fileName == "WonderWalls_FirstAge.fbx" || fileName == "WonderWalls_SecondAge.fbx")
                return Profile(fileName.Contains("SecondAge", StringComparison.Ordinal) ? "Stone wonder walls" : "Wood wonder walls",
                    6.80f, "Complete fortress perimeter paired with the matching wonder progression.");

            var level = DevelopmentLevel(fileName);
            if (level == 0)
                throw new InvalidOperationException("No deterministic production balance rule for source: " + sourceAssetPath);
            var family = DevelopmentFamily(fileName);
            if (fileName.StartsWith("Archery_", StringComparison.Ordinal))
                return Developed("Archery range", family, level, 1.88f, 2.38f, 3.02f,
                    "Training enclosure grows from stall-scale range to a substantial compound.");
            if (fileName.StartsWith("Storage_", StringComparison.Ordinal))
                return Developed("Storehouse", family, level, 1.82f, 2.30f, 2.90f,
                    "Storage grows from large-cargo scale to a small warehouse.");
            if (fileName.StartsWith("Barracks_", StringComparison.Ordinal))
                return Developed("Barracks", family, level, 2.35f, 2.98f, 3.78f,
                    "Military building grows from a small hut to a large compound.");
            if (fileName.StartsWith("Port_", StringComparison.Ordinal))
                return Developed("Port", family, level, 3.05f, 3.86f, 4.88f,
                    "Port footprint grows by at least 25% per development level.");
            if (fileName.StartsWith("WatchTower_FirstAge_", StringComparison.Ordinal))
                return Developed("Watchtower first age", family, level, 4.25f, 5.35f, 6.74f,
                    "Watchtower stays above an ordinary house and grows at least 25% per level.");
            if (fileName.StartsWith("WatchTower_SecondAge_", StringComparison.Ordinal))
                return Developed("Watchtower second age", family, level, 4.30f, 5.42f, 6.82f,
                    "Second-age watchtower stays above houses and grows at least 25% per level.");
            if (fileName.StartsWith("Market_", StringComparison.Ordinal))
                return Developed("Market", family, level, 4.22f, 5.30f, 6.68f,
                    "Market develops from a hall into a top-tier civic landmark.");
            if (fileName.StartsWith("Temple_", StringComparison.Ordinal))
                return Developed("Temple", family, level, 4.26f, 5.36f, 6.76f,
                    "Temple develops from a civic shrine into a monumental landmark.");
            if (fileName.StartsWith("TownCenter_", StringComparison.Ordinal))
                return Developed("Town center", family, level, 4.34f, 5.46f, 6.84f,
                    "Town center develops into a monumental administrative landmark.");
            if (fileName.StartsWith("Wonder_FirstAge_", StringComparison.Ordinal))
                return Developed("Wooden castle wonder", family, level, 4.28f, 5.40f, 6.80f,
                    "Wooden fortress develops into a top-tier castle-scale wonder.");
            if (fileName.StartsWith("Wonder_SecondAge_", StringComparison.Ordinal))
                return Developed("Stone castle wonder", family, level, 4.32f, 5.45f, 6.86f,
                    "Stone fortress develops into the largest capture-safe castle-scale wonder.");
            if (fileName.StartsWith("Houses_", StringComparison.Ordinal))
                return HouseProfile(fileName, family, level);

            throw new InvalidOperationException("No deterministic production balance rule for source: " + sourceAssetPath);
        }

        private static ProductionBalanceProfile YughuesProfile(string fileName)
        {
            if (fileName.StartsWith("HP3_clovers", StringComparison.Ordinal))
                return Profile("Ground clover", 0.26f, "Low ground cover, above only the smallest handheld props.");
            if (fileName.StartsWith("HP3_grass", StringComparison.Ordinal))
                return Profile("Ground grass", 0.28f, "Low grass decoration.");
            if (fileName.StartsWith("HP3_weed", StringComparison.Ordinal))
                return Profile("Ground weed", 0.32f, "Small ground decoration, below flowers and portable props.");
            if (fileName.StartsWith("HP3_flower", StringComparison.Ordinal))
                return Profile("Small flower", 0.40f, "Flower decoration, still far below furniture.");
            if (fileName.StartsWith("HP3_bush", StringComparison.Ordinal))
                return Profile("Small bush", 0.72f, "Low vegetation in the portable-prop band.");
            if (fileName.StartsWith("HP3_pineBig", StringComparison.Ordinal))
                return Profile("Large pine", 2.65f, "Tall mature pine with an ordinary-house-adjacent footprint.");
            if (string.Equals(fileName, "HP3_pine1.fbx", StringComparison.Ordinal))
                return new ProductionBalanceProfile(
                    "Small pine",
                    HierarchyRank(1.98f),
                    1.98f,
                    TierForRequiredCapture(2.10f),
                    15.7f,
                    39,
                    2.10f,
                    1.04f,
                    "Young tree above furniture and below huts/houses; alpha-aware profile keeps the visible trunk narrow while collider depth prevents billboard tipping.",
                    string.Empty,
                    0);
            if (fileName.StartsWith("HP3_pine", StringComparison.Ordinal))
                return Profile("Small pine", 1.98f, "Young tree above furniture and below huts/houses.");
            throw new InvalidOperationException("No Yughues production balance rule for " + fileName);
        }

        private static ProductionBalanceProfile HouseProfile(string fileName, string family, int level)
        {
            if (fileName.StartsWith("Houses_FirstAge_2_", StringComparison.Ordinal))
                return Developed("Pavilion house", family, level, 2.10f, 2.68f, 3.42f,
                    "Small pavilion grows into an ordinary then clearly large house.");
            if (fileName.StartsWith("Houses_FirstAge_1_", StringComparison.Ordinal))
                return Developed("First-age house 1", family, level, 2.72f, 3.44f, 4.35f,
                    "Residential development grows at least 25% per level.");
            if (fileName.StartsWith("Houses_FirstAge_3_", StringComparison.Ordinal))
                return Developed("First-age house 3", family, level, 2.76f, 3.49f, 4.42f,
                    "Residential development grows at least 25% per level.");
            if (fileName.StartsWith("Houses_SecondAge_1_", StringComparison.Ordinal))
                return Developed("Second-age estate 1", family, level, 3.45f, 4.36f, 5.50f,
                    "Explicit large-house line grows into an estate and palace compound.");
            if (fileName.StartsWith("Houses_SecondAge_2_", StringComparison.Ordinal))
                return Developed("Second-age estate 2", family, level, 3.50f, 4.44f, 5.58f,
                    "Explicit large-house variant grows into an estate and palace compound.");
            if (fileName.StartsWith("Houses_SecondAge_3_", StringComparison.Ordinal))
                return Developed("Second-age house 3", family, level, 2.82f, 3.56f, 4.50f,
                    "Ordinary second-age residence grows into a clear large-house form.");
            throw new InvalidOperationException("No house production balance rule for " + fileName);
        }

        private static ProductionBalanceProfile Developed(
            string semanticRoot,
            string family,
            int level,
            float level1,
            float level2,
            float level3,
            string rationale)
        {
            var size = level == 1 ? level1 : level == 2 ? level2 : level3;
            var stage = level == 1 ? "level 1" : level == 2 ? "level 2" : "level 3";
            return Profile(semanticRoot + " " + stage, size, rationale, family, level);
        }

        private static ProductionBalanceProfile Profile(
            string semanticClass,
            float effectiveSize,
            string rationale,
            string developmentFamily = "",
            int developmentLevel = 0)
        {
            var requiredCapture = effectiveSize + CaptureMargin;
            var tier = TierForRequiredCapture(requiredCapture);
            var mass = Mathf.Max(0.10f, Mathf.Round(effectiveSize * effectiveSize * 4f * 10f) / 10f);
            var valueHalfUnits = Mathf.Max(2, Mathf.RoundToInt(effectiveSize * effectiveSize * 10f));
            return new ProductionBalanceProfile(
                semanticClass,
                HierarchyRank(effectiveSize),
                effectiveSize,
                tier,
                mass,
                valueHalfUnits,
                requiredCapture,
                effectiveSize * 0.5f + PlacementMargin,
                rationale,
                developmentFamily,
                developmentLevel);
        }

        private static int TierForRequiredCapture(float requiredCapture)
        {
            // Growth diameter multiplied by RuntimeCollectibleBody.CaptureFitClearanceRatio (0.95).
            var limits = new[] { 1.33f, 1.805f, 2.375f, 3.1825f, 4.2275f, 5.51f, 7.03f };
            for (var i = 0; i < limits.Length; i++)
                if (requiredCapture <= limits[i] + 0.0001f) return i + 1;
            throw new InvalidOperationException($"Target {requiredCapture:F3}m exceeds the level-seven capture contract.");
        }

        private static int HierarchyRank(float size)
        {
            if (size <= 0.45f) return 1;
            if (size <= 0.95f) return 2;
            if (size <= 1.32f) return 3;
            if (size <= 1.90f) return 4;
            if (size <= 2.60f) return 5;
            if (size <= 3.20f) return 6;
            if (size <= 4.05f) return 7;
            if (size <= 5.60f) return 8;
            if (size <= 6.30f) return 9;
            return 10;
        }

        private static int DevelopmentLevel(string fileName)
        {
            if (fileName.Contains("Level1", StringComparison.Ordinal)) return 1;
            if (fileName.Contains("Level2", StringComparison.Ordinal)) return 2;
            if (fileName.Contains("Level3", StringComparison.Ordinal) || fileName.Contains("Leve3", StringComparison.Ordinal)) return 3;
            return 0;
        }

        private static int DevelopmentLevelFromSuffix(string fileName)
        {
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var separator = stem.LastIndexOf('_');
            return separator >= 0 && int.TryParse(stem.Substring(separator + 1), out var level) ? level : 1;
        }

        private static float SizeFromNumericSuffix(string fileName, float level1, float level2, float level3)
        {
            switch (DevelopmentLevelFromSuffix(fileName))
            {
                case 1: return level1;
                case 2: return level2;
                default: return level3;
            }
        }

        private static string DevelopmentFamily(string fileName)
        {
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var levelIndex = stem.LastIndexOf("_Level", StringComparison.Ordinal);
            if (levelIndex < 0) levelIndex = stem.LastIndexOf("_Leve3", StringComparison.Ordinal);
            return levelIndex < 0 ? stem : stem.Substring(0, levelIndex);
        }
    }

    internal readonly struct ProductionBalanceProfile
    {
        internal readonly string semanticClass;
        internal readonly int hierarchyRank;
        internal readonly float effectiveSize;
        internal readonly int tier;
        internal readonly float mass;
        internal readonly int valueHalfUnits;
        internal readonly float requiredCaptureDiameter;
        internal readonly float placementClearanceRadius;
        internal readonly string rationale;
        internal readonly string developmentFamily;
        internal readonly int developmentLevel;

        internal ProductionBalanceProfile(
            string semanticClass,
            int hierarchyRank,
            float effectiveSize,
            int tier,
            float mass,
            int valueHalfUnits,
            float requiredCaptureDiameter,
            float placementClearanceRadius,
            string rationale,
            string developmentFamily,
            int developmentLevel)
        {
            this.semanticClass = semanticClass;
            this.hierarchyRank = hierarchyRank;
            this.effectiveSize = effectiveSize;
            this.tier = tier;
            this.mass = mass;
            this.valueHalfUnits = valueHalfUnits;
            this.requiredCaptureDiameter = requiredCaptureDiameter;
            this.placementClearanceRadius = placementClearanceRadius;
            this.rationale = rationale;
            this.developmentFamily = developmentFamily;
            this.developmentLevel = developmentLevel;
        }
    }
}
