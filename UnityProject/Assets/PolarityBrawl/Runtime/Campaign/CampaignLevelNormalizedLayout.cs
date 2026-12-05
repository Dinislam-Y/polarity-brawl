using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [Serializable]
    public sealed class CampaignNormalizedLayoutEnvelope
    {
        public string schema = string.Empty;
        public string layoutSha256 = string.Empty;
        public CampaignNormalizedLayoutManifest manifest = new CampaignNormalizedLayoutManifest();
    }

    [Serializable]
    public sealed class CampaignNormalizedLayoutManifest
    {
        public string revision = string.Empty;
        public string levelId = string.Empty;
        public string layoutId = string.Empty;
        public string arenaId = string.Empty;
        public string sourceBlueprintFile = string.Empty;
        public string sourceBlueprintSha256 = string.Empty;
        public string sourceCompositionFile = string.Empty;
        public string sourceCompositionFileSha256 = string.Empty;
        public string sourceCompositionSha256 = string.Empty;
        public string coordinateSpace = string.Empty;
        public string worldConversionStatus = string.Empty;
        public string sceneBindingStatus = string.Empty;
        public string orientationPolicy = string.Empty;
        public string status = string.Empty;
        public CampaignNormalizedPlayerSpawn playerSpawn = new CampaignNormalizedPlayerSpawn();
        public CampaignNormalizedNode[] nodes = Array.Empty<CampaignNormalizedNode>();
        public CampaignNormalizedEdge[] edges = Array.Empty<CampaignNormalizedEdge>();
        public string[] criticalRoute = Array.Empty<string>();
        public string[] alternativeRoute = Array.Empty<string>();
        public CampaignNormalizedCluster[] clusters = Array.Empty<CampaignNormalizedCluster>();
        public CampaignNormalizedPlacement[] placements = Array.Empty<CampaignNormalizedPlacement>();
        public CampaignNormalizedDiagnostics diagnostics = new CampaignNormalizedDiagnostics();
        public CampaignNormalizedClaims claims = new CampaignNormalizedClaims();
        public string[] openGates = Array.Empty<string>();
    }

    [Serializable]
    public sealed class CampaignNormalizedPlayerSpawn
    {
        public string nodeId = string.Empty;
        public double normalizedX;
        public double normalizedZ;
        public double safetyRadiusNormalized;
        public bool worldSafetyUnverified;
    }

    [Serializable]
    public sealed class CampaignNormalizedNode
    {
        public string nodeId = string.Empty;
        public double normalizedX;
        public double normalizedZ;
    }

    [Serializable]
    public sealed class CampaignNormalizedEdge
    {
        public string edgeId = string.Empty;
        public string a = string.Empty;
        public string b = string.Empty;
        public string direction = string.Empty;
    }

    [Serializable]
    public sealed class CampaignNormalizedTierCounts
    {
        public int T1;
        public int T2;
        public int T3;
        public int T4;
    }

    [Serializable]
    public sealed class CampaignNormalizedCluster
    {
        public string clusterId = string.Empty;
        public string nodeId = string.Empty;
        public double centerX;
        public double centerZ;
        public double declaredRadiusNormalized;
        public int instanceCount;
        public int sourceHU;
        public CampaignNormalizedTierCounts tierCounts = new CampaignNormalizedTierCounts();
    }

    [Serializable]
    public sealed class CampaignNormalizedPlacement
    {
        public string stableInstanceId = string.Empty;
        public string clusterId = string.Empty;
        public string nodeId = string.Empty;
        public string assetId = string.Empty;
        public int tier;
        public int valueHU;
        public double normalizedX;
        public double normalizedZ;
        public int ringIndex;
        public int ringOrdinal;
        public double radiusNormalized;
        public double angleDegrees;
    }

    [Serializable]
    public sealed class CampaignNormalizedDiagnostics
    {
        public double minimumNormalizedPairDistance;
        public string[] minimumNormalizedPairIds = Array.Empty<string>();
        public double nearestPlacementToSpawnDistance;
        public string nearestPlacementToSpawnId = string.Empty;
        public double minimumClusterEnvelopeGap;
        public string[] minimumClusterEnvelopePair = Array.Empty<string>();
    }

    [Serializable]
    public sealed class CampaignNormalizedClaims
    {
        public bool compositionBound;
        public bool normalizedCoordinates;
        public bool uniqueNormalizedPositions;
        public bool canonicalGraphAndRoutes;
        public bool normalizedSpawnReserve;
        public bool worldCoordinates;
        public bool sceneMaterialization;
        public bool modelColliderClearance;
        public bool routeReachability;
        public bool ordinaryPlayerClear;
        public bool visualMatch;
        public bool performance;
    }

    public sealed class CampaignNormalizedLayoutException : InvalidOperationException
    {
        public CampaignNormalizedLayoutException(string message) : base(message) { }
        public CampaignNormalizedLayoutException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Strict normalized-only L001 authority. It never materializes a world.</summary>
    public static class CampaignLevelNormalizedLayout
    {
        public const string ResourcePath = "Campaign/L001-normalized-layout";
        public const string CompositionResourcePath = "Campaign/L001-composition";
        public const string Schema = "pb-campaign-normalized-layout-v1";
        public const string Revision = "PB-L001-NORMALIZED-LAYOUT-V1";
        public const string LevelId = "L001";
        public const string LayoutId = "AR01-LAY-01";
        public const string ArenaId = "AR01";
        public const string CoordinateSpace = "normalized-xz-0-100-origin-south-west";
        public const string WorldConversionStatus = "PENDING_SEPARATE_OWNER_FREEZE";
        public const string SceneBindingStatus = "NONE";
        public const string OrientationPolicy = "MODEL_DEPENDENT_PENDING";
        public const string Status = "NORMALIZED_LAYOUT_PASS / WORLD_MODEL_RUNTIME_UNIQUE_VISUAL_PENDING";
        public const string CandidateStatus = "NORMALIZED_LAYOUT_CANDIDATE / WORLD_MODEL_RUNTIME_UNIQUE_VISUAL_PENDING";
        public const string CandidateLayoutSha256 = "1ec1788f7d611921654fc76d3ff26ccfd914fe1c75d5eae550d687c2d162a473";
        public const string ExpectedLayoutSha256 = "1f9bbd1d2ab7ffb03239b419a05c1cedf2d8a6278414ce72cd50d274f118c2e5";
        public const string ExpectedResourceSha256 = "82dfcae3ab93c98d1d3096433b85c90dd4b6fcd6ab4e5be50d4a6c35493f34d6";
        public const string ExpectedCompositionFileSha256 = "e87803710f3ead8a9926ee113f77d860470e9737c3e619357d9b8e7a93b10673";
        public const string ExpectedCompositionSha256 = "a95e5fb0138bb10cad7a2a056ccab52eb7be2d9b351605db57697bae368547af";
        public const string ExpectedBlueprintFile = "24_LEVEL_BLUEPRINTS_L001_L020.json";
        public const string ExpectedBlueprintSha256 = "c3d87710fd1da47d961867bb208104a5938a5d0a4dd45c98dd4759b629a7e038";
        public const string ExpectedSourceAuditSha256 = "66abe081112a5eb84f832aa53e60b5e5b989ba6835aa7d46658077088254cd04";
        public const string ExpectedCandidateJsonSha256 = "4572405df593115f5bcc8ae9bc152e74f3b854965e857084f07f2af2a437710c";
        public const string ExpectedCandidateSvgSha256 = "5e1fe99d16aabf7dfa247403dc4862fbcc9cd7eb0f84e90461d9bb3774b7a5b7";

        private const int ExpectedResourceLength = 70768;
        private const int ExpectedPlacementCount = 132;
        private const int ExpectedTotalHU = 720;
        private const double EqualityTolerance = 0.0000000001d;
        private const double SpawnSafetyRadius = 1.3d;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly string[] ClusterIds = { "C0", "C1", "C2", "C3", "C4" };
        private static readonly string[] NodeIds = { "S", "A", "B", "C", "P" };
        private static readonly double[] NodeX = { 18d, 30d, 43d, 55d, 30d };
        private static readonly double[] NodeZ = { 18d, 20d, 29d, 42d, 44d };
        private static readonly double[] ClusterBaseAngles = { 15d, 63d, 111d, 159d, 207d };
        private static readonly int[] ClusterStarts = { 0, 29, 55, 83, 109 };
        private static readonly int[] ClusterCounts = { 29, 26, 28, 26, 23 };
        private static readonly int[] ClusterHU = { 106, 100, 150, 178, 186 };
        private static readonly int[,] ClusterTierCounts =
        {
            { 17, 6, 3, 3 },
            { 12, 8, 4, 2 },
            { 8, 7, 6, 7 },
            { 3, 5, 7, 11 },
            { 2, 2, 4, 15 }
        };
        private static readonly double[] TierPhases = { 0d, 0d, 19d, 41d, 67d };
        private static CampaignNormalizedLayoutEnvelope cachedEnvelope;
        private static string cachedLayoutFileSha256 = string.Empty;
        private static string cachedCompositionFileSha256 = string.Empty;

#if UNITY_EDITOR
        private static Func<byte[]> layoutBytesOverrideForEditorValidation;
        private static Func<byte[]> compositionBytesOverrideForEditorValidation;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ResetCacheCore();

        public static CampaignNormalizedLayoutEnvelope LoadRequired()
        {
            var layoutBytes = LoadBytesRequired(ResourcePath, true);
            var compositionBytes = LoadBytesRequired(CompositionResourcePath, false);
            Require(layoutBytes != null && layoutBytes.Length > 0,
                "L001 normalized-layout resource is missing or empty.");
            Require(compositionBytes != null && compositionBytes.Length > 0,
                "L001 composition resource is missing or empty.");
            var layoutSha = Sha256Hex(layoutBytes);
            var compositionSha = Sha256Hex(compositionBytes);
            if (cachedEnvelope != null &&
                string.Equals(cachedLayoutFileSha256, layoutSha, StringComparison.Ordinal) &&
                string.Equals(cachedCompositionFileSha256, compositionSha, StringComparison.Ordinal))
                return DeepCopy(cachedEnvelope);

            var parsed = ParseAndValidateRequired(layoutBytes, compositionBytes);
            cachedEnvelope = DeepCopy(parsed);
            cachedLayoutFileSha256 = layoutSha;
            cachedCompositionFileSha256 = compositionSha;
            return DeepCopy(cachedEnvelope);
        }

        public static CampaignNormalizedLayoutEnvelope ParseAndValidateRequired(
            byte[] layoutBytes,
            byte[] compositionBytes)
        {
            Require(layoutBytes != null && layoutBytes.Length == ExpectedResourceLength,
                "L001 normalized-layout resource has the wrong byte length.");
            Require(string.Equals(Sha256Hex(layoutBytes), ExpectedResourceSha256, StringComparison.Ordinal),
                "L001 normalized-layout resource bytes do not match the frozen authority.");
            Require(compositionBytes != null && compositionBytes.Length > 0,
                "L001 composition resource is missing or empty.");
            Require(string.Equals(Sha256Hex(compositionBytes), ExpectedCompositionFileSha256,
                    StringComparison.Ordinal),
                "L001 composition resource bytes do not match the frozen authority.");

            var layoutText = DecodeUtf8NoBom(layoutBytes, "L001 normalized-layout resource", true);
            var compositionText = DecodeUtf8NoBom(compositionBytes, "L001 composition resource", true);
            CampaignLevelCompositionEnvelope composition;
            try { composition = JsonUtility.FromJson<CampaignLevelCompositionEnvelope>(compositionText); }
            catch (Exception exception)
            {
                throw new CampaignNormalizedLayoutException(
                    "L001 composition resource could not be parsed.", exception);
            }
            ValidateCompositionEnvelope(composition);

            var expected = CreateExpectedEnvelope(composition.manifest);
            var canonicalBytes = SerializeEnvelopeCanonical(expected);
            Require(BytesEqual(layoutBytes, canonicalBytes),
                "L001 normalized-layout resource is not the canonical frozen envelope.");

            CampaignNormalizedLayoutEnvelope actual;
            try { actual = JsonUtility.FromJson<CampaignNormalizedLayoutEnvelope>(layoutText); }
            catch (Exception exception)
            {
                throw new CampaignNormalizedLayoutException(
                    "L001 normalized-layout resource could not be parsed.", exception);
            }
            ValidateEnvelopeIdentity(actual, expected);
            return DeepCopy(actual);
        }

        public static CampaignNormalizedLayoutEnvelope CreateExpectedEnvelope(
            CampaignLevelCompositionManifest composition)
        {
            ValidateCompositionManifest(composition);
            var manifest = BuildExpectedManifest(composition);
            var layoutSha = Sha256Hex(SerializeManifestCompact(manifest));
            Require(string.Equals(layoutSha, ExpectedLayoutSha256, StringComparison.Ordinal),
                "Generated L001 normalized-layout digest differs from the frozen authority.");
            return new CampaignNormalizedLayoutEnvelope
            {
                schema = Schema,
                layoutSha256 = layoutSha,
                manifest = manifest
            };
        }

        public static byte[] SerializeEnvelopeCanonical(CampaignNormalizedLayoutEnvelope envelope)
        {
            if (envelope == null || envelope.manifest == null)
                throw new ArgumentNullException(nameof(envelope));
            var writer = new CanonicalJsonWriter(true);
            WriteEnvelope(writer, envelope);
            return StrictUtf8.GetBytes(writer.Complete(true));
        }

        public static string Sha256Hex(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes);
                var builder = new StringBuilder(digest.Length * 2);
                foreach (var value in digest) builder.Append(value.ToString("x2", Invariant));
                return builder.ToString();
            }
        }

#if UNITY_EDITOR
        public static void SetBytesOverridesForEditorValidation(
            Func<byte[]> layoutProvider,
            Func<byte[]> compositionProvider)
        {
            layoutBytesOverrideForEditorValidation = layoutProvider;
            compositionBytesOverrideForEditorValidation = compositionProvider;
            ResetCacheCore();
        }

        public static void ResetCacheForEditorValidation()
        {
            layoutBytesOverrideForEditorValidation = null;
            compositionBytesOverrideForEditorValidation = null;
            ResetCacheCore();
        }
#endif
        private static CampaignNormalizedLayoutManifest BuildExpectedManifest(
            CampaignLevelCompositionManifest composition)
        {
            var nodes = new CampaignNormalizedNode[NodeIds.Length];
            for (var index = 0; index < nodes.Length; index++)
                nodes[index] = new CampaignNormalizedNode
                {
                    nodeId = NodeIds[index],
                    normalizedX = NodeX[index],
                    normalizedZ = NodeZ[index]
                };

            var edges = new[]
            {
                Edge("E01", "S", "A"),
                Edge("E02", "A", "B"),
                Edge("E03", "B", "C"),
                Edge("E04", "B", "P"),
                Edge("E05", "P", "C")
            };
            var clusters = new CampaignNormalizedCluster[ClusterIds.Length];
            for (var index = 0; index < clusters.Length; index++)
                clusters[index] = new CampaignNormalizedCluster
                {
                    clusterId = ClusterIds[index],
                    nodeId = NodeIds[index],
                    centerX = NodeX[index],
                    centerZ = NodeZ[index],
                    declaredRadiusNormalized = 5.2d,
                    instanceCount = ClusterCounts[index],
                    sourceHU = ClusterHU[index],
                    tierCounts = TierCounts(index)
                };

            var placements = BuildPlacements(composition);
            return new CampaignNormalizedLayoutManifest
            {
                revision = Revision,
                levelId = LevelId,
                layoutId = LayoutId,
                arenaId = ArenaId,
                sourceBlueprintFile = ExpectedBlueprintFile,
                sourceBlueprintSha256 = ExpectedBlueprintSha256,
                sourceCompositionFile = "L001-composition.json",
                sourceCompositionFileSha256 = ExpectedCompositionFileSha256,
                sourceCompositionSha256 = ExpectedCompositionSha256,
                coordinateSpace = CoordinateSpace,
                worldConversionStatus = WorldConversionStatus,
                sceneBindingStatus = SceneBindingStatus,
                orientationPolicy = OrientationPolicy,
                status = Status,
                playerSpawn = new CampaignNormalizedPlayerSpawn
                {
                    nodeId = "S",
                    normalizedX = 18d,
                    normalizedZ = 18d,
                    safetyRadiusNormalized = SpawnSafetyRadius,
                    worldSafetyUnverified = true
                },
                nodes = nodes,
                edges = edges,
                criticalRoute = new[] { "S", "A", "B", "C" },
                alternativeRoute = new[] { "S", "A", "B", "P", "C" },
                clusters = clusters,
                placements = placements,
                diagnostics = CalculateDiagnostics(placements, clusters),
                claims = new CampaignNormalizedClaims
                {
                    compositionBound = true,
                    normalizedCoordinates = true,
                    uniqueNormalizedPositions = true,
                    canonicalGraphAndRoutes = true,
                    normalizedSpawnReserve = true,
                    worldCoordinates = false,
                    sceneMaterialization = false,
                    modelColliderClearance = false,
                    routeReachability = false,
                    ordinaryPlayerClear = false,
                    visualMatch = false,
                    performance = false
                },
                openGates = new[]
                {
                    "world conversion and arena boundary",
                    "model orientation and footprint clearance",
                    "permanent blockers, gates and late-open objects",
                    "scene materialization and immutable world LayoutHash",
                    "reachability and route budget",
                    "ordinary-player runtime clears",
                    "gameplay-camera visual acceptance",
                    "performance and Yandex hosted behavior"
                }
            };
        }

        private static CampaignNormalizedEdge Edge(string id, string left, string right) =>
            new CampaignNormalizedEdge
            {
                edgeId = id,
                a = left,
                b = right,
                direction = "bidirectional"
            };

        private static CampaignNormalizedTierCounts TierCounts(int clusterIndex) =>
            new CampaignNormalizedTierCounts
            {
                T1 = ClusterTierCounts[clusterIndex, 0],
                T2 = ClusterTierCounts[clusterIndex, 1],
                T3 = ClusterTierCounts[clusterIndex, 2],
                T4 = ClusterTierCounts[clusterIndex, 3]
            };

        private static CampaignNormalizedPlacement[] BuildPlacements(
            CampaignLevelCompositionManifest composition)
        {
            var result = new CampaignNormalizedPlacement[ExpectedPlacementCount];
            for (var clusterIndex = 0; clusterIndex < ClusterIds.Length; clusterIndex++)
            {
                for (var tier = 1; tier <= 4; tier++)
                {
                    var sourceIndices = new List<int>();
                    for (var sourceIndex = 0; sourceIndex < composition.instances.Length; sourceIndex++)
                    {
                        var source = composition.instances[sourceIndex];
                        if (source.clusterId == ClusterIds[clusterIndex] && source.tier == tier)
                            sourceIndices.Add(sourceIndex);
                    }
                    Require(sourceIndices.Count == ClusterTierCounts[clusterIndex, tier - 1],
                        "L001 composition Tier allocation changed.");

                    var cursor = 0;
                    if (tier == 1 && sourceIndices.Count > 8)
                    {
                        EmitRing(composition, result, sourceIndices, ref cursor,
                            clusterIndex, tier, 0, 8, 1.6d);
                        EmitRing(composition, result, sourceIndices, ref cursor,
                            clusterIndex, tier, 1, sourceIndices.Count - 8, 2.6d);
                    }
                    else
                    {
                        EmitRing(composition, result, sourceIndices, ref cursor,
                            clusterIndex, tier, 0, sourceIndices.Count, TierRadius(tier));
                    }
                    Require(cursor == sourceIndices.Count,
                        "L001 normalized ring allocation did not consume its source rows.");
                }
            }

            var stableIds = new HashSet<string>(StringComparer.Ordinal);
            var positions = new HashSet<string>(StringComparer.Ordinal);
            var totalHU = 0;
            for (var index = 0; index < result.Length; index++)
            {
                var row = result[index];
                Require(row != null, "L001 normalized placement is missing at index " + index + ".");
                Require(stableIds.Add(row.stableInstanceId),
                    "L001 normalized placement stable IDs are not unique.");
                Require(positions.Add(PositionKey(row.normalizedX, row.normalizedZ)),
                    "L001 normalized positions are not unique.");
                totalHU = checked(totalHU + row.valueHU);
            }
            Require(totalHU == ExpectedTotalHU, "L001 normalized placement HU total changed.");
            return result;
        }

        private static void EmitRing(
            CampaignLevelCompositionManifest composition,
            CampaignNormalizedPlacement[] output,
            List<int> sourceIndices,
            ref int cursor,
            int clusterIndex,
            int tier,
            int ringIndex,
            int ringCount,
            double radius)
        {
            if (ringCount <= 0) return;
            var angularStep = 360d / ringCount;
            var ringPhase = ringIndex > 0 ? angularStep * 0.5d : 0d;
            for (var ringOrdinal = 0; ringOrdinal < ringCount; ringOrdinal++)
            {
                var sourceIndex = sourceIndices[cursor++];
                var source = composition.instances[sourceIndex];
                var fullAngle = (ClusterBaseAngles[clusterIndex] + TierPhases[tier] +
                                 ringPhase + angularStep * ringOrdinal) % 360d;
                var radians = fullAngle * Math.PI / 180d;
                var x = Round6(NodeX[clusterIndex] + Math.Cos(radians) * radius);
                var z = Round6(NodeZ[clusterIndex] + Math.Sin(radians) * radius);
                Require(IsFinite(x) && IsFinite(z) && x >= 0d && x <= 100d && z >= 0d && z <= 100d,
                    "L001 normalized placement is outside the normalized arena: " +
                    source.stableInstanceId);
                output[sourceIndex] = new CampaignNormalizedPlacement
                {
                    stableInstanceId = source.stableInstanceId,
                    clusterId = source.clusterId,
                    nodeId = NodeIds[clusterIndex],
                    assetId = source.assetId,
                    tier = source.tier,
                    valueHU = source.valueHU,
                    normalizedX = x,
                    normalizedZ = z,
                    ringIndex = ringIndex,
                    ringOrdinal = ringOrdinal,
                    radiusNormalized = radius,
                    angleDegrees = Round6(fullAngle)
                };
            }
        }

        private static double TierRadius(int tier)
        {
            switch (tier)
            {
                case 1: return 1.6d;
                case 2: return 3.6d;
                case 3: return 4.4d;
                case 4: return 5.2d;
                default: throw new ArgumentOutOfRangeException(nameof(tier));
            }
        }

        private static CampaignNormalizedDiagnostics CalculateDiagnostics(
            CampaignNormalizedPlacement[] placements,
            CampaignNormalizedCluster[] clusters)
        {
            var minimumPair = double.PositiveInfinity;
            var minimumPairIds = new string[2];
            for (var leftIndex = 0; leftIndex < placements.Length; leftIndex++)
            {
                var left = placements[leftIndex];
                for (var rightIndex = leftIndex + 1; rightIndex < placements.Length; rightIndex++)
                {
                    var right = placements[rightIndex];
                    var distance = Distance(left.normalizedX, left.normalizedZ,
                        right.normalizedX, right.normalizedZ);
                    if (!(distance < minimumPair)) continue;
                    minimumPair = distance;
                    minimumPairIds[0] = left.stableInstanceId;
                    minimumPairIds[1] = right.stableInstanceId;
                }
            }

            var nearestSpawn = double.PositiveInfinity;
            var nearestSpawnId = string.Empty;
            foreach (var placement in placements)
            {
                var distance = Distance(18d, 18d, placement.normalizedX, placement.normalizedZ);
                if (!(distance < nearestSpawn)) continue;
                nearestSpawn = distance;
                nearestSpawnId = placement.stableInstanceId;
            }
            Require(nearestSpawn > SpawnSafetyRadius,
                "L001 normalized spawn reserve is occupied.");

            var minimumClusterGap = double.PositiveInfinity;
            var minimumClusterPair = new string[2];
            for (var leftIndex = 0; leftIndex < clusters.Length; leftIndex++)
            {
                var left = clusters[leftIndex];
                for (var rightIndex = leftIndex + 1; rightIndex < clusters.Length; rightIndex++)
                {
                    var right = clusters[rightIndex];
                    var gap = Distance(left.centerX, left.centerZ, right.centerX, right.centerZ) -
                              left.declaredRadiusNormalized - right.declaredRadiusNormalized;
                    if (!(gap < minimumClusterGap)) continue;
                    minimumClusterGap = gap;
                    minimumClusterPair[0] = left.clusterId;
                    minimumClusterPair[1] = right.clusterId;
                }
            }

            return new CampaignNormalizedDiagnostics
            {
                minimumNormalizedPairDistance = Round6(minimumPair),
                minimumNormalizedPairIds = minimumPairIds,
                nearestPlacementToSpawnDistance = Round6(nearestSpawn),
                nearestPlacementToSpawnId = nearestSpawnId,
                minimumClusterEnvelopeGap = Round6(minimumClusterGap),
                minimumClusterEnvelopePair = minimumClusterPair
            };
        }

        private static double Distance(double ax, double az, double bx, double bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return Math.Sqrt(dx * dx + dz * dz);
        }
        private static void ValidateCompositionEnvelope(CampaignLevelCompositionEnvelope envelope)
        {
            Require(envelope != null && envelope.manifest != null,
                "L001 composition envelope is incomplete.");
            Require(string.Equals(envelope.schema, CampaignLevelComposition.Schema,
                    StringComparison.Ordinal),
                "L001 composition schema changed.");
            Require(string.Equals(envelope.compositionSha256, ExpectedCompositionSha256,
                    StringComparison.Ordinal),
                "L001 composition digest changed.");
            var actualDigest = Sha256Hex(StrictUtf8.GetBytes(
                JsonUtility.ToJson(envelope.manifest, false)));
            Require(string.Equals(actualDigest, envelope.compositionSha256,
                    StringComparison.Ordinal),
                "L001 composition embedded digest is invalid.");
            ValidateCompositionManifest(envelope.manifest);
        }

        private static void ValidateCompositionManifest(CampaignLevelCompositionManifest manifest)
        {
            Require(manifest != null, "L001 composition manifest is missing.");
            Require(string.Equals(manifest.revision, CampaignCatalog.Revision,
                    StringComparison.Ordinal) &&
                    string.Equals(manifest.levelId, LevelId, StringComparison.Ordinal) &&
                    string.Equals(manifest.layoutId, LayoutId, StringComparison.Ordinal) &&
                    string.Equals(manifest.arenaId, ArenaId, StringComparison.Ordinal),
                "L001 composition identity changed.");
            Require(string.Equals(manifest.sourceCatalogSha256,
                    CampaignLevelComposition.ExpectedCatalogSha256, StringComparison.Ordinal) &&
                    string.Equals(manifest.sourceBlueprintFile, ExpectedBlueprintFile,
                        StringComparison.Ordinal) &&
                    string.Equals(manifest.sourceBlueprintSha256, ExpectedBlueprintSha256,
                        StringComparison.Ordinal) &&
                    string.Equals(manifest.assetRegisterSha256,
                        CampaignLevelComposition.ExpectedAssetRegisterSha256,
                        StringComparison.Ordinal) &&
                    string.Equals(manifest.status, CampaignLevelComposition.Status,
                        StringComparison.Ordinal),
                "L001 composition source attestations changed.");
            Require(manifest.bodyTargetCount == ExpectedPlacementCount &&
                    manifest.compositionTotalHU == ExpectedTotalHU &&
                    manifest.designSourceTotalHU == ExpectedTotalHU &&
                    manifest.designGuaranteedAvailableHU == ExpectedTotalHU &&
                    manifest.designFixedTargetHU == 600 && manifest.designReserveHU == 0 &&
                    manifest.designValueMarginHU == 120,
                "L001 composition totals changed.");
            Require(manifest.clusters != null && manifest.clusters.Length == ClusterIds.Length &&
                    manifest.instances != null && manifest.instances.Length == ExpectedPlacementCount,
                "L001 composition cardinality changed.");

            for (var clusterIndex = 0; clusterIndex < ClusterIds.Length; clusterIndex++)
            {
                var cluster = manifest.clusters[clusterIndex];
                Require(cluster != null &&
                        string.Equals(cluster.id, ClusterIds[clusterIndex], StringComparison.Ordinal) &&
                        cluster.firstInstanceIndex == ClusterStarts[clusterIndex] &&
                        cluster.instanceCount == ClusterCounts[clusterIndex] &&
                        cluster.sourceHU == ClusterHU[clusterIndex],
                    "L001 composition cluster summary changed at " + ClusterIds[clusterIndex] + ".");
            }

            var stableIds = new HashSet<string>(StringComparer.Ordinal);
            var totalHU = 0;
            var cursor = 0;
            for (var clusterIndex = 0; clusterIndex < ClusterIds.Length; clusterIndex++)
            {
                for (var tier = 1; tier <= 4; tier++)
                {
                    var count = ClusterTierCounts[clusterIndex, tier - 1];
                    for (var ordinal = 1; ordinal <= count; ordinal++)
                    {
                        var row = manifest.instances[cursor++];
                        var expectedStableId = "PB_L001_" + ClusterIds[clusterIndex] +
                                               "_T" + tier + "_" + ordinal.ToString("000", Invariant);
                        Require(row != null &&
                                string.Equals(row.stableInstanceId, expectedStableId,
                                    StringComparison.Ordinal) &&
                                string.Equals(row.clusterId, ClusterIds[clusterIndex],
                                    StringComparison.Ordinal) &&
                                row.tier == tier && row.valueHU == ExpectedValueHU(tier) &&
                                row.enabled && row.collectible && !row.permanent &&
                                string.Equals(row.mobility, "stationary", StringComparison.Ordinal) &&
                                string.Equals(row.cargoRole, "none", StringComparison.Ordinal) &&
                                !string.IsNullOrEmpty(row.assetId) &&
                                row.assetId.StartsWith("PB_AR01_OBJ_", StringComparison.Ordinal) &&
                                stableIds.Add(row.stableInstanceId),
                            "L001 composition row changed at index " + (cursor - 1) + ".");
                        totalHU = checked(totalHU + row.valueHU);
                    }
                }
            }
            Require(cursor == ExpectedPlacementCount && totalHU == ExpectedTotalHU,
                "L001 composition rows no longer match the frozen totals.");
        }

        private static int ExpectedValueHU(int tier)
        {
            switch (tier)
            {
                case 1: return 2;
                case 2: return 4;
                case 3: return 6;
                case 4: return 10;
                default: throw new ArgumentOutOfRangeException(nameof(tier));
            }
        }

        private static void ValidateEnvelopeIdentity(
            CampaignNormalizedLayoutEnvelope actual,
            CampaignNormalizedLayoutEnvelope expected)
        {
            Require(actual != null && actual.manifest != null,
                "L001 normalized-layout envelope is incomplete.");
            Require(string.Equals(actual.schema, Schema, StringComparison.Ordinal) &&
                    string.Equals(actual.layoutSha256, ExpectedLayoutSha256,
                        StringComparison.Ordinal) &&
                    IsLowercaseSha256(actual.layoutSha256),
                "L001 normalized-layout root identity is invalid.");
            var digest = Sha256Hex(SerializeManifestCompact(actual.manifest));
            Require(string.Equals(digest, actual.layoutSha256, StringComparison.Ordinal),
                "L001 normalized-layout embedded digest is invalid.");
            Require(string.Equals(actual.manifest.revision, Revision, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.levelId, LevelId, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.layoutId, LayoutId, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.arenaId, ArenaId, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.status, Status, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.coordinateSpace, CoordinateSpace,
                        StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.worldConversionStatus,
                        WorldConversionStatus, StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.sceneBindingStatus, SceneBindingStatus,
                        StringComparison.Ordinal) &&
                    string.Equals(actual.manifest.orientationPolicy, OrientationPolicy,
                        StringComparison.Ordinal),
                "L001 normalized-layout manifest identity is invalid.");
            Require(actual.manifest.nodes != null && actual.manifest.nodes.Length == 5 &&
                    actual.manifest.edges != null && actual.manifest.edges.Length == 5 &&
                    actual.manifest.clusters != null && actual.manifest.clusters.Length == 5 &&
                    actual.manifest.placements != null &&
                    actual.manifest.placements.Length == ExpectedPlacementCount &&
                    expected != null && expected.manifest != null,
                "L001 normalized-layout manifest cardinality is invalid.");
        }

        private static byte[] SerializeManifestCompact(CampaignNormalizedLayoutManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            var writer = new CanonicalJsonWriter(false);
            WriteManifest(writer, manifest);
            return StrictUtf8.GetBytes(writer.Complete(false));
        }

        private static byte[] LoadBytesRequired(string resourcePath, bool layout)
        {
#if UNITY_EDITOR
            var provider = layout
                ? layoutBytesOverrideForEditorValidation
                : compositionBytesOverrideForEditorValidation;
            if (provider != null) return CloneBytes(provider());
#endif
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null)
                throw new CampaignNormalizedLayoutException(
                    "Required Campaign resource is missing: " + resourcePath);
            return CloneBytes(asset.bytes);
        }

        private static string DecodeUtf8NoBom(
            byte[] bytes,
            string subject,
            bool requireOneFinalLf)
        {
            Require(bytes != null && bytes.Length > 0, subject + " is missing or empty.");
            Require(!HasBom(bytes), subject + " must not contain a BOM.");
            if (requireOneFinalLf)
                Require(bytes[bytes.Length - 1] == (byte)'\n' &&
                        (bytes.Length < 2 || bytes[bytes.Length - 2] != (byte)'\n'),
                    subject + " must end with exactly one LF.");
            try
            {
                var text = StrictUtf8.GetString(bytes);
                Require(BytesEqual(bytes, StrictUtf8.GetBytes(text)),
                    subject + " is not canonical UTF-8.");
                return text;
            }
            catch (CampaignNormalizedLayoutException) { throw; }
            catch (Exception exception)
            {
                throw new CampaignNormalizedLayoutException(
                    subject + " is not strict UTF-8.", exception);
            }
        }

        private static bool HasBom(byte[] bytes) =>
            bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ||
            bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe ||
            bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff ||
            bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 &&
                bytes[2] == 0xfe && bytes[3] == 0xff ||
            bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xfe &&
                bytes[2] == 0x00 && bytes[3] == 0x00;

        private static string PositionKey(double x, double z) =>
            FormatDouble(x) + "|" + FormatDouble(z);

        private static double Round6(double value)
        {
            var rounded = Math.Round(value, 6, MidpointRounding.ToEven);
            return rounded == 0d ? 0d : rounded;
        }

        private static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsLowercaseSha256(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (var character in value)
                if (!(character >= '0' && character <= '9') &&
                    !(character >= 'a' && character <= 'f')) return false;
            return true;
        }

        private static byte[] CloneBytes(byte[] source)
        {
            if (source == null) return null;
            var result = new byte[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new CampaignNormalizedLayoutException(message);
        }

        private static void ResetCacheCore()
        {
            cachedEnvelope = null;
            cachedLayoutFileSha256 = string.Empty;
            cachedCompositionFileSha256 = string.Empty;
        }
        private static void WriteEnvelope(
            CanonicalJsonWriter writer,
            CampaignNormalizedLayoutEnvelope envelope)
        {
            writer.BeginObject();
            writer.Property("schema"); writer.StringValue(envelope.schema);
            writer.Property("layoutSha256"); writer.StringValue(envelope.layoutSha256);
            writer.Property("manifest"); WriteManifest(writer, envelope.manifest);
            writer.EndObject();
        }

        private static void WriteManifest(
            CanonicalJsonWriter writer,
            CampaignNormalizedLayoutManifest manifest)
        {
            writer.BeginObject();
            writer.Property("revision"); writer.StringValue(manifest.revision);
            writer.Property("levelId"); writer.StringValue(manifest.levelId);
            writer.Property("layoutId"); writer.StringValue(manifest.layoutId);
            writer.Property("arenaId"); writer.StringValue(manifest.arenaId);
            writer.Property("sourceBlueprintFile"); writer.StringValue(manifest.sourceBlueprintFile);
            writer.Property("sourceBlueprintSha256"); writer.StringValue(manifest.sourceBlueprintSha256);
            writer.Property("sourceCompositionFile"); writer.StringValue(manifest.sourceCompositionFile);
            writer.Property("sourceCompositionFileSha256");
            writer.StringValue(manifest.sourceCompositionFileSha256);
            writer.Property("sourceCompositionSha256");
            writer.StringValue(manifest.sourceCompositionSha256);
            writer.Property("coordinateSpace"); writer.StringValue(manifest.coordinateSpace);
            writer.Property("worldConversionStatus"); writer.StringValue(manifest.worldConversionStatus);
            writer.Property("sceneBindingStatus"); writer.StringValue(manifest.sceneBindingStatus);
            writer.Property("orientationPolicy"); writer.StringValue(manifest.orientationPolicy);
            writer.Property("status"); writer.StringValue(manifest.status);
            writer.Property("playerSpawn"); WritePlayerSpawn(writer, manifest.playerSpawn);
            writer.Property("nodes"); WriteNodes(writer, manifest.nodes);
            writer.Property("edges"); WriteEdges(writer, manifest.edges);
            writer.Property("criticalRoute"); WriteStrings(writer, manifest.criticalRoute);
            writer.Property("alternativeRoute"); WriteStrings(writer, manifest.alternativeRoute);
            writer.Property("clusters"); WriteClusters(writer, manifest.clusters);
            writer.Property("placements"); WritePlacements(writer, manifest.placements);
            writer.Property("diagnostics"); WriteDiagnostics(writer, manifest.diagnostics);
            writer.Property("claims"); WriteClaims(writer, manifest.claims);
            writer.Property("openGates"); WriteStrings(writer, manifest.openGates);
            writer.EndObject();
        }

        private static void WritePlayerSpawn(
            CanonicalJsonWriter writer,
            CampaignNormalizedPlayerSpawn value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            writer.BeginObject();
            writer.Property("nodeId"); writer.StringValue(value.nodeId);
            writer.Property("normalizedX"); writer.DoubleValue(value.normalizedX);
            writer.Property("normalizedZ"); writer.DoubleValue(value.normalizedZ);
            writer.Property("safetyRadiusNormalized");
            writer.DoubleValue(value.safetyRadiusNormalized);
            writer.Property("worldSafetyUnverified");
            writer.BooleanValue(value.worldSafetyUnverified);
            writer.EndObject();
        }

        private static void WriteNodes(
            CanonicalJsonWriter writer,
            CampaignNormalizedNode[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                if (value == null) throw new ArgumentNullException(nameof(values));
                writer.BeginObject();
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("normalizedX"); writer.DoubleValue(value.normalizedX);
                writer.Property("normalizedZ"); writer.DoubleValue(value.normalizedZ);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteEdges(
            CanonicalJsonWriter writer,
            CampaignNormalizedEdge[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                if (value == null) throw new ArgumentNullException(nameof(values));
                writer.BeginObject();
                writer.Property("edgeId"); writer.StringValue(value.edgeId);
                writer.Property("a"); writer.StringValue(value.a);
                writer.Property("b"); writer.StringValue(value.b);
                writer.Property("direction"); writer.StringValue(value.direction);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteStrings(CanonicalJsonWriter writer, string[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values) writer.StringValue(value);
            writer.EndArray();
        }

        private static void WriteClusters(
            CanonicalJsonWriter writer,
            CampaignNormalizedCluster[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                if (value == null || value.tierCounts == null)
                    throw new ArgumentNullException(nameof(values));
                writer.BeginObject();
                writer.Property("clusterId"); writer.StringValue(value.clusterId);
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("centerX"); writer.DoubleValue(value.centerX);
                writer.Property("centerZ"); writer.DoubleValue(value.centerZ);
                writer.Property("declaredRadiusNormalized");
                writer.DoubleValue(value.declaredRadiusNormalized);
                writer.Property("instanceCount"); writer.IntegerValue(value.instanceCount);
                writer.Property("sourceHU"); writer.IntegerValue(value.sourceHU);
                writer.Property("tierCounts"); WriteTierCounts(writer, value.tierCounts);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteTierCounts(
            CanonicalJsonWriter writer,
            CampaignNormalizedTierCounts value)
        {
            writer.BeginObject();
            writer.Property("T1"); writer.IntegerValue(value.T1);
            writer.Property("T2"); writer.IntegerValue(value.T2);
            writer.Property("T3"); writer.IntegerValue(value.T3);
            writer.Property("T4"); writer.IntegerValue(value.T4);
            writer.EndObject();
        }

        private static void WritePlacements(
            CanonicalJsonWriter writer,
            CampaignNormalizedPlacement[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                if (value == null) throw new ArgumentNullException(nameof(values));
                writer.BeginObject();
                writer.Property("stableInstanceId"); writer.StringValue(value.stableInstanceId);
                writer.Property("clusterId"); writer.StringValue(value.clusterId);
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("assetId"); writer.StringValue(value.assetId);
                writer.Property("tier"); writer.IntegerValue(value.tier);
                writer.Property("valueHU"); writer.IntegerValue(value.valueHU);
                writer.Property("normalizedX"); writer.DoubleValue(value.normalizedX);
                writer.Property("normalizedZ"); writer.DoubleValue(value.normalizedZ);
                writer.Property("ringIndex"); writer.IntegerValue(value.ringIndex);
                writer.Property("ringOrdinal"); writer.IntegerValue(value.ringOrdinal);
                writer.Property("radiusNormalized"); writer.DoubleValue(value.radiusNormalized);
                writer.Property("angleDegrees"); writer.DoubleValue(value.angleDegrees);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteDiagnostics(
            CanonicalJsonWriter writer,
            CampaignNormalizedDiagnostics value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            writer.BeginObject();
            writer.Property("minimumNormalizedPairDistance");
            writer.DoubleValue(value.minimumNormalizedPairDistance);
            writer.Property("minimumNormalizedPairIds");
            WriteStrings(writer, value.minimumNormalizedPairIds);
            writer.Property("nearestPlacementToSpawnDistance");
            writer.DoubleValue(value.nearestPlacementToSpawnDistance);
            writer.Property("nearestPlacementToSpawnId");
            writer.StringValue(value.nearestPlacementToSpawnId);
            writer.Property("minimumClusterEnvelopeGap");
            writer.DoubleValue(value.minimumClusterEnvelopeGap);
            writer.Property("minimumClusterEnvelopePair");
            WriteStrings(writer, value.minimumClusterEnvelopePair);
            writer.EndObject();
        }

        private static void WriteClaims(
            CanonicalJsonWriter writer,
            CampaignNormalizedClaims value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            writer.BeginObject();
            writer.Property("compositionBound"); writer.BooleanValue(value.compositionBound);
            writer.Property("normalizedCoordinates");
            writer.BooleanValue(value.normalizedCoordinates);
            writer.Property("uniqueNormalizedPositions");
            writer.BooleanValue(value.uniqueNormalizedPositions);
            writer.Property("canonicalGraphAndRoutes");
            writer.BooleanValue(value.canonicalGraphAndRoutes);
            writer.Property("normalizedSpawnReserve");
            writer.BooleanValue(value.normalizedSpawnReserve);
            writer.Property("worldCoordinates"); writer.BooleanValue(value.worldCoordinates);
            writer.Property("sceneMaterialization");
            writer.BooleanValue(value.sceneMaterialization);
            writer.Property("modelColliderClearance");
            writer.BooleanValue(value.modelColliderClearance);
            writer.Property("routeReachability"); writer.BooleanValue(value.routeReachability);
            writer.Property("ordinaryPlayerClear"); writer.BooleanValue(value.ordinaryPlayerClear);
            writer.Property("visualMatch"); writer.BooleanValue(value.visualMatch);
            writer.Property("performance"); writer.BooleanValue(value.performance);
            writer.EndObject();
        }

        private static string FormatDouble(double value)
        {
            if (!IsFinite(value))
                throw new CampaignNormalizedLayoutException(
                    "Canonical normalized-layout JSON cannot serialize a non-finite number.");
            if (value == 0d) value = 0d;
            return value.ToString("0.0#####", Invariant);
        }

        private sealed class CanonicalJsonWriter
        {
            private readonly StringBuilder builder = new StringBuilder(81920);
            private readonly bool pretty;
            private readonly List<bool> firstValues = new List<bool>();
            private bool propertyValuePending;
            private int depth;

            public CanonicalJsonWriter(bool prettyOutput) => pretty = prettyOutput;

            public void BeginObject()
            {
                BeforeValue();
                builder.Append('{');
                depth++;
                firstValues.Add(true);
            }

            public void EndObject()
            {
                RequireWriterContext();
                var wasEmpty = firstValues[firstValues.Count - 1];
                firstValues.RemoveAt(firstValues.Count - 1);
                depth--;
                if (pretty && !wasEmpty)
                {
                    builder.Append('\n');
                    AppendIndent();
                }
                builder.Append('}');
            }

            public void BeginArray()
            {
                BeforeValue();
                builder.Append('[');
                depth++;
                firstValues.Add(true);
            }

            public void EndArray()
            {
                RequireWriterContext();
                var wasEmpty = firstValues[firstValues.Count - 1];
                firstValues.RemoveAt(firstValues.Count - 1);
                depth--;
                if (pretty && !wasEmpty)
                {
                    builder.Append('\n');
                    AppendIndent();
                }
                builder.Append(']');
            }

            public void Property(string name)
            {
                if (propertyValuePending)
                    throw new InvalidOperationException("Canonical JSON property has no value.");
                BeforeValue();
                AppendEscapedString(name);
                builder.Append(pretty ? ": " : ":");
                propertyValuePending = true;
            }

            public void StringValue(string value)
            {
                BeforeValue();
                AppendEscapedString(value ?? throw new ArgumentNullException(nameof(value)));
            }

            public void IntegerValue(int value)
            {
                BeforeValue();
                builder.Append(value.ToString(Invariant));
            }

            public void DoubleValue(double value)
            {
                BeforeValue();
                builder.Append(FormatDouble(value));
            }

            public void BooleanValue(bool value)
            {
                BeforeValue();
                builder.Append(value ? "true" : "false");
            }

            public string Complete(bool finalLf)
            {
                if (propertyValuePending || firstValues.Count != 0 || depth != 0)
                    throw new InvalidOperationException("Canonical JSON writer did not close its document.");
                if (finalLf) builder.Append('\n');
                return builder.ToString();
            }

            private void BeforeValue()
            {
                if (propertyValuePending)
                {
                    propertyValuePending = false;
                    return;
                }
                if (firstValues.Count == 0) return;
                var last = firstValues.Count - 1;
                if (!firstValues[last]) builder.Append(',');
                if (pretty)
                {
                    builder.Append('\n');
                    AppendIndent();
                }
                firstValues[last] = false;
            }

            private void AppendIndent()
            {
                for (var index = 0; index < depth; index++) builder.Append("    ");
            }

            private void RequireWriterContext()
            {
                if (propertyValuePending || firstValues.Count == 0 || depth <= 0)
                    throw new InvalidOperationException("Canonical JSON writer context is invalid.");
            }

            private void AppendEscapedString(string value)
            {
                builder.Append('"');
                foreach (var character in value)
                {
                    switch (character)
                    {
                        case '"': builder.Append("\\\""); break;
                        case '\\': builder.Append("\\\\"); break;
                        case '\b': builder.Append("\\b"); break;
                        case '\f': builder.Append("\\f"); break;
                        case '\n': builder.Append("\\n"); break;
                        case '\r': builder.Append("\\r"); break;
                        case '\t': builder.Append("\\t"); break;
                        default:
                            if (character < 0x20)
                                builder.Append("\\u").Append(((int)character).ToString("x4", Invariant));
                            else
                                builder.Append(character);
                            break;
                    }
                }
                builder.Append('"');
            }
        }
        private static CampaignNormalizedLayoutEnvelope DeepCopy(
            CampaignNormalizedLayoutEnvelope source)
        {
            if (source == null) return null;
            return new CampaignNormalizedLayoutEnvelope
            {
                schema = source.schema,
                layoutSha256 = source.layoutSha256,
                manifest = DeepCopy(source.manifest)
            };
        }

        private static CampaignNormalizedLayoutManifest DeepCopy(
            CampaignNormalizedLayoutManifest source)
        {
            if (source == null) return null;
            return new CampaignNormalizedLayoutManifest
            {
                revision = source.revision,
                levelId = source.levelId,
                layoutId = source.layoutId,
                arenaId = source.arenaId,
                sourceBlueprintFile = source.sourceBlueprintFile,
                sourceBlueprintSha256 = source.sourceBlueprintSha256,
                sourceCompositionFile = source.sourceCompositionFile,
                sourceCompositionFileSha256 = source.sourceCompositionFileSha256,
                sourceCompositionSha256 = source.sourceCompositionSha256,
                coordinateSpace = source.coordinateSpace,
                worldConversionStatus = source.worldConversionStatus,
                sceneBindingStatus = source.sceneBindingStatus,
                orientationPolicy = source.orientationPolicy,
                status = source.status,
                playerSpawn = CopySpawn(source.playerSpawn),
                nodes = CopyNodes(source.nodes),
                edges = CopyEdges(source.edges),
                criticalRoute = CopyStrings(source.criticalRoute),
                alternativeRoute = CopyStrings(source.alternativeRoute),
                clusters = CopyClusters(source.clusters),
                placements = CopyPlacements(source.placements),
                diagnostics = CopyDiagnostics(source.diagnostics),
                claims = CopyClaims(source.claims),
                openGates = CopyStrings(source.openGates)
            };
        }

        private static CampaignNormalizedPlayerSpawn CopySpawn(
            CampaignNormalizedPlayerSpawn source) =>
            source == null ? null : new CampaignNormalizedPlayerSpawn
            {
                nodeId = source.nodeId,
                normalizedX = source.normalizedX,
                normalizedZ = source.normalizedZ,
                safetyRadiusNormalized = source.safetyRadiusNormalized,
                worldSafetyUnverified = source.worldSafetyUnverified
            };

        private static CampaignNormalizedNode[] CopyNodes(CampaignNormalizedNode[] source)
        {
            if (source == null) return null;
            var result = new CampaignNormalizedNode[source.Length];
            for (var index = 0; index < result.Length; index++)
            {
                var value = source[index];
                if (value == null) continue;
                result[index] = new CampaignNormalizedNode
                {
                    nodeId = value.nodeId,
                    normalizedX = value.normalizedX,
                    normalizedZ = value.normalizedZ
                };
            }
            return result;
        }

        private static CampaignNormalizedEdge[] CopyEdges(CampaignNormalizedEdge[] source)
        {
            if (source == null) return null;
            var result = new CampaignNormalizedEdge[source.Length];
            for (var index = 0; index < result.Length; index++)
            {
                var value = source[index];
                if (value == null) continue;
                result[index] = new CampaignNormalizedEdge
                {
                    edgeId = value.edgeId,
                    a = value.a,
                    b = value.b,
                    direction = value.direction
                };
            }
            return result;
        }

        private static CampaignNormalizedCluster[] CopyClusters(
            CampaignNormalizedCluster[] source)
        {
            if (source == null) return null;
            var result = new CampaignNormalizedCluster[source.Length];
            for (var index = 0; index < result.Length; index++)
            {
                var value = source[index];
                if (value == null) continue;
                result[index] = new CampaignNormalizedCluster
                {
                    clusterId = value.clusterId,
                    nodeId = value.nodeId,
                    centerX = value.centerX,
                    centerZ = value.centerZ,
                    declaredRadiusNormalized = value.declaredRadiusNormalized,
                    instanceCount = value.instanceCount,
                    sourceHU = value.sourceHU,
                    tierCounts = value.tierCounts == null ? null :
                        new CampaignNormalizedTierCounts
                        {
                            T1 = value.tierCounts.T1,
                            T2 = value.tierCounts.T2,
                            T3 = value.tierCounts.T3,
                            T4 = value.tierCounts.T4
                        }
                };
            }
            return result;
        }

        private static CampaignNormalizedPlacement[] CopyPlacements(
            CampaignNormalizedPlacement[] source)
        {
            if (source == null) return null;
            var result = new CampaignNormalizedPlacement[source.Length];
            for (var index = 0; index < result.Length; index++)
            {
                var value = source[index];
                if (value == null) continue;
                result[index] = new CampaignNormalizedPlacement
                {
                    stableInstanceId = value.stableInstanceId,
                    clusterId = value.clusterId,
                    nodeId = value.nodeId,
                    assetId = value.assetId,
                    tier = value.tier,
                    valueHU = value.valueHU,
                    normalizedX = value.normalizedX,
                    normalizedZ = value.normalizedZ,
                    ringIndex = value.ringIndex,
                    ringOrdinal = value.ringOrdinal,
                    radiusNormalized = value.radiusNormalized,
                    angleDegrees = value.angleDegrees
                };
            }
            return result;
        }

        private static CampaignNormalizedDiagnostics CopyDiagnostics(
            CampaignNormalizedDiagnostics source) =>
            source == null ? null : new CampaignNormalizedDiagnostics
            {
                minimumNormalizedPairDistance = source.minimumNormalizedPairDistance,
                minimumNormalizedPairIds = CopyStrings(source.minimumNormalizedPairIds),
                nearestPlacementToSpawnDistance = source.nearestPlacementToSpawnDistance,
                nearestPlacementToSpawnId = source.nearestPlacementToSpawnId,
                minimumClusterEnvelopeGap = source.minimumClusterEnvelopeGap,
                minimumClusterEnvelopePair = CopyStrings(source.minimumClusterEnvelopePair)
            };

        private static CampaignNormalizedClaims CopyClaims(CampaignNormalizedClaims source) =>
            source == null ? null : new CampaignNormalizedClaims
            {
                compositionBound = source.compositionBound,
                normalizedCoordinates = source.normalizedCoordinates,
                uniqueNormalizedPositions = source.uniqueNormalizedPositions,
                canonicalGraphAndRoutes = source.canonicalGraphAndRoutes,
                normalizedSpawnReserve = source.normalizedSpawnReserve,
                worldCoordinates = source.worldCoordinates,
                sceneMaterialization = source.sceneMaterialization,
                modelColliderClearance = source.modelColliderClearance,
                routeReachability = source.routeReachability,
                ordinaryPlayerClear = source.ordinaryPlayerClear,
                visualMatch = source.visualMatch,
                performance = source.performance
            };

        private static string[] CopyStrings(string[] source)
        {
            if (source == null) return null;
            var result = new string[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }
    }
}
