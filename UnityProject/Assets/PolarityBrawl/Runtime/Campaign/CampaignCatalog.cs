using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [Serializable]
    public sealed class CampaignCatalogSource
    {
        public string file = string.Empty;
        public string sha256 = string.Empty;
        public int firstLevel;
        public int lastLevel;
    }

    [Serializable]
    public sealed class CampaignTierCounts
    {
        public int T1;
        public int T2;
        public int T3;
        public int T4;
        public int T5;
        public int T6;
        public int T7;
        public int T8;
        public int T9;
        public int T10;
        public int T11;
        public int T12;
    }

    [Serializable]
    public sealed class CampaignClusterRecord
    {
        public string id = string.Empty;
        public string center = string.Empty;
        public CampaignTierCounts tierCounts = new CampaignTierCounts();
    }

    [Serializable]
    public sealed class CampaignLevelRecord
    {
        public string levelId = string.Empty;
        public string layoutId = string.Empty;
        public string arenaId = string.Empty;
        public string title = string.Empty;
        public string playerSpawn = string.Empty;
        public string zoneGraph = string.Empty;
        public string rivals = string.Empty;
        public string trafficPedestrians = string.Empty;
        public string criticalRoute = string.Empty;
        public string alternativeRoute = string.Empty;
        public string tailRisk = string.Empty;
        public string blueprintAcceptance = string.Empty;
        public string status = string.Empty;
        public string sourceFile = string.Empty;
        public string sourceSha256 = string.Empty;
        public int chapter;
        public int chapterLevel;
        public int bodyTargetCount;
        public int sourceTotalHU;
        public int guaranteedAvailableHU;
        public int reserveHU;
        public int fixedTargetHU;
        public CampaignTierCounts tierMix = new CampaignTierCounts();
        public CampaignClusterRecord[] clusters = Array.Empty<CampaignClusterRecord>();
        public string[] assetFamilies = Array.Empty<string>();

        public int Ordinal => (chapter - 1) * CampaignCatalog.LevelsPerChapter + chapterLevel;
    }

    [Serializable]
    public sealed class CampaignCatalogPayload
    {
        public string schema = string.Empty;
        public string revision = string.Empty;
        public CampaignCatalogSource[] sources = Array.Empty<CampaignCatalogSource>();
        public CampaignLevelRecord[] levels = Array.Empty<CampaignLevelRecord>();
    }

    public static class CampaignCatalog
    {
        public const string ResourcePath = "Campaign/pb-campaign-v2";
        public const string Schema = "pb-campaign-runtime-v3";
        public const string Revision = "PB-YANDEX-DOC-V2-WIP";
        public const int ChapterCount = 10;
        public const int LevelsPerChapter = 10;
        public const int LevelCount = ChapterCount * LevelsPerChapter;
        public const int RequiredSourceCount = 5;
        public const string BlueprintPendingStatus =
            "BLUEPRINT_PASS / DATA_MODEL_RUNTIME_VISUAL_PENDING";

        private static readonly string[] ExpectedSourceFiles =
        {
            "24_LEVEL_BLUEPRINTS_L001_L020.json",
            "25_LEVEL_BLUEPRINTS_L021_L040.json",
            "26_LEVEL_BLUEPRINTS_L041_L060.json",
            "27_LEVEL_BLUEPRINTS_L061_L080.json",
            "28_LEVEL_BLUEPRINTS_L081_L100.json"
        };

        private static readonly string[] ExpectedSourceHashes =
        {
            "c3d87710fd1da47d961867bb208104a5938a5d0a4dd45c98dd4759b629a7e038",
            "e6ea32096e3f9c864573bfc7d04bb8b1cbd0f07039ec45921a468de1ba4a9df8",
            "29e9489bc5e3e0b3278a18a2796f8cfb710ba4266730fe0e500b8e18b0bb042a",
            "6033dd5382b2b68c6736fd172b6b3f6b17dfbdf88e74a0fc438a67b678db73ad",
            "ded3a73a74b0635356502bce6ac6469a2b0ada3469d96445951a8e1770e0ca8a"
        };

        private static CampaignCatalogPayload loaded;
        private static Dictionary<string, CampaignLevelRecord> byId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ResetCache();

        public static string CanonicalSourceFileAt(int index)
        {
            if (index < 0 || index >= RequiredSourceCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return ExpectedSourceFiles[index];
        }

        public static string CanonicalSourceSha256At(int index)
        {
            if (index < 0 || index >= RequiredSourceCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return ExpectedSourceHashes[index];
        }

        public static CampaignCatalogPayload LoadRequired()
        {
            if (loaded != null) return loaded;
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
                throw new InvalidOperationException(
                    "Campaign catalog is missing. Run Polarity Brawl/Campaign/Bake Canonical Catalog.");
            loaded = ParseAndValidateRequired(asset.text);
            byId = BuildIndex(loaded);
            return loaded;
        }

        public static CampaignCatalogPayload ParseAndValidateRequired(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("Campaign catalog JSON is empty.");
            CampaignCatalogPayload candidate;
            try
            {
                candidate = JsonUtility.FromJson<CampaignCatalogPayload>(json);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("Campaign catalog JSON could not be parsed.", exception);
            }
            ValidateOrThrow(candidate);
            return candidate;
        }

        public static CampaignLevelRecord FindRequired(string levelId)
        {
            LoadRequired();
            if (levelId == null || !byId.TryGetValue(levelId, out var level))
                throw new ArgumentException("Unknown Campaign LevelId: " + levelId, nameof(levelId));
            return level;
        }

        public static CampaignLevelRecord LevelAt(int ordinal)
        {
            var payload = LoadRequired();
            if (ordinal < 1 || ordinal > payload.levels.Length)
                throw new ArgumentOutOfRangeException(nameof(ordinal));
            return payload.levels[ordinal - 1];
        }

#if UNITY_EDITOR
        public static void ResetCacheForEditorValidation() => ResetCache();
#endif

        private static void ResetCache()
        {
            loaded = null;
            byId = null;
        }

        private static Dictionary<string, CampaignLevelRecord> BuildIndex(CampaignCatalogPayload payload)
        {
            var result = new Dictionary<string, CampaignLevelRecord>(LevelCount, StringComparer.Ordinal);
            foreach (var level in payload.levels) result.Add(level.levelId, level);
            return result;
        }

        public static void ValidateOrThrow(CampaignCatalogPayload payload)
        {
            if (payload == null || !string.Equals(payload.schema, Schema, StringComparison.Ordinal) ||
                !string.Equals(payload.revision, Revision, StringComparison.Ordinal))
                throw new InvalidOperationException("Campaign catalog schema/revision is invalid.");
            if (payload.sources == null || payload.sources.Length != RequiredSourceCount)
                throw new InvalidOperationException("Campaign catalog must bind exactly five canonical source files.");
            if (payload.levels == null || payload.levels.Length != LevelCount)
                throw new InvalidOperationException("Campaign catalog must contain exactly 100 levels.");

            for (var sourceIndex = 0; sourceIndex < payload.sources.Length; sourceIndex++)
            {
                var source = payload.sources[sourceIndex];
                var first = sourceIndex * 20 + 1;
                var last = first + 19;
                if (source == null ||
                    !string.Equals(source.file, ExpectedSourceFiles[sourceIndex], StringComparison.Ordinal) ||
                    !string.Equals(source.sha256, ExpectedSourceHashes[sourceIndex], StringComparison.Ordinal) ||
                    source.firstLevel != first || source.lastLevel != last)
                    throw new InvalidOperationException(
                        "Campaign canonical source binding is invalid at index " + sourceIndex + ".");
            }

            var levelIds = new HashSet<string>(StringComparer.Ordinal);
            var layoutIds = new HashSet<string>(StringComparer.Ordinal);
            var titles = new HashSet<string>(StringComparer.Ordinal);
            var zoneGraphs = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < payload.levels.Length; index++)
            {
                var level = payload.levels[index];
                var ordinal = index + 1;
                var expectedId = "L" + ordinal.ToString("000");
                var expectedChapter = (ordinal - 1) / LevelsPerChapter + 1;
                var expectedChapterLevel = (ordinal - 1) % LevelsPerChapter + 1;
                var expectedArena = "AR" + expectedChapter.ToString("00");
                var sourceIndex = index / 20;
                var source = payload.sources[sourceIndex];
                var marginValid = level != null &&
                                  (long)level.guaranteedAvailableHU * 5L >=
                                  (long)level.fixedTargetHU * 6L;

                if (level == null || level.levelId != expectedId ||
                    level.chapter != expectedChapter || level.chapterLevel != expectedChapterLevel ||
                    level.Ordinal != ordinal || level.arenaId != expectedArena ||
                    string.IsNullOrWhiteSpace(level.layoutId) || !layoutIds.Add(level.layoutId) ||
                    string.IsNullOrWhiteSpace(level.title) || !titles.Add(level.title) ||
                    !levelIds.Add(level.levelId) || string.IsNullOrWhiteSpace(level.playerSpawn) ||
                    string.IsNullOrWhiteSpace(level.zoneGraph) || !zoneGraphs.Add(level.zoneGraph) ||
                    string.IsNullOrWhiteSpace(level.rivals) ||
                    string.IsNullOrWhiteSpace(level.trafficPedestrians) ||
                    string.IsNullOrWhiteSpace(level.criticalRoute) ||
                    string.IsNullOrWhiteSpace(level.alternativeRoute) ||
                    level.criticalRoute == level.alternativeRoute ||
                    string.IsNullOrWhiteSpace(level.tailRisk) ||
                    string.IsNullOrWhiteSpace(level.blueprintAcceptance) ||
                    level.status != BlueprintPendingStatus || level.bodyTargetCount <= 0 ||
                    level.fixedTargetHU <= 0 || level.sourceTotalHU <= 0 ||
                    level.guaranteedAvailableHU < level.fixedTargetHU || !marginValid ||
                    level.sourceTotalHU < level.guaranteedAvailableHU ||
                    level.reserveHU != level.sourceTotalHU - level.guaranteedAvailableHU ||
                    level.sourceFile != source.file || level.sourceSha256 != source.sha256)
                    throw new InvalidOperationException("Campaign level record is invalid at " + expectedId + ".");

                ValidateBlueprintData(level, expectedId);
            }
        }

        public const int TierCount = 12;

        private static void ValidateBlueprintData(
            CampaignLevelRecord level,
            string expectedId)
        {
            if (level.tierMix == null || level.clusters == null ||
                level.clusters.Length == 0 || level.assetFamilies == null ||
                level.assetFamilies.Length == 0)
                throw new InvalidOperationException(
                    "Campaign blueprint data is missing at " + expectedId + ".");

            long tierTotal = 0;
            for (var tier = 1; tier <= TierCount; tier++)
            {
                var value = TierValue(level.tierMix, tier);
                if (value < 0)
                    throw new InvalidOperationException(
                        "Campaign tier mix is negative at " + expectedId + ".");
                tierTotal += value;
                if (tierTotal > int.MaxValue)
                    throw new InvalidOperationException(
                        "Campaign tier mix overflowed at " + expectedId + ".");
            }
            if (tierTotal != level.bodyTargetCount)
                throw new InvalidOperationException(
                    "Campaign tier mix total is invalid at " + expectedId + ".");

            var clusterIds = new HashSet<string>(StringComparer.Ordinal);
            var aggregate = new long[TierCount];
            long clusterAggregateTotal = 0;
            foreach (var cluster in level.clusters)
            {
                if (cluster == null || string.IsNullOrWhiteSpace(cluster.id) ||
                    !clusterIds.Add(cluster.id) || string.IsNullOrWhiteSpace(cluster.center) ||
                    cluster.tierCounts == null)
                    throw new InvalidOperationException(
                        "Campaign cluster identity is invalid at " + expectedId + ".");

                long clusterTotal = 0;
                for (var tier = 1; tier <= TierCount; tier++)
                {
                    var value = TierValue(cluster.tierCounts, tier);
                    if (value < 0)
                        throw new InvalidOperationException(
                            "Campaign cluster tier is negative at " + expectedId + ".");
                    aggregate[tier - 1] += value;
                    clusterTotal += value;
                    if (aggregate[tier - 1] > int.MaxValue || clusterTotal > int.MaxValue)
                        throw new InvalidOperationException(
                            "Campaign cluster aggregate overflowed at " + expectedId + ".");
                }
                if (clusterTotal <= 0)
                    throw new InvalidOperationException(
                        "Campaign cluster is empty at " + expectedId + ".");
                clusterAggregateTotal += clusterTotal;
                if (clusterAggregateTotal > int.MaxValue)
                    throw new InvalidOperationException(
                        "Campaign cluster total overflowed at " + expectedId + ".");
            }

            if (clusterAggregateTotal != level.bodyTargetCount)
                throw new InvalidOperationException(
                    "Campaign cluster total is invalid at " + expectedId + ".");
            for (var tier = 1; tier <= TierCount; tier++)
                if (aggregate[tier - 1] != TierValue(level.tierMix, tier))
                    throw new InvalidOperationException(
                        "Campaign cluster tiers do not match tier mix at " + expectedId + ".");

            var ruleValues = new HashSet<string>(StringComparer.Ordinal);
            var expandedSlots = new HashSet<int>();
            foreach (var rule in level.assetFamilies)
            {
                if (string.IsNullOrWhiteSpace(rule) || !ruleValues.Add(rule) ||
                    !TryParseAssetFamilyRule(rule, out var startSlot, out var endSlot,
                        out _, out _))
                    throw new InvalidOperationException(
                        "Campaign slot-family rule is invalid at " + expectedId + ".");
                for (var slot = startSlot; slot <= endSlot; slot++)
                    if (!expandedSlots.Add(slot))
                        throw new InvalidOperationException(
                            "Campaign slot-family rules overlap at " + expectedId + ".");
            }
        }

        public static int TierValue(CampaignTierCounts counts, int tier)
        {
            switch (tier)
            {
                case 1: return counts.T1;
                case 2: return counts.T2;
                case 3: return counts.T3;
                case 4: return counts.T4;
                case 5: return counts.T5;
                case 6: return counts.T6;
                case 7: return counts.T7;
                case 8: return counts.T8;
                case 9: return counts.T9;
                case 10: return counts.T10;
                case 11: return counts.T11;
                case 12: return counts.T12;
                default: throw new ArgumentOutOfRangeException(nameof(tier));
            }
        }

        public static bool TryParseAssetFamilyRule(
            string rule,
            out int startSlot,
            out int endSlot,
            out int tier,
            out bool permanent)
        {
            startSlot = 0;
            endSlot = 0;
            tier = 0;
            permanent = false;
            if (string.IsNullOrEmpty(rule)) return false;

            var equals = rule.IndexOf('=');
            if (equals <= 0 || equals != rule.LastIndexOf('=')) return false;
            var range = rule.Substring(0, equals);
            var tierToken = rule.Substring(equals + 1);
            var separator = range.IndexOf("..", StringComparison.Ordinal);
            if (separator < 0)
            {
                if (!TryParseSlot(range, out startSlot)) return false;
                endSlot = startSlot;
            }
            else
            {
                if (separator != 3 || range.Length != 8 ||
                    range.LastIndexOf("..", StringComparison.Ordinal) != separator ||
                    !TryParseSlot(range.Substring(0, 3), out startSlot) ||
                    !TryParseSlot(range.Substring(5, 3), out endSlot) ||
                    startSlot > endSlot)
                    return false;
            }

            if (tierToken.EndsWith("/P", StringComparison.Ordinal))
            {
                permanent = true;
                tierToken = tierToken.Substring(0, tierToken.Length - 2);
            }
            if (tierToken.Length == 2 && tierToken[0] == 'T' &&
                tierToken[1] >= '1' && tierToken[1] <= '9')
                tier = tierToken[1] - '0';
            else if (tierToken.Length == 3 && tierToken[0] == 'T' &&
                     tierToken[1] == '1' && tierToken[2] >= '0' && tierToken[2] <= '2')
                tier = 10 + tierToken[2] - '0';
            else
                return false;

            return !permanent || tier == 12;
        }

        private static bool TryParseSlot(string value, out int slot)
        {
            slot = 0;
            if (value == null || value.Length != 3) return false;
            for (var index = 0; index < value.Length; index++)
            {
                var digit = value[index];
                if (digit < '0' || digit > '9') return false;
                slot = slot * 10 + digit - '0';
            }
            return slot > 0;
        }
    }
}
