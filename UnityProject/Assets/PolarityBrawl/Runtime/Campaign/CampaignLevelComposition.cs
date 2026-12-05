using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [Serializable]
    public sealed class CampaignLevelCompositionEnvelope
    {
        public string schema = string.Empty;
        public string compositionSha256 = string.Empty;
        public CampaignLevelCompositionManifest manifest = new CampaignLevelCompositionManifest();
    }

    [Serializable]
    public sealed class CampaignLevelCompositionManifest
    {
        public string revision = string.Empty;
        public string levelId = string.Empty;
        public string layoutId = string.Empty;
        public string arenaId = string.Empty;
        public string sourceCatalogSha256 = string.Empty;
        public string sourceBlueprintFile = string.Empty;
        public string sourceBlueprintSha256 = string.Empty;
        public string assetRegisterSha256 = string.Empty;
        public string status = string.Empty;
        public int bodyTargetCount;
        public int compositionTotalHU;
        public int designSourceTotalHU;
        public int designGuaranteedAvailableHU;
        public int designFixedTargetHU;
        public int designReserveHU;
        public int designValueMarginHU;
        public CampaignLevelCompositionCluster[] clusters = Array.Empty<CampaignLevelCompositionCluster>();
        public CampaignLevelCompositionInstance[] instances = Array.Empty<CampaignLevelCompositionInstance>();
    }

    [Serializable]
    public sealed class CampaignLevelCompositionCluster
    {
        public string id = string.Empty;
        public string centerToken = string.Empty;
        public int firstInstanceIndex;
        public int instanceCount;
        public int sourceHU;
    }

    [Serializable]
    public sealed class CampaignLevelCompositionInstance
    {
        public string stableInstanceId = string.Empty;
        public string clusterId = string.Empty;
        public string assetId = string.Empty;
        public int tier;
        public int valueHU;
        public bool enabled;
        public bool collectible;
        public bool permanent;
        public string mobility = string.Empty;
        public string cargoRole = string.Empty;
    }

    internal sealed class CampaignCatalogBytesException : InvalidOperationException
    {
        internal CampaignCatalogBytesException(string message) : base(message) { }
        internal CampaignCatalogBytesException(string message, Exception inner) : base(message, inner) { }
    }

    internal sealed class CampaignCompositionException : InvalidOperationException
    {
        internal CampaignCompositionException(string message) : base(message) { }
        internal CampaignCompositionException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Immutable authority for the non-spatial L001 composition manifest. Every public load returns
    /// a deep copy and rechecks current resource bytes before consulting the internal cache.
    /// </summary>
    public static class CampaignLevelComposition
    {
        public const string ResourcePath = "Campaign/L001-composition";
        public const string Schema = "pb-campaign-composition-v1";
        public const string LevelId = "L001";
        public const string LayoutId = "AR01-LAY-01";
        public const string ArenaId = "AR01";
        public const string Status =
            "COMPOSITION_PASS / POSITION_LAYOUT_MODEL_RUNTIME_UNIQUE_VISUAL_PENDING";
        public const string ExpectedCatalogSha256 =
            "64b600f14a59265ed8040067caefa6e87eca21863a6248328aba521f2cb929f3";
        public const string ExpectedBlueprintFile = "24_LEVEL_BLUEPRINTS_L001_L020.json";
        public const string ExpectedBlueprintSha256 =
            "c3d87710fd1da47d961867bb208104a5938a5d0a4dd45c98dd4759b629a7e038";
        public const string ExpectedAssetRegisterSha256 =
            "5fd351777053e42388ca6ebbd144be910195617a7fc867196d06104c8bbc7295";

        private const int ExpectedBodyCount = 132;
        private const int ExpectedCompositionHU = 720;
        private const int ExpectedFixedTargetHU = 600;
        private const int ExpectedMarginHU = 120;
        private const string StationaryMobility = "stationary";
        private const string NoCargoRole = "none";

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static CampaignLevelCompositionEnvelope cachedEnvelope;
        private static string cachedCatalogFileSha256 = string.Empty;
        private static string cachedCompositionFileSha256 = string.Empty;

#if UNITY_EDITOR
        internal static Func<byte[]> CatalogBytesOverrideForEditorValidation;
        internal static Func<byte[]> CompositionBytesOverrideForEditorValidation;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ResetCacheCore();

        public static CampaignLevelCompositionEnvelope LoadRequired()
        {
            var catalogBytes = LoadCatalogBytesRequired();
            if (catalogBytes == null || catalogBytes.Length == 0)
                throw new CampaignCatalogBytesException(
                    "Campaign catalog resource is missing or empty.");
            var catalogFileSha = Sha256Hex(catalogBytes);
            if (!string.Equals(catalogFileSha, ExpectedCatalogSha256, StringComparison.Ordinal))
                throw new CampaignCatalogBytesException(
                    "Campaign catalog bytes do not match the frozen L001 source.");

            var compositionBytes = LoadCompositionBytesRequired();
            if (compositionBytes == null || compositionBytes.Length == 0)
                throw new CampaignCompositionException(
                    "L001 composition resource is missing or empty.");
            var compositionFileSha = Sha256Hex(compositionBytes);
            if (cachedEnvelope != null &&
                string.Equals(cachedCatalogFileSha256, catalogFileSha, StringComparison.Ordinal) &&
                string.Equals(cachedCompositionFileSha256, compositionFileSha, StringComparison.Ordinal))
                return DeepCopy(cachedEnvelope);

            var parsed = ParseAndValidateRequired(compositionBytes, catalogBytes);
            cachedEnvelope = DeepCopy(parsed);
            cachedCatalogFileSha256 = catalogFileSha;
            cachedCompositionFileSha256 = compositionFileSha;
            return DeepCopy(cachedEnvelope);
        }

        public static CampaignLevelCompositionEnvelope ParseAndValidateRequired(
            byte[] compositionBytes,
            byte[] catalogBytes)
        {
            var level = ParseVerifiedCatalog(catalogBytes, out var catalogSha256);
            if (compositionBytes == null || compositionBytes.Length == 0)
                throw new CampaignCompositionException("L001 composition resource is missing or empty.");

            var compositionText = DecodeUtf8NoBom(
                compositionBytes,
                "L001 composition resource",
                true);
            var expected = CreateExpectedEnvelope(level, catalogSha256);
            var expectedBytes = SerializeEnvelopeCanonical(expected);
            if (!BytesEqual(compositionBytes, expectedBytes))
                throw new CampaignCompositionException(
                    "L001 composition resource bytes are not the canonical frozen envelope.");

            CampaignLevelCompositionEnvelope actual;
            try
            {
                actual = JsonUtility.FromJson<CampaignLevelCompositionEnvelope>(compositionText);
            }
            catch (Exception exception)
            {
                throw new CampaignCompositionException(
                    "L001 composition JSON could not be parsed.", exception);
            }
            if (actual == null || actual.manifest == null)
                throw new CampaignCompositionException("L001 composition envelope is incomplete.");

            ValidateEnvelopeAgainstExpected(actual, expected);
            return DeepCopy(actual);
        }

        public static CampaignLevelCompositionEnvelope CreateExpectedEnvelope(
            CampaignLevelRecord level,
            string verifiedCatalogSha256)
        {
            var manifest = BuildExpectedManifest(level, verifiedCatalogSha256);
            var compactManifestBytes = SerializeManifestCompact(manifest);
            return new CampaignLevelCompositionEnvelope
            {
                schema = Schema,
                compositionSha256 = Sha256Hex(compactManifestBytes),
                manifest = manifest
            };
        }

        public static byte[] SerializeEnvelopeCanonical(CampaignLevelCompositionEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            return StrictUtf8.GetBytes(JsonUtility.ToJson(envelope, true) + "\n");
        }

        public static string Sha256Hex(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes);
                var builder = new StringBuilder(digest.Length * 2);
                for (var index = 0; index < digest.Length; index++)
                    builder.Append(digest[index].ToString("x2"));
                return builder.ToString();
            }
        }

        internal static CampaignLevelCompositionManifest DeepCopyManifest(
            CampaignLevelCompositionManifest source) => DeepCopy(source);

#if UNITY_EDITOR
        public static void ResetCacheForEditorValidation()
        {
            ResetCacheCore();
            CatalogBytesOverrideForEditorValidation = null;
            CompositionBytesOverrideForEditorValidation = null;
        }
#endif

        private static CampaignLevelRecord ParseVerifiedCatalog(
            byte[] catalogBytes,
            out string catalogSha256)
        {
            if (catalogBytes == null || catalogBytes.Length == 0)
                throw new CampaignCatalogBytesException("Campaign catalog resource is missing or empty.");
            catalogSha256 = Sha256Hex(catalogBytes);
            if (!string.Equals(catalogSha256, ExpectedCatalogSha256, StringComparison.Ordinal))
                throw new CampaignCatalogBytesException(
                    "Campaign catalog bytes do not match the frozen L001 source.");

            var catalogText = DecodeUtf8NoBom(catalogBytes, "Campaign catalog resource", false);
            CampaignCatalogPayload payload;
            try
            {
                payload = CampaignCatalog.ParseAndValidateRequired(catalogText);
            }
            catch (Exception exception)
            {
                throw new CampaignCatalogBytesException(
                    "Campaign catalog could not be validated for L001 composition.", exception);
            }

            CampaignLevelRecord level = null;
            foreach (var candidate in payload.levels)
            {
                if (candidate == null ||
                    !string.Equals(candidate.levelId, LevelId, StringComparison.Ordinal)) continue;
                if (level != null)
                    throw new CampaignCatalogBytesException("Campaign catalog contains duplicate L001 rows.");
                level = candidate;
            }
            if (level == null)
                throw new CampaignCatalogBytesException("Campaign catalog does not contain L001.");
            return level;
        }

        private static CampaignLevelCompositionManifest BuildExpectedManifest(
            CampaignLevelRecord level,
            string verifiedCatalogSha256)
        {
            ValidateExactL001(level, verifiedCatalogSha256);
            var assetsByTier = BuildAllowedAssets(level);
            var tierCursors = new int[CampaignCatalog.TierCount + 1];
            var instances = new List<CampaignLevelCompositionInstance>(ExpectedBodyCount);
            var clusters = new List<CampaignLevelCompositionCluster>(level.clusters.Length);

            foreach (var sourceCluster in level.clusters)
            {
                var firstInstanceIndex = instances.Count;
                var clusterHU = 0;
                for (var tier = 1; tier <= CampaignCatalog.TierCount; tier++)
                {
                    var count = CampaignCatalog.TierValue(sourceCluster.tierCounts, tier);
                    if (count <= 0) continue;
                    var allowedAssets = assetsByTier[tier];
                    if (allowedAssets == null || allowedAssets.Count == 0)
                        throw new CampaignCompositionException(
                            "L001 has instances without an allowed Asset family for T" + tier + ".");
                    var valueHU = DefaultValueHU(tier);
                    for (var localOrdinal = 1; localOrdinal <= count; localOrdinal++)
                    {
                        var assetId = allowedAssets[tierCursors[tier] % allowedAssets.Count];
                        tierCursors[tier]++;
                        instances.Add(new CampaignLevelCompositionInstance
                        {
                            stableInstanceId = "PB_L001_" + sourceCluster.id + "_T" + tier + "_" +
                                               localOrdinal.ToString("000"),
                            clusterId = sourceCluster.id,
                            assetId = assetId,
                            tier = tier,
                            valueHU = valueHU,
                            enabled = true,
                            collectible = true,
                            permanent = false,
                            mobility = StationaryMobility,
                            cargoRole = NoCargoRole
                        });
                        clusterHU = checked(clusterHU + valueHU);
                    }
                }
                clusters.Add(new CampaignLevelCompositionCluster
                {
                    id = sourceCluster.id,
                    centerToken = sourceCluster.center,
                    firstInstanceIndex = firstInstanceIndex,
                    instanceCount = instances.Count - firstInstanceIndex,
                    sourceHU = clusterHU
                });
            }

            var compositionHU = 0;
            foreach (var instance in instances)
                compositionHU = checked(compositionHU + instance.valueHU);

            var manifest = new CampaignLevelCompositionManifest
            {
                revision = CampaignCatalog.Revision,
                levelId = level.levelId,
                layoutId = level.layoutId,
                arenaId = level.arenaId,
                sourceCatalogSha256 = verifiedCatalogSha256,
                sourceBlueprintFile = level.sourceFile,
                sourceBlueprintSha256 = level.sourceSha256,
                assetRegisterSha256 = ExpectedAssetRegisterSha256,
                status = Status,
                bodyTargetCount = level.bodyTargetCount,
                compositionTotalHU = compositionHU,
                designSourceTotalHU = level.sourceTotalHU,
                designGuaranteedAvailableHU = level.guaranteedAvailableHU,
                designFixedTargetHU = level.fixedTargetHU,
                designReserveHU = level.reserveHU,
                designValueMarginHU = checked(level.guaranteedAvailableHU - level.fixedTargetHU),
                clusters = clusters.ToArray(),
                instances = instances.ToArray()
            };
            ValidateManifestShape(manifest);
            return manifest;
        }

        private static void ValidateExactL001(
            CampaignLevelRecord level,
            string verifiedCatalogSha256)
        {
            if (level == null ||
                !string.Equals(verifiedCatalogSha256, ExpectedCatalogSha256, StringComparison.Ordinal) ||
                !string.Equals(level.levelId, LevelId, StringComparison.Ordinal) ||
                !string.Equals(level.layoutId, LayoutId, StringComparison.Ordinal) ||
                !string.Equals(level.arenaId, ArenaId, StringComparison.Ordinal) ||
                !string.Equals(level.sourceFile, ExpectedBlueprintFile, StringComparison.Ordinal) ||
                !string.Equals(level.sourceSha256, ExpectedBlueprintSha256, StringComparison.Ordinal) ||
                !string.Equals(level.status, CampaignCatalog.BlueprintPendingStatus, StringComparison.Ordinal) ||
                level.bodyTargetCount != ExpectedBodyCount ||
                level.sourceTotalHU != ExpectedCompositionHU ||
                level.guaranteedAvailableHU != ExpectedCompositionHU ||
                level.fixedTargetHU != ExpectedFixedTargetHU ||
                level.reserveHU != 0 ||
                level.tierMix == null || level.clusters == null || level.clusters.Length != 5 ||
                level.assetFamilies == null || level.assetFamilies.Length != 4)
                throw new CampaignCompositionException("Campaign catalog L001 does not match the frozen identity.");

            var expectedTierMix = new[] { 0, 42, 28, 24, 38, 0, 0, 0, 0, 0, 0, 0, 0 };
            for (var tier = 1; tier <= CampaignCatalog.TierCount; tier++)
                if (CampaignCatalog.TierValue(level.tierMix, tier) != expectedTierMix[tier])
                    throw new CampaignCompositionException("Campaign catalog L001 TierMix changed.");

            var expectedClusterIds = new[] { "C0", "C1", "C2", "C3", "C4" };
            var expectedCenters = new[] { "S@18,18", "A@30,20", "B@43,29", "C@55,42", "P@30,44" };
            var expectedClusterTiers = new[,]
            {
                { 17, 6, 3, 3 },
                { 12, 8, 4, 2 },
                { 8, 7, 6, 7 },
                { 3, 5, 7, 11 },
                { 2, 2, 4, 15 }
            };
            for (var clusterIndex = 0; clusterIndex < level.clusters.Length; clusterIndex++)
            {
                var cluster = level.clusters[clusterIndex];
                if (cluster == null ||
                    !string.Equals(cluster.id, expectedClusterIds[clusterIndex], StringComparison.Ordinal) ||
                    !string.Equals(cluster.center, expectedCenters[clusterIndex], StringComparison.Ordinal) ||
                    cluster.tierCounts == null)
                    throw new CampaignCompositionException("Campaign catalog L001 cluster identity changed.");
                for (var tier = 1; tier <= CampaignCatalog.TierCount; tier++)
                {
                    var expected = tier <= 4 ? expectedClusterTiers[clusterIndex, tier - 1] : 0;
                    if (CampaignCatalog.TierValue(cluster.tierCounts, tier) != expected)
                        throw new CampaignCompositionException("Campaign catalog L001 cluster Tier counts changed.");
                }
            }

            var expectedRules = new[]
            {
                "001..003=T1", "004..005=T2", "006..007=T3", "008=T4"
            };
            for (var index = 0; index < expectedRules.Length; index++)
                if (!string.Equals(level.assetFamilies[index], expectedRules[index], StringComparison.Ordinal))
                    throw new CampaignCompositionException("Campaign catalog L001 asset-family rules changed.");
        }

        private static List<string>[] BuildAllowedAssets(CampaignLevelRecord level)
        {
            var result = new List<string>[CampaignCatalog.TierCount + 1];
            for (var tier = 1; tier <= CampaignCatalog.TierCount; tier++)
                result[tier] = new List<string>();

            foreach (var rule in level.assetFamilies)
            {
                if (!CampaignCatalog.TryParseAssetFamilyRule(
                        rule, out var startSlot, out var endSlot, out var tier, out var permanent) ||
                    permanent)
                    throw new CampaignCompositionException("L001 asset-family rule is invalid.");
                for (var slot = startSlot; slot <= endSlot; slot++)
                    result[tier].Add("PB_" + ArenaId + "_OBJ_" + slot.ToString("000"));
            }
            for (var tier = 1; tier <= CampaignCatalog.TierCount; tier++)
                result[tier].Sort(StringComparer.Ordinal);
            return result;
        }

        private static int DefaultValueHU(int tier)
        {
            switch (tier)
            {
                case 1: return 2;
                case 2: return 4;
                case 3: return 6;
                case 4: return 10;
                case 5: return 16;
                case 6: return 24;
                case 7: return 43;
                case 8: return 58;
                case 9: return 80;
                case 10: return 88;
                case 11: return 118;
                case 12: return 160;
                default: throw new ArgumentOutOfRangeException(nameof(tier));
            }
        }

        private static void ValidateEnvelopeAgainstExpected(
            CampaignLevelCompositionEnvelope actual,
            CampaignLevelCompositionEnvelope expected)
        {
            if (!string.Equals(actual.schema, Schema, StringComparison.Ordinal) ||
                !IsLowercaseSha256(actual.compositionSha256) || actual.manifest == null)
                throw new CampaignCompositionException("L001 composition envelope fields are invalid.");

            var actualDigest = Sha256Hex(SerializeManifestCompact(actual.manifest));
            if (!string.Equals(actualDigest, actual.compositionSha256, StringComparison.Ordinal) ||
                !string.Equals(actual.compositionSha256, expected.compositionSha256, StringComparison.Ordinal) ||
                !string.Equals(
                    JsonUtility.ToJson(actual.manifest, false),
                    JsonUtility.ToJson(expected.manifest, false),
                    StringComparison.Ordinal))
                throw new CampaignCompositionException("L001 composition manifest does not match the frozen authority.");
            ValidateManifestShape(actual.manifest);
        }

        private static void ValidateManifestShape(CampaignLevelCompositionManifest manifest)
        {
            if (manifest == null ||
                !string.Equals(manifest.revision, CampaignCatalog.Revision, StringComparison.Ordinal) ||
                !string.Equals(manifest.levelId, LevelId, StringComparison.Ordinal) ||
                !string.Equals(manifest.layoutId, LayoutId, StringComparison.Ordinal) ||
                !string.Equals(manifest.arenaId, ArenaId, StringComparison.Ordinal) ||
                !string.Equals(manifest.sourceCatalogSha256, ExpectedCatalogSha256, StringComparison.Ordinal) ||
                !string.Equals(manifest.sourceBlueprintFile, ExpectedBlueprintFile, StringComparison.Ordinal) ||
                !string.Equals(manifest.sourceBlueprintSha256, ExpectedBlueprintSha256, StringComparison.Ordinal) ||
                !string.Equals(manifest.assetRegisterSha256, ExpectedAssetRegisterSha256, StringComparison.Ordinal) ||
                !string.Equals(manifest.status, Status, StringComparison.Ordinal) ||
                manifest.bodyTargetCount != ExpectedBodyCount ||
                manifest.compositionTotalHU != ExpectedCompositionHU ||
                manifest.designSourceTotalHU != ExpectedCompositionHU ||
                manifest.designGuaranteedAvailableHU != ExpectedCompositionHU ||
                manifest.designFixedTargetHU != ExpectedFixedTargetHU ||
                manifest.designReserveHU != 0 ||
                manifest.designValueMarginHU != ExpectedMarginHU ||
                manifest.clusters == null || manifest.clusters.Length != 5 ||
                manifest.instances == null || manifest.instances.Length != ExpectedBodyCount)
                throw new CampaignCompositionException("L001 composition manifest header is invalid.");

            var expectedClusterIds = new[] { "C0", "C1", "C2", "C3", "C4" };
            var expectedCenters = new[] { "S@18,18", "A@30,20", "B@43,29", "C@55,42", "P@30,44" };
            var expectedStarts = new[] { 0, 29, 55, 83, 109 };
            var expectedCounts = new[] { 29, 26, 28, 26, 23 };
            var expectedHU = new[] { 106, 100, 150, 178, 186 };
            for (var index = 0; index < manifest.clusters.Length; index++)
            {
                var cluster = manifest.clusters[index];
                if (cluster == null ||
                    !string.Equals(cluster.id, expectedClusterIds[index], StringComparison.Ordinal) ||
                    !string.Equals(cluster.centerToken, expectedCenters[index], StringComparison.Ordinal) ||
                    cluster.firstInstanceIndex != expectedStarts[index] ||
                    cluster.instanceCount != expectedCounts[index] ||
                    cluster.sourceHU != expectedHU[index])
                    throw new CampaignCompositionException("L001 composition cluster summary is invalid.");
            }

            var stableIds = new HashSet<string>(StringComparer.Ordinal);
            var totalHU = 0;
            for (var index = 0; index < manifest.instances.Length; index++)
            {
                var instance = manifest.instances[index];
                if (instance == null || string.IsNullOrEmpty(instance.stableInstanceId) ||
                    !stableIds.Add(instance.stableInstanceId) ||
                    instance.tier < 1 || instance.tier > CampaignCatalog.TierCount ||
                    instance.valueHU != DefaultValueHU(instance.tier) || !instance.enabled ||
                    !instance.collectible || instance.permanent ||
                    !string.Equals(instance.mobility, StationaryMobility, StringComparison.Ordinal) ||
                    !string.Equals(instance.cargoRole, NoCargoRole, StringComparison.Ordinal))
                    throw new CampaignCompositionException("L001 composition instance state is invalid.");
                totalHU = checked(totalHU + instance.valueHU);
            }
            if (totalHU != ExpectedCompositionHU)
                throw new CampaignCompositionException("L001 composition HU total is invalid.");
        }

        private static byte[] SerializeManifestCompact(CampaignLevelCompositionManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            return StrictUtf8.GetBytes(JsonUtility.ToJson(manifest, false));
        }

        private static string DecodeUtf8NoBom(byte[] bytes, string subject, bool requireOneTrailingLf)
        {
            if (bytes == null || bytes.Length == 0)
                throw new CampaignCompositionException(subject + " is empty.");
            if (HasBom(bytes))
                throw new CampaignCompositionException(subject + " must not contain a BOM.");
            if (requireOneTrailingLf &&
                (bytes[bytes.Length - 1] != (byte)'\n' ||
                 bytes.Length >= 2 && bytes[bytes.Length - 2] == (byte)'\n'))
                throw new CampaignCompositionException(subject + " must end with exactly one LF.");
            try
            {
                return StrictUtf8.GetString(bytes);
            }
            catch (Exception exception)
            {
                throw new CampaignCompositionException(subject + " is not strict UTF-8.", exception);
            }
        }

        private static bool HasBom(byte[] bytes)
        {
            return bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ||
                   bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe ||
                   bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff ||
                   bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 &&
                   bytes[2] == 0xfe && bytes[3] == 0xff;
        }

        private static bool IsLowercaseSha256(string value)
        {
            if (value == null || value.Length != 64) return false;
            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (!(character >= '0' && character <= '9') &&
                    !(character >= 'a' && character <= 'f')) return false;
            }
            return true;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }

        private static byte[] LoadCatalogBytesRequired()
        {
#if UNITY_EDITOR
            if (CatalogBytesOverrideForEditorValidation != null)
                return CloneBytes(CatalogBytesOverrideForEditorValidation());
#endif
            var asset = Resources.Load<TextAsset>(CampaignCatalog.ResourcePath);
            if (asset == null) throw new CampaignCatalogBytesException("Campaign catalog resource is missing.");
            return CloneBytes(asset.bytes);
        }

        private static byte[] LoadCompositionBytesRequired()
        {
#if UNITY_EDITOR
            if (CompositionBytesOverrideForEditorValidation != null)
                return CloneBytes(CompositionBytesOverrideForEditorValidation());
#endif
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null) throw new CampaignCompositionException("L001 composition resource is missing.");
            return CloneBytes(asset.bytes);
        }

        private static byte[] CloneBytes(byte[] source)
        {
            if (source == null) return null;
            var result = new byte[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }

        private static CampaignLevelCompositionEnvelope DeepCopy(CampaignLevelCompositionEnvelope source)
        {
            if (source == null) return null;
            return new CampaignLevelCompositionEnvelope
            {
                schema = source.schema,
                compositionSha256 = source.compositionSha256,
                manifest = DeepCopy(source.manifest)
            };
        }

        private static CampaignLevelCompositionManifest DeepCopy(CampaignLevelCompositionManifest source)
        {
            if (source == null) return null;
            var clusters = source.clusters == null
                ? null
                : new CampaignLevelCompositionCluster[source.clusters.Length];
            if (clusters != null)
                for (var index = 0; index < clusters.Length; index++)
                {
                    var value = source.clusters[index];
                    if (value == null) continue;
                    clusters[index] = new CampaignLevelCompositionCluster
                    {
                        id = value.id,
                        centerToken = value.centerToken,
                        firstInstanceIndex = value.firstInstanceIndex,
                        instanceCount = value.instanceCount,
                        sourceHU = value.sourceHU
                    };
                }

            var instances = source.instances == null
                ? null
                : new CampaignLevelCompositionInstance[source.instances.Length];
            if (instances != null)
                for (var index = 0; index < instances.Length; index++)
                {
                    var value = source.instances[index];
                    if (value == null) continue;
                    instances[index] = new CampaignLevelCompositionInstance
                    {
                        stableInstanceId = value.stableInstanceId,
                        clusterId = value.clusterId,
                        assetId = value.assetId,
                        tier = value.tier,
                        valueHU = value.valueHU,
                        enabled = value.enabled,
                        collectible = value.collectible,
                        permanent = value.permanent,
                        mobility = value.mobility,
                        cargoRole = value.cargoRole
                    };
                }

            return new CampaignLevelCompositionManifest
            {
                revision = source.revision,
                levelId = source.levelId,
                layoutId = source.layoutId,
                arenaId = source.arenaId,
                sourceCatalogSha256 = source.sourceCatalogSha256,
                sourceBlueprintFile = source.sourceBlueprintFile,
                sourceBlueprintSha256 = source.sourceBlueprintSha256,
                assetRegisterSha256 = source.assetRegisterSha256,
                status = source.status,
                bodyTargetCount = source.bodyTargetCount,
                compositionTotalHU = source.compositionTotalHU,
                designSourceTotalHU = source.designSourceTotalHU,
                designGuaranteedAvailableHU = source.designGuaranteedAvailableHU,
                designFixedTargetHU = source.designFixedTargetHU,
                designReserveHU = source.designReserveHU,
                designValueMarginHU = source.designValueMarginHU,
                clusters = clusters,
                instances = instances
            };
        }

        private static void ResetCacheCore()
        {
            cachedEnvelope = null;
            cachedCatalogFileSha256 = string.Empty;
            cachedCompositionFileSha256 = string.Empty;
        }
    }
}
