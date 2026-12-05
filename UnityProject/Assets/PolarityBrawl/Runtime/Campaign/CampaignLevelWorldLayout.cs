using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    [Serializable]
    public sealed class CampaignWorldLayoutEnvelope
    {
        public string schema = string.Empty;
        public string worldLayoutSha256 = string.Empty;
        public CampaignWorldLayoutManifest manifest = new CampaignWorldLayoutManifest();
    }
    [Serializable]
    public sealed class CampaignWorldLayoutManifest
    {
        public string revision = string.Empty;
        public string levelId = string.Empty;
        public string layoutId = string.Empty;
        public string arenaId = string.Empty;
        public string sourceNormalizedFile = string.Empty;
        public string sourceNormalizedFileSha256 = string.Empty;
        public string sourceNormalizedLayoutSha256 = string.Empty;
        public string sourceCoordinateSpace = string.Empty;
        public string worldCoordinateSpace = string.Empty;
        public string status = string.Empty;
        public CampaignWorldConversion conversion = new CampaignWorldConversion();
        public CampaignWorldSupportPlane supportPlane = new CampaignWorldSupportPlane();
        public CampaignWorldBoundary boundary = new CampaignWorldBoundary();
        public CampaignWorldPlayerSpawn playerSpawn = new CampaignWorldPlayerSpawn();
        public CampaignWorldNode[] nodes = Array.Empty<CampaignWorldNode>();
        public CampaignNormalizedEdge[] edges = Array.Empty<CampaignNormalizedEdge>();
        public string[] criticalRoute = Array.Empty<string>();
        public string[] alternativeRoute = Array.Empty<string>();
        public CampaignWorldCluster[] clusters = Array.Empty<CampaignWorldCluster>();
        public CampaignWorldPlacement[] placements = Array.Empty<CampaignWorldPlacement>();
        public CampaignWorldDiagnostics diagnostics = new CampaignWorldDiagnostics();
        public CampaignWorldClaims claims = new CampaignWorldClaims();
        public string[] openGates = Array.Empty<string>();
    }
    [Serializable]
    public sealed class CampaignWorldConversion
    {
        public double normalizedMin;
        public double normalizedMax;
        public double metresPerNormalizedUnit;
        public double worldOriginX;
        public double worldOriginZ;
        public string arithmeticType = string.Empty;
        public int roundingDigits;
        public string roundingMode = string.Empty;
        public string formula = string.Empty;
    }
    [Serializable]
    public sealed class CampaignWorldSupportPlane
    {
        public string supportId = string.Empty;
        public double supportTopY;
        public double normalX;
        public double normalY;
        public double normalZ;
        public double apertureAnchorOffsetY;
        public double apertureAnchorY;
        public string placementAnchorPolicy = string.Empty;
    }
    [Serializable]
    public sealed class CampaignWorldBoundaryVertex
    {
        public double worldX;
        public double worldZ;
    }
    [Serializable]
    public sealed class CampaignWorldBoundary
    {
        public string boundaryId = string.Empty;
        public string shape = string.Empty;
        public string winding = string.Empty;
        public CampaignWorldBoundaryVertex[] vertices = Array.Empty<CampaignWorldBoundaryVertex>();
        public double mappedNormalizedSquareMinBoundaryClearance;
        public double classicMaximumVisualDiameter;
        public double classicMaximumBoundaryInset;
        public double mappedSquareResidualClearanceAtClassicMaximum;
    }
    [Serializable]
    public sealed class CampaignWorldPlayerSpawn
    {
        public string nodeId = string.Empty;
        public double worldX;
        public double worldY;
        public double worldZ;
        public double declaredSafetyRadiusNormalized;
        public double declaredSafetyRadiusWorld;
        public double startingVisualDiameter;
        public double startingPhysicalOpeningRadius;
        public double currentProjectT1UpperBoundRequiredDiameter;
        public double currentProjectT1UpperBoundRequiredRadius;
        public double authoringReserveExtraGap;
        public double provisionalAuthoringCenterSeparation;
        public double nearestPlacementDistance;
        public string nearestPlacementId = string.Empty;
        public double authoringReserveMargin;
        public double minimumScaleForAuthoringReserve;
        public double boundaryDistance;
        public double boundaryInsetAtStart;
        public double boundaryClearanceAfterStartInset;
    }
    [Serializable]
    public sealed class CampaignWorldNode
    {
        public string nodeId = string.Empty;
        public double worldX;
        public double supportAnchorY;
        public double worldZ;
    }
    [Serializable]
    public sealed class CampaignWorldCluster
    {
        public string clusterId = string.Empty;
        public string nodeId = string.Empty;
        public double centerWorldX;
        public double centerWorldZ;
        public double radiusWorld;
        public int instanceCount;
        public int sourceHU;
        public CampaignNormalizedTierCounts tierCounts = new CampaignNormalizedTierCounts();
    }
    [Serializable]
    public sealed class CampaignWorldPlacement
    {
        public string stableInstanceId = string.Empty;
        public string clusterId = string.Empty;
        public string nodeId = string.Empty;
        public string assetId = string.Empty;
        public int tier;
        public int valueHU;
        public double normalizedX;
        public double normalizedZ;
        public double worldX;
        public double supportAnchorY;
        public double worldZ;
    }
    [Serializable]
    public sealed class CampaignWorldDiagnostics
    {
        public int placementCount;
        public int totalHU;
        public int uniqueWorldPositions;
        public double minimumWorldPairDistance;
        public string[] minimumWorldPairIds = Array.Empty<string>();
        public double nearestPlacementToSpawnDistance;
        public string nearestPlacementToSpawnId = string.Empty;
        public double minimumPlacementBoundaryDistance;
        public string minimumPlacementBoundaryId = string.Empty;
        public double criticalRouteLength;
        public double alternativeRouteLength;
        public double provisionalSpawnAuthoringSeparation;
        public double spawnAuthoringReserveMargin;
    }
    [Serializable]
    public sealed class CampaignWorldClaims
    {
        public bool normalizedSourceBound;
        public bool worldXZCoordinates;
        public bool supportPlane;
        public bool arenaBoundary;
        public bool spawnAuthoringReserveRule;
        public bool spawnPhysicalClearance;
        public bool sceneMaterialization;
        public bool modelPivots;
        public bool colliderClearance;
        public bool routeReachability;
        public bool ordinaryPlayerClear;
        public bool visualMatch;
        public bool performance;
    }
    public sealed class CampaignWorldLayoutException : InvalidOperationException
    {
        public CampaignWorldLayoutException(string message) : base(message) { }
        public CampaignWorldLayoutException(string message, Exception inner) : base(message, inner) { }
    }
    /// <summary>Strict L001 world-coordinate data authority. It never materializes a scene.</summary>
    public static class CampaignLevelWorldLayout
    {
        public const string ResourcePath = "Campaign/L001-world-layout";
        public const string Schema = "pb-campaign-world-layout-v1";
        public const string Revision = "PB-L001-WORLD-LAYOUT-V1";
        public const string LevelId = "L001";
        public const string LayoutId = "AR01-LAY-01";
        public const string ArenaId = "AR01";
        public const string WorldCoordinateSpace = "unity-world-xz-metres-y-up";
        public const string Status = "WORLD_XZ_BOUNDARY_SUPPORT_PASS / MODEL_COLLIDER_SCENE_RUNTIME_UNIQUE_VISUAL_PENDING";
        public const string CandidateStatus = "WORLD_XZ_BOUNDARY_SUPPORT_CANDIDATE / MODEL_COLLIDER_SCENE_RUNTIME_UNIQUE_VISUAL_PENDING";
        public const string ExpectedNormalizedFileSha256 = "82dfcae3ab93c98d1d3096433b85c90dd4b6fcd6ab4e5be50d4a6c35493f34d6";
        public const string ExpectedNormalizedLayoutSha256 = "1f9bbd1d2ab7ffb03239b419a05c1cedf2d8a6278414ce72cd50d274f118c2e5";
        public const string CandidateWorldLayoutSha256 = "985df7d7778c7e4a1f7f900868998959d2142e43c7ab670012c3e34be1b67473";
        public const string ExpectedWorldLayoutSha256 = "605bb9bb9dbb6e113c2191faa1c5bd69cf6ea069d9b4cf6ac35fc404abf2d351";
        public const string ExpectedResourceSha256 = "b4589253c5b59692019f841020d0e641bad5c4081496e61d281ef4e9b1bdaed3";
        public const string ExpectedSourceAuditSha256 = "c338a3859a276d02ca6651c2669a25659c9ba5d96a8a364ef5a4d8c393cce11e";
        public const string ExpectedCandidateJsonSha256 = "d88e758ecffa008480f7504f770590631759c84e132c59e4a3151fe9b57241f6";
        public const string ExpectedCandidateSvgSha256 = "b972cce07b12c6e61c9183bfc329e26e9ad70b353d8725ed3a36654d2b769909";
        public const int ExpectedResourceLength = 69518;
        public const int ExpectedPlacementCount = 132;
        public const int ExpectedTotalHU = 720;
        private const double MetresPerNormalizedUnit = 1d;
        private const double WorldOriginX = -50d;
        private const double WorldOriginZ = -50d;
        private const double SupportTopY = 0.12d;
        private const double ApertureAnchorOffsetY = 0.018d;
        private const double CurrentProjectT1UpperBoundDiameter = 1.103d;
        private const double AuthoringReserveExtraGap = 0.1d;
        private const double BaseDiameterLiteral = 1.4d;
        private const double ClassicStartMultiplier = 1.357142857d;
        private const double ClassicMaximumMultiplier = 5.285714286d;
        private const double ApertureOuterRadiusLiteral = 0.59d;
        private const double BoundaryExtraInset = 0.08d;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly double[] BoundaryX = { -52d, 52d, 56d, 56d, 52d, -52d, -56d, -56d };
        private static readonly double[] BoundaryZ = { -56d, -56d, -52d, 52d, 56d, 56d, 52d, -52d };
        private static readonly string[] OpenGates =
        {
            "MODEL_PIVOTS",
            "COLLIDER_CLEARANCE",
            "PERMANENT_BLOCKERS_AND_GATES",
            "SCENE_MATERIALIZATION",
            "WORLD_LAYOUT_HASH",
            "ROUTE_REACHABILITY",
            "DATA_PASS",
            "MODEL_PASS",
            "RUNTIME_PASS",
            "UNIQUE_PASS",
            "VISUAL_PASS",
            "PERFORMANCE",
        };
        private static CampaignWorldLayoutEnvelope cachedEnvelope;
        private static string cachedFileSha256 = string.Empty;
#if UNITY_EDITOR
        private static Func<byte[]> worldBytesOverrideForEditorValidation;
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => ResetCacheCore();

        public static CampaignWorldLayoutEnvelope LoadRequired()
        {
            var bytes = LoadBytesRequired();
            var fileSha = Sha256Hex(bytes);
            // The world cache never outranks its normalized/composition authority.
            // LoadRequired() re-attests those bytes before any cached world result can return.
            var normalized = CampaignLevelNormalizedLayout.LoadRequired();
            if (cachedEnvelope != null && string.Equals(cachedFileSha256, fileSha, StringComparison.Ordinal))
                return DeepCopy(cachedEnvelope);
            var parsed = ParseAndValidateRequired(bytes, normalized);
            cachedEnvelope = DeepCopy(parsed);
            cachedFileSha256 = fileSha;
            return DeepCopy(cachedEnvelope);
        }

        public static CampaignWorldLayoutEnvelope ParseAndValidateRequired(
            byte[] worldBytes,
            CampaignNormalizedLayoutEnvelope normalized)
        {
            Require(worldBytes != null && worldBytes.Length == ExpectedResourceLength,
                "L001 world-layout resource has the wrong byte length.");
            Require(string.Equals(Sha256Hex(worldBytes), ExpectedResourceSha256, StringComparison.Ordinal),
                "L001 world-layout resource bytes do not match the frozen authority.");
            var text = DecodeUtf8NoBom(worldBytes, "L001 world-layout resource", true);
            var expected = CreateExpectedEnvelope(normalized);
            var expectedBytes = SerializeEnvelopeCanonical(expected);
            Require(BytesEqual(worldBytes, expectedBytes),
                "L001 world-layout resource is not the canonical frozen envelope.");
            CampaignWorldLayoutEnvelope actual;
            try { actual = JsonUtility.FromJson<CampaignWorldLayoutEnvelope>(text); }
            catch (Exception exception)
            {
                throw new CampaignWorldLayoutException(
                    "L001 world-layout resource could not be parsed.", exception);
            }
            ValidateEnvelopeIdentity(actual, expected);
            return DeepCopy(actual);
        }

        public static CampaignWorldLayoutEnvelope CreateExpectedEnvelope(
            CampaignNormalizedLayoutEnvelope normalized)
        {
            ValidateNormalizedSource(normalized);
            var manifest = BuildExpectedManifest(normalized.manifest);
            var digest = Sha256Hex(SerializeManifestCompact(manifest));
            Require(string.Equals(digest, ExpectedWorldLayoutSha256, StringComparison.Ordinal),
                "Generated L001 world-layout digest differs from the frozen authority.");
            return new CampaignWorldLayoutEnvelope
            {
                schema = Schema,
                worldLayoutSha256 = digest,
                manifest = manifest
            };
        }

        public static byte[] SerializeEnvelopeCanonical(CampaignWorldLayoutEnvelope envelope)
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
        public static void SetBytesOverrideForEditorValidation(Func<byte[]> provider)
        {
            worldBytesOverrideForEditorValidation = provider;
            ResetCacheCore();
        }

        public static void ResetCacheForEditorValidation()
        {
            worldBytesOverrideForEditorValidation = null;
            ResetCacheCore();
        }
#endif

        private static CampaignWorldLayoutManifest BuildExpectedManifest(
            CampaignNormalizedLayoutManifest source)
        {
            var nodes = BuildNodes(source.nodes);
            var clusters = BuildClusters(source.clusters);
            var placements = BuildPlacements(source.placements);
            var boundary = BuildBoundary();
            var spawn = BuildPlayerSpawn(source, boundary, placements);
            var diagnostics = CalculateDiagnostics(source, nodes, boundary, placements, spawn);
            return new CampaignWorldLayoutManifest
            {
                revision = Revision,
                levelId = LevelId,
                layoutId = LayoutId,
                arenaId = ArenaId,
                sourceNormalizedFile = "L001-normalized-layout.json",
                sourceNormalizedFileSha256 = ExpectedNormalizedFileSha256,
                sourceNormalizedLayoutSha256 = ExpectedNormalizedLayoutSha256,
                sourceCoordinateSpace = CampaignLevelNormalizedLayout.CoordinateSpace,
                worldCoordinateSpace = WorldCoordinateSpace,
                status = Status,
                conversion = new CampaignWorldConversion
                {
                    normalizedMin = 0d,
                    normalizedMax = 100d,
                    metresPerNormalizedUnit = MetresPerNormalizedUnit,
                    worldOriginX = WorldOriginX,
                    worldOriginZ = WorldOriginZ,
                    arithmeticType = "IEEE-754-binary64",
                    roundingDigits = 6,
                    roundingMode = "MidpointToEven",
                    formula = "worldX=worldOriginX+normalizedX*metresPerNormalizedUnit;worldZ=worldOriginZ+normalizedZ*metresPerNormalizedUnit"
                },
                supportPlane = new CampaignWorldSupportPlane
                {
                    supportId = "AR01-SUPPORT-V1",
                    supportTopY = SupportTopY,
                    normalX = 0d,
                    normalY = 1d,
                    normalZ = 0d,
                    apertureAnchorOffsetY = ApertureAnchorOffsetY,
                    apertureAnchorY = R6(SupportTopY + ApertureAnchorOffsetY),
                    placementAnchorPolicy = "support-anchor-only-model-pivot-pending"
                },
                boundary = boundary,
                playerSpawn = spawn,
                nodes = nodes,
                edges = CopyEdges(source.edges),
                criticalRoute = CopyStrings(source.criticalRoute),
                alternativeRoute = CopyStrings(source.alternativeRoute),
                clusters = clusters,
                placements = placements,
                diagnostics = diagnostics,
                claims = new CampaignWorldClaims
                {
                    normalizedSourceBound = true,
                    worldXZCoordinates = true,
                    supportPlane = true,
                    arenaBoundary = true,
                    spawnAuthoringReserveRule = true,
                    spawnPhysicalClearance = false,
                    sceneMaterialization = false,
                    modelPivots = false,
                    colliderClearance = false,
                    routeReachability = false,
                    ordinaryPlayerClear = false,
                    visualMatch = false,
                    performance = false
                },
                openGates = CopyStrings(OpenGates)
            };
        }

        private static CampaignWorldNode[] BuildNodes(CampaignNormalizedNode[] source)
        {
            Require(source != null && source.Length == 5, "Normalized L001 node cardinality changed.");
            var result = new CampaignWorldNode[source.Length];
            for (var index = 0; index < source.Length; index++)
            {
                var row = source[index];
                Require(row != null, "Normalized L001 node is missing at index " + index + ".");
                result[index] = new CampaignWorldNode
                {
                    nodeId = row.nodeId,
                    worldX = WorldX(row.normalizedX),
                    supportAnchorY = SupportTopY,
                    worldZ = WorldZ(row.normalizedZ)
                };
            }
            return result;
        }
        private static CampaignWorldCluster[] BuildClusters(CampaignNormalizedCluster[] source)
        {
            Require(source != null && source.Length == 5,
                "Normalized L001 cluster cardinality changed.");
            var result = new CampaignWorldCluster[source.Length];
            for (var index = 0; index < source.Length; index++)
            {
                var row = source[index];
                Require(row != null && row.tierCounts != null,
                    "Normalized L001 cluster is incomplete at index " + index + ".");
                result[index] = new CampaignWorldCluster
                {
                    clusterId = row.clusterId,
                    nodeId = row.nodeId,
                    centerWorldX = WorldX(row.centerX),
                    centerWorldZ = WorldZ(row.centerZ),
                    radiusWorld = R6(row.declaredRadiusNormalized * MetresPerNormalizedUnit),
                    instanceCount = row.instanceCount,
                    sourceHU = row.sourceHU,
                    tierCounts = new CampaignNormalizedTierCounts
                    {
                        T1 = row.tierCounts.T1,
                        T2 = row.tierCounts.T2,
                        T3 = row.tierCounts.T3,
                        T4 = row.tierCounts.T4
                    }
                };
            }
            return result;
        }

        private static CampaignWorldPlacement[] BuildPlacements(CampaignNormalizedPlacement[] source)
        {
            Require(source != null && source.Length == ExpectedPlacementCount,
                "Normalized L001 placement cardinality changed.");
            var result = new CampaignWorldPlacement[source.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var positions = new HashSet<string>(StringComparer.Ordinal);
            var totalHU = 0;
            for (var index = 0; index < source.Length; index++)
            {
                var row = source[index];
                Require(row != null && ids.Add(row.stableInstanceId),
                    "Normalized L001 placement identity changed at index " + index + ".");
                var worldX = WorldX(row.normalizedX);
                var worldZ = WorldZ(row.normalizedZ);
                Require(positions.Add(PositionKey(worldX, worldZ)),
                    "Converted L001 world positions are not unique.");
                result[index] = new CampaignWorldPlacement
                {
                    stableInstanceId = row.stableInstanceId,
                    clusterId = row.clusterId,
                    nodeId = row.nodeId,
                    assetId = row.assetId,
                    tier = row.tier,
                    valueHU = row.valueHU,
                    normalizedX = row.normalizedX,
                    normalizedZ = row.normalizedZ,
                    worldX = worldX,
                    supportAnchorY = SupportTopY,
                    worldZ = worldZ
                };
                totalHU = checked(totalHU + row.valueHU);
            }
            Require(totalHU == ExpectedTotalHU, "Converted L001 HU total changed.");
            return result;
        }
        private static CampaignWorldBoundary BuildBoundary()
        {
            var vertices = new CampaignWorldBoundaryVertex[BoundaryX.Length];
            for (var index = 0; index < vertices.Length; index++)
                vertices[index] = new CampaignWorldBoundaryVertex
                {
                    worldX = BoundaryX[index],
                    worldZ = BoundaryZ[index]
                };
            var squareClearance = double.PositiveInfinity;
            foreach (var x in new[] { -50d, 50d })
                foreach (var z in new[] { -50d, 50d })
                    squareClearance = Math.Min(squareClearance, SignedBoundaryDistance(x, z));
            squareClearance = R6(squareClearance);
            var maximumDiameter = R6(BaseDiameterLiteral * ClassicMaximumMultiplier);
            var maximumInset = R6(maximumDiameter * 0.5d + BoundaryExtraInset);
            var residual = R6(squareClearance - maximumInset);
            Require(residual > 0d, "Mapped L001 square cannot contain the Classic maximum aperture.");
            return new CampaignWorldBoundary
            {
                boundaryId = "AR01-BOUNDARY-V1",
                shape = "convex-octagon",
                winding = "counter-clockwise",
                vertices = vertices,
                mappedNormalizedSquareMinBoundaryClearance = squareClearance,
                classicMaximumVisualDiameter = maximumDiameter,
                classicMaximumBoundaryInset = maximumInset,
                mappedSquareResidualClearanceAtClassicMaximum = residual
            };
        }

        private static CampaignWorldPlayerSpawn BuildPlayerSpawn(
            CampaignNormalizedLayoutManifest source,
            CampaignWorldBoundary boundary,
            CampaignWorldPlacement[] placements)
        {
            Require(source.playerSpawn != null, "Normalized L001 spawn is missing.");
            var spawnX = WorldX(source.playerSpawn.normalizedX);
            var spawnZ = WorldZ(source.playerSpawn.normalizedZ);
            var startingVisualDiameter = R6(BaseDiameterLiteral * ClassicStartMultiplier);
            var openingRadius = R6(ApertureOuterRadiusLiteral *
                                   (startingVisualDiameter / BaseDiameterLiteral));
            var tierRadius = R6(CurrentProjectT1UpperBoundDiameter * 0.5d);
            var provisionalSeparation = R6(openingRadius + tierRadius + AuthoringReserveExtraGap);
            var nearestDistance = R6(source.diagnostics.nearestPlacementToSpawnDistance *
                                     MetresPerNormalizedUnit);
            var reserveMargin = R6(nearestDistance - provisionalSeparation);
            var minimumScale = R6(provisionalSeparation /
                                  source.diagnostics.nearestPlacementToSpawnDistance);
            var boundaryDistance = R6(SignedBoundaryDistance(spawnX, spawnZ));
            var startingInset = R6(startingVisualDiameter * 0.5d + BoundaryExtraInset);
            Require(reserveMargin > 0d && boundaryDistance > startingInset,
                "L001 spawn authoring reserve is invalid.");
            return new CampaignWorldPlayerSpawn
            {
                nodeId = source.playerSpawn.nodeId,
                worldX = spawnX,
                worldY = R6(SupportTopY + ApertureAnchorOffsetY),
                worldZ = spawnZ,
                declaredSafetyRadiusNormalized = source.playerSpawn.safetyRadiusNormalized,
                declaredSafetyRadiusWorld = R6(source.playerSpawn.safetyRadiusNormalized *
                                                MetresPerNormalizedUnit),
                startingVisualDiameter = startingVisualDiameter,
                startingPhysicalOpeningRadius = openingRadius,
                currentProjectT1UpperBoundRequiredDiameter = CurrentProjectT1UpperBoundDiameter,
                currentProjectT1UpperBoundRequiredRadius = tierRadius,
                authoringReserveExtraGap = AuthoringReserveExtraGap,
                provisionalAuthoringCenterSeparation = provisionalSeparation,
                nearestPlacementDistance = nearestDistance,
                nearestPlacementId = source.diagnostics.nearestPlacementToSpawnId,
                authoringReserveMargin = reserveMargin,
                minimumScaleForAuthoringReserve = minimumScale,
                boundaryDistance = boundaryDistance,
                boundaryInsetAtStart = startingInset,
                boundaryClearanceAfterStartInset = R6(boundaryDistance - startingInset)
            };
        }
        private static CampaignWorldDiagnostics CalculateDiagnostics(
            CampaignNormalizedLayoutManifest source,
            CampaignWorldNode[] nodes,
            CampaignWorldBoundary boundary,
            CampaignWorldPlacement[] placements,
            CampaignWorldPlayerSpawn spawn)
        {
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var totalHU = 0;
            var minimumBoundary = double.PositiveInfinity;
            var minimumBoundaryId = string.Empty;
            foreach (var row in placements)
            {
                unique.Add(PositionKey(row.worldX, row.worldZ));
                totalHU = checked(totalHU + row.valueHU);
                var distance = SignedBoundaryDistance(row.worldX, row.worldZ);
                Require(distance > 0d,
                    "Converted L001 placement is outside AR01 boundary: " + row.stableInstanceId);
                if (!(distance < minimumBoundary)) continue;
                minimumBoundary = distance;
                minimumBoundaryId = row.stableInstanceId;
            }
            Require(unique.Count == ExpectedPlacementCount && totalHU == ExpectedTotalHU,
                "Converted L001 summary changed.");
            return new CampaignWorldDiagnostics
            {
                placementCount = placements.Length,
                totalHU = totalHU,
                uniqueWorldPositions = unique.Count,
                minimumWorldPairDistance = R6(
                    source.diagnostics.minimumNormalizedPairDistance * MetresPerNormalizedUnit),
                minimumWorldPairIds = CopyStrings(source.diagnostics.minimumNormalizedPairIds),
                nearestPlacementToSpawnDistance = spawn.nearestPlacementDistance,
                nearestPlacementToSpawnId = spawn.nearestPlacementId,
                minimumPlacementBoundaryDistance = R6(minimumBoundary),
                minimumPlacementBoundaryId = minimumBoundaryId,
                criticalRouteLength = RouteLength(source.criticalRoute, nodes),
                alternativeRouteLength = RouteLength(source.alternativeRoute, nodes),
                provisionalSpawnAuthoringSeparation =
                    spawn.provisionalAuthoringCenterSeparation,
                spawnAuthoringReserveMargin = spawn.authoringReserveMargin
            };
        }

        private static double RouteLength(string[] route, CampaignWorldNode[] nodes)
        {
            Require(route != null && route.Length >= 2, "L001 route is incomplete.");
            var sum = 0d;
            for (var index = 1; index < route.Length; index++)
            {
                var left = FindNode(route[index - 1], nodes);
                var right = FindNode(route[index], nodes);
                sum += Distance(left.worldX, left.worldZ, right.worldX, right.worldZ);
            }
            return R6(sum);
        }

        private static CampaignWorldNode FindNode(string id, CampaignWorldNode[] nodes)
        {
            foreach (var node in nodes)
                if (node != null && string.Equals(node.nodeId, id, StringComparison.Ordinal))
                    return node;
            throw new CampaignWorldLayoutException("L001 route references an unknown node: " + id);
        }
        private static void ValidateNormalizedSource(CampaignNormalizedLayoutEnvelope source)
        {
            Require(source != null && source.manifest != null,
                "Accepted L001 normalized-layout source is missing.");
            RequireCanonicalNormalizedNumbers(source, "normalized");
            byte[] canonicalSourceBytes;
            try
            {
                canonicalSourceBytes = CampaignLevelNormalizedLayout.SerializeEnvelopeCanonical(source);
            }
            catch (Exception exception)
            {
                throw new CampaignWorldLayoutException(
                    "Accepted L001 normalized-layout source could not be attested.", exception);
            }
            Require(string.Equals(Sha256Hex(canonicalSourceBytes), ExpectedNormalizedFileSha256,
                    StringComparison.Ordinal),
                "Accepted L001 normalized-layout object differs from the frozen canonical source.");
            Require(string.Equals(source.schema, CampaignLevelNormalizedLayout.Schema,
                    StringComparison.Ordinal) &&
                    string.Equals(source.layoutSha256, ExpectedNormalizedLayoutSha256,
                        StringComparison.Ordinal),
                "Accepted L001 normalized-layout root identity changed.");
            var manifest = source.manifest;
            Require(string.Equals(manifest.revision, CampaignLevelNormalizedLayout.Revision,
                    StringComparison.Ordinal) &&
                    string.Equals(manifest.levelId, LevelId, StringComparison.Ordinal) &&
                    string.Equals(manifest.layoutId, LayoutId, StringComparison.Ordinal) &&
                    string.Equals(manifest.arenaId, ArenaId, StringComparison.Ordinal) &&
                    string.Equals(manifest.coordinateSpace,
                        CampaignLevelNormalizedLayout.CoordinateSpace, StringComparison.Ordinal) &&
                    string.Equals(manifest.status, CampaignLevelNormalizedLayout.Status,
                        StringComparison.Ordinal) &&
                    string.Equals(manifest.sceneBindingStatus,
                        CampaignLevelNormalizedLayout.SceneBindingStatus, StringComparison.Ordinal),
                "Accepted L001 normalized-layout manifest identity changed.");
            Require(manifest.playerSpawn != null && manifest.nodes != null &&
                    manifest.nodes.Length == 5 && manifest.edges != null &&
                    manifest.edges.Length == 5 && manifest.clusters != null &&
                    manifest.clusters.Length == 5 && manifest.placements != null &&
                    manifest.placements.Length == ExpectedPlacementCount &&
                    manifest.diagnostics != null && manifest.claims != null,
                "Accepted L001 normalized-layout structure changed.");
            Require(manifest.claims.normalizedCoordinates &&
                    manifest.claims.uniqueNormalizedPositions &&
                    manifest.claims.canonicalGraphAndRoutes &&
                    !manifest.claims.worldCoordinates &&
                    !manifest.claims.sceneMaterialization &&
                    !manifest.claims.modelColliderClearance,
                "Accepted L001 normalized-layout claims changed.");
        }

        private static void ValidateEnvelopeIdentity(
            CampaignWorldLayoutEnvelope actual,
            CampaignWorldLayoutEnvelope expected)
        {
            Require(actual != null && actual.manifest != null && expected != null &&
                    expected.manifest != null,
                "L001 world-layout envelope is incomplete.");
            Require(string.Equals(actual.schema, Schema, StringComparison.Ordinal) &&
                    string.Equals(actual.worldLayoutSha256, ExpectedWorldLayoutSha256,
                        StringComparison.Ordinal) && IsLowercaseSha256(actual.worldLayoutSha256),
                "L001 world-layout root identity is invalid.");
            var digest = Sha256Hex(SerializeManifestCompact(actual.manifest));
            Require(string.Equals(digest, actual.worldLayoutSha256, StringComparison.Ordinal),
                "L001 world-layout embedded digest is invalid.");
            var manifest = actual.manifest;
            Require(string.Equals(manifest.revision, Revision, StringComparison.Ordinal) &&
                    string.Equals(manifest.levelId, LevelId, StringComparison.Ordinal) &&
                    string.Equals(manifest.layoutId, LayoutId, StringComparison.Ordinal) &&
                    string.Equals(manifest.arenaId, ArenaId, StringComparison.Ordinal) &&
                    string.Equals(manifest.status, Status, StringComparison.Ordinal) &&
                    string.Equals(manifest.sourceNormalizedFileSha256,
                        ExpectedNormalizedFileSha256, StringComparison.Ordinal) &&
                    string.Equals(manifest.sourceNormalizedLayoutSha256,
                        ExpectedNormalizedLayoutSha256, StringComparison.Ordinal),
                "L001 world-layout manifest identity is invalid.");
            Require(manifest.nodes != null && manifest.nodes.Length == 5 &&
                    manifest.edges != null && manifest.edges.Length == 5 &&
                    manifest.clusters != null && manifest.clusters.Length == 5 &&
                    manifest.placements != null &&
                    manifest.placements.Length == ExpectedPlacementCount &&
                    manifest.claims != null && manifest.claims.spawnAuthoringReserveRule &&
                    !manifest.claims.spawnPhysicalClearance &&
                    !manifest.claims.sceneMaterialization && !manifest.claims.modelPivots &&
                    !manifest.claims.colliderClearance,
                "L001 world-layout structure or non-claims are invalid.");
        }
        private static byte[] SerializeManifestCompact(CampaignWorldLayoutManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            var writer = new CanonicalJsonWriter(false);
            WriteManifest(writer, manifest);
            return StrictUtf8.GetBytes(writer.Complete(false));
        }

        private static void WriteEnvelope(
            CanonicalJsonWriter writer,
            CampaignWorldLayoutEnvelope envelope)
        {
            writer.BeginObject();
            writer.Property("schema"); writer.StringValue(envelope.schema);
            writer.Property("worldLayoutSha256"); writer.StringValue(envelope.worldLayoutSha256);
            writer.Property("manifest"); WriteManifest(writer, envelope.manifest);
            writer.EndObject();
        }

        private static void WriteManifest(
            CanonicalJsonWriter writer,
            CampaignWorldLayoutManifest value)
        {
            writer.BeginObject();
            writer.Property("revision"); writer.StringValue(value.revision);
            writer.Property("levelId"); writer.StringValue(value.levelId);
            writer.Property("layoutId"); writer.StringValue(value.layoutId);
            writer.Property("arenaId"); writer.StringValue(value.arenaId);
            writer.Property("sourceNormalizedFile"); writer.StringValue(value.sourceNormalizedFile);
            writer.Property("sourceNormalizedFileSha256"); writer.StringValue(value.sourceNormalizedFileSha256);
            writer.Property("sourceNormalizedLayoutSha256"); writer.StringValue(value.sourceNormalizedLayoutSha256);
            writer.Property("sourceCoordinateSpace"); writer.StringValue(value.sourceCoordinateSpace);
            writer.Property("worldCoordinateSpace"); writer.StringValue(value.worldCoordinateSpace);
            writer.Property("status"); writer.StringValue(value.status);
            writer.Property("conversion"); WriteConversion(writer, value.conversion);
            writer.Property("supportPlane"); WriteSupportPlane(writer, value.supportPlane);
            writer.Property("boundary"); WriteBoundary(writer, value.boundary);
            writer.Property("playerSpawn"); WritePlayerSpawn(writer, value.playerSpawn);
            writer.Property("nodes"); WriteNodes(writer, value.nodes);
            writer.Property("edges"); WriteEdges(writer, value.edges);
            writer.Property("criticalRoute"); WriteStrings(writer, value.criticalRoute);
            writer.Property("alternativeRoute"); WriteStrings(writer, value.alternativeRoute);
            writer.Property("clusters"); WriteClusters(writer, value.clusters);
            writer.Property("placements"); WritePlacements(writer, value.placements);
            writer.Property("diagnostics"); WriteDiagnostics(writer, value.diagnostics);
            writer.Property("claims"); WriteClaims(writer, value.claims);
            writer.Property("openGates"); WriteStrings(writer, value.openGates);
            writer.EndObject();
        }
        private static void WriteConversion(CanonicalJsonWriter writer, CampaignWorldConversion value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("normalizedMin"); writer.DoubleValue(value.normalizedMin);
            writer.Property("normalizedMax"); writer.DoubleValue(value.normalizedMax);
            writer.Property("metresPerNormalizedUnit"); writer.DoubleValue(value.metresPerNormalizedUnit);
            writer.Property("worldOriginX"); writer.DoubleValue(value.worldOriginX);
            writer.Property("worldOriginZ"); writer.DoubleValue(value.worldOriginZ);
            writer.Property("arithmeticType"); writer.StringValue(value.arithmeticType);
            writer.Property("roundingDigits"); writer.IntegerValue(value.roundingDigits);
            writer.Property("roundingMode"); writer.StringValue(value.roundingMode);
            writer.Property("formula"); writer.StringValue(value.formula);
            writer.EndObject();
        }

        private static void WriteSupportPlane(CanonicalJsonWriter writer, CampaignWorldSupportPlane value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("supportId"); writer.StringValue(value.supportId);
            writer.Property("supportTopY"); writer.DoubleValue(value.supportTopY);
            writer.Property("normalX"); writer.DoubleValue(value.normalX);
            writer.Property("normalY"); writer.DoubleValue(value.normalY);
            writer.Property("normalZ"); writer.DoubleValue(value.normalZ);
            writer.Property("apertureAnchorOffsetY"); writer.DoubleValue(value.apertureAnchorOffsetY);
            writer.Property("apertureAnchorY"); writer.DoubleValue(value.apertureAnchorY);
            writer.Property("placementAnchorPolicy"); writer.StringValue(value.placementAnchorPolicy);
            writer.EndObject();
        }

        private static void WriteBoundary(CanonicalJsonWriter writer, CampaignWorldBoundary value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("boundaryId"); writer.StringValue(value.boundaryId);
            writer.Property("shape"); writer.StringValue(value.shape);
            writer.Property("winding"); writer.StringValue(value.winding);
            writer.Property("vertices"); WriteBoundaryVertices(writer, value.vertices);
            writer.Property("mappedNormalizedSquareMinBoundaryClearance"); writer.DoubleValue(value.mappedNormalizedSquareMinBoundaryClearance);
            writer.Property("classicMaximumVisualDiameter"); writer.DoubleValue(value.classicMaximumVisualDiameter);
            writer.Property("classicMaximumBoundaryInset"); writer.DoubleValue(value.classicMaximumBoundaryInset);
            writer.Property("mappedSquareResidualClearanceAtClassicMaximum"); writer.DoubleValue(value.mappedSquareResidualClearanceAtClassicMaximum);
            writer.EndObject();
        }
        private static void WriteBoundaryVertices(
            CanonicalJsonWriter writer,
            CampaignWorldBoundaryVertex[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                RequireNotNull(value);
                writer.BeginObject();
                writer.Property("worldX"); writer.DoubleValue(value.worldX);
                writer.Property("worldZ"); writer.DoubleValue(value.worldZ);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WritePlayerSpawn(CanonicalJsonWriter writer, CampaignWorldPlayerSpawn value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("nodeId"); writer.StringValue(value.nodeId);
            writer.Property("worldX"); writer.DoubleValue(value.worldX);
            writer.Property("worldY"); writer.DoubleValue(value.worldY);
            writer.Property("worldZ"); writer.DoubleValue(value.worldZ);
            writer.Property("declaredSafetyRadiusNormalized"); writer.DoubleValue(value.declaredSafetyRadiusNormalized);
            writer.Property("declaredSafetyRadiusWorld"); writer.DoubleValue(value.declaredSafetyRadiusWorld);
            writer.Property("startingVisualDiameter"); writer.DoubleValue(value.startingVisualDiameter);
            writer.Property("startingPhysicalOpeningRadius"); writer.DoubleValue(value.startingPhysicalOpeningRadius);
            writer.Property("currentProjectT1UpperBoundRequiredDiameter"); writer.DoubleValue(value.currentProjectT1UpperBoundRequiredDiameter);
            writer.Property("currentProjectT1UpperBoundRequiredRadius"); writer.DoubleValue(value.currentProjectT1UpperBoundRequiredRadius);
            writer.Property("authoringReserveExtraGap"); writer.DoubleValue(value.authoringReserveExtraGap);
            writer.Property("provisionalAuthoringCenterSeparation"); writer.DoubleValue(value.provisionalAuthoringCenterSeparation);
            writer.Property("nearestPlacementDistance"); writer.DoubleValue(value.nearestPlacementDistance);
            writer.Property("nearestPlacementId"); writer.StringValue(value.nearestPlacementId);
            writer.Property("authoringReserveMargin"); writer.DoubleValue(value.authoringReserveMargin);
            writer.Property("minimumScaleForAuthoringReserve"); writer.DoubleValue(value.minimumScaleForAuthoringReserve);
            writer.Property("boundaryDistance"); writer.DoubleValue(value.boundaryDistance);
            writer.Property("boundaryInsetAtStart"); writer.DoubleValue(value.boundaryInsetAtStart);
            writer.Property("boundaryClearanceAfterStartInset"); writer.DoubleValue(value.boundaryClearanceAfterStartInset);
            writer.EndObject();
        }
        private static void WriteNodes(CanonicalJsonWriter writer, CampaignWorldNode[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                RequireNotNull(value);
                writer.BeginObject();
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("worldX"); writer.DoubleValue(value.worldX);
                writer.Property("supportAnchorY"); writer.DoubleValue(value.supportAnchorY);
                writer.Property("worldZ"); writer.DoubleValue(value.worldZ);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteEdges(CanonicalJsonWriter writer, CampaignNormalizedEdge[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                RequireNotNull(value);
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

        private static void WriteClusters(CanonicalJsonWriter writer, CampaignWorldCluster[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                RequireNotNull(value); RequireNotNull(value.tierCounts);
                writer.BeginObject();
                writer.Property("clusterId"); writer.StringValue(value.clusterId);
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("centerWorldX"); writer.DoubleValue(value.centerWorldX);
                writer.Property("centerWorldZ"); writer.DoubleValue(value.centerWorldZ);
                writer.Property("radiusWorld"); writer.DoubleValue(value.radiusWorld);
                writer.Property("instanceCount"); writer.IntegerValue(value.instanceCount);
                writer.Property("sourceHU"); writer.IntegerValue(value.sourceHU);
                writer.Property("tierCounts"); WriteTierCounts(writer, value.tierCounts);
                writer.EndObject();
            }
            writer.EndArray();
        }
        private static void WriteTierCounts(CanonicalJsonWriter writer, CampaignNormalizedTierCounts value)
        {
            writer.BeginObject();
            writer.Property("T1"); writer.IntegerValue(value.T1);
            writer.Property("T2"); writer.IntegerValue(value.T2);
            writer.Property("T3"); writer.IntegerValue(value.T3);
            writer.Property("T4"); writer.IntegerValue(value.T4);
            writer.EndObject();
        }

        private static void WritePlacements(CanonicalJsonWriter writer, CampaignWorldPlacement[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            writer.BeginArray();
            foreach (var value in values)
            {
                RequireNotNull(value);
                writer.BeginObject();
                writer.Property("stableInstanceId"); writer.StringValue(value.stableInstanceId);
                writer.Property("clusterId"); writer.StringValue(value.clusterId);
                writer.Property("nodeId"); writer.StringValue(value.nodeId);
                writer.Property("assetId"); writer.StringValue(value.assetId);
                writer.Property("tier"); writer.IntegerValue(value.tier);
                writer.Property("valueHU"); writer.IntegerValue(value.valueHU);
                writer.Property("normalizedX"); writer.DoubleValue(value.normalizedX);
                writer.Property("normalizedZ"); writer.DoubleValue(value.normalizedZ);
                writer.Property("worldX"); writer.DoubleValue(value.worldX);
                writer.Property("supportAnchorY"); writer.DoubleValue(value.supportAnchorY);
                writer.Property("worldZ"); writer.DoubleValue(value.worldZ);
                writer.EndObject();
            }
            writer.EndArray();
        }

        private static void WriteDiagnostics(CanonicalJsonWriter writer, CampaignWorldDiagnostics value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("placementCount"); writer.IntegerValue(value.placementCount);
            writer.Property("totalHU"); writer.IntegerValue(value.totalHU);
            writer.Property("uniqueWorldPositions"); writer.IntegerValue(value.uniqueWorldPositions);
            writer.Property("minimumWorldPairDistance"); writer.DoubleValue(value.minimumWorldPairDistance);
            writer.Property("minimumWorldPairIds"); WriteStrings(writer, value.minimumWorldPairIds);
            writer.Property("nearestPlacementToSpawnDistance"); writer.DoubleValue(value.nearestPlacementToSpawnDistance);
            writer.Property("nearestPlacementToSpawnId"); writer.StringValue(value.nearestPlacementToSpawnId);
            writer.Property("minimumPlacementBoundaryDistance"); writer.DoubleValue(value.minimumPlacementBoundaryDistance);
            writer.Property("minimumPlacementBoundaryId"); writer.StringValue(value.minimumPlacementBoundaryId);
            writer.Property("criticalRouteLength"); writer.DoubleValue(value.criticalRouteLength);
            writer.Property("alternativeRouteLength"); writer.DoubleValue(value.alternativeRouteLength);
            writer.Property("provisionalSpawnAuthoringSeparation"); writer.DoubleValue(value.provisionalSpawnAuthoringSeparation);
            writer.Property("spawnAuthoringReserveMargin"); writer.DoubleValue(value.spawnAuthoringReserveMargin);
            writer.EndObject();
        }
        private static void WriteClaims(CanonicalJsonWriter writer, CampaignWorldClaims value)
        {
            RequireNotNull(value);
            writer.BeginObject();
            writer.Property("normalizedSourceBound"); writer.BooleanValue(value.normalizedSourceBound);
            writer.Property("worldXZCoordinates"); writer.BooleanValue(value.worldXZCoordinates);
            writer.Property("supportPlane"); writer.BooleanValue(value.supportPlane);
            writer.Property("arenaBoundary"); writer.BooleanValue(value.arenaBoundary);
            writer.Property("spawnAuthoringReserveRule"); writer.BooleanValue(value.spawnAuthoringReserveRule);
            writer.Property("spawnPhysicalClearance"); writer.BooleanValue(value.spawnPhysicalClearance);
            writer.Property("sceneMaterialization"); writer.BooleanValue(value.sceneMaterialization);
            writer.Property("modelPivots"); writer.BooleanValue(value.modelPivots);
            writer.Property("colliderClearance"); writer.BooleanValue(value.colliderClearance);
            writer.Property("routeReachability"); writer.BooleanValue(value.routeReachability);
            writer.Property("ordinaryPlayerClear"); writer.BooleanValue(value.ordinaryPlayerClear);
            writer.Property("visualMatch"); writer.BooleanValue(value.visualMatch);
            writer.Property("performance"); writer.BooleanValue(value.performance);
            writer.EndObject();
        }

        private static CampaignNormalizedEdge[] CopyEdges(CampaignNormalizedEdge[] source)
        {
            if (source == null) return Array.Empty<CampaignNormalizedEdge>();
            var result = new CampaignNormalizedEdge[source.Length];
            for (var index = 0; index < source.Length; index++)
            {
                var row = source[index];
                RequireNotNull(row);
                result[index] = new CampaignNormalizedEdge
                {
                    edgeId = row.edgeId, a = row.a, b = row.b, direction = row.direction
                };
            }
            return result;
        }

        private static void RequireCanonicalNormalizedNumbers(object value, string path)
        {
            if (value == null) return;
            var type = value.GetType();
            if (type == typeof(double))
            {
                var number = (double)value;
                Require(!double.IsNaN(number) && !double.IsInfinity(number),
                    "Normalized numeric field is not finite: " + path);
                var rounded = R6(number);
                var exact = BitConverter.DoubleToInt64Bits(number) ==
                            BitConverter.DoubleToInt64Bits(rounded);
                if (number == 0d)
                    exact &= BitConverter.DoubleToInt64Bits(number) == 0L;
                Require(exact,
                    "Normalized numeric field is not canonical R6/ToEven data: " + path);
                return;
            }
            if (type == typeof(float))
            {
                var number = (float)value;
                Require(!float.IsNaN(number) && !float.IsInfinity(number),
                    "Normalized numeric field is not finite: " + path);
                Require(BitConverter.SingleToInt32Bits(number) ==
                        BitConverter.SingleToInt32Bits((float)R6(number)),
                    "Normalized numeric field is not canonical R6/ToEven data: " + path);
                return;
            }
            if (type == typeof(string) || type.IsPrimitive || type.IsEnum) return;
            if (value is Array array)
            {
                for (var index = 0; index < array.Length; index++)
                    RequireCanonicalNormalizedNumbers(array.GetValue(index),
                        path + "[" + index.ToString(Invariant) + "]");
                return;
            }
            Require(type.Namespace == typeof(CampaignNormalizedLayoutEnvelope).Namespace,
                "Normalized source contains an unsupported field type: " + type.FullName);
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
                RequireCanonicalNormalizedNumbers(field.GetValue(value), path + "." + field.Name);
        }

        private static string[] CopyStrings(string[] source)
        {
            if (source == null) return Array.Empty<string>();
            var result = new string[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }
        private static double WorldX(double normalized) =>
            R6(WorldOriginX + normalized * MetresPerNormalizedUnit);

        private static double WorldZ(double normalized) =>
            R6(WorldOriginZ + normalized * MetresPerNormalizedUnit);

        private static double R6(double value) =>
            Math.Round(value, 6, MidpointRounding.ToEven);

        private static double Distance(double ax, double az, double bx, double bz)
        {
            var dx = ax - bx;
            var dz = az - bz;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static double SignedBoundaryDistance(double x, double z)
        {
            var result = double.PositiveInfinity;
            for (var index = 0; index < BoundaryX.Length; index++)
            {
                var next = (index + 1) % BoundaryX.Length;
                var edgeX = BoundaryX[next] - BoundaryX[index];
                var edgeZ = BoundaryZ[next] - BoundaryZ[index];
                var length = Math.Sqrt(edgeX * edgeX + edgeZ * edgeZ);
                var inwardX = -edgeZ / length;
                var inwardZ = edgeX / length;
                result = Math.Min(result,
                    inwardX * (x - BoundaryX[index]) + inwardZ * (z - BoundaryZ[index]));
            }
            return result;
        }

        private static string PositionKey(double x, double z) =>
            FormatDouble(x) + "," + FormatDouble(z);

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

        private static string FormatDouble(double value)
        {
            if (!IsFinite(value))
                throw new CampaignWorldLayoutException(
                    "Canonical world-layout JSON cannot serialize a non-finite number.");
            if (value == 0d) value = 0d;
            return value.ToString("0.0#####", Invariant);
        }
        private static byte[] LoadBytesRequired()
        {
#if UNITY_EDITOR
            if (worldBytesOverrideForEditorValidation != null)
                return CloneBytes(worldBytesOverrideForEditorValidation());
#endif
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
                throw new CampaignWorldLayoutException(
                    "Required Campaign resource is missing: " + ResourcePath);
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
            catch (CampaignWorldLayoutException) { throw; }
            catch (Exception exception)
            {
                throw new CampaignWorldLayoutException(subject + " is not strict UTF-8.", exception);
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
            if (!condition) throw new CampaignWorldLayoutException(message);
        }

        private static void RequireNotNull(object value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
        }

        private static void ResetCacheCore()
        {
            cachedEnvelope = null;
            cachedFileSha256 = string.Empty;
        }

        private static CampaignWorldLayoutEnvelope DeepCopy(CampaignWorldLayoutEnvelope source)
        {
            if (source == null) return null;
            var copy = JsonUtility.FromJson<CampaignWorldLayoutEnvelope>(JsonUtility.ToJson(source, false));
            if (copy == null || copy.manifest == null)
                throw new CampaignWorldLayoutException("L001 world-layout defensive copy failed.");
            return copy;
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
    }
}
