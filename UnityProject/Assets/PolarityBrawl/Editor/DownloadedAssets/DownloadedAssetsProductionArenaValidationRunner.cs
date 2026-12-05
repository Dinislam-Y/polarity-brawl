using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Read-only structural, provenance, appearance, geometry, membership, and placement gate for the
    /// saved downloaded-assets production arena. The only write is its machine-readable external receipt.
    /// </summary>
    public static class DownloadedAssetsProductionArenaValidationRunner
    {
        private const string PhysicsMaterialPath =
            "Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset";
        private const string LicenseRegistryPath = "docs/licenses/THIRD_PARTY_ASSETS.md";
        private const string AdapterPrefix =
            "Assets/PolarityBrawl/Art/Project/DownloadedAssetsProductionArena/Materials/";
        private const float SupportTopY = 0.12f;
        private const float GeometryEpsilon = 0.003f;
        private const float PlacementEpsilon = 0.0002f;
        private const float MaximumPenetration = 0.02f;
        private const float MaximumRelaxation = 18f;
        private const int ExpectedRendererCount = 1239;
        private const int ExpectedMaterialSlotCount = 1346;
        private const int ExpectedAdaptedSlotCount = 1177;
        private const int ExpectedSourceUrpSlotCount = 169;

        private static readonly float[] TierDiameters = { 0f, 0.8f, 1.22f, 1.72f, 2.32f, 3.05f, 4.15f, 5.65f };
        private static readonly float[] TierMasses = { 0f, 0.8f, 1.2f, 2f, 3.5f, 6f, 10f, 16f };
        private static readonly int[] TierValues = { 0, 1, 2, 4, 8, 14, 22, 32 };
        private static readonly Vector2[] ProtectedSpawns =
        {
            new Vector2(0f, 2f),
            new Vector2(0f, -12f)
        };
        private static readonly Rect SpawnSightline = Rect.MinMaxRect(-2.5f, -18f, 2.5f, 3.5f);
        private static readonly HashSet<int> KnownZFightOrdinals =
            new HashSet<int> { 64, 170, 171, 175, 178, 179, 182 };
        private static readonly Vector2[] Boundary =
        {
            new Vector2(-52f, -56f), new Vector2(52f, -56f), new Vector2(56f, -52f),
            new Vector2(56f, 52f), new Vector2(52f, 56f), new Vector2(-52f, 56f),
            new Vector2(-56f, 52f), new Vector2(-56f, -52f)
        };

        private static readonly PackageExpectation[] Packages =
        {
            new PackageExpectation(
                "PKG-SKYDEN", "Assets/Skyden_Games/Low Poly Environment", "Assets/Skyden_Games",
                50, 64, 2704614,
                "7f40dc7c46875cce6b67b61f4690d28abc457b6e46d006d5dae66e6d6081e244",
                122, "f02fc3d6a1531001dc271241ef1f0dec465a4adb326077bcd0b0d26e68a933cf"),
            new PackageExpectation(
                "PKG-PALMOV", "Assets/Palmov Island/Low Poly Atmospheric Locations Pack", "Assets/Palmov Island",
                211, 534, 5710490,
                "40cfbd6a816ae290193605535a9a5869feacbc4e1458a823ced9aa42c8d41053",
                974, "8e0f81981e60d4da4fb4f70f0f2de1bfe3d60af16e28fa8c39053c36eee4c361"),
            new PackageExpectation(
                "PKG-VEN", "Assets/SimplePoly City - Low Poly Assets", "Assets/SimplePoly City - Low Poly Assets",
                138, 391, 3584612,
                "10b6b93bffdb4942294a51b6142b240bcb15f28287ee0427b216936570f92c2a",
                771, "56c65c954d75bcae302d75e643f648f1a99499735f506bb67b378c0456ad3ec6"),
            new PackageExpectation(
                "PKG-AWBM", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars", "Assets/Awbmecreations",
                10, 42, 1302849,
                "2a57f39cc86c15f1ef62b1c41441f220a25da311eea75427210e49730829e051",
                75, "655714c71eb2d4e5d24ee9dd4f197cec4c90fc13f860858878d1aa31e51af143"),
            new PackageExpectation(
                "PKG-FLORESWA", "Assets/Floreswa", "Assets/Floreswa",
                12, 43, 1244868,
                "45ef4dd130c6e60dfa6d1ae05e95483d107d5dda46b8a2b075666be00a11ff24",
                81, "813468b96384953bdbcfe43f4472f8a5fca03a40d9ecb106b83d407743f63d8a")
        };

        [MenuItem("Polarity Brawl/Downloaded Assets/Validate Saved Production Arena")]
        public static void ValidateSavedProductionArena()
        {
            var report = ValidateSavedProductionArenaInternal(true);
            Debug.Log("PB DAPA PRODUCTION VALIDATION PASS\n" + JsonUtility.ToJson(report, true));
        }

        internal static ValidationReport ValidateSavedProductionArenaInternal(bool writeReport)
        {
            var report = new ValidationReport
            {
                schema = "pb-downloaded-assets-production-arena-validation-v1",
                status = "RUNNING",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                scene = DownloadedAssetsProductionArenaBaker.ScenePath,
                donorCandidate = "0bd3944b0b8797b51ecca95749e13917f316679c"
            };
            try
            {
                ValidateFrozenInputsAndVendorBytes(report);
                var productionReceipt = ReadProductionReceipt();
                ValidateProductionReceipt(productionReceipt, report);
                var livingTrafficReceipt = LivingTrafficBakeContract.ReadReceipt();
                ValidateLivingTrafficReceipt(livingTrafficReceipt, productionReceipt, report);
                ValidateAssetDatabaseInventory(productionReceipt, report);
                ValidateSavedScene(productionReceipt, livingTrafficReceipt, report);
                report.status = "PASS";
                if (writeReport) WriteReport(report);
                return report;
            }
            catch (Exception exception)
            {
                report.status = "FAIL";
                report.failure = exception.ToString();
                if (writeReport) WriteReport(report);
                throw;
            }
        }

        private static void ValidateFrozenInputsAndVendorBytes(ValidationReport report)
        {
            LivingTrafficBakeContract.ValidateCompiledRosterAndFrozenCsv();
            Require(Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ManifestPath)) ==
                    DownloadedAssetsProductionArenaBaker.ManifestSha256,
                "Frozen level-designer manifest SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.RiskManifestPath)) ==
                    DownloadedAssetsProductionArenaBaker.RiskManifestSha256,
                "Frozen asset-risk manifest SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.CorrectionLevelPlanPath)) ==
                    DownloadedAssetsProductionArenaBaker.CorrectionLevelPlanSha256,
                "Authoritative correction level-plan SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanPath)) ==
                    DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanSha256,
                "Authoritative correction asset-plan SHA-256 mismatch.");
            Require(Packages.All(package =>
                        DownloadedAssetVendorSourceGuard.IsImmutableVendorPath(package.vendorTreeRoot) &&
                        DownloadedAssetVendorSourceGuard.IsImmutableVendorPath(package.vendorTreeRoot + ".meta") &&
                        DownloadedAssetVendorSourceGuard.IsImmutableVendorPath(package.sourceRoot) &&
                        DownloadedAssetVendorSourceGuard.IsImmutableVendorPath(package.sourceRoot + ".meta")) &&
                    !DownloadedAssetVendorSourceGuard.IsImmutableVendorPath(
                        DownloadedAssetsProductionArenaBaker.AdapterFolder + "/probe.mat"),
                "Immutable vendor save guard does not cover every exact vendor root/meta safely.");
            report.vendorSaveGuardPassed = true;
            var licensePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", LicenseRegistryPath));
            Require(File.Exists(licensePath), "Third-party license registry is missing.");
            var licenseText = File.ReadAllText(licensePath, Encoding.UTF8);
            var facts = new List<VendorFact>(Packages.Length);
            foreach (var package in Packages)
            {
                var tree = VendorTreeDigest(package.vendorTreeRoot);
                Require(tree.fileCount == package.vendorFileCount,
                    $"{package.id} vendor file count {tree.fileCount} != {package.vendorFileCount}.");
                Require(tree.sha256 == package.vendorTreeSha256,
                    package.id + " vendor bytes differ from donor candidate 0bd3944.");
                Require(licenseText.Contains(package.id) && licenseText.Contains(package.cachedPackageSha256),
                    "License registry is missing immutable provenance for " + package.id + ".");
                facts.Add(new VendorFact
                {
                    packageId = package.id,
                    sourceRoot = package.sourceRoot,
                    sourcePrefabCount = package.prefabCount,
                    pathnameRecords = package.pathnameRecords,
                    cachedPackageBytes = package.cachedPackageBytes,
                    cachedPackageSha256 = package.cachedPackageSha256,
                    vendorFileCount = tree.fileCount,
                    vendorTreeSha256 = tree.sha256,
                    byteIdenticalToDonorCandidate = true
                });
            }
            Require(facts.Sum(item => item.pathnameRecords) == 1074,
                "Vendor package pathname-record total is not 1,074.");
            report.manifestSha256 = DownloadedAssetsProductionArenaBaker.ManifestSha256;
            report.riskManifestSha256 = DownloadedAssetsProductionArenaBaker.RiskManifestSha256;
            report.correctionLevelPlanSha256 = DownloadedAssetsProductionArenaBaker.CorrectionLevelPlanSha256;
            report.correctionAssetPlanSha256 = DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanSha256;
            report.vendorPackages = facts.ToArray();
            report.vendorPathnameRecordCount = facts.Sum(item => item.pathnameRecords);
            report.vendorByteAuditPassed = true;
        }

        private static DownloadedAssetsProductionArenaBaker.ProductionReceipt ReadProductionReceipt()
        {
            var path = AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ReceiptPath);
            Require(File.Exists(path), "Production bake receipt is missing.");
            var receipt = JsonUtility.FromJson<DownloadedAssetsProductionArenaBaker.ProductionReceipt>(
                File.ReadAllText(path, Encoding.UTF8));
            Require(receipt != null && receipt.placements != null, "Production bake receipt is malformed.");
            return receipt;
        }

        private static void ValidateProductionReceipt(
            DownloadedAssetsProductionArenaBaker.ProductionReceipt receipt,
            ValidationReport report)
        {
            Require(receipt.schema == "pb-downloaded-assets-production-arena-v1" &&
                    receipt.scene == DownloadedAssetsProductionArenaBaker.ScenePath,
                "Production bake receipt schema or scene drifted.");
            Require(receipt.manifestSha256 == DownloadedAssetsProductionArenaBaker.ManifestSha256 &&
                    receipt.riskManifestSha256 == DownloadedAssetsProductionArenaBaker.RiskManifestSha256 &&
                    receipt.correctionLevelPlanSha256 == DownloadedAssetsProductionArenaBaker.CorrectionLevelPlanSha256 &&
                    receipt.correctionAssetPlanSha256 == DownloadedAssetsProductionArenaBaker.CorrectionAssetPlanSha256,
                "Production receipt does not bind both frozen manifests and both correction plans.");
            Require(receipt.existingBodyCount == DownloadedAssetsProductionArenaBaker.ExistingBodyCount &&
                    receipt.importedBodyCount == DownloadedAssetsProductionArenaBaker.ImportedBodyCount &&
                    receipt.productionBodyCount == DownloadedAssetsProductionArenaBaker.ProductionBodyCount &&
                    receipt.existingMicroSceneCount == DownloadedAssetsProductionArenaBaker.ExistingMicroSceneCount &&
                    receipt.importedMicroSceneCount == DownloadedAssetsProductionArenaBaker.ImportedMicroSceneCount &&
                    receipt.productionMicroSceneCount == DownloadedAssetsProductionArenaBaker.ProductionMicroSceneCount &&
                    receipt.materialAdapterCount == DownloadedAssetsProductionArenaBaker.ExpectedAdapterCount &&
                    receipt.bakeRecipeRevision == DownloadedAssetsProductionArenaBaker.BakeRecipeRevision &&
                    receipt.imp01PlayableCyclePolicy == DownloadedAssetsProductionArenaBaker.Imp01PlayableCyclePolicy &&
                    Mathf.Abs(receipt.visualOuterApronDiameterMetres -
                              DownloadedAssetsProductionArenaBaker.VisualOuterApronDiameterMetres) <=
                    PlacementEpsilon,
                "Production receipt contract counts drifted.");
            Require(receipt.placements.Length == DownloadedAssetsProductionArenaBaker.ImportedBodyCount,
                "Production receipt placement count is not 421.");
            Require(receipt.placements.Select(item => item.ordinal)
                    .SequenceEqual(Enumerable.Range(1, DownloadedAssetsProductionArenaBaker.ImportedBodyCount)),
                "Production receipt ordinals are not the exact 1..421 sequence.");
            Require(receipt.placements.All(item => item.connected),
                "Production receipt contains a disconnected source instance.");
            for (var routeIndex = 1; routeIndex <= DownloadedAssetsProductionArenaBaker.ImportedMicroSceneCount;
                 routeIndex++)
            {
                var route = $"IMP-{routeIndex:00}";
                var expectedCount = routeIndex == 1 ? 22 : 21;
                var placements = receipt.placements.Where(item => item.routeMicroScene == route)
                    .OrderBy(item => item.groupSlot).ToArray();
                Require(placements.Length == expectedCount && placements.Select(item => item.groupSlot)
                            .SequenceEqual(Enumerable.Range(1, expectedCount)),
                    route + " production receipt slots are not the exact continuous route order.");
            }
            Require(receipt.placements.Where(item => item.routeMicroScene == "IMP-01")
                        .All(item => item.tier == 1),
                "IMP-01 is not a self-contained fresh-session capture cycle.");
            Require(receipt.placements.Select(item => item.sourceGuid).Distinct(StringComparer.Ordinal).Count() == 421 &&
                    receipt.placements.Select(item => item.sourcePath).Distinct(StringComparer.Ordinal).Count() == 421 &&
                    receipt.placements.Select(item => item.stableInstanceId).Distinct(StringComparer.Ordinal).Count() == 421 &&
                    receipt.placements.Select(item => item.definitionPath).Distinct(StringComparer.Ordinal).Count() == 421,
                "Production receipt one-to-one identity drifted.");
            var computedMapping = MappingDigest(receipt.placements);
            Require(computedMapping == receipt.mappingSha256,
                "Production receipt deterministic mapping SHA-256 is invalid.");
            report.productionReceiptSha256 = Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ReceiptPath));
            report.mappingSha256 = receipt.mappingSha256;
            report.receiptMappingRecomputed = true;
        }

        private static void ValidateLivingTrafficReceipt(
            LivingTrafficBakeContract.LivingTrafficReceipt receipt,
            DownloadedAssetsProductionArenaBaker.ProductionReceipt productionReceipt,
            ValidationReport report)
        {
            Require(File.Exists(AbsoluteAssetPath(LivingTrafficBakeContract.ReceiptPath) + ".meta"),
                "Living-traffic receipt Unity .meta file is missing.");
            Require(!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(LivingTrafficBakeContract.ReceiptPath)),
                "Living-traffic receipt has no resolvable Unity asset GUID.");
            Require(receipt.schema == LivingTrafficBakeContract.ReceiptSchema &&
                    receipt.scene == DownloadedAssetsProductionArenaBaker.ScenePath &&
                    receipt.allowlistSha256 == LivingTrafficBakeContract.AllowlistSha256 &&
                    receipt.rosterExtensionSha256 == LivingTrafficBakeContract.RosterExtensionSha256,
                "Living-traffic receipt schema, scene, or roster binding drifted.");
            var dapaReceiptSha256 = LivingTrafficBakeContract.Sha256Asset(
                DownloadedAssetsProductionArenaBaker.ReceiptPath);
            Require(receipt.dapaReceiptSha256 == dapaReceiptSha256 &&
                    receipt.dapaMappingSha256 == productionReceipt.mappingSha256,
                "Living-traffic receipt does not bind the current DAPA receipt and mapping.");
            Require(receipt.agentCount == LivingTrafficBakeContract.AgentCount &&
                    receipt.vehicleCount == LivingTrafficBakeContract.VehicleCount &&
                    receipt.personCount == LivingTrafficBakeContract.PersonCount &&
                    receipt.nativeWheelRigCount == LivingTrafficBakeContract.NativeWheelRigCount &&
                    receipt.proxyWheelRigCount == LivingTrafficBakeContract.ProxyWheelRigCount &&
                    receipt.humanoidRigCount == LivingTrafficBakeContract.HumanoidRigCount &&
                    receipt.agents.Length == LivingTrafficBakeContract.AgentCount,
                "Living-traffic receipt actor/rig counts are not exactly 66/57/9 and 31/26/9.");
            Require(Mathf.Abs(receipt.decisionFrequencyHz - LivingTrafficBakeContract.DecisionFrequencyHz) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.playerBaseSpeed - LivingTrafficBakeContract.PlayerBaseSpeed) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.playerTurboMultiplier - LivingTrafficBakeContract.PlayerTurboMultiplier) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.playerTurboSpeed - LivingTrafficBakeContract.PlayerTurboSpeed) <=
                        PlacementEpsilon &&
                    Mathf.Abs(PolarityArenaSession.ProductionBaseSpeedMetresPerSecond -
                              LivingTrafficBakeContract.PlayerBaseSpeed) <= PlacementEpsilon &&
                    Mathf.Abs(TurboReserve.SpeedMultiplier - LivingTrafficBakeContract.PlayerTurboMultiplier) <=
                        PlacementEpsilon &&
                    Mathf.Abs(PolarityArenaSession.ProductionBaseSpeedMetresPerSecond *
                              TurboReserve.SpeedMultiplier - LivingTrafficBakeContract.PlayerTurboSpeed) <=
                        PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PlayerBaseSpeed - LivingTrafficBakeContract.PlayerBaseSpeed) <=
                        PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PlayerTurboSpeed - LivingTrafficBakeContract.PlayerTurboSpeed) <=
                        PlacementEpsilon &&
                    LivingTrafficCoordinator.DecisionRateHz ==
                        (int)LivingTrafficBakeContract.DecisionFrequencyHz &&
                    Mathf.Abs(LivingTrafficProfile.ThreatPredictionSeconds -
                              LivingTrafficBakeContract.PredictedThreatSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.BoundarySteeringDistance -
                              LivingTrafficBakeContract.BoundarySteeringDistance) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.BoundaryInsetPadding -
                              LivingTrafficBakeContract.BoundaryInsetPadding) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehiclePersonAvoidanceBypassChance -
                              LivingTrafficBakeContract.VehiclePersonCollisionChance) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehiclePersonAvoidanceBypassSeconds -
                              LivingTrafficBakeContract.VehiclePersonAvoidanceDisableSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleCollisionCooldownSeconds -
                              LivingTrafficBakeContract.VehicleCollisionPairCooldownSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleNudgeCoefficient -
                              LivingTrafficBakeContract.VehicleNudgeCoefficient) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleMaximumNudgeImpulse -
                              LivingTrafficBakeContract.VehicleMaximumImpulse) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleMaximumFrontSteerDegrees -
                              LivingTrafficBakeContract.VehicleMaximumFrontSteerDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleStuckProgressSpeed -
                              LivingTrafficBakeContract.VehicleStuckProgressSpeed) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleStuckTriggerSeconds -
                              LivingTrafficBakeContract.VehicleStuckTriggerSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleRecoveryReverseSpeed -
                              LivingTrafficBakeContract.VehicleRecoveryReverseSpeed) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleRecoveryMaximumSeconds -
                              LivingTrafficBakeContract.VehicleRecoveryMaximumSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.VehicleRecoveryCooldownSeconds -
                              LivingTrafficBakeContract.VehicleRecoveryCooldownSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonGaitCycleMetres -
                              LivingTrafficBakeContract.PersonGaitCycleMetres) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonGaitBlendSeconds -
                              LivingTrafficBakeContract.PersonGaitBlendSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonGaitBobMetres -
                              LivingTrafficBakeContract.PersonGaitBobMetres) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonGaitLeanDegrees -
                              LivingTrafficBakeContract.PersonGaitLeanDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonThighSwingDegrees -
                              LivingTrafficBakeContract.PersonThighSwingDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(LivingTrafficProfile.PersonKneeFlexDegrees -
                              LivingTrafficBakeContract.PersonKneeFlexDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.predictedThreatSeconds - LivingTrafficBakeContract.PredictedThreatSeconds) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.boundarySteeringDistance -
                              LivingTrafficBakeContract.BoundarySteeringDistance) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.boundaryInsetPadding - LivingTrafficBakeContract.BoundaryInsetPadding) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.vehiclePersonCollisionChance -
                              LivingTrafficBakeContract.VehiclePersonCollisionChance) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehiclePersonAvoidanceDisableSeconds -
                              LivingTrafficBakeContract.VehiclePersonAvoidanceDisableSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleCollisionPairCooldownSeconds -
                              LivingTrafficBakeContract.VehicleCollisionPairCooldownSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleNudgeCoefficient - LivingTrafficBakeContract.VehicleNudgeCoefficient) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleMaximumImpulse - LivingTrafficBakeContract.VehicleMaximumImpulse) <=
                        PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleMaximumFrontSteerDegrees -
                              LivingTrafficBakeContract.VehicleMaximumFrontSteerDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleStuckProgressSpeed -
                              LivingTrafficBakeContract.VehicleStuckProgressSpeed) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleStuckTriggerSeconds -
                              LivingTrafficBakeContract.VehicleStuckTriggerSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleRecoveryReverseSpeed -
                              LivingTrafficBakeContract.VehicleRecoveryReverseSpeed) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleRecoveryMaximumSeconds -
                              LivingTrafficBakeContract.VehicleRecoveryMaximumSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.vehicleRecoveryCooldownSeconds -
                              LivingTrafficBakeContract.VehicleRecoveryCooldownSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personGaitCycleMetres -
                              LivingTrafficBakeContract.PersonGaitCycleMetres) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personGaitBlendSeconds -
                              LivingTrafficBakeContract.PersonGaitBlendSeconds) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personGaitBobMetres -
                              LivingTrafficBakeContract.PersonGaitBobMetres) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personGaitLeanDegrees -
                              LivingTrafficBakeContract.PersonGaitLeanDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personThighSwingDegrees -
                              LivingTrafficBakeContract.PersonThighSwingDegrees) <= PlacementEpsilon &&
                    Mathf.Abs(receipt.personKneeFlexDegrees -
                              LivingTrafficBakeContract.PersonKneeFlexDegrees) <= PlacementEpsilon,
                "Living-traffic receipt shared constants differ from the frozen slice.");
            Require(receipt.integritySha256 == LivingTrafficBakeContract.ReceiptIntegrityDigest(receipt),
                "Living-traffic receipt integrity SHA-256 is invalid.");
            Require(receipt.agents.Select(item => item.coordinatorOrder)
                        .SequenceEqual(Enumerable.Range(0, LivingTrafficBakeContract.AgentCount)) &&
                    receipt.agents.Select(item => item.dapaOrdinal).Distinct().Count() ==
                        LivingTrafficBakeContract.AgentCount &&
                    receipt.agents.Select(item => item.sourceGuid).Distinct(StringComparer.Ordinal).Count() ==
                        LivingTrafficBakeContract.AgentCount &&
                    receipt.agents.Select(item => item.stableInstanceId).Distinct(StringComparer.Ordinal).Count() ==
                        LivingTrafficBakeContract.AgentCount,
                "Living-traffic receipt order or identity uniqueness drifted.");

            var dapaByOrdinal = productionReceipt.placements.ToDictionary(item => item.ordinal);
            for (var index = 0; index < LivingTrafficBakeContract.AgentCount; index++)
            {
                var expected = LivingTrafficBakeContract.Roster[index];
                var item = receipt.agents[index];
                var profile = LivingTrafficBakeContract.ProfileFor(expected.role);
                Require(item.coordinatorOrder == index && item.dapaOrdinal == expected.ordinal &&
                        item.role == expected.role && item.packageId == expected.packageId &&
                        item.sourceGuid == expected.sourceGuid && item.sourcePath == expected.sourcePath &&
                        item.stableInstanceId == expected.stableInstanceId,
                    "Living-traffic receipt differs from compiled roster at coordinator order " + index + ".");
                Require(dapaByOrdinal.TryGetValue(expected.ordinal, out var dapa) &&
                        dapa.sourceGuid == expected.sourceGuid && dapa.sourcePath == expected.sourcePath &&
                        dapa.stableInstanceId == expected.stableInstanceId &&
                        item.wrapperPath == dapa.wrapperPath && item.runtimeBodyPath == dapa.wrapperPath &&
                        item.rigidbodyPath == dapa.wrapperPath &&
                        item.visualPivotPath == dapa.wrapperPath + "/VisualPivot" &&
                        item.motionRigPath == dapa.wrapperPath &&
                        item.visualRig == LivingTrafficBakeContract.ExpectedVisualRig(expected) &&
                        item.motionVisualsPath == (item.visualRig == "proxy_wheels"
                            ? dapa.wrapperPath + "/MotionVisuals"
                            : string.Empty) &&
                        (expected.role == "vehicle"
                            ? item.wheelBindingCount >= 4 && item.wheelBindingCount <= 12 &&
                              item.wheelBindingCount % 2 == 0 && item.frontWheelBindingCount >= 2 &&
                              item.frontWheelBindingCount < item.wheelBindingCount &&
                              item.humanoidBoneBindingCount == 0
                            : item.wheelBindingCount == 0 && item.frontWheelBindingCount == 0 &&
                              item.humanoidBoneBindingCount == 13),
                    "Living-traffic receipt body references differ from DAPA provenance: " + expected.sourceGuid);
                Require(IsFinitePositive(item.cruiseSpeed) && IsFinitePositive(item.fleeSpeed) &&
                        IsFinitePositive(item.threatEdgeDistance) && IsFinitePositive(item.threatMemorySeconds) &&
                        IsFinitePositive(item.acceleration) && IsFinitePositive(item.turnDegreesPerSecond) &&
                        IsFinitePositive(item.probeLookahead) && IsFinitePositive(item.expectedMass) &&
                        Mathf.Abs(item.cruiseSpeed - profile.cruiseSpeed) <= PlacementEpsilon &&
                        Mathf.Abs(item.fleeSpeed - profile.fleeSpeed) <= PlacementEpsilon &&
                        Mathf.Abs(item.threatEdgeDistance - profile.threatEdgeDistance) <= PlacementEpsilon &&
                        Mathf.Abs(item.threatMemorySeconds - profile.threatMemorySeconds) <= PlacementEpsilon &&
                        Mathf.Abs(item.acceleration - profile.acceleration) <= PlacementEpsilon &&
                        Mathf.Abs(item.turnDegreesPerSecond - profile.turnDegreesPerSecond) <= PlacementEpsilon &&
                        Mathf.Abs(item.probeLookahead - profile.probeLookahead) <= PlacementEpsilon &&
                        item.rewardHalfUnits == profile.rewardHalfUnits &&
                        Mathf.Abs(item.expectedMass - (expected.role == "vehicle" ? 3.5f : 2f)) <=
                        PlacementEpsilon,
                    "Living-traffic receipt contains a non-finite or non-frozen profile: " + expected.sourceGuid);
            }

            report.livingTrafficReceiptSha256 = LivingTrafficBakeContract.Sha256Asset(
                LivingTrafficBakeContract.ReceiptPath);
            report.livingTrafficReceiptIntegritySha256 = receipt.integritySha256;
            report.livingTrafficAllowlistSha256 = receipt.allowlistSha256;
            report.livingTrafficRosterExtensionSha256 = receipt.rosterExtensionSha256;
            report.livingTrafficBoundDapaReceiptSha256 = receipt.dapaReceiptSha256;
            report.livingTrafficReceiptIntegrityRecomputed = true;
        }

        private static void ValidateAssetDatabaseInventory(
            DownloadedAssetsProductionArenaBaker.ProductionReceipt receipt,
            ValidationReport report)
        {
            var expectedPaths = receipt.placements.Select(item => item.sourcePath).ToHashSet(StringComparer.Ordinal);
            var actualPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var package in Packages)
            {
                Require(AssetDatabase.IsValidFolder(package.sourceRoot),
                    "Vendor source root is missing: " + package.sourceRoot);
                var paths = AssetDatabase.FindAssets("t:Prefab", new[] { package.sourceRoot })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                Require(paths.Length == package.prefabCount,
                    $"{package.id} contains {paths.Length} direct prefabs, expected {package.prefabCount}.");
                foreach (var path in paths) Require(actualPaths.Add(path), "Duplicate vendor prefab path: " + path);
            }
            Require(actualPaths.SetEquals(expectedPaths),
                "AssetDatabase direct-prefab inventory differs from the frozen 421-row receipt.");
            foreach (var placement in receipt.placements)
                Require(AssetDatabase.AssetPathToGUID(placement.sourcePath) == placement.sourceGuid,
                    "Source GUID/path drift: " + placement.sourcePath);
            report.assetDatabasePrefabCount = actualPaths.Count;
            report.assetDatabaseGuidCount = actualPaths.Select(AssetDatabase.AssetPathToGUID)
                .Distinct(StringComparer.Ordinal).Count();
            Require(report.assetDatabaseGuidCount == 421, "Vendor direct prefab GUIDs are not globally unique.");
        }

        private static void ValidateSavedScene(
            DownloadedAssetsProductionArenaBaker.ProductionReceipt receipt,
            LivingTrafficBakeContract.LivingTrafficReceipt livingTrafficReceipt,
            ValidationReport report)
        {
            var sceneDiskPath = AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ScenePath);
            Require(File.Exists(sceneDiskPath),
                "Saved production scene is missing.");
            var sceneShaBefore = Sha256(sceneDiskPath);
            var scene = EditorSceneManager.OpenScene(DownloadedAssetsProductionArenaBaker.ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Saved production scene did not open.");
            Require(!scene.isDirty, "Production scene is dirty immediately after opening.");
            var allTransforms = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            var allObjects = allTransforms.Select(item => item.gameObject).ToArray();
            var missingScriptObjectCount = allObjects.Count(item =>
                GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item) > 0);
            Require(missingScriptObjectCount == 0,
                $"Production scene contains {missingScriptObjectCount} objects with missing scripts.");

            var outerAprons = allTransforms.Where(item =>
                item.name == DownloadedAssetsProductionArenaBaker.VisualOuterApronName).ToArray();
            Require(outerAprons.Length == 1,
                $"Saved scene must contain one {DownloadedAssetsProductionArenaBaker.VisualOuterApronName}.");
            var outerApron = outerAprons[0];
            var outerApronRenderer = outerApron.GetComponent<Renderer>();
            Require(outerApronRenderer != null && outerApron.GetComponent<Collider>() == null &&
                    outerApronRenderer.sharedMaterial != null &&
                    AssetDatabase.GetAssetPath(outerApronRenderer.sharedMaterial) ==
                    DownloadedAssetsProductionArenaBaker.VisualOuterApronMaterialPath &&
                    Mathf.Abs(outerApron.localScale.x -
                              DownloadedAssetsProductionArenaBaker.VisualOuterApronLocalScale) <= PlacementEpsilon &&
                    Mathf.Abs(outerApron.localScale.z -
                              DownloadedAssetsProductionArenaBaker.VisualOuterApronLocalScale) <= PlacementEpsilon,
                "Visual-only coastal apron no longer provides the intended non-playable perimeter framing.");
            report.visualOuterApronDiameterMetres =
                DownloadedAssetsProductionArenaBaker.VisualOuterApronDiameterMetres;

            var bindings = allObjects.Select(item => item.GetComponent<ArenaSceneBindings>())
                .Where(item => item != null).Single();
            Require(bindings.session != null, "Production session binding is missing.");
            var generatedRoots = scene.GetRootGameObjects()
                .Where(root => root.name == DownloadedAssetsProductionArenaBaker.GeneratedRootName).ToArray();
            Require(generatedRoots.Length == 1, "Production scene must contain one imported-assets root.");
            var generatedRoot = generatedRoots[0];
            var expectedRootChildren = Packages.Select(item => item.id).Append("RouteReceipts")
                .OrderBy(item => item, StringComparer.Ordinal).ToArray();
            var actualRootChildren = Enumerable.Range(0, generatedRoot.transform.childCount)
                .Select(index => generatedRoot.transform.GetChild(index).name)
                .OrderBy(item => item, StringComparer.Ordinal).ToArray();
            Require(actualRootChildren.SequenceEqual(expectedRootChildren, StringComparer.Ordinal),
                "Imported root does not contain the exact five package roots plus RouteReceipts.");

            var markers = generatedRoot.GetComponentsInChildren<DownloadedAssetPlacementMarker>(true)
                .OrderBy(item => item.Ordinal).ToArray();
            Require(markers.Length == DownloadedAssetsProductionArenaBaker.ImportedBodyCount,
                $"Saved production scene contains {markers.Length} imported markers, expected 421.");
            var allSceneBodies = allObjects.Select(item => item.GetComponent<RuntimeCollectibleBody>())
                .Where(item => item != null).ToArray();
            Require(allSceneBodies.Length == DownloadedAssetsProductionArenaBaker.ProductionBodyCount,
                $"Saved scene has {allSceneBodies.Length} runtime bodies, expected 479.");
            Require(allSceneBodies.Distinct().Count() == allSceneBodies.Length &&
                    allSceneBodies.Select(item => item.StableInstanceId).Distinct(StringComparer.Ordinal).Count() ==
                    allSceneBodies.Length,
                "Saved production body identities are not one-to-one.");
            var importedBodySet = markers.Select(item => item.GetComponent<RuntimeCollectibleBody>())
                .ToHashSet();
            Require(importedBodySet.Count == 421 && importedBodySet.All(item => item != null),
                "Every imported marker must own one runtime body.");
            Require(allSceneBodies.Count(item => !importedBodySet.Contains(item)) == 58 &&
                    allSceneBodies.Where(item => !importedBodySet.Contains(item))
                        .All(item => !item.transform.IsChildOf(generatedRoot.transform)),
                "The original 58 bodies were not preserved outside the imported root.");

            Require(bindings.collectibleBodies != null && bindings.collectibleBodies.Count == 479 &&
                    bindings.collectibleBodies.All(item => item != null) &&
                    bindings.collectibleBodies.Distinct().Count() == 479,
                "ArenaSceneBindings production body list is malformed.");
            var bindingSet = bindings.collectibleBodies.ToHashSet();
            Require(bindingSet.SetEquals(allSceneBodies),
                "ArenaSceneBindings does not reference the exact 479 saved bodies.");
            var sessionBodies = ReadObjectReferenceList<RuntimeCollectibleBody>(bindings.session, "collectibleBodies");
            Require(sessionBodies.Count == 479 && sessionBodies.SequenceEqual(bindings.collectibleBodies),
                "Session and bindings body lists are not the same saved 479 instances in the same order.");
            ValidateLivingTrafficScene(allObjects, generatedRoot, markers, allSceneBodies, bindings.session,
                livingTrafficReceipt, report);

            var expectedByOrdinal = receipt.placements.ToDictionary(item => item.ordinal);
            var usedDefinitions = new HashSet<CollectibleDefinitionAsset>();
            var placementFacts = new List<PlacementFact>(421);
            var importedGeometry = new List<ImportedGeometry>(421);
            var adapterPaths = new HashSet<string>(StringComparer.Ordinal);
            var adapterSourceKeys = new HashSet<string>(StringComparer.Ordinal);
            var skydenAdapterKeys = new HashSet<string>(StringComparer.Ordinal);
            var palmovAdapterKeys = new HashSet<string>(StringComparer.Ordinal);
            var cityAdapterKeys = new HashSet<string>(StringComparer.Ordinal);
            var sourcePaths = new HashSet<string>(StringComparer.Ordinal);
            var sourceGuids = new HashSet<string>(StringComparer.Ordinal);
            var rendererCount = 0;
            var materialSlotCount = 0;
            var adaptedSlotCount = 0;
            var sourceUrpSlotCount = 0;
            var startCaptureTargetCount = 0;
            var maximumRelaxation = 0f;
            var liftedThinItemCount = 0;
            var knownZFightRowsVerified = 0;

            Physics.SyncTransforms();
            foreach (var marker in markers)
            {
                Require(expectedByOrdinal.TryGetValue(marker.Ordinal, out var expected),
                    "Marker ordinal is outside the production receipt: " + marker.Ordinal);
                var wrapper = marker.gameObject;
                Require(wrapper.activeInHierarchy && marker.enabled, "Imported wrapper is not active: " + wrapper.name);
                Require(sourcePaths.Add(marker.SourceAssetPath) && sourceGuids.Add(marker.SourceGuid),
                    "Duplicate imported source path or GUID: " + marker.SourceAssetPath);
                Require(marker.PackageId == expected.packageId && marker.SourceGuid == expected.sourceGuid &&
                        marker.SourceAssetPath == expected.sourcePath && marker.RouteMicroScene == expected.routeMicroScene &&
                        marker.ArtZone == expected.artZone && marker.PlacementRole == expected.placementRole &&
                        marker.SemanticCluster == expected.semanticCluster &&
                        marker.CompositionLayer == expected.compositionLayer,
                    "Marker provenance/route fields differ from production receipt: " + marker.SourceAssetPath);
                Require(marker.SourcePrefab != null && AssetDatabase.GetAssetPath(marker.SourcePrefab) == marker.SourceAssetPath &&
                        AssetDatabase.AssetPathToGUID(marker.SourceAssetPath) == marker.SourceGuid,
                    "Marker prefab/GUID/path identity is invalid: " + marker.SourceAssetPath);
                var visualPivot = wrapper.transform.Find("VisualPivot");
                Require(visualPivot != null && visualPivot.parent == wrapper.transform,
                    "Wrapper must contain one direct VisualPivot: " + wrapper.name);
                var isProxyVehicle = LivingTrafficBakeContract.TryGetBySourceGuid(
                                         marker.SourceGuid, out var livingRosterEntry, out _) &&
                                     LivingTrafficBakeContract.ExpectedVisualRig(livingRosterEntry) ==
                                     "proxy_wheels";
                var motionVisuals = wrapper.transform.Find("MotionVisuals");
                Require(isProxyVehicle
                        ? wrapper.transform.childCount == 2 && motionVisuals != null &&
                          motionVisuals.parent == wrapper.transform
                        : wrapper.transform.childCount == 1 && motionVisuals == null,
                    "Wrapper project-owned visual-child contract drifted: " + wrapper.name);
                var pivot = visualPivot;
                Require(pivot.childCount == 1 && pivot.GetChild(0).name == "SourceVisual",
                    "VisualPivot must contain exactly one direct SourceVisual: " + wrapper.name);
                var sourceInstance = pivot.GetChild(0).gameObject;
                Require(PrefabUtility.GetPrefabInstanceStatus(sourceInstance) == PrefabInstanceStatus.Connected &&
                        PrefabUtility.GetNearestPrefabInstanceRoot(sourceInstance) == sourceInstance &&
                        PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sourceInstance) == marker.SourceAssetPath,
                    "SourceVisual is not a connected direct instance of the exact vendor prefab: " + marker.SourceAssetPath);
                Require(Approximately(sourceInstance.transform.localPosition, Vector3.zero, PlacementEpsilon) &&
                        Quaternion.Angle(sourceInstance.transform.localRotation,
                            Quaternion.Euler(marker.SourceVisualLocalEuler)) <= 0.001f &&
                        Approximately(marker.SourceVisualLocalEuler, expected.sourceVisualLocalEuler,
                            PlacementEpsilon) &&
                        Approximately(sourceInstance.transform.localScale, Vector3.one, PlacementEpsilon),
                    "SourceVisual correction differs from its asset-parity receipt: " + marker.SourceAssetPath);
                Require(Quaternion.Angle(pivot.localRotation, Quaternion.identity) <= 0.001f &&
                        Approximately(pivot.localScale, Vector3.one * marker.UniformScale, PlacementEpsilon),
                    "VisualPivot has a non-normalization rotation/scale: " + marker.SourceAssetPath);
                Require(Mathf.Abs(marker.VisualLift - expected.visualLift) <= PlacementEpsilon &&
                        (Mathf.Abs(marker.VisualLift) <= PlacementEpsilon ||
                         Mathf.Abs(marker.VisualLift - 0.020f) <= PlacementEpsilon),
                    "VisualPivot lift differs from the correction asset plan: " + marker.SourceAssetPath);
                if (marker.VisualLift > PlacementEpsilon) liftedThinItemCount++;
                Require(Approximately(wrapper.transform.localScale, Vector3.one, PlacementEpsilon) &&
                        Vector3.Angle(wrapper.transform.up, Vector3.up) <= 0.001f &&
                        Mathf.Abs(Mathf.DeltaAngle(wrapper.transform.eulerAngles.y, marker.ManifestYaw)) <= 0.001f,
                    "Only authored wrapper yaw is permitted: " + marker.SourceAssetPath);
                Require(Approximately(wrapper.transform.position, marker.ResolvedPosition, PlacementEpsilon) &&
                        Approximately(wrapper.transform.position, expected.resolvedPosition, PlacementEpsilon) &&
                        Mathf.Abs(wrapper.transform.position.y - SupportTopY) <= PlacementEpsilon,
                    "Saved wrapper position differs from its deterministic receipt: " + marker.SourceAssetPath);
                var relaxation = Vector2.Distance(new Vector2(marker.ManifestPosition.x, marker.ManifestPosition.z),
                    new Vector2(wrapper.transform.position.x, wrapper.transform.position.z));
                Require(relaxation <= MaximumRelaxation + PlacementEpsilon,
                    "Local relaxation exceeded the frozen 18 m limit: " + marker.SourceAssetPath);
                maximumRelaxation = Mathf.Max(maximumRelaxation, relaxation);

                ValidateSourceHierarchy(sourceInstance, marker.SourcePrefab, marker.SourceAssetPath);
                var materialStats = ValidateRendererAndMaterialFidelity(sourceInstance, marker.SourcePrefab,
                    adapterPaths, adapterSourceKeys, skydenAdapterKeys, palmovAdapterKeys, cityAdapterKeys);
                rendererCount += materialStats.rendererCount;
                materialSlotCount += materialStats.materialSlotCount;
                adaptedSlotCount += materialStats.adaptedSlotCount;
                sourceUrpSlotCount += materialStats.sourceUrpSlotCount;

                var body = wrapper.GetComponent<RuntimeCollectibleBody>();
                var authoring = wrapper.GetComponent<CollectibleAuthoring>();
                var rigidbody = wrapper.GetComponent<Rigidbody>();
                var rootColliders = wrapper.GetComponents<Collider>();
                Require(body != null && authoring != null && rigidbody != null &&
                        wrapper.GetComponents<RuntimeCollectibleBody>().Length == 1 &&
                        wrapper.GetComponents<CollectibleAuthoring>().Length == 1 &&
                        wrapper.GetComponents<Rigidbody>().Length == 1,
                    "Wrapper root component contract is incomplete: " + wrapper.name);
                Require(wrapper.GetComponentsInChildren<Rigidbody>(true).Length == 1 &&
                        wrapper.GetComponentsInChildren<Rigidbody>(true)[0] == rigidbody,
                    "Wrapper must own exactly one root Rigidbody: " + wrapper.name);
                Require(!rigidbody.isKinematic && rigidbody.useGravity && rigidbody.mass > 0f &&
                        rigidbody.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic,
                    "Wrapper Rigidbody is not the production dynamic-gravity body: " + wrapper.name);
                Require(rootColliders.Length == 1 && rootColliders[0] is BoxCollider,
                    "Wrapper must own exactly one project BoxCollider: " + wrapper.name);
                var box = (BoxCollider)rootColliders[0];
                var all3dColliders = sourceInstance.GetComponentsInChildren<Collider>(true);
                var all2dColliders = sourceInstance.GetComponentsInChildren<Collider2D>(true);
                Require(all3dColliders.All(item => !item.enabled) && all2dColliders.All(item => !item.enabled),
                    "Every vendor collider must be disabled as an instance override: " + marker.SourceAssetPath);
                Require(all3dColliders.All(item => PrefabUtility.GetCorrespondingObjectFromSource(item) != null) &&
                        all2dColliders.All(item => PrefabUtility.GetCorrespondingObjectFromSource(item) != null),
                    "A non-vendor collider was added under SourceVisual: " + marker.SourceAssetPath);
                Require(box.enabled && !box.isTrigger && AssetDatabase.GetAssetPath(box.sharedMaterial) == PhysicsMaterialPath,
                    "Root BoxCollider does not use PB_PHYS_Collectible: " + wrapper.name);
                Require(sourceInstance.GetComponentsInChildren<MonoBehaviour>(true).All(item => item == null),
                    "Unsafe vendor MonoBehaviour exists under SourceVisual: " + marker.SourceAssetPath);
                Require(sourceInstance.GetComponentsInChildren<MeshCollider>(true)
                        .All(item => !item.enabled || item.convex),
                    "Enabled non-convex vendor MeshCollider exists: " + marker.SourceAssetPath);
                ValidateAnimators(sourceInstance, marker.SourceAssetPath);
                body.ValidateOrThrow();
                Require(body.Body == rigidbody && body.Collectible == authoring &&
                        body.StableInstanceId == expected.stableInstanceId &&
                        body.CapturePolicy == CapturePolicy.PhysicalAperture,
                    "RuntimeCollectibleBody binding differs from receipt: " + wrapper.name);

                var definition = authoring.definition;
                Require(definition != null && usedDefinitions.Add(definition),
                    "Each wrapper must own a distinct project definition: " + wrapper.name);
                var definitionPath = AssetDatabase.GetAssetPath(definition);
                Require(definitionPath == expected.definitionPath &&
                        definitionPath.StartsWith(DownloadedAssetsProductionArenaBaker.DefinitionFolder + "/",
                            StringComparison.Ordinal),
                    "Definition provenance differs from receipt: " + wrapper.name);
                ValidateDefinition(definition, rigidbody, box, marker, expected);
                if (definition.tier == 1 &&
                    definition.requiredCaptureDiameter <= GrowthCurve.BaseDiameter * RuntimeCollectibleBody.CaptureFitClearanceRatio)
                    startCaptureTargetCount++;

                var bounds = RendererBoundsAtNeutralWrapperYaw(wrapper.transform, sourceInstance.transform);
                var motionRig = wrapper.GetComponent<LivingTrafficMotionRig>();
                var isGroundedHuman = motionRig != null && motionRig.Kind == LivingTrafficMotionRigKind.PersonHumanoid;
                var soleCorrection = isGroundedHuman ? motionRig.GroundSupportCorrectionMetres : 0f;
                if (isGroundedHuman)
                    Require(Mathf.Abs(LivingTrafficMotionRigBaker.MeasureHumanoidSoleWorldY(sourceInstance.transform) -
                                      box.bounds.min.y) <= 0.001f,
                        "Human rendered sole must meet its physical support: " + marker.SourceAssetPath);
                Require(Mathf.Abs(bounds.center.x) <= GeometryEpsilon &&
                        Mathf.Abs(bounds.center.z) <= GeometryEpsilon &&
                        Mathf.Abs(bounds.min.y - (marker.VisualLift - soleCorrection)) <= GeometryEpsilon,
                    $"Live renderer geometry is not centered/grounded/lifted from support top " +
                    $"(center={bounds.center:R}, minY={bounds.min.y:R}): " + marker.SourceAssetPath);
                if (KnownZFightOrdinals.Contains(marker.Ordinal))
                {
                    Require(Mathf.Abs(marker.VisualLift - 0.020f) <= PlacementEpsilon &&
                            bounds.min.y >= 0.020f - GeometryEpsilon,
                        "Known z-fight row lacks its exact visual-only clearance: " + marker.SourceAssetPath);
                    knownZFightRowsVerified++;
                }
                Require(Approximately(bounds.size, marker.NormalizedRendererDimensions, GeometryEpsilon) &&
                        Approximately(bounds.size, expected.rendererDimensions, GeometryEpsilon),
                    "Live renderer bounds differ from marker/receipt: " + marker.SourceAssetPath);
                var expectedColliderSize = new Vector3(Mathf.Max(bounds.size.x, 0.02f),
                    Mathf.Max(bounds.size.y, 0.08f), Mathf.Max(bounds.size.z, 0.02f));
                Require(Approximately(box.size, expectedColliderSize, GeometryEpsilon) &&
                        Approximately(box.center, new Vector3(0f, box.size.y * 0.5f, 0f), GeometryEpsilon) &&
                        Mathf.Abs(box.bounds.min.y - SupportTopY) <= GeometryEpsilon,
                    "Project BoxCollider is not bounds-accurate and grounded: " + marker.SourceAssetPath);
                Require(HorizontalDiagonal(expectedColliderSize) > 0f && IsFinite(expectedColliderSize),
                    "Collider dimensions are not finite: " + marker.SourceAssetPath);

                ValidateSpawnAndBoundary(box, marker.SourceAssetPath);
                importedGeometry.Add(new ImportedGeometry(body, box, marker));
                placementFacts.Add(new PlacementFact
                {
                    ordinal = marker.Ordinal,
                    packageId = marker.PackageId,
                    sourceGuid = marker.SourceGuid,
                    sourcePath = marker.SourceAssetPath,
                    connectedInstancePath = HierarchyPath(sourceInstance.transform),
                    wrapperPath = HierarchyPath(wrapper.transform),
                    routeMicroScene = marker.RouteMicroScene,
                    artZone = marker.ArtZone,
                    placementRole = marker.PlacementRole,
                    semanticCluster = marker.SemanticCluster,
                    compositionLayer = marker.CompositionLayer,
                    manifestPosition = marker.ManifestPosition,
                    resolvedPosition = wrapper.transform.position,
                    sourceVisualLocalEuler = marker.SourceVisualLocalEuler,
                    visualLift = marker.VisualLift,
                    localRelaxationMetres = relaxation,
                    rendererBounds = bounds.size,
                    colliderBounds = box.size,
                    tier = definition.tier,
                    definitionPath = definitionPath,
                    rendererCount = materialStats.rendererCount,
                    materialSlotCount = materialStats.materialSlotCount,
                    connected = true,
                    grounded = true,
                    insideBoundary = true,
                    spawnClearancePassed = true
                });
            }

            Require(rendererCount == ExpectedRendererCount,
                $"Imported renderer count {rendererCount} != {ExpectedRendererCount}.");
            Require(materialSlotCount == ExpectedMaterialSlotCount &&
                    adaptedSlotCount == ExpectedAdaptedSlotCount &&
                    sourceUrpSlotCount == ExpectedSourceUrpSlotCount,
                $"Material slot split {adaptedSlotCount}+{sourceUrpSlotCount}={materialSlotCount} differs from 1177+169=1346.");
            Require(adapterPaths.Count == 72 && adapterSourceKeys.Count == 72 &&
                    skydenAdapterKeys.Count == 2 && palmovAdapterKeys.Count == 1 && cityAdapterKeys.Count == 69,
                "Adapter cardinality/provenance differs from 2 Skyden + 1 Palmov + 69 City.");
            var adapterAssets = AssetDatabase.FindAssets("t:Material", new[] {
                    DownloadedAssetsProductionArenaBaker.AdapterFolder })
                .Select(AssetDatabase.GUIDToAssetPath).Where(path => path.EndsWith(".mat", StringComparison.Ordinal))
                .ToHashSet(StringComparer.Ordinal);
            Require(adapterAssets.Count == 72 && adapterAssets.SetEquals(adapterPaths),
                "Project material adapter folder is not the exact used 72-asset set.");
            Require(startCaptureTargetCount > 0,
                "Imported definitions provide no new L1 target capturable at the starting diameter.");
            Require(sourcePaths.Count == 421 && sourceGuids.Count == 421 && usedDefinitions.Count == 421,
                "Saved scene direct prefab/definition one-to-one count drifted.");
            Require(liftedThinItemCount == 41 && knownZFightRowsVerified == KnownZFightOrdinals.Count,
                "Thin-item or known z-fight correction coverage drifted.");
            Require(markers.Select(item => item.SemanticCluster).Distinct(StringComparer.Ordinal).Count() == 34,
                "Saved scene does not contain the exact 34 semantic correction clusters.");
            ValidateLaunchSourceParity(markers);
            ValidateStarterRoute(markers);

            var maximumAuthoredPenetration = ValidateOverlaps(importedGeometry, allSceneBodies, out var pairChecks);
            ValidateMembership(bindings, allSceneBodies, importedGeometry, receipt, report);
            bindings.ValidateOrThrow();
            Require(!scene.isDirty && Sha256(sceneDiskPath) == sceneShaBefore,
                "Read-only DAPA validation changed the saved production scene.");

            report.sceneSha256 = Sha256(AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ScenePath));
            report.sceneObjectCount = allObjects.Length;
            report.missingScriptObjectCount = missingScriptObjectCount;
            report.existingBodyCount = 58;
            report.importedBodyCount = importedGeometry.Count;
            report.productionBodyCount = allSceneBodies.Length;
            report.rendererCount = rendererCount;
            report.materialSlotCount = materialSlotCount;
            report.adaptedMaterialSlotCount = adaptedSlotCount;
            report.sourceUrpMaterialSlotCount = sourceUrpSlotCount;
            report.materialAdapterCount = adapterPaths.Count;
            report.skydenAdapterCount = skydenAdapterKeys.Count;
            report.palmovAdapterCount = palmovAdapterKeys.Count;
            report.cityAdapterCount = cityAdapterKeys.Count;
            report.definitionCount = usedDefinitions.Count;
            report.startCaptureTargetCount = startCaptureTargetCount;
            report.maximumLocalRelaxationMetres = maximumRelaxation;
            report.maximumAuthoredPenetrationMetres = maximumAuthoredPenetration;
            report.liftedThinItemCount = liftedThinItemCount;
            report.knownZFightRowsVerified = knownZFightRowsVerified;
            report.semanticClusterCount = 34;
            report.imp01FreshSessionEligibleBodyCount = 22;
            report.imp01PlayableCyclePolicy = receipt.imp01PlayableCyclePolicy;
            report.overlapPairChecks = pairChecks;
            report.placements = placementFacts.OrderBy(item => item.ordinal).ToArray();
            report.connectedPrefabCount = 421;
            report.excludedPrefabCount = 0;
            report.sceneRemainedClean = true;
        }

        private static void ValidateLivingTrafficScene(
            IReadOnlyList<GameObject> allObjects,
            GameObject generatedRoot,
            IReadOnlyList<DownloadedAssetPlacementMarker> markers,
            IReadOnlyList<RuntimeCollectibleBody> allSceneBodies,
            PolarityArenaSession session,
            LivingTrafficBakeContract.LivingTrafficReceipt receipt,
            ValidationReport report)
        {
            Require(session != null &&
                    Mathf.Abs(session.BaseSpeedMetresPerSecond - LivingTrafficBakeContract.PlayerBaseSpeed) <=
                    PlacementEpsilon,
                "Saved player base speed differs from the frozen living-traffic chase profile.");
            var allCoordinators = allObjects.SelectMany(item => item.GetComponents<LivingTrafficCoordinator>())
                .ToArray();
            Require(allCoordinators.Length == 1 && allCoordinators[0].gameObject == generatedRoot,
                "Saved scene must contain one living-traffic coordinator on the imported root.");
            var coordinator = allCoordinators[0];
            coordinator.ValidateOrThrow();
            Require(coordinator.AgentCount == LivingTrafficBakeContract.AgentCount &&
                    LivingTrafficCoordinator.DecisionRateHz == LivingTrafficBakeContract.DecisionFrequencyHz &&
                    coordinator.ObstacleMask.value == Physics.DefaultRaycastLayers,
                "Living-traffic coordinator count or decision rate differs from the frozen profile.");

            var allAgents = allObjects.SelectMany(item => item.GetComponents<LivingTrafficAgent>()).ToArray();
            Require(allAgents.Length == LivingTrafficBakeContract.AgentCount &&
                    allAgents.All(item => item.transform.IsChildOf(generatedRoot.transform)),
                "Saved scene does not contain exactly 66 living agents under the imported root.");
            var allMotionRigs = allObjects.SelectMany(item => item.GetComponents<LivingTrafficMotionRig>()).ToArray();
            Require(allMotionRigs.Length == LivingTrafficBakeContract.AgentCount &&
                    allMotionRigs.All(item => item.transform.IsChildOf(generatedRoot.transform)),
                "Saved scene does not contain exactly 66 living motion rigs under the imported root.");
            var orderedAgents = allAgents.OrderBy(item => item.CoordinatorOrder).ToArray();
            Require(orderedAgents.Select(item => item.CoordinatorOrder)
                        .SequenceEqual(Enumerable.Range(0, LivingTrafficBakeContract.AgentCount)) &&
                    coordinator.Agents.SequenceEqual(orderedAgents),
                "Living-traffic coordinator references are not the exact ascending allowlist order.");

            var vehicleCount = 0;
            var personCount = 0;
            var nativeWheelRigCount = 0;
            var proxyWheelRigCount = 0;
            var humanoidRigCount = 0;
            var nonRosterWrapperCount = 0;
            var nonRosterComponentCount = 0;
            var markerByGuid = markers.ToDictionary(item => item.SourceGuid, StringComparer.Ordinal);
            foreach (var marker in markers)
            {
                var components = marker.GetComponents<LivingTrafficAgent>();
                var rigComponents = marker.GetComponents<LivingTrafficMotionRig>();
                if (!LivingTrafficBakeContract.TryGetBySourceGuid(
                        marker.SourceGuid, out var rosterEntry, out var coordinatorOrder))
                {
                    nonRosterWrapperCount++;
                    nonRosterComponentCount += components.Length + rigComponents.Length;
                    Require(components.Length == 0 && rigComponents.Length == 0,
                        "A non-roster imported wrapper has a living-traffic component or rig: " +
                        marker.SourceAssetPath);
                    continue;
                }

                Require(components.Length == 1,
                    "An allowlisted wrapper does not have exactly one living-traffic component: " +
                    marker.SourceAssetPath);
                var agent = components[0];
                var body = marker.GetComponent<RuntimeCollectibleBody>();
                var rigidbody = marker.GetComponent<Rigidbody>();
                var visualPivot = marker.transform.Find("VisualPivot");
                var motionRig = marker.GetComponent<LivingTrafficMotionRig>();
                var expectedRole = rosterEntry.role == "vehicle"
                    ? LivingTrafficRole.Vehicle
                    : LivingTrafficRole.Person;
                var expectedVisualRig = LivingTrafficBakeContract.ExpectedVisualRig(rosterEntry);
                var expectedRigKind = expectedVisualRig == "native_wheels"
                    ? LivingTrafficMotionRigKind.VehicleNativeWheels
                    : expectedVisualRig == "proxy_wheels"
                        ? LivingTrafficMotionRigKind.VehicleProxyWheels
                        : LivingTrafficMotionRigKind.PersonHumanoid;
                agent.ValidateOrThrow();
                Require(agent.enabled && agent.CoordinatorOrder == coordinatorOrder &&
                        agent.Role == expectedRole && agent.CollectibleBody == body &&
                        agent.Body == rigidbody && agent.VisualPivot == visualPivot &&
                        motionRig != null && marker.GetComponents<LivingTrafficMotionRig>().Length == 1 &&
                        agent.MotionRig == motionRig && motionRig.Kind == expectedRigKind &&
                        motionRig.VisualsRoot == visualPivot &&
                        agent.StableInstanceId == rosterEntry.stableInstanceId &&
                        agent.Profile.Equals(LivingTrafficProfile.ForRole(expectedRole)) &&
                        agent.RewardOverrideHalfUnits ==
                        LivingTrafficProfile.ForRole(expectedRole).RewardOverrideHalfUnits &&
                        agent.ResolveCaptureValueHalfUnits(body.Collectible.definition.value) ==
                        LivingTrafficProfile.ForRole(expectedRole).RewardOverrideHalfUnits &&
                        agent.CanBeginCapture(false) && agent.CanBeginCapture(true),
                    "Living-traffic component binding, profile, reward, or capture gate drifted: " +
                    marker.SourceAssetPath);
                motionRig.ValidateOrThrow(expectedRole);
                Require(expectedRole == LivingTrafficRole.Vehicle
                        ? motionRig.WheelBindingCount >= 4 && motionRig.WheelBindingCount <= 12 &&
                          motionRig.WheelBindingCount % 2 == 0 && motionRig.FrontWheelBindingCount >= 2 &&
                          motionRig.FrontWheelBindingCount < motionRig.WheelBindingCount &&
                          motionRig.HumanoidBoneBindingCount == 0
                        : motionRig.WheelBindingCount == 0 && motionRig.FrontWheelBindingCount == 0 &&
                          motionRig.HumanoidBoneBindingCount == 13,
                    "Living-traffic serialized motion binding counts drifted: " + marker.SourceAssetPath);
                var proxyVisuals = marker.transform.Find("MotionVisuals");
                if (expectedRigKind == LivingTrafficMotionRigKind.VehicleProxyWheels)
                {
                    Require(proxyVisuals != null && proxyVisuals.parent == marker.transform &&
                            proxyVisuals.GetComponentsInChildren<Collider>(true).Length == 0 &&
                            proxyVisuals.GetComponentsInChildren<MonoBehaviour>(true).Length == 0,
                        "Proxy-wheel visuals must be direct, renderer-only project geometry: " +
                        marker.SourceAssetPath);
                    var proxyFilters = proxyVisuals.GetComponentsInChildren<MeshFilter>(true);
                    var proxyRenderers = proxyVisuals.GetComponentsInChildren<MeshRenderer>(true);
                    var expectedWheelCount = motionRig.WheelBindingCount;
                    Require(proxyFilters.Length == expectedWheelCount * 2 &&
                            proxyRenderers.Length == expectedWheelCount * 2 &&
                            proxyFilters.Count(item =>
                                AssetDatabase.GetAssetPath(item.sharedMesh) ==
                                LivingTrafficMotionRigBaker.ProxyTireMeshPath) == expectedWheelCount &&
                            proxyFilters.Count(item =>
                                AssetDatabase.GetAssetPath(item.sharedMesh) ==
                                LivingTrafficMotionRigBaker.ProxySpokeMeshPath) == expectedWheelCount &&
                            proxyRenderers.Count(item =>
                                AssetDatabase.GetAssetPath(item.sharedMaterial) ==
                                LivingTrafficMotionRigBaker.ProxyTireMaterialPath) == expectedWheelCount &&
                            proxyRenderers.Count(item =>
                                AssetDatabase.GetAssetPath(item.sharedMaterial) ==
                                LivingTrafficMotionRigBaker.ProxySpokeMaterialPath) == expectedWheelCount,
                        "Proxy-wheel mesh/material coverage differs from its bound wheels: " +
                        marker.SourceAssetPath);
                }
                else
                {
                    Require(proxyVisuals == null,
                        "Native/humanoid rig unexpectedly owns proxy visuals: " + marker.SourceAssetPath);
                }
                var profile = agent.Profile;
                Require(IsFinitePositive(profile.CruiseSpeed) && IsFinitePositive(profile.FleeSpeed) &&
                        IsFinitePositive(profile.ThreatEdgeDistance) && IsFinite(profile.ThreatMemorySeconds) &&
                        profile.ThreatMemorySeconds >= 0f && IsFinitePositive(profile.ObstacleLookahead) &&
                        IsFinitePositive(profile.MaximumAcceleration) &&
                        IsFinitePositive(profile.MaximumHeadingTurnDegreesPerSecond) &&
                        IsFinitePositive(profile.ExpectedMass) &&
                        Mathf.Abs(rigidbody.mass - profile.ExpectedMass) <= PlacementEpsilon,
                    "Living-traffic runtime profile is non-finite or disagrees with body mass: " +
                    marker.SourceAssetPath);

                var receiptRow = receipt.agents[coordinatorOrder];
                Require(receiptRow.sourceGuid == marker.SourceGuid &&
                        receiptRow.wrapperPath == HierarchyPath(marker.transform) &&
                        receiptRow.runtimeBodyPath == HierarchyPath(body.transform) &&
                        receiptRow.rigidbodyPath == HierarchyPath(rigidbody.transform) &&
                        receiptRow.visualPivotPath == HierarchyPath(visualPivot) &&
                        receiptRow.motionRigPath == HierarchyPath(motionRig.transform) &&
                        receiptRow.visualRig == expectedVisualRig &&
                        receiptRow.wheelBindingCount == motionRig.WheelBindingCount &&
                        receiptRow.frontWheelBindingCount == motionRig.FrontWheelBindingCount &&
                        receiptRow.humanoidBoneBindingCount == motionRig.HumanoidBoneBindingCount,
                    "Living-traffic receipt does not reference the saved component/body hierarchy: " +
                    marker.SourceAssetPath);
                if (expectedRole == LivingTrafficRole.Vehicle)
                {
                    vehicleCount++;
                    if (motionRig.Kind == LivingTrafficMotionRigKind.VehicleNativeWheels) nativeWheelRigCount++;
                    else proxyWheelRigCount++;
                }
                else
                {
                    personCount++;
                    humanoidRigCount++;
                }
            }

            Require(vehicleCount == LivingTrafficBakeContract.VehicleCount &&
                    personCount == LivingTrafficBakeContract.PersonCount &&
                    nativeWheelRigCount == LivingTrafficBakeContract.NativeWheelRigCount &&
                    proxyWheelRigCount == LivingTrafficBakeContract.ProxyWheelRigCount &&
                    humanoidRigCount == LivingTrafficBakeContract.HumanoidRigCount &&
                    nonRosterWrapperCount == LivingTrafficBakeContract.NonRosterImportedWrapperCount &&
                    nonRosterComponentCount == 0 &&
                    markerByGuid.Count == DownloadedAssetsProductionArenaBaker.ImportedBodyCount,
                "Saved living-traffic role split or non-roster component count drifted.");
            for (var index = 0; index < LivingTrafficBakeContract.Roster.Length; index++)
            {
                var rosterEntry = LivingTrafficBakeContract.Roster[index];
                Require(markerByGuid.TryGetValue(rosterEntry.sourceGuid, out var marker) &&
                        marker.Ordinal == rosterEntry.ordinal && marker.PackageId == rosterEntry.packageId &&
                        marker.SourceAssetPath == rosterEntry.sourcePath &&
                        marker.GetComponent<RuntimeCollectibleBody>().StableInstanceId ==
                        rosterEntry.stableInstanceId,
                    "Compiled living-traffic identity is absent from the saved scene: " + rosterEntry.sourceGuid);
            }

            var ferris = allSceneBodies.Single(item => item.StableInstanceId == "hub-ferris-wheel-centre");
            Require(ferris.IsAnchoredWhileGrounded && ferris.Mobility == GroundedMobility.AnchoredWhileGrounded,
                "Ferris wheel is not explicitly anchored while Grounded.");
            Require(ValidateLivingTrafficMotorStateGate(),
                "Living-traffic motor-force state gate does not reject every ineligible lifecycle state.");
            Require(session.ValidateLivingTrafficSpatialIndexContract(),
                "Living-traffic per-tick spatial-index freshness contract failed.");

            report.livingTrafficAgentCount = allAgents.Length;
            report.livingTrafficVehicleCount = vehicleCount;
            report.livingTrafficPersonCount = personCount;
            report.livingTrafficNativeWheelRigCount = nativeWheelRigCount;
            report.livingTrafficProxyWheelRigCount = proxyWheelRigCount;
            report.livingTrafficHumanoidRigCount = humanoidRigCount;
            report.livingTrafficNonRosterWrapperCount = nonRosterWrapperCount;
            report.livingTrafficNonRosterComponentCount = nonRosterComponentCount;
            report.livingTrafficCoordinatorOrderPassed = true;
            report.livingTrafficComponentBindingsPassed = true;
            report.livingTrafficProfilesPassed = true;
            report.livingTrafficTurboCapturePolarityPassed = true;
            report.livingTrafficMotorStateGatePassed = true;
            report.livingTrafficSpatialIndexFreshnessPassed = true;
            report.ferrisWheelGroundedAnchorPassed = true;
            report.livingTrafficPlayerBaseSpeed = session.BaseSpeedMetresPerSecond;
            report.livingTrafficPlayerTurboMultiplier = TurboReserve.SpeedMultiplier;
            report.livingTrafficPlayerTurboSpeed =
                session.BaseSpeedMetresPerSecond * TurboReserve.SpeedMultiplier;
        }

        private static bool ValidateLivingTrafficMotorStateGate()
        {
            if (!LivingTrafficAgent.CanIssueMotorForce(
                    true, true, true, CaptureLifecycleState.Grounded, false, false)) return false;
            if (LivingTrafficAgent.CanIssueMotorForce(
                    false, true, true, CaptureLifecycleState.Grounded, false, false)) return false;
            if (LivingTrafficAgent.CanIssueMotorForce(
                    true, false, true, CaptureLifecycleState.Grounded, false, false)) return false;
            if (LivingTrafficAgent.CanIssueMotorForce(
                    true, true, false, CaptureLifecycleState.Grounded, false, false)) return false;
            if (LivingTrafficAgent.CanIssueMotorForce(
                    true, true, true, CaptureLifecycleState.Grounded, true, false)) return false;
            if (LivingTrafficAgent.CanIssueMotorForce(
                    true, true, true, CaptureLifecycleState.Grounded, false, true)) return false;

            foreach (CaptureLifecycleState state in Enum.GetValues(typeof(CaptureLifecycleState)))
            {
                if (state == CaptureLifecycleState.Grounded) continue;
                if (LivingTrafficAgent.CanIssueMotorForce(true, true, true, state, false, false)) return false;
            }
            return true;
        }

        private static void ValidateSourceHierarchy(GameObject instance, GameObject source, string sourcePath)
        {
            var sourceTransforms = source.GetComponentsInChildren<Transform>(true);
            var instanceTransforms = instance.GetComponentsInChildren<Transform>(true);
            Require(instanceTransforms.Length == sourceTransforms.Length,
                "Connected source hierarchy cardinality drifted: " + sourcePath);
            foreach (var transform in instanceTransforms)
            {
                Require(PrefabUtility.GetCorrespondingObjectFromSource(transform) != null,
                    "SourceVisual contains an added/unpacked transform: " + sourcePath);
                Require(GameObjectUtility.GetStaticEditorFlags(transform.gameObject) == 0,
                    "Moving vendor visual is marked Static: " + sourcePath);
            }
            foreach (var filter in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                var sourceFilter = PrefabUtility.GetCorrespondingObjectFromSource(filter) as MeshFilter;
                Require(sourceFilter != null && filter.sharedMesh != null && filter.sharedMesh == sourceFilter.sharedMesh,
                    "MeshFilter source mesh assignment drifted: " + sourcePath);
            }
            foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var sourceRenderer = PrefabUtility.GetCorrespondingObjectFromSource(renderer) as SkinnedMeshRenderer;
                Require(sourceRenderer != null && renderer.sharedMesh != null &&
                        renderer.sharedMesh == sourceRenderer.sharedMesh,
                    "Skinned source mesh assignment drifted: " + sourcePath);
            }
        }

        private static void ValidateLaunchSourceParity(
            IReadOnlyList<DownloadedAssetPlacementMarker> markers)
        {
            var byOrdinal = markers.ToDictionary(item => item.Ordinal);
            var booster = byOrdinal[317];
            var pad = byOrdinal[318];
            var shuttle = byOrdinal[319];
            var tank = byOrdinal[320];
            var composite = byOrdinal[193];
            Require(ApproximatelyEuler(booster.SourceVisualLocalEuler, new Vector3(-90f, 0f, 0f)) &&
                    ApproximatelyEuler(pad.SourceVisualLocalEuler, Vector3.zero) &&
                    ApproximatelyEuler(shuttle.SourceVisualLocalEuler, new Vector3(-90f, 180f, 0f)) &&
                    ApproximatelyEuler(tank.SourceVisualLocalEuler, new Vector3(-90f, 180f, 0f)),
                "Saved launch source-orientation parity drifted for DAPA-317..320.");
            Require(Mathf.Abs(pad.VisualLift - 0.020f) <= PlacementEpsilon,
                "DAPA-318 launch pad must retain the exact 0.020 m visual lift.");
            foreach (var upright in new[] { booster, shuttle, tank })
            {
                var dimensions = upright.NormalizedRendererDimensions;
                Require(dimensions.y > Mathf.Max(dimensions.x, dimensions.z),
                    $"DAPA-{upright.Ordinal:000} launch asset is not upright after normalization.");
            }
            var compositeDistance = Vector2.Distance(
                new Vector2(composite.transform.position.x, composite.transform.position.z),
                new Vector2(pad.transform.position.x, pad.transform.position.z));
            Require(compositeDistance >= 4f - GeometryEpsilon && compositeDistance <= 6f + GeometryEpsilon,
                $"DAPA-193 intact launch composite is {compositeDistance:F3} m from DAPA-318, expected 4-6 m.");
        }

        private static void ValidateStarterRoute(IReadOnlyList<DownloadedAssetPlacementMarker> markers)
        {
            var byOrdinal = markers.ToDictionary(item => item.Ordinal);
            var routeOrdinals = Enumerable.Range(4, 19).Concat(new[] { 188, 189, 190 }).ToArray();
            var route = routeOrdinals.Select(ordinal => byOrdinal[ordinal]).ToArray();
            Require(route.All(item => item.RouteMicroScene == "IMP-01") && route.Length == 22,
                "IMP-01 starter route does not contain its exact 22 saved bodies.");
            var definitions = route.Select(item => item.GetComponent<CollectibleAuthoring>().definition).ToArray();
            Require(definitions.All(item => item.tier == 1 &&
                                            item.requiredCaptureDiameter <= GrowthCurve.BaseDiameter + GeometryEpsilon),
                "IMP-01 ordinary traversal contains a body that is not eligible in a fresh session.");
            for (var index = 1; index < route.Length; index++)
            {
                var previous = route[index - 1].transform.position;
                var current = route[index].transform.position;
                Require(Vector2.Distance(new Vector2(previous.x, previous.z), new Vector2(current.x, current.z)) <= 3.5f,
                    $"IMP-01 has a non-continuous gap before DAPA-{route[index].Ordinal:000}.");
            }
            var first = route[0].transform.position;
            Require(Vector2.Distance(new Vector2(first.x, first.z), ProtectedSpawns[0]) <= 6.5f,
                "IMP-01 first L1 target is not immediately discoverable from the saved player spawn.");
        }

        private static MaterialStats ValidateRendererAndMaterialFidelity(
            GameObject instance,
            GameObject sourcePrefab,
            ISet<string> adapterPaths,
            ISet<string> adapterSourceKeys,
            ISet<string> skydenAdapterKeys,
            ISet<string> palmovAdapterKeys,
            ISet<string> cityAdapterKeys)
        {
            var instanceRenderers = instance.GetComponentsInChildren<Renderer>(true)
                .Where(item => !(item is ParticleSystemRenderer)).ToArray();
            var sourceRenderers = sourcePrefab.GetComponentsInChildren<Renderer>(true)
                .Where(item => !(item is ParticleSystemRenderer)).ToArray();
            Require(instanceRenderers.Length == sourceRenderers.Length,
                "Renderer hierarchy cardinality drifted: " + AssetDatabase.GetAssetPath(sourcePrefab));
            var stats = new MaterialStats { rendererCount = instanceRenderers.Length };
            foreach (var renderer in instanceRenderers)
            {
                Require(renderer is MeshRenderer || renderer is SkinnedMeshRenderer,
                    "Unsupported vendor Renderer type: " + renderer.GetType().Name);
                var sourceRenderer = PrefabUtility.GetCorrespondingObjectFromSource(renderer) as Renderer;
                Require(sourceRenderer != null, "Renderer is not connected to vendor source: " + renderer.name);
                var materials = renderer.sharedMaterials;
                var sourceMaterials = sourceRenderer.sharedMaterials;
                Require(materials.Length == sourceMaterials.Length,
                    "Renderer material slot count drifted: " + renderer.name);
                stats.materialSlotCount += materials.Length;
                for (var index = 0; index < materials.Length; index++)
                {
                    var source = sourceMaterials[index];
                    var current = materials[index];
                    Require(source != null && current != null && current.shader != null &&
                            current.shader.name != "Hidden/InternalErrorShader" && current.shader.isSupported,
                        "Missing, pink, or unsupported material slot: " + renderer.name);
                    var sourceKey = SourceObjectKey(source);
                    if (IsUrpCompatible(source))
                    {
                        Require(current == source,
                            "Source URP material must remain assigned unchanged: " + sourceKey);
                        stats.sourceUrpSlotCount++;
                    }
                    else
                    {
                        var expectedPath = AdapterPrefix + "PB_DAPA_MAT_" + sourceKey.Replace(':', '_') + ".mat";
                        Require(AssetDatabase.GetAssetPath(current) == expectedPath &&
                                current.shader.name == "Universal Render Pipeline/Lit",
                            "Built-in/Legacy slot does not use its source-keyed project adapter: " + sourceKey);
                        ValidateAdapterAppearance(source, current);
                        adapterPaths.Add(expectedPath);
                        adapterSourceKeys.Add(sourceKey);
                        var sourcePath = AssetDatabase.GetAssetPath(source);
                        if (sourcePath.StartsWith("Assets/Skyden_Games/", StringComparison.Ordinal))
                            skydenAdapterKeys.Add(sourceKey);
                        else if (sourcePath.StartsWith("Assets/Palmov Island/", StringComparison.Ordinal))
                            palmovAdapterKeys.Add(sourceKey);
                        else if (sourcePath.StartsWith("Assets/SimplePoly City - Low Poly Assets/", StringComparison.Ordinal))
                            cityAdapterKeys.Add(sourceKey);
                        else throw new InvalidOperationException("Adapter source is outside the three approved packages: " + sourcePath);
                        stats.adaptedSlotCount++;
                    }
                }
            }
            return stats;
        }

        private static void ValidateAdapterAppearance(Material source, Material adapter)
        {
            var color = ReadColor(source);
            Require(Approximately(adapter.GetColor("_BaseColor"), color, 0.0001f),
                "Adapter base color/alpha differs from source: " + source.name);
            var textureProperty = source.HasProperty("_BaseMap") ? "_BaseMap" :
                source.HasProperty("_MainTex") ? "_MainTex" : string.Empty;
            if (string.IsNullOrEmpty(textureProperty))
                Require(adapter.GetTexture("_BaseMap") == null, "Adapter gained an unowned base texture: " + source.name);
            else
            {
                Require(adapter.GetTexture("_BaseMap") == source.GetTexture(textureProperty) &&
                        Approximately(adapter.GetTextureScale("_BaseMap"), source.GetTextureScale(textureProperty), 0.0001f) &&
                        Approximately(adapter.GetTextureOffset("_BaseMap"), source.GetTextureOffset(textureProperty), 0.0001f),
                    "Adapter base texture/UV differs from source: " + source.name);
            }
            var metallic = source.HasProperty("_Metallic") ? source.GetFloat("_Metallic") : 0f;
            var smoothness = source.HasProperty("_Smoothness") ? source.GetFloat("_Smoothness") :
                source.HasProperty("_Glossiness") ? source.GetFloat("_Glossiness") : 0.5f;
            Require(Mathf.Abs(adapter.GetFloat("_Metallic") - metallic) <= 0.0001f &&
                    Mathf.Abs(adapter.GetFloat("_Smoothness") - smoothness) <= 0.0001f,
                "Adapter metallic/smoothness differs from source: " + source.name);
            var emission = source.HasProperty("_EmissionColor") ? source.GetColor("_EmissionColor") : Color.black;
            Require(Approximately(adapter.GetColor("_EmissionColor"), emission, 0.0001f),
                "Adapter emission differs from source: " + source.name);
            if (source.HasProperty("_EmissionMap"))
                Require(adapter.GetTexture("_EmissionMap") == source.GetTexture("_EmissionMap"),
                    "Adapter emission map differs from source: " + source.name);
            var transparent = color.a < 0.999f ||
                              source.HasProperty("_Surface") && source.GetFloat("_Surface") > 0.5f ||
                              source.HasProperty("_Mode") && source.GetFloat("_Mode") > 0.5f;
            Require((adapter.GetFloat("_Surface") > 0.5f) == transparent &&
                    adapter.enableInstancing == source.enableInstancing,
                "Adapter alpha surface or instancing differs from source: " + source.name);
            if (adapter.HasProperty("_AlphaClip"))
            {
                var alphaClip = source.HasProperty("_AlphaClip") ? source.GetFloat("_AlphaClip") : 0f;
                Require(Mathf.Abs(adapter.GetFloat("_AlphaClip") - alphaClip) <= 0.0001f,
                    "Adapter alpha clip differs from source: " + source.name);
            }
            if (adapter.HasProperty("_Cutoff"))
            {
                var cutoff = source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : 0.5f;
                Require(Mathf.Abs(adapter.GetFloat("_Cutoff") - cutoff) <= 0.0001f,
                    "Adapter cutoff differs from source: " + source.name);
            }
        }

        private static void ValidateAnimators(GameObject sourceInstance, string sourcePath)
        {
            foreach (var animator in sourceInstance.GetComponentsInChildren<Animator>(true))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(animator) as Animator;
                Require(source != null && animator.runtimeAnimatorController == source.runtimeAnimatorController,
                    "Animator source/controller drifted: " + sourcePath);
                if (source.runtimeAnimatorController != null)
                    Require(animator.enabled == source.enabled, "Safe authored Animator was disabled: " + sourcePath);
                else Require(!animator.enabled, "Controller-less vendor Animator must be disabled: " + sourcePath);
            }
        }

        private static void ValidateDefinition(
            CollectibleDefinitionAsset definition,
            Rigidbody rigidbody,
            BoxCollider box,
            DownloadedAssetPlacementMarker marker,
            DownloadedAssetsProductionArenaBaker.ProductionPlacementReceipt expected)
        {
            Require(definition.tier == expected.tier && definition.tier >= 1 && definition.tier <= 7,
                "Definition tier differs from receipt: " + definition.name);
            var tier = definition.tier;
            Require(Mathf.Abs(marker.TargetCaptureDiameter - TierDiameters[tier]) <= 0.0001f &&
                    Mathf.Abs(marker.TargetCaptureDiameter - expected.effectiveSize) <= GeometryEpsilon &&
                    Mathf.Abs(definition.effectiveSize - marker.TargetCaptureDiameter) <= GeometryEpsilon,
                "Definition does not use the frozen target-diameter tier ladder: " + definition.name);
            Require(Mathf.Abs(definition.mass - TierMasses[tier]) <= 0.0001f &&
                    Mathf.Abs(rigidbody.mass - definition.mass) <= 0.0001f &&
                    definition.value == TierValues[tier],
                "Definition mass/value is not monotonic tier data: " + definition.name);
            Require(Approximately(definition.normalizedDimensions, box.size, GeometryEpsilon) &&
                    Mathf.Abs(definition.requiredCaptureDiameter - (definition.effectiveSize + 0.12f)) <= 0.0002f &&
                    Mathf.Abs(definition.placementClearanceRadius - (definition.effectiveSize * 0.5f + 0.05f)) <= 0.0002f,
                "Definition bounds/capture/clearance data is not geometry-derived: " + definition.name);
            Require(definition.requiredCaptureDiameter > definition.effectiveSize &&
                    definition.placementClearanceRadius > definition.effectiveSize * 0.5f &&
                    definition.hierarchyRank == tier && definition.wrapperPrefab == null,
                "Definition monotonic hierarchy fields are invalid: " + definition.name);
            Require(Mathf.Abs(expected.mass - definition.mass) <= 0.0001f &&
                    expected.valueHalfUnits == definition.value &&
                    Mathf.Abs(expected.requiredCaptureDiameter - definition.requiredCaptureDiameter) <= 0.0002f &&
                    Mathf.Abs(expected.placementClearanceRadius - definition.placementClearanceRadius) <= 0.0002f,
                "Definition fields differ from production receipt: " + definition.name);
        }

        private static void ValidateSpawnAndBoundary(BoxCollider box, string sourcePath)
        {
            var transform = box.transform;
            var center = transform.TransformPoint(box.center);
            var rotation = transform.rotation;
            var scale = transform.lossyScale;
            var half = Vector3.Scale(box.size * 0.5f,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            foreach (var spawn in ProtectedSpawns)
            {
                var spawnWorld = new Vector3(spawn.x, center.y, spawn.y);
                var localSpawn = Quaternion.Inverse(rotation) * (spawnWorld - center);
                var dx = Mathf.Max(Mathf.Abs(localSpawn.x) - half.x, 0f);
                var dz = Mathf.Max(Mathf.Abs(localSpawn.z) - half.z, 0f);
                Require(Mathf.Sqrt(dx * dx + dz * dz) >= 5f - GeometryEpsilon,
                    $"Imported collider violates 5 m clearance from protected spawn {spawn}: " + sourcePath);
            }
            var bounds = box.bounds;
            Require(bounds.max.x <= SpawnSightline.xMin + GeometryEpsilon ||
                    bounds.min.x >= SpawnSightline.xMax - GeometryEpsilon ||
                    bounds.max.z <= SpawnSightline.yMin + GeometryEpsilon ||
                    bounds.min.z >= SpawnSightline.yMax - GeometryEpsilon,
                "Imported collider occludes the protected spawn/HUD focal sightline: " + sourcePath);
            for (var x = -1; x <= 1; x += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var corner = center + rotation * new Vector3(x * half.x, 0f, z * half.z);
                Require(PointInsideBoundary(new Vector2(corner.x, corner.z)),
                    "Imported collider leaves the octagonal arena boundary: " + sourcePath);
            }
        }

        private static float ValidateOverlaps(
            IReadOnlyList<ImportedGeometry> imported,
            IReadOnlyList<RuntimeCollectibleBody> allBodies,
            out int pairChecks)
        {
            var maximum = 0f;
            pairChecks = 0;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in imported)
            foreach (var otherBody in allBodies)
            {
                if (candidate.body == otherBody) continue;
                var left = candidate.body.GetInstanceID();
                var right = otherBody.GetInstanceID();
                var key = left < right ? left + ":" + right : right + ":" + left;
                if (!visited.Add(key)) continue;
                foreach (var other in otherBody.GetComponentsInChildren<Collider>(true))
                {
                    if (other == null || !other.enabled || other.isTrigger) continue;
                    pairChecks++;
                    if (!Physics.ComputePenetration(candidate.box, candidate.box.transform.position,
                            candidate.box.transform.rotation, other, other.transform.position,
                            other.transform.rotation, out _, out var distance)) continue;
                    maximum = Mathf.Max(maximum, distance);
                    Require(distance <= MaximumPenetration + GeometryEpsilon,
                        $"Authored body penetration {distance:F6} m exceeds 0.02 m: " +
                        candidate.marker.SourceAssetPath + " vs " + otherBody.StableInstanceId);
                }
            }
            return maximum;
        }

        private static void ValidateMembership(
            ArenaSceneBindings bindings,
            IReadOnlyList<RuntimeCollectibleBody> allBodies,
            IReadOnlyList<ImportedGeometry> imported,
            DownloadedAssetsProductionArenaBaker.ProductionReceipt receipt,
            ValidationReport report)
        {
            Require(bindings.scenicClusters != null && bindings.scenicClusters.Count == 26 &&
                    bindings.scenicClusters.All(item => item != null),
                "Bindings must contain the exact 26 production micro-scene transforms.");
            var groups = bindings.scenicClusters.Select(item => item.GetComponent<ArenaMicroScene>()).ToArray();
            Require(groups.All(item => item != null) &&
                    groups.Select(item => item.ClusterId).Distinct(StringComparer.Ordinal).Count() == 26,
                "Every scenic cluster must be one uniquely identified ArenaMicroScene.");
            var membership = allBodies.ToDictionary(item => item, _ => 0);
            foreach (var group in groups)
            {
                group.ValidateOrThrow();
                foreach (var body in group.Bodies)
                {
                    Require(body != null && membership.ContainsKey(body),
                        "Micro-scene references a body outside the saved 479-body scene.");
                    membership[body]++;
                }
            }
            Require(membership.All(pair => pair.Value == 1),
                "Every production body must belong to exactly one replenishment receipt.");
            // The generated root is itself a scene root, so select imported receipts by their stable route object names.
            var importedGroups = groups.Where(item => item.transform.parent != null &&
                    item.transform.parent.name == "RouteReceipts" &&
                    item.transform.parent.parent != null &&
                    item.transform.parent.parent.name == DownloadedAssetsProductionArenaBaker.GeneratedRootName)
                .OrderBy(item => item.name, StringComparer.Ordinal).ToArray();
            Require(importedGroups.Length == 20, "Saved scene must contain exactly 20 imported route receipts.");
            for (var index = 0; index < importedGroups.Length; index++)
            {
                var expectedRoute = $"IMP-{index + 1:00}";
                var group = importedGroups[index];
                var expectedCount = index == 0 ? 22 : 21;
                Require(group.name == expectedRoute && group.Bodies.Count == expectedCount &&
                        group.ReplenishmentEnabled && group.SurfacePatch != null &&
                        group.SurfacePatch.name == "SurfacePatch_VisualOnly",
                    expectedRoute + " saved replenishment receipt drifted.");
                var slotsByStableId = receipt.placements.Where(item => item.routeMicroScene == expectedRoute)
                    .ToDictionary(item => item.stableInstanceId, item => item.groupSlot, StringComparer.Ordinal);
                var expectedBodies = imported.Where(item => item.marker.RouteMicroScene == expectedRoute)
                    .OrderBy(item => slotsByStableId[item.body.StableInstanceId]).Select(item => item.body).ToArray();
                Require(group.Bodies.SequenceEqual(expectedBodies),
                    expectedRoute + " does not reference the exact saved instances in deterministic order.");
            }
            report.productionMicroSceneCount = groups.Length;
            report.importedMicroSceneCount = importedGroups.Length;
            report.microSceneSize22Count = importedGroups.Count(item => item.Bodies.Count == 22);
            report.microSceneSize21Count = importedGroups.Count(item => item.Bodies.Count == 21);
            Require(report.microSceneSize22Count == 1 && report.microSceneSize21Count == 19,
                "Imported route receipt distribution is not one group of 22 plus nineteen groups of 21.");
            report.everyBodyHasExactlyOneReceipt = true;
            report.sessionAndBindingsListsMatch = true;
            report.replenishmentUsesSavedInstances = true;
            report.overlapBufferCapacity = ArenaMicroScene.ProductionOverlapBufferCapacity;
            Require(report.overlapBufferCapacity >= 479,
                "ArenaMicroScene overlap buffer is not safe for the 479-body production arena.");
        }

        private static List<T> ReadObjectReferenceList<T>(UnityEngine.Object owner, string propertyName)
            where T : UnityEngine.Object
        {
            var property = new SerializedObject(owner).FindProperty(propertyName);
            Require(property != null && property.isArray, "Missing serialized list: " + propertyName);
            var values = new List<T>(property.arraySize);
            for (var index = 0; index < property.arraySize; index++)
                values.Add(property.GetArrayElementAtIndex(index).objectReferenceValue as T);
            return values;
        }

        private static Bounds RendererBoundsAtNeutralWrapperYaw(Transform wrapper, Transform rendererRoot)
        {
            var rotation = wrapper.rotation;
            try
            {
                wrapper.rotation = Quaternion.identity;
                Physics.SyncTransforms();
                var renderers = rendererRoot.GetComponentsInChildren<Renderer>(true)
                    .Where(item => !(item is ParticleSystemRenderer) && item.enabled && item.gameObject.activeInHierarchy)
                    .ToArray();
                Require(renderers.Length > 0,
                    "SourceVisual has no active renderer geometry: " + rendererRoot.name);
                var world = renderers[0].bounds;
                for (var index = 1; index < renderers.Length; index++) world.Encapsulate(renderers[index].bounds);
                var local = new Bounds(world.center - wrapper.position, world.size);
                Require(IsFinite(local.center) && IsFinite(local.size),
                    "Renderer bounds are not finite: " + rendererRoot.name);
                return local;
            }
            finally
            {
                wrapper.rotation = rotation;
                Physics.SyncTransforms();
            }
        }

        private static bool PointInsideBoundary(Vector2 point)
        {
            for (var index = 0; index < Boundary.Length; index++)
            {
                var first = Boundary[index];
                var second = Boundary[(index + 1) % Boundary.Length];
                var edge = second - first;
                var relative = point - first;
                if (edge.x * relative.y - edge.y * relative.x < -GeometryEpsilon) return false;
            }
            return true;
        }

        private static TreeDigest VendorTreeDigest(string assetRoot)
        {
            var absoluteRoot = AbsoluteAssetPath(assetRoot);
            Require(Directory.Exists(absoluteRoot), "Vendor tree is missing: " + assetRoot);
            var files = Directory.GetFiles(absoluteRoot, "*", SearchOption.AllDirectories).ToList();
            var rootMeta = absoluteRoot + ".meta";
            if (File.Exists(rootMeta)) files.Add(rootMeta);
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var records = files.Select(path => new
                {
                    path = Path.GetRelativePath(projectRoot, path).Replace('\\', '/'),
                    sha = Sha256(path)
                })
                .OrderBy(item => item.path, StringComparer.Ordinal).ToArray();
            var canonical = string.Concat(records.Select(item => item.path + "\0" + item.sha + "\n"));
            return new TreeDigest(records.Length, Sha256(Encoding.UTF8.GetBytes(canonical)));
        }

        private static string MappingDigest(
            IEnumerable<DownloadedAssetsProductionArenaBaker.ProductionPlacementReceipt> placements)
        {
            var builder = new StringBuilder();
            foreach (var item in placements.OrderBy(value => value.ordinal))
            {
                builder.Append(item.ordinal).Append('|').Append(item.packageId).Append('|')
                    .Append(item.sourceGuid).Append('|').Append(item.sourcePath).Append('|')
                    .Append(item.connectedInstancePath).Append('|').Append(item.stableInstanceId).Append('|')
                    .Append(item.routeMicroScene).Append('|').Append(item.groupSlot).Append('|')
                    .Append(item.artZone).Append('|')
                    .Append(item.placementRole).Append('|').Append(item.semanticCluster).Append('|')
                    .Append(item.compositionLayer).Append('|').Append(FormatVector(item.resolvedPosition)).Append('|')
                    .Append(item.wrapperYaw.ToString("F6", CultureInfo.InvariantCulture)).Append('|')
                    .Append(FormatVector(item.sourceVisualLocalEuler)).Append('|')
                    .Append(item.visualLift.ToString("F6", CultureInfo.InvariantCulture)).Append('|')
                    .Append(item.uniformScale.ToString("F9", CultureInfo.InvariantCulture)).Append('|')
                    .Append(FormatVector(item.colliderDimensions)).Append('|').Append(item.definitionPath).Append('|')
                    .Append(string.Join(";", item.materialMappings ?? Array.Empty<string>())).Append('\n');
            }
            return Sha256(Encoding.UTF8.GetBytes(builder.ToString()));
        }

        private static string SourceObjectKey(UnityEngine.Object source)
        {
            Require(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out var guid, out long localId),
                "Unable to resolve source object identity: " + source.name);
            return guid + ":" + localId;
        }

        private static bool IsUrpCompatible(Material material)
        {
            var shaderName = material.shader == null ? string.Empty : material.shader.name;
            return shaderName.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal) ||
                   shaderName.StartsWith("Shader Graphs/", StringComparison.Ordinal);
        }

        private static Color ReadColor(Material source)
        {
            if (source.HasProperty("_BaseColor")) return source.GetColor("_BaseColor");
            if (source.HasProperty("_Color")) return source.GetColor("_Color");
            return Color.white;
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

        private static string FormatVector(Vector3 value) =>
            value.x.ToString("F6", CultureInfo.InvariantCulture) + "," +
            value.y.ToString("F6", CultureInfo.InvariantCulture) + "," +
            value.z.ToString("F6", CultureInfo.InvariantCulture);

        private static string OutputPath()
        {
            var configured = Environment.GetEnvironmentVariable("PB_DAPA_VALIDATION_OUTPUT");
            return string.IsNullOrWhiteSpace(configured)
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".codex-tmp", "dapa",
                    "validation.json"))
                : Path.GetFullPath(configured);
        }

        private static void WriteReport(ValidationReport report)
        {
            var path = OutputPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException(
                "Validation output has no parent folder."));
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        }

        private static string AbsoluteAssetPath(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static float HorizontalDiagonal(Vector3 size) =>
            Mathf.Sqrt(size.x * size.x + size.z * size.z);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinitePositive(float value) => value > 0f && IsFinite(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool Approximately(Vector3 left, Vector3 right, float epsilon) =>
            Mathf.Abs(left.x - right.x) <= epsilon && Mathf.Abs(left.y - right.y) <= epsilon &&
            Mathf.Abs(left.z - right.z) <= epsilon;
        private static bool Approximately(Vector2 left, Vector2 right, float epsilon) =>
            Mathf.Abs(left.x - right.x) <= epsilon && Mathf.Abs(left.y - right.y) <= epsilon;
        private static bool Approximately(Color left, Color right, float epsilon) =>
            Mathf.Abs(left.r - right.r) <= epsilon && Mathf.Abs(left.g - right.g) <= epsilon &&
            Mathf.Abs(left.b - right.b) <= epsilon && Mathf.Abs(left.a - right.a) <= epsilon;
        private static bool ApproximatelyEuler(Vector3 actual, Vector3 expected) =>
            Mathf.Abs(Mathf.DeltaAngle(actual.x, expected.x)) <= PlacementEpsilon &&
            Mathf.Abs(Mathf.DeltaAngle(actual.y, expected.y)) <= PlacementEpsilon &&
            Mathf.Abs(Mathf.DeltaAngle(actual.z, expected.z)) <= PlacementEpsilon;

        private static string Sha256(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static string Sha256(byte[] bytes)
        {
            using var algorithm = SHA256.Create();
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class PackageExpectation
        {
            public readonly string id;
            public readonly string sourceRoot;
            public readonly string vendorTreeRoot;
            public readonly int prefabCount;
            public readonly int pathnameRecords;
            public readonly int cachedPackageBytes;
            public readonly string cachedPackageSha256;
            public readonly int vendorFileCount;
            public readonly string vendorTreeSha256;

            public PackageExpectation(string id, string sourceRoot, string vendorTreeRoot, int prefabCount,
                int pathnameRecords, int cachedPackageBytes, string cachedPackageSha256, int vendorFileCount,
                string vendorTreeSha256)
            {
                this.id = id;
                this.sourceRoot = sourceRoot;
                this.vendorTreeRoot = vendorTreeRoot;
                this.prefabCount = prefabCount;
                this.pathnameRecords = pathnameRecords;
                this.cachedPackageBytes = cachedPackageBytes;
                this.cachedPackageSha256 = cachedPackageSha256;
                this.vendorFileCount = vendorFileCount;
                this.vendorTreeSha256 = vendorTreeSha256;
            }
        }

        private readonly struct TreeDigest
        {
            public readonly int fileCount;
            public readonly string sha256;
            public TreeDigest(int fileCount, string sha256)
            {
                this.fileCount = fileCount;
                this.sha256 = sha256;
            }
        }

        private sealed class ImportedGeometry
        {
            public readonly RuntimeCollectibleBody body;
            public readonly BoxCollider box;
            public readonly DownloadedAssetPlacementMarker marker;
            public ImportedGeometry(RuntimeCollectibleBody body, BoxCollider box,
                DownloadedAssetPlacementMarker marker)
            {
                this.body = body;
                this.box = box;
                this.marker = marker;
            }
        }

        private struct MaterialStats
        {
            public int rendererCount;
            public int materialSlotCount;
            public int adaptedSlotCount;
            public int sourceUrpSlotCount;
        }

        [Serializable]
        internal sealed class ValidationReport
        {
            public string schema;
            public string status;
            public string failure;
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public string donorCandidate;
            public string manifestSha256;
            public string riskManifestSha256;
            public string correctionLevelPlanSha256;
            public string correctionAssetPlanSha256;
            public string productionReceiptSha256;
            public string mappingSha256;
            public string livingTrafficReceiptSha256;
            public string livingTrafficReceiptIntegritySha256;
            public string livingTrafficAllowlistSha256;
            public string livingTrafficRosterExtensionSha256;
            public string livingTrafficBoundDapaReceiptSha256;
            public string sceneSha256;
            public bool vendorByteAuditPassed;
            public bool vendorSaveGuardPassed;
            public bool receiptMappingRecomputed;
            public bool livingTrafficReceiptIntegrityRecomputed;
            public bool sceneRemainedClean;
            public bool everyBodyHasExactlyOneReceipt;
            public bool sessionAndBindingsListsMatch;
            public bool replenishmentUsesSavedInstances;
            public int vendorPathnameRecordCount;
            public int assetDatabasePrefabCount;
            public int assetDatabaseGuidCount;
            public int sceneObjectCount;
            public int missingScriptObjectCount;
            public int existingBodyCount;
            public int importedBodyCount;
            public int productionBodyCount;
            public int connectedPrefabCount;
            public int excludedPrefabCount;
            public int livingTrafficAgentCount;
            public int livingTrafficVehicleCount;
            public int livingTrafficPersonCount;
            public int livingTrafficNativeWheelRigCount;
            public int livingTrafficProxyWheelRigCount;
            public int livingTrafficHumanoidRigCount;
            public int livingTrafficNonRosterWrapperCount;
            public int livingTrafficNonRosterComponentCount;
            public bool livingTrafficCoordinatorOrderPassed;
            public bool livingTrafficComponentBindingsPassed;
            public bool livingTrafficProfilesPassed;
            public bool livingTrafficTurboCapturePolarityPassed;
            public bool livingTrafficMotorStateGatePassed;
            public bool livingTrafficSpatialIndexFreshnessPassed;
            public bool ferrisWheelGroundedAnchorPassed;
            public float livingTrafficPlayerBaseSpeed;
            public float livingTrafficPlayerTurboMultiplier;
            public float livingTrafficPlayerTurboSpeed;
            public int rendererCount;
            public int materialSlotCount;
            public int adaptedMaterialSlotCount;
            public int sourceUrpMaterialSlotCount;
            public int materialAdapterCount;
            public int skydenAdapterCount;
            public int palmovAdapterCount;
            public int cityAdapterCount;
            public int definitionCount;
            public int startCaptureTargetCount;
            public int liftedThinItemCount;
            public int knownZFightRowsVerified;
            public int semanticClusterCount;
            public int imp01FreshSessionEligibleBodyCount;
            public string imp01PlayableCyclePolicy;
            public int productionMicroSceneCount;
            public int importedMicroSceneCount;
            public int microSceneSize22Count;
            public int microSceneSize21Count;
            public int overlapBufferCapacity;
            public int overlapPairChecks;
            public float maximumLocalRelaxationMetres;
            public float maximumAuthoredPenetrationMetres;
            public float visualOuterApronDiameterMetres;
            public VendorFact[] vendorPackages;
            public PlacementFact[] placements;
        }

        [Serializable]
        internal sealed class VendorFact
        {
            public string packageId;
            public string sourceRoot;
            public int sourcePrefabCount;
            public int pathnameRecords;
            public int cachedPackageBytes;
            public string cachedPackageSha256;
            public int vendorFileCount;
            public string vendorTreeSha256;
            public bool byteIdenticalToDonorCandidate;
        }

        [Serializable]
        internal sealed class PlacementFact
        {
            public int ordinal;
            public string packageId;
            public string sourceGuid;
            public string sourcePath;
            public string connectedInstancePath;
            public string wrapperPath;
            public string routeMicroScene;
            public string artZone;
            public string placementRole;
            public string semanticCluster;
            public string compositionLayer;
            public Vector3 manifestPosition;
            public Vector3 resolvedPosition;
            public Vector3 sourceVisualLocalEuler;
            public float visualLift;
            public float localRelaxationMetres;
            public Vector3 rendererBounds;
            public Vector3 colliderBounds;
            public int tier;
            public string definitionPath;
            public int rendererCount;
            public int materialSlotCount;
            public bool connected;
            public bool grounded;
            public bool insideBoundary;
            public bool spawnClearancePassed;
        }
    }
}
