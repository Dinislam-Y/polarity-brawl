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
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// One-shot deterministic authoring command for the frozen downloaded-assets production slice.
    /// Runtime consumes only the saved scene, definitions, adapters, and receipt produced here.
    /// </summary>
    public static class DownloadedAssetsProductionArenaBaker
    {
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string ManifestPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/DAPA_LevelDesignerManifest.csv";
        public const string RiskManifestPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/DAPA_AssetRiskManifest.csv";
        public const string CorrectionLevelPlanPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/DAPA_CorrectionLevelPlan.csv";
        public const string CorrectionAssetPlanPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/DAPA_CorrectionAssetPlan.csv";
        public const string ReceiptPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/DAPA_ProductionReceipt.json";
        public const string DefinitionFolder =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/Definitions";
        public const string AdapterFolder =
            "Assets/PolarityBrawl/Art/Project/DownloadedAssetsProductionArena/Materials";
        public const string GeneratedRootName = "PB_IMPORTED_ASSET_BODIES";
        public const string ManifestSha256 =
            "1518abbb81cbaa871613561bbf56f9e1ab1e8be964cc624446631114844a32f2";
        public const string RiskManifestSha256 =
            "78624115ddf1f78183c56b0466549e8025943b2737d66f61f6fb6d8082008a5d";
        public const string CorrectionLevelPlanSha256 =
            "583d13a7525096f7b4119bc207715e64b3576c5dd09621e35a418d64299682b7";
        public const string CorrectionAssetPlanSha256 =
            "aead68cc529e70a0afddc92e6b4c3861a401ceb4dcf756973234bab64897d011";
        public const int ExistingBodyCount = 58;
        public const int ImportedBodyCount = 421;
        public const int ProductionBodyCount = 479;
        public const int ExistingMicroSceneCount = 6;
        public const int ImportedMicroSceneCount = 20;
        public const int ProductionMicroSceneCount = 26;
        public const int ExpectedAdapterCount = 72;

        private const string PhysicsMaterialPath =
            "Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset";
        public const string VisualOuterApronMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep.mat";
        private const float SupportTopY = 0.12f;
        private const float SpawnClearanceMetres = 5f;
        private const float ColliderMinimumThickness = 0.08f;
        private const float PlacementSafetyGap = 0.035f;
        private const float MaximumLocalRelaxation = 18f;
        private const float PositionEpsilon = 0.0001f;
        public const float VisualOuterApronLocalScale = 2.25f;
        public const float VisualOuterApronDiameterMetres = 252f;
        public const string VisualOuterApronName = "LagoonDeep_Apron_252m_VisualOnly";
        public const string Imp01PlayableCyclePolicy =
            "IMP-01 uses 22 tier-1 saved bodies in route order; DAPA-001..003 swap placement/membership with DAPA-190..188.";
        public const string BakeRecipeRevision = "dapa-production-route-v4-natural-living-motion";

        private static readonly Vector2[] ProtectedSpawns =
        {
            new Vector2(0f, 2f),
            new Vector2(0f, -12f)
        };
        private static readonly Rect SpawnSightline = Rect.MinMaxRect(-2.5f, -18f, 2.5f, 3.5f);
        private static readonly Vector2[] Boundary =
        {
            new Vector2(-52f, -56f), new Vector2(52f, -56f), new Vector2(56f, -52f),
            new Vector2(56f, 52f), new Vector2(52f, 56f), new Vector2(-52f, 56f),
            new Vector2(-56f, 52f), new Vector2(-56f, -52f)
        };

        private static readonly PackageDefinition[] Packages =
        {
            new PackageDefinition(
                "PKG-SKYDEN", "Assets/Skyden_Games/Low Poly Environment", "Assets/Skyden_Games",
                50, 64, 2704614,
                "7f40dc7c46875cce6b67b61f4690d28abc457b6e46d006d5dae66e6d6081e244",
                122, "f02fc3d6a1531001dc271241ef1f0dec465a4adb326077bcd0b0d26e68a933cf"),
            new PackageDefinition(
                "PKG-PALMOV", "Assets/Palmov Island/Low Poly Atmospheric Locations Pack", "Assets/Palmov Island",
                211, 534, 5710490,
                "40cfbd6a816ae290193605535a9a5869feacbc4e1458a823ced9aa42c8d41053",
                974, "8e0f81981e60d4da4fb4f70f0f2de1bfe3d60af16e28fa8c39053c36eee4c361"),
            new PackageDefinition(
                "PKG-VEN", "Assets/SimplePoly City - Low Poly Assets",
                "Assets/SimplePoly City - Low Poly Assets", 138, 391, 3584612,
                "10b6b93bffdb4942294a51b6142b240bcb15f28287ee0427b216936570f92c2a",
                771, "56c65c954d75bcae302d75e643f648f1a99499735f506bb67b378c0456ad3ec6"),
            new PackageDefinition(
                "PKG-AWBM", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars",
                "Assets/Awbmecreations", 10, 42, 1302849,
                "2a57f39cc86c15f1ef62b1c41441f220a25da311eea75427210e49730829e051",
                75, "655714c71eb2d4e5d24ee9dd4f197cec4c90fc13f860858878d1aa31e51af143"),
            new PackageDefinition(
                "PKG-FLORESWA", "Assets/Floreswa", "Assets/Floreswa", 12, 43, 1244868,
                "45ef4dd130c6e60dfa6d1ae05e95483d107d5dda46b8a2b075666be00a11ff24",
                81, "813468b96384953bdbcfe43f4472f8a5fca03a40d9ecb106b83d407743f63d8a")
        };

        private static readonly Dictionary<string, Material> AdapterBySource =
            new Dictionary<string, Material>(StringComparer.Ordinal);

        [MenuItem("Polarity Brawl/Downloaded Assets/Bake Saved Production Arena")]
        public static void BakeSavedProductionArena()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureFolder(DefinitionFolder);
            EnsureFolder(AdapterFolder);
            EnsureFolder(Path.GetDirectoryName(ReceiptPath)?.Replace('\\', '/'));
            LivingTrafficBakeContract.ValidateCompiledRosterAndFrozenCsv();

            Require(Sha256(AbsoluteAssetPath(ManifestPath)) == ManifestSha256,
                "Frozen level-designer manifest SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(RiskManifestPath)) == RiskManifestSha256,
                "Frozen asset-risk manifest SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(CorrectionLevelPlanPath)) == CorrectionLevelPlanSha256,
                "Authoritative correction level-plan SHA-256 mismatch.");
            Require(Sha256(AbsoluteAssetPath(CorrectionAssetPlanPath)) == CorrectionAssetPlanSha256,
                "Authoritative correction asset-plan SHA-256 mismatch.");
            var vendorFacts = ValidateVendorTrees();
            var rows = ReadAndValidateManifest();
            ValidateAssetDatabaseInventory(rows);

            var previousMappingDigest = ReadPreviousMappingDigest();
            var previousLivingTrafficDigest = LivingTrafficBakeContract.ReadPreviousIntegrityOrEmpty();
            AdapterBySource.Clear();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Unable to open the saved production scene.");
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var session = bindings.session;
            Require(session != null, "Production scene session binding is missing.");
            ConfigureVisualOuterApron(scene);

            var oldRoots = scene.GetRootGameObjects().Where(root => root.name == GeneratedRootName).ToArray();
            Require(oldRoots.Length <= 1, "More than one imported-assets production root exists.");
            var oldRoot = oldRoots.SingleOrDefault();
            var preservedBodies = bindings.collectibleBodies
                .Where(body => body != null && (oldRoot == null || !body.transform.IsChildOf(oldRoot.transform)))
                .ToList();
            Require(preservedBodies.Count == ExistingBodyCount,
                $"Bake must preserve exactly {ExistingBodyCount} existing bodies; found {preservedBodies.Count}.");
            var preservedGroups = bindings.scenicClusters
                .Where(item => item != null && (oldRoot == null || !item.IsChildOf(oldRoot.transform)))
                .ToList();
            Require(preservedGroups.Count == ExistingMicroSceneCount &&
                    preservedGroups.All(item => item.GetComponent<ArenaMicroScene>() != null),
                "Bake must preserve the existing six micro-scene receipts.");
            var preservedState = CapturePreservedState(preservedBodies);
            if (oldRoot != null) UnityEngine.Object.DestroyImmediate(oldRoot);

            var generatedRoot = new GameObject(GeneratedRootName);
            var packageRoots = Packages.ToDictionary(
                package => package.id,
                package => CreateChild(generatedRoot.transform, package.id).transform,
                StringComparer.Ordinal);
            var routeRootsByPackage = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var importedBodies = new List<RuntimeCollectibleBody>(ImportedBodyCount);
            var receiptRows = new List<ProductionPlacementReceipt>(ImportedBodyCount);
            var livingAgents = new List<LivingTrafficAgent>(LivingTrafficBakeContract.AgentCount);
            var livingReceiptRows = new List<LivingTrafficBakeContract.LivingTrafficAgentReceipt>(
                LivingTrafficBakeContract.AgentCount);
            var bodiesByRoute = Enumerable.Range(1, ImportedMicroSceneCount).ToDictionary(
                index => $"IMP-{index:00}", _ => new List<(int Slot, RuntimeCollectibleBody Body)>(),
                StringComparer.Ordinal);
            var placementObstacles = CaptureExistingObstacles(preservedBodies);
            var physicsMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(PhysicsMaterialPath);
            Require(physicsMaterial != null, "PB_PHYS_Collectible physics material is missing.");

            foreach (var row in rows)
            {
                var packageRoot = packageRoots[row.packageId];
                var routeKey = row.packageId + "|" + row.routeMicroScene;
                if (!routeRootsByPackage.TryGetValue(routeKey, out var routeRoot))
                {
                    routeRoot = CreateChild(packageRoot, row.routeMicroScene).transform;
                    routeRootsByPackage.Add(routeKey, routeRoot);
                }
                var result = CreateBody(scene, routeRoot, row, physicsMaterial, placementObstacles);
                importedBodies.Add(result.body);
                bodiesByRoute[row.routeMicroScene].Add((row.groupSlot, result.body));
                receiptRows.Add(result.receipt);
                if (LivingTrafficBakeContract.TryGetBySourceGuid(
                        row.sourceGuid, out var rosterEntry, out var coordinatorOrder))
                {
                    var livingResult = ConfigureLivingTrafficAgent(
                        result.body, result.receipt, row, rosterEntry, coordinatorOrder);
                    livingAgents.Add(livingResult.agent);
                    livingReceiptRows.Add(livingResult.receipt);
                }
            }

            Require(importedBodies.Count == ImportedBodyCount, "Imported body count drifted during bake.");
            Require(AdapterBySource.Count == ExpectedAdapterCount,
                $"Expected {ExpectedAdapterCount} source-faithful URP adapters; created/used {AdapterBySource.Count}.");
            Require(livingAgents.Count == LivingTrafficBakeContract.AgentCount &&
                    livingAgents.Select(item => item.CoordinatorOrder)
                        .SequenceEqual(Enumerable.Range(0, LivingTrafficBakeContract.AgentCount)),
                "Living-traffic agents are not the exact 66 wrappers in frozen coordinator order.");
            var livingCoordinator = generatedRoot.AddComponent<LivingTrafficCoordinator>();
            livingCoordinator.Configure(livingAgents.ToArray(), Physics.DefaultRaycastLayers);
            livingCoordinator.ValidateOrThrow();
            EditorUtility.SetDirty(livingCoordinator);

            var routeReceiptRoot = CreateChild(generatedRoot.transform, "RouteReceipts").transform;
            var importedReceipts = new List<ArenaMicroScene>(ImportedMicroSceneCount);
            foreach (var route in bodiesByRoute.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var expectedCount = route.Key == "IMP-01" ? 22 : 21;
                Require(route.Value.Count == expectedCount,
                    $"{route.Key} contains {route.Value.Count} bodies; expected {expectedCount}.");
                var receiptObject = CreateChild(routeReceiptRoot, route.Key);
                var surfacePatch = CreateChild(receiptObject.transform, "SurfacePatch_VisualOnly");
                var receipt = receiptObject.AddComponent<ArenaMicroScene>();
                var zone = rows.First(item => item.routeMicroScene == route.Key).artZone;
                receipt.Configure("dapa-" + route.Key.ToLowerInvariant(),
                    zone + " — frozen route-local downloaded-asset replenishment receipt.",
                    surfacePatch.transform,
                    route.Value.OrderBy(item => item.Slot).Select(item => item.Body).ToList());
                receipt.ConfigureReplenishment(true);
                importedReceipts.Add(receipt);
            }

            var allBodies = preservedBodies.Concat(importedBodies).ToList();
            Require(allBodies.Count == ProductionBodyCount, "Production body total is not 479.");
            SetObjectReferenceList(new SerializedObject(session), "collectibleBodies", allBodies);
            bindings.collectibleBodies = allBodies;
            bindings.scenicClusters = preservedGroups.Concat(importedReceipts.Select(item => item.transform)).ToList();
            Require(bindings.scenicClusters.Count == ProductionMicroSceneCount,
                "Production micro-scene total is not 26.");
            EditorUtility.SetDirty(bindings);
            EditorUtility.SetDirty(session);
            foreach (var receipt in importedReceipts) EditorUtility.SetDirty(receipt);

            VerifyPreservedState(preservedState);
            Physics.SyncTransforms();
            var mappingDigest = MappingDigest(receiptRows);
            var productionReceipt = new ProductionReceipt
            {
                schema = "pb-downloaded-assets-production-arena-v1",
                scene = ScenePath,
                manifestSha256 = ManifestSha256,
                riskManifestSha256 = RiskManifestSha256,
                correctionLevelPlanSha256 = CorrectionLevelPlanSha256,
                correctionAssetPlanSha256 = CorrectionAssetPlanSha256,
                generatedRoot = GeneratedRootName,
                existingBodyCount = ExistingBodyCount,
                importedBodyCount = ImportedBodyCount,
                productionBodyCount = ProductionBodyCount,
                existingMicroSceneCount = ExistingMicroSceneCount,
                importedMicroSceneCount = ImportedMicroSceneCount,
                productionMicroSceneCount = ProductionMicroSceneCount,
                materialAdapterCount = AdapterBySource.Count,
                visualOuterApronDiameterMetres = VisualOuterApronDiameterMetres,
                bakeRecipeRevision = BakeRecipeRevision,
                imp01PlayableCyclePolicy = Imp01PlayableCyclePolicy,
                mappingSha256 = mappingDigest,
                vendorPackages = vendorFacts,
                placements = receiptRows.OrderBy(item => item.ordinal).ToArray()
            };
            WriteReceipt(productionReceipt);
            var livingTrafficReceipt = new LivingTrafficBakeContract.LivingTrafficReceipt
            {
                schema = LivingTrafficBakeContract.ReceiptSchema,
                scene = ScenePath,
                allowlistSha256 = LivingTrafficBakeContract.AllowlistSha256,
                rosterExtensionSha256 = LivingTrafficBakeContract.RosterExtensionSha256,
                dapaReceiptSha256 = LivingTrafficBakeContract.Sha256Asset(ReceiptPath),
                dapaMappingSha256 = mappingDigest,
                agentCount = LivingTrafficBakeContract.AgentCount,
                vehicleCount = LivingTrafficBakeContract.VehicleCount,
                personCount = LivingTrafficBakeContract.PersonCount,
                nativeWheelRigCount = LivingTrafficBakeContract.NativeWheelRigCount,
                proxyWheelRigCount = LivingTrafficBakeContract.ProxyWheelRigCount,
                humanoidRigCount = LivingTrafficBakeContract.HumanoidRigCount,
                playerBaseSpeed = LivingTrafficBakeContract.PlayerBaseSpeed,
                playerTurboMultiplier = LivingTrafficBakeContract.PlayerTurboMultiplier,
                playerTurboSpeed = LivingTrafficBakeContract.PlayerTurboSpeed,
                decisionFrequencyHz = LivingTrafficBakeContract.DecisionFrequencyHz,
                predictedThreatSeconds = LivingTrafficBakeContract.PredictedThreatSeconds,
                boundarySteeringDistance = LivingTrafficBakeContract.BoundarySteeringDistance,
                boundaryInsetPadding = LivingTrafficBakeContract.BoundaryInsetPadding,
                vehiclePersonCollisionChance = LivingTrafficBakeContract.VehiclePersonCollisionChance,
                vehiclePersonAvoidanceDisableSeconds =
                    LivingTrafficBakeContract.VehiclePersonAvoidanceDisableSeconds,
                vehicleCollisionPairCooldownSeconds =
                    LivingTrafficBakeContract.VehicleCollisionPairCooldownSeconds,
                vehicleNudgeCoefficient = LivingTrafficBakeContract.VehicleNudgeCoefficient,
                vehicleMaximumImpulse = LivingTrafficBakeContract.VehicleMaximumImpulse,
                vehicleMaximumFrontSteerDegrees = LivingTrafficBakeContract.VehicleMaximumFrontSteerDegrees,
                vehicleStuckProgressSpeed = LivingTrafficBakeContract.VehicleStuckProgressSpeed,
                vehicleStuckTriggerSeconds = LivingTrafficBakeContract.VehicleStuckTriggerSeconds,
                vehicleRecoveryReverseSpeed = LivingTrafficBakeContract.VehicleRecoveryReverseSpeed,
                vehicleRecoveryMaximumSeconds = LivingTrafficBakeContract.VehicleRecoveryMaximumSeconds,
                vehicleRecoveryCooldownSeconds = LivingTrafficBakeContract.VehicleRecoveryCooldownSeconds,
                personGaitCycleMetres = LivingTrafficBakeContract.PersonGaitCycleMetres,
                personGaitBlendSeconds = LivingTrafficBakeContract.PersonGaitBlendSeconds,
                personGaitBobMetres = LivingTrafficBakeContract.PersonGaitBobMetres,
                personGaitLeanDegrees = LivingTrafficBakeContract.PersonGaitLeanDegrees,
                personThighSwingDegrees = LivingTrafficBakeContract.PersonThighSwingDegrees,
                personKneeFlexDegrees = LivingTrafficBakeContract.PersonKneeFlexDegrees,
                agents = livingReceiptRows.OrderBy(item => item.coordinatorOrder).ToArray()
            };
            LivingTrafficBakeContract.WriteReceipt(livingTrafficReceipt);
            Require(File.Exists(AbsoluteAssetPath(LivingTrafficBakeContract.ReceiptPath) + ".meta"),
                "Living-traffic receipt was imported without a Unity .meta file.");
            Require(!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(LivingTrafficBakeContract.ReceiptPath)),
                "Living-traffic receipt has no resolvable Unity asset GUID.");
            AssetDatabase.SaveAssets();
            Require(EditorSceneManager.SaveScene(scene, ScenePath), "Unable to save production arena.");
            Require(!scene.isDirty, "Production scene remained dirty after save.");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var repeatMatches = string.IsNullOrEmpty(previousMappingDigest) ||
                                string.Equals(previousMappingDigest, mappingDigest, StringComparison.Ordinal);
            Require(repeatMatches, "Repeated bake changed the deterministic mapping receipt.");
            var livingTrafficRepeatMatches = string.IsNullOrEmpty(previousLivingTrafficDigest) ||
                                             string.Equals(previousLivingTrafficDigest,
                                                 livingTrafficReceipt.integritySha256,
                                                 StringComparison.Ordinal);
            Require(livingTrafficRepeatMatches,
                "Repeated bake changed the deterministic living-traffic receipt.");
            Debug.Log("PB DAPA PRODUCTION BAKE PASS\n" +
                      $"scene={ScenePath}\nexistingBodies={ExistingBodyCount}\nimportedBodies={ImportedBodyCount}" +
                      $"\ntotalBodies={ProductionBodyCount}\nmicroScenes={ProductionMicroSceneCount}" +
                      $"\nmaterialAdapters={AdapterBySource.Count}" +
                      $"\nvisualOuterApronDiameterMetres={VisualOuterApronDiameterMetres:R}" +
                      $"\nmappingSha256={mappingDigest}" +
                      $"\nrepeatMappingMatches={repeatMatches}\npreviousReceiptPresent={!string.IsNullOrEmpty(previousMappingDigest)}" +
                      $"\nlivingTrafficAgents={livingAgents.Count}" +
                      $"\nlivingTrafficReceiptSha256={livingTrafficReceipt.integritySha256}" +
                      $"\nlivingTrafficRepeatMatches={livingTrafficRepeatMatches}");
        }

        private static LivingBodyResult ConfigureLivingTrafficAgent(
            RuntimeCollectibleBody body,
            ProductionPlacementReceipt placement,
            ManifestRow row,
            LivingTrafficBakeContract.LivingTrafficRosterEntry rosterEntry,
            int coordinatorOrder)
        {
            Require(row.ordinal == rosterEntry.ordinal && row.packageId == rosterEntry.packageId &&
                    row.sourceGuid == rosterEntry.sourceGuid && row.sourceFile == rosterEntry.sourcePath &&
                    row.stableInstanceId == rosterEntry.stableInstanceId,
                "Frozen living-traffic identity differs from DAPA row: " + row.sourceGuid);
            var role = rosterEntry.role == "vehicle" ? LivingTrafficRole.Vehicle : LivingTrafficRole.Person;
            var visualPivot = body.transform.Find("VisualPivot");
            Require(visualPivot != null && visualPivot.parent == body.transform,
                "Living-traffic wrapper has no direct VisualPivot: " + row.sourceFile);
            var sourceVisual = visualPivot.Find("SourceVisual");
            Require(sourceVisual != null && sourceVisual.parent == visualPivot,
                "Living-traffic wrapper has no direct SourceVisual: " + row.sourceFile);
            var expectedVisualRig = LivingTrafficBakeContract.ExpectedVisualRig(rosterEntry);
            var motionResult = LivingTrafficMotionRigBaker.Configure(
                body.gameObject, visualPivot, sourceVisual, role, expectedVisualRig,
                placement.colliderDimensions);
            var agent = body.gameObject.AddComponent<LivingTrafficAgent>();
            agent.Configure(coordinatorOrder, role, body, body.Body, visualPivot, motionResult.rig);
            agent.ValidateOrThrow();

            var runtimeProfile = agent.Profile;
            var frozenProfile = LivingTrafficBakeContract.ProfileFor(rosterEntry.role);
            Require(Mathf.Abs(runtimeProfile.CruiseSpeed - frozenProfile.cruiseSpeed) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.FleeSpeed - frozenProfile.fleeSpeed) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.ThreatEdgeDistance - frozenProfile.threatEdgeDistance) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.ThreatMemorySeconds - frozenProfile.threatMemorySeconds) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.MaximumAcceleration - frozenProfile.acceleration) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.MaximumHeadingTurnDegreesPerSecond -
                              frozenProfile.turnDegreesPerSecond) <= PositionEpsilon &&
                    Mathf.Abs(runtimeProfile.ObstacleLookahead - frozenProfile.probeLookahead) <= PositionEpsilon &&
                    runtimeProfile.RewardOverrideHalfUnits == frozenProfile.rewardHalfUnits &&
                    Mathf.Abs(runtimeProfile.ExpectedMass - body.Body.mass) <= PositionEpsilon,
                "Runtime living-traffic profile differs from the frozen bake profile: " + row.sourceFile);
            EditorUtility.SetDirty(agent);

            return new LivingBodyResult(agent, new LivingTrafficBakeContract.LivingTrafficAgentReceipt
            {
                coordinatorOrder = coordinatorOrder,
                dapaOrdinal = row.ordinal,
                role = rosterEntry.role,
                packageId = row.packageId,
                sourceGuid = row.sourceGuid,
                sourcePath = row.sourceFile,
                stableInstanceId = row.stableInstanceId,
                wrapperPath = placement.wrapperPath,
                runtimeBodyPath = HierarchyPath(body.transform),
                rigidbodyPath = HierarchyPath(body.Body.transform),
                visualPivotPath = HierarchyPath(visualPivot),
                motionRigPath = HierarchyPath(motionResult.rig.transform),
                visualRig = motionResult.visualRig,
                motionVisualsPath = motionResult.motionVisuals == null
                    ? string.Empty
                    : HierarchyPath(motionResult.motionVisuals),
                wheelBindingCount = motionResult.rig.WheelBindingCount,
                frontWheelBindingCount = motionResult.rig.FrontWheelBindingCount,
                humanoidBoneBindingCount = motionResult.rig.HumanoidBoneBindingCount,
                cruiseSpeed = runtimeProfile.CruiseSpeed,
                fleeSpeed = runtimeProfile.FleeSpeed,
                threatEdgeDistance = runtimeProfile.ThreatEdgeDistance,
                threatMemorySeconds = runtimeProfile.ThreatMemorySeconds,
                acceleration = runtimeProfile.MaximumAcceleration,
                turnDegreesPerSecond = runtimeProfile.MaximumHeadingTurnDegreesPerSecond,
                probeLookahead = runtimeProfile.ObstacleLookahead,
                rewardHalfUnits = runtimeProfile.RewardOverrideHalfUnits,
                expectedMass = runtimeProfile.ExpectedMass
            });
        }

        private static void ConfigureVisualOuterApron(Scene scene)
        {
            var candidates = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Where(item => item.name == "LagoonDeep_Apron_VisualOnly" ||
                               item.name.StartsWith("LagoonDeep_Apron_", StringComparison.Ordinal) ||
                               item.name.StartsWith("DryOuterGround_", StringComparison.Ordinal))
                .ToArray();
            Require(candidates.Length == 1,
                $"Expected one visual-only outer apron; found {candidates.Length}.");
            var apron = candidates[0];
            var renderer = apron.GetComponent<Renderer>();
            Require(renderer != null && apron.GetComponent<Collider>() == null,
                "Outer apron must remain renderer-only and must not expand the playable support.");
            var lagoonMaterial = AssetDatabase.LoadAssetAtPath<Material>(VisualOuterApronMaterialPath);
            Require(lagoonMaterial != null, "Coastal perimeter material is missing.");
            apron.name = VisualOuterApronName;
            apron.localScale = new Vector3(VisualOuterApronLocalScale, apron.localScale.y,
                VisualOuterApronLocalScale);
            renderer.sharedMaterial = lagoonMaterial;
            EditorUtility.SetDirty(apron);
            EditorUtility.SetDirty(renderer);
        }

        private static BodyResult CreateBody(
            Scene scene,
            Transform routeRoot,
            ManifestRow row,
            PhysicsMaterial physicsMaterial,
            ICollection<PlacementObstacle> obstacles)
        {
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(row.sourceFile);
            Require(sourcePrefab != null, "Unable to load source prefab: " + row.sourceFile);
            Require(string.Equals(AssetDatabase.AssetPathToGUID(row.sourceFile), row.sourceGuid,
                    StringComparison.Ordinal), "Manifest GUID/path mismatch: " + row.sourceFile);

            var wrapper = new GameObject(row.wrapperName);
            wrapper.transform.SetParent(routeRoot, false);
            wrapper.transform.localPosition = Vector3.zero;
            wrapper.transform.localRotation = Quaternion.identity;
            wrapper.transform.localScale = Vector3.one;
            var visualPivot = CreateChild(wrapper.transform, "VisualPivot").transform;
            var sourceInstance = PrefabUtility.InstantiatePrefab(sourcePrefab, scene) as GameObject;
            Require(sourceInstance != null, "Unable to instantiate connected source prefab: " + row.sourceFile);
            sourceInstance.name = "SourceVisual";
            sourceInstance.transform.SetParent(visualPivot, false);
            sourceInstance.transform.localPosition = Vector3.zero;
            sourceInstance.transform.localRotation = Quaternion.Euler(row.sourceVisualLocalEuler);
            sourceInstance.transform.localScale = Vector3.one;
            PrefabUtility.RecordPrefabInstancePropertyModifications(sourceInstance.transform);

            ClearStaticFlags(sourceInstance);
            DisableVendorPhysics(sourceInstance);
            DisableUnsafeVendorBehaviours(sourceInstance);
            var materialMappings = ApplyCompatibleMaterialOverrides(sourceInstance);
            var sourceBounds = RendererBounds(sourceInstance.transform);
            var sourceDiameter = HorizontalDiagonal(sourceBounds.size);
            Require(sourceDiameter > 0.0001f && IsFinite(sourceDiameter),
                "Source prefab has no finite rendered XZ footprint: " + row.sourceFile);
            var uniformScale = row.targetCaptureDiameter / sourceDiameter;
            Require(uniformScale > 0.000001f && IsFinite(uniformScale),
                "Computed uniform scale is invalid: " + row.sourceFile);
            visualPivot.localScale = Vector3.one * uniformScale;
            Physics.SyncTransforms();
            var scaledBounds = RendererBounds(sourceInstance.transform);
            visualPivot.localPosition = new Vector3(
                visualPivot.localPosition.x - scaledBounds.center.x,
                visualPivot.localPosition.y - scaledBounds.min.y + row.visualLift,
                visualPivot.localPosition.z - scaledBounds.center.z);
            Physics.SyncTransforms();
            var normalizedBounds = RendererBounds(sourceInstance.transform);
            var dimensions = normalizedBounds.size;
            dimensions.x = Mathf.Max(dimensions.x, 0.02f);
            dimensions.y = Mathf.Max(dimensions.y, ColliderMinimumThickness);
            dimensions.z = Mathf.Max(dimensions.z, 0.02f);
            var effectiveSize = HorizontalDiagonal(dimensions);
            Require(Mathf.Abs(effectiveSize - row.targetCaptureDiameter) <= 0.0025f,
                $"Normalized diameter {effectiveSize:F6} differs from manifest target " +
                $"{row.targetCaptureDiameter:F6}: {row.sourceFile}");

            var box = wrapper.AddComponent<BoxCollider>();
            box.sharedMaterial = physicsMaterial;
            box.size = dimensions;
            box.center = new Vector3(0f, dimensions.y * 0.5f, 0f);
            box.isTrigger = false;

            var planned = new Vector2(row.position.x, row.position.z);
            var resolved = ResolvePlacement(row, planned, dimensions, obstacles);
            wrapper.transform.SetPositionAndRotation(
                new Vector3(resolved.x, SupportTopY, resolved.y),
                Quaternion.Euler(0f, row.yaw, 0f));
            Physics.SyncTransforms();

            var definition = CreateOrUpdateDefinition(row, dimensions, effectiveSize);
            var authoring = wrapper.AddComponent<CollectibleAuthoring>();
            authoring.definition = definition;
            var rigidbody = wrapper.AddComponent<Rigidbody>();
            rigidbody.mass = MassForTier(row.tier);
            rigidbody.useGravity = true;
            rigidbody.isKinematic = false;
            rigidbody.linearDamping = 0.18f;
            rigidbody.angularDamping = 0.48f;
            rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rigidbody.constraints = RigidbodyConstraints.None;
            var runtimeBody = wrapper.AddComponent<RuntimeCollectibleBody>();
            runtimeBody.Configure(row.stableInstanceId, CapturePolicy.PhysicalAperture, rigidbody, authoring);
            var marker = wrapper.AddComponent<DownloadedAssetPlacementMarker>();
            marker.Configure(row.ordinal, row.packageId, row.sourceGuid, row.sourceFile, sourcePrefab,
                row.routeMicroScene, row.artZone, row.placementRole, row.semanticCluster,
                row.compositionLayer, row.position, row.yaw, wrapper.transform.position,
                row.sourceVisualLocalEuler, row.visualLift, uniformScale, row.targetCaptureDiameter,
                normalizedBounds.size, materialMappings);

            obstacles.Add(new PlacementObstacle(resolved, effectiveSize * 0.5f + PlacementSafetyGap,
                row.stableInstanceId));
            var actualSourcePath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sourceInstance);
            Require(PrefabUtility.GetPrefabInstanceStatus(sourceInstance) == PrefabInstanceStatus.Connected &&
                    string.Equals(actualSourcePath, row.sourceFile, StringComparison.Ordinal),
                "Source instance lost its exact connected prefab identity: " + row.sourceFile);

            var receipt = new ProductionPlacementReceipt
            {
                ordinal = row.ordinal,
                packageId = row.packageId,
                sourceGuid = row.sourceGuid,
                sourcePath = row.sourceFile,
                connectedInstancePath = HierarchyPath(sourceInstance.transform),
                wrapperPath = HierarchyPath(wrapper.transform),
                stableInstanceId = row.stableInstanceId,
                routeMicroScene = row.routeMicroScene,
                groupSlot = row.groupSlot,
                artZone = row.artZone,
                placementRole = row.placementRole,
                semanticCluster = row.semanticCluster,
                compositionLayer = row.compositionLayer,
                manifestPosition = row.position,
                resolvedPosition = wrapper.transform.position,
                wrapperYaw = row.yaw,
                sourceVisualLocalEuler = row.sourceVisualLocalEuler,
                visualLift = row.visualLift,
                uniformScale = uniformScale,
                rendererDimensions = normalizedBounds.size,
                colliderDimensions = dimensions,
                tier = row.tier,
                mass = definition.mass,
                valueHalfUnits = definition.value,
                effectiveSize = definition.effectiveSize,
                requiredCaptureDiameter = definition.requiredCaptureDiameter,
                placementClearanceRadius = definition.placementClearanceRadius,
                definitionPath = AssetDatabase.GetAssetPath(definition),
                materialMappings = materialMappings,
                sourceColliderCount = sourceInstance.GetComponentsInChildren<Collider>(true).Length,
                sourceCollider2DCount = sourceInstance.GetComponentsInChildren<Collider2D>(true).Length,
                sourceRendererCount = sourceInstance.GetComponentsInChildren<Renderer>(true)
                    .Count(item => !(item is ParticleSystemRenderer)),
                connected = true
            };
            return new BodyResult(runtimeBody, receipt);
        }

        private static CollectibleDefinitionAsset CreateOrUpdateDefinition(
            ManifestRow row,
            Vector3 dimensions,
            float effectiveSize)
        {
            var path = DefinitionFolder + $"/PB_DAPA_{row.ordinal:000}_{row.sourceGuid.Substring(0, 8)}_Definition.asset";
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
            if (definition == null)
            {
                definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
                AssetDatabase.CreateAsset(definition, path);
            }
            definition.name = Path.GetFileNameWithoutExtension(path);
            definition.stableId = "dapa-def-" + row.ordinal.ToString("000", CultureInfo.InvariantCulture) + "-" +
                                  row.sourceGuid.Substring(0, 8);
            definition.collectibleClass = row.tier <= 2 ? CollectibleClass.Micro :
                row.tier <= 4 ? CollectibleClass.Structural : CollectibleClass.Huge;
            definition.tier = row.tier;
            definition.normalizedDimensions = dimensions;
            definition.mass = MassForTier(row.tier);
            definition.value = ValueForTier(row.tier);
            definition.semanticRole = row.placementRole;
            definition.semanticClass = Path.GetFileNameWithoutExtension(row.sourceFile);
            definition.hierarchyRank = row.tier;
            definition.effectiveSize = effectiveSize;
            definition.requiredCaptureDiameter = effectiveSize + 0.12f;
            definition.placementClearanceRadius = effectiveSize * 0.5f + 0.05f;
            definition.balanceRationale =
                "Live renderer bounds normalized to the frozen DAPA tier ladder; source geometry and materials preserved.";
            definition.wrapperPrefab = null;
            EditorUtility.SetDirty(definition);
            return definition;
        }

        private static float MassForTier(int tier)
        {
            return tier switch
            {
                1 => 0.8f,
                2 => 1.2f,
                3 => 2f,
                4 => 3.5f,
                5 => 6f,
                6 => 10f,
                7 => 16f,
                _ => throw new ArgumentOutOfRangeException(nameof(tier))
            };
        }

        private static int ValueForTier(int tier)
        {
            return tier switch
            {
                1 => 1,
                2 => 2,
                3 => 4,
                4 => 8,
                5 => 14,
                6 => 22,
                7 => 32,
                _ => throw new ArgumentOutOfRangeException(nameof(tier))
            };
        }

        private static Vector2 ResolvePlacement(
            ManifestRow row,
            Vector2 planned,
            Vector3 colliderSize,
            ICollection<PlacementObstacle> obstacles)
        {
            var candidateRadius = HorizontalDiagonal(colliderSize) * 0.5f + PlacementSafetyGap;
            if (PlacementIsClear(planned, row.yaw, colliderSize, candidateRadius, obstacles)) return planned;

            var seed = Convert.ToUInt32(row.sourceGuid.Substring(0, 8), 16);
            var startingAngle = seed % 360u * Mathf.Deg2Rad;
            const float radialStep = 0.25f;
            var rings = Mathf.CeilToInt(MaximumLocalRelaxation / radialStep);
            for (var ring = 1; ring <= rings; ring++)
            {
                var radius = ring * radialStep;
                var samples = Mathf.Max(16, Mathf.CeilToInt(2f * Mathf.PI * radius / 0.45f));
                for (var sample = 0; sample < samples; sample++)
                {
                    var angle = startingAngle + sample * 2f * Mathf.PI / samples;
                    var candidate = planned + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    if (PlacementIsClear(candidate, row.yaw, colliderSize, candidateRadius, obstacles))
                        return candidate;
                }
            }
            throw new InvalidOperationException(
                $"Unable to resolve {row.sourceFile} within {MaximumLocalRelaxation:F1}m of its authored route position.");
        }

        private static bool PlacementIsClear(
            Vector2 candidate,
            float yaw,
            Vector3 size,
            float radius,
            IEnumerable<PlacementObstacle> obstacles)
        {
            if (ProtectedSpawns.Any(spawn =>
                    Vector2.Distance(candidate, spawn) - radius < SpawnClearanceMetres - PositionEpsilon))
                return false;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var right = rotation * Vector3.right;
            var forward = rotation * Vector3.forward;
            var worldHalfX = Mathf.Abs(right.x) * size.x * 0.5f + Mathf.Abs(forward.x) * size.z * 0.5f;
            var worldHalfZ = Mathf.Abs(right.z) * size.x * 0.5f + Mathf.Abs(forward.z) * size.z * 0.5f;
            if (candidate.x + worldHalfX > SpawnSightline.xMin + PositionEpsilon &&
                candidate.x - worldHalfX < SpawnSightline.xMax - PositionEpsilon &&
                candidate.y + worldHalfZ > SpawnSightline.yMin + PositionEpsilon &&
                candidate.y - worldHalfZ < SpawnSightline.yMax - PositionEpsilon)
                return false;
            for (var x = -1; x <= 1; x += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var offset = rotation * new Vector3(x * size.x * 0.5f, 0f, z * size.z * 0.5f);
                if (!PointInsideBoundary(candidate + new Vector2(offset.x, offset.z))) return false;
            }
            foreach (var obstacle in obstacles)
            {
                var minimum = radius + obstacle.radius;
                if ((candidate - obstacle.position).sqrMagnitude < minimum * minimum - PositionEpsilon) return false;
            }
            return true;
        }

        private static bool PointInsideBoundary(Vector2 point)
        {
            for (var index = 0; index < Boundary.Length; index++)
            {
                var first = Boundary[index];
                var second = Boundary[(index + 1) % Boundary.Length];
                var edge = second - first;
                var relative = point - first;
                if (edge.x * relative.y - edge.y * relative.x < -PositionEpsilon) return false;
            }
            return true;
        }

        private static List<PlacementObstacle> CaptureExistingObstacles(
            IEnumerable<RuntimeCollectibleBody> preservedBodies)
        {
            Physics.SyncTransforms();
            var result = new List<PlacementObstacle>();
            foreach (var body in preservedBodies)
            foreach (var collider in body.GetComponentsInChildren<Collider>(true))
            {
                if (collider == null || !collider.enabled || collider.isTrigger) continue;
                var bounds = collider.bounds;
                result.Add(new PlacementObstacle(
                    new Vector2(bounds.center.x, bounds.center.z),
                    HorizontalDiagonal(bounds.size) * 0.5f + PlacementSafetyGap,
                    body.StableInstanceId));
            }
            return result;
        }

        private static void DisableVendorPhysics(GameObject sourceInstance)
        {
            Require(sourceInstance.GetComponentsInChildren<Rigidbody>(true).Length == 0,
                "Vendor source unexpectedly contains a Rigidbody: " + sourceInstance.name);
            foreach (var collider in sourceInstance.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
            }
            foreach (var collider in sourceInstance.GetComponentsInChildren<Collider2D>(true))
            {
                collider.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
            }
        }

        private static void DisableUnsafeVendorBehaviours(GameObject sourceInstance)
        {
            var missingScripts = sourceInstance.GetComponentsInChildren<Transform>(true)
                .Count(item => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject) > 0);
            Require(missingScripts == 0, "Vendor source contains a missing script: " + sourceInstance.name);
            var monoBehaviours = sourceInstance.GetComponentsInChildren<MonoBehaviour>(true)
                .Where(item => item != null).ToArray();
            Require(monoBehaviours.Length == 0,
                "Vendor source unexpectedly contains executable MonoBehaviour components: " + sourceInstance.name);
            foreach (var animator in sourceInstance.GetComponentsInChildren<Animator>(true))
            {
                if (animator.runtimeAnimatorController != null) continue;
                animator.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            }
        }

        private static void ClearStaticFlags(GameObject sourceInstance)
        {
            foreach (var transform in sourceInstance.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(transform.gameObject, 0);
        }

        private static string[] ApplyCompatibleMaterialOverrides(GameObject sourceInstance)
        {
            var mappings = new HashSet<string>(StringComparer.Ordinal);
            foreach (var renderer in sourceInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is ParticleSystemRenderer) continue;
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var index = 0; index < materials.Length; index++)
                {
                    var source = materials[index];
                    Require(source != null, "Vendor renderer contains a missing material: " + renderer.name);
                    var sourceKey = SourceObjectKey(source);
                    if (IsUrpCompatible(source))
                    {
                        mappings.Add(sourceKey + "=>SOURCE_URP");
                        continue;
                    }
                    var adapter = GetOrCreateAdapter(source, sourceKey);
                    materials[index] = adapter;
                    mappings.Add(sourceKey + "=>" + AssetDatabase.GetAssetPath(adapter));
                    changed = true;
                }
                if (!changed) continue;
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            return mappings.OrderBy(item => item, StringComparer.Ordinal).ToArray();
        }

        private static Material GetOrCreateAdapter(Material source, string sourceKey)
        {
            if (AdapterBySource.TryGetValue(sourceKey, out var cached)) return cached;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null, "Universal Render Pipeline/Lit shader is unavailable.");
            var path = AdapterFolder + "/PB_DAPA_MAT_" + sourceKey.Replace(':', '_') + ".mat";
            var adapter = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (adapter == null)
            {
                adapter = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(adapter, path);
            }
            adapter.shader = shader;
            var color = ReadColor(source);
            adapter.SetColor("_BaseColor", color);
            var textureProperty = source.HasProperty("_BaseMap") ? "_BaseMap" :
                source.HasProperty("_MainTex") ? "_MainTex" : string.Empty;
            if (string.IsNullOrEmpty(textureProperty))
            {
                adapter.SetTexture("_BaseMap", null);
            }
            else
            {
                adapter.SetTexture("_BaseMap", source.GetTexture(textureProperty));
                adapter.SetTextureScale("_BaseMap", source.GetTextureScale(textureProperty));
                adapter.SetTextureOffset("_BaseMap", source.GetTextureOffset(textureProperty));
            }
            adapter.SetFloat("_Metallic", ReadFloat(source, "_Metallic", 0f));
            adapter.SetFloat("_Smoothness", source.HasProperty("_Smoothness")
                ? source.GetFloat("_Smoothness")
                : ReadFloat(source, "_Glossiness", 0.5f));
            if (adapter.HasProperty("_EmissionColor"))
            {
                var emission = source.HasProperty("_EmissionColor")
                    ? source.GetColor("_EmissionColor")
                    : Color.black;
                adapter.SetColor("_EmissionColor", emission);
                if (source.HasProperty("_EmissionMap") && adapter.HasProperty("_EmissionMap"))
                    adapter.SetTexture("_EmissionMap", source.GetTexture("_EmissionMap"));
                if (emission.maxColorComponent > 0.001f) adapter.EnableKeyword("_EMISSION");
                else adapter.DisableKeyword("_EMISSION");
            }
            if (adapter.HasProperty("_AlphaClip"))
                adapter.SetFloat("_AlphaClip", ReadFloat(source, "_AlphaClip", 0f));
            if (adapter.HasProperty("_Cutoff"))
                adapter.SetFloat("_Cutoff", ReadFloat(source, "_Cutoff", 0.5f));
            ConfigureSurface(adapter, SourceUsesTransparency(source, color));
            adapter.enableInstancing = source.enableInstancing;
            EditorUtility.SetDirty(adapter);
            AssetDatabase.SaveAssetIfDirty(adapter);
            AdapterBySource.Add(sourceKey, adapter);
            return adapter;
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

        private static float ReadFloat(Material source, string property, float fallback)
        {
            return source.HasProperty(property) ? source.GetFloat(property) : fallback;
        }

        private static bool SourceUsesTransparency(Material source, Color color)
        {
            if (color.a < 0.999f) return true;
            if (source.HasProperty("_Surface") && source.GetFloat("_Surface") > 0.5f) return true;
            return source.HasProperty("_Mode") && source.GetFloat("_Mode") > 0.5f;
        }

        private static void ConfigureSurface(Material material, bool transparent)
        {
            material.SetFloat("_Surface", transparent ? 1f : 0f);
            if (transparent)
            {
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                material.SetOverrideTag("RenderType", "Opaque");
                material.SetFloat("_SrcBlend", (float)BlendMode.One);
                material.SetFloat("_DstBlend", (float)BlendMode.Zero);
                material.SetFloat("_ZWrite", 1f);
                material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = -1;
            }
        }

        private static Bounds RendererBounds(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(item => !(item is ParticleSystemRenderer) && item.enabled && item.gameObject.activeInHierarchy)
                .ToArray();
            Require(renderers.Length > 0, "No active renderer geometry found under " + root.name + ".");
            var result = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++) result.Encapsulate(renderers[index].bounds);
            Require(IsFinite(result.center) && IsFinite(result.size), "Renderer bounds are non-finite: " + root.name);
            return result;
        }

        private static PreservedBodyState[] CapturePreservedState(IEnumerable<RuntimeCollectibleBody> bodies)
        {
            return bodies.Select(body => new PreservedBodyState
            {
                body = body,
                stableId = body.StableInstanceId,
                parent = body.transform.parent,
                localPosition = body.transform.localPosition,
                localRotation = body.transform.localRotation,
                localScale = body.transform.localScale,
                active = body.gameObject.activeSelf
            }).ToArray();
        }

        private static void VerifyPreservedState(IEnumerable<PreservedBodyState> states)
        {
            foreach (var state in states)
            {
                Require(state.body != null && state.body.StableInstanceId == state.stableId &&
                        state.body.transform.parent == state.parent &&
                        Vector3.Distance(state.body.transform.localPosition, state.localPosition) <= PositionEpsilon &&
                        Quaternion.Angle(state.body.transform.localRotation, state.localRotation) <= 0.001f &&
                        Vector3.Distance(state.body.transform.localScale, state.localScale) <= PositionEpsilon &&
                        state.body.gameObject.activeSelf == state.active,
                    "Bake changed a preserved production body: " + state.stableId);
            }
        }

        private static ManifestRow[] ReadAndValidateManifest()
        {
            var rows = ParseCsv(File.ReadAllText(AbsoluteAssetPath(ManifestPath), Encoding.UTF8));
            Require(rows.Count == ImportedBodyCount + 1, "Level manifest must contain one header and 421 rows.");
            var header = Header(rows, "frozen level manifest");
            string Cell(IReadOnlyList<string> values, string name) =>
                CsvCell(values, header, name, "Frozen level manifest");

            var result = new List<ManifestRow>(ImportedBodyCount);
            for (var index = 1; index < rows.Count; index++)
            {
                var values = rows[index];
                Require(values.Count == header.Count && values.All(value => !string.IsNullOrEmpty(value)),
                    "Manifest row contains a blank or malformed cell: " + index);
                var plannedPath = Cell(values, "planned_scene_instance");
                var pathParts = plannedPath.Split('/');
                Require(pathParts.Length == 5 && pathParts[0] == GeneratedRootName &&
                        pathParts[4] == "SourceVisual", "Manifest planned instance path is malformed: " + plannedPath);
                result.Add(new ManifestRow
                {
                    ordinal = ParseInt(Cell(values, "ordinal")),
                    packageId = Cell(values, "package_id"),
                    sourceGuid = Cell(values, "source_prefab_guid"),
                    sourceFile = Cell(values, "source_file"),
                    plannedInstance = plannedPath,
                    wrapperName = pathParts[3],
                    stableInstanceId = Cell(values, "stable_instance_id"),
                    routeMicroScene = Cell(values, "route_micro_scene"),
                    artZone = Cell(values, "art_zone"),
                    placementRole = Cell(values, "placement_role"),
                    position = new Vector3(ParseFloat(Cell(values, "position_x")),
                        ParseFloat(Cell(values, "position_y")), ParseFloat(Cell(values, "position_z"))),
                    yaw = ParseFloat(Cell(values, "rotation_y")),
                    tier = ParseInt(Cell(values, "tier")),
                    targetCaptureDiameter = ParseFloat(Cell(values, "target_capture_diameter_m")),
                    previousUniformScale = ParseFloat(Cell(values, "uniform_scale")),
                    directInstanceCount = ParseInt(Cell(values, "direct_instance_count")),
                    excluded = bool.Parse(Cell(values, "excluded"))
                });
            }

            var levelRows = ParseCsv(File.ReadAllText(AbsoluteAssetPath(CorrectionLevelPlanPath), Encoding.UTF8));
            Require(levelRows.Count == ImportedBodyCount + 1,
                "Correction level plan must contain one header and 421 rows.");
            var levelHeader = Header(levelRows, "correction level plan");
            string LevelCell(IReadOnlyList<string> values, string name) =>
                CsvCell(values, levelHeader, name, "Correction level plan");
            for (var index = 1; index < levelRows.Count; index++)
            {
                var values = levelRows[index];
                Require(values.Count == levelHeader.Count && values.All(value => !string.IsNullOrEmpty(value)),
                    "Correction level-plan row contains a blank or malformed cell: " + index);
                var ordinal = ParseInt(LevelCell(values, "ordinal"));
                Require(ordinal == index, "Correction level-plan ordinals must be the exact 1..421 sequence.");
                var row = result[ordinal - 1];
                Require(LevelCell(values, "stable_instance_id") == row.stableInstanceId &&
                        LevelCell(values, "package_id") == row.packageId &&
                        LevelCell(values, "source_prefab_guid") == row.sourceGuid &&
                        LevelCell(values, "source_file") == row.sourceFile,
                    "Correction level-plan identity differs from frozen inventory at ordinal " + ordinal + ".");
                var connectedPath = LevelCell(values, "connected_instance_path");
                var pathParts = connectedPath.Split('/');
                Require(pathParts.Length == 6 && pathParts[0] == GeneratedRootName &&
                        pathParts[1] == row.packageId && pathParts[4] == "VisualPivot" &&
                        pathParts[5] == "SourceVisual" && pathParts[3] == row.wrapperName,
                    "Correction level-plan connected path is malformed: " + connectedPath);
                row.plannedInstance = connectedPath;
                row.routeMicroScene = LevelCell(values, "group_id");
                Require(pathParts[2] == row.routeMicroScene,
                    "Correction level-plan path/group mismatch: " + connectedPath);
                row.groupSlot = ParseInt(LevelCell(values, "group_slot"));
                row.artZone = LevelCell(values, "target_zone");
                row.routeSpine = LevelCell(values, "route_spine");
                row.placementRole = LevelCell(values, "cluster_id");
                row.compositionLayer = LevelCell(values, "composition_layer");
                row.levelPlanPosition = new Vector3(ParseFloat(LevelCell(values, "target_x")),
                    ParseFloat(LevelCell(values, "target_y")), ParseFloat(LevelCell(values, "target_z")));
                row.position = row.levelPlanPosition;
                row.yaw = ParseFloat(LevelCell(values, "target_wrapper_yaw_deg"));
                Require(Mathf.Abs(ParseFloat(LevelCell(values, "wrapper_pitch_deg"))) <= PositionEpsilon &&
                        Mathf.Abs(ParseFloat(LevelCell(values, "wrapper_roll_deg"))) <= PositionEpsilon,
                    "Correction level plan must keep wrapper pitch/roll at zero: " + ordinal);
                Require(Mathf.Abs(ParseFloat(LevelCell(values, "uniform_scale")) - row.previousUniformScale) <= 0.000001f,
                    "Correction level plan changed the frozen display scale: " + ordinal);
            }

            var assetRows = ParseCsv(File.ReadAllText(AbsoluteAssetPath(CorrectionAssetPlanPath), Encoding.UTF8));
            Require(assetRows.Count == ImportedBodyCount + 1,
                "Correction asset plan must contain one header and 421 rows.");
            var assetHeader = Header(assetRows, "correction asset plan");
            string AssetCell(IReadOnlyList<string> values, string name) =>
                CsvCell(values, assetHeader, name, "Correction asset plan");
            for (var index = 1; index < assetRows.Count; index++)
            {
                var values = assetRows[index];
                Require(values.Count == assetHeader.Count && values.All(value => !string.IsNullOrEmpty(value)),
                    "Correction asset-plan row contains a blank or malformed cell: " + index);
                var ordinal = ParseInt(AssetCell(values, "ordinal"));
                Require(ordinal == index && AssetCell(values, "dapa_id") == $"DAPA-{ordinal:000}",
                    "Correction asset-plan ordinals/IDs must be the exact 1..421 sequence.");
                var row = result[ordinal - 1];
                Require(AssetCell(values, "package_id") == row.packageId &&
                        AssetCell(values, "source_prefab_guid") == row.sourceGuid &&
                        AssetCell(values, "source_file") == row.sourceFile &&
                        ParseInt(AssetCell(values, "tier")) == row.tier &&
                        ParseInt(AssetCell(values, "direct_instance_required")) == 1 &&
                        !bool.Parse(AssetCell(values, "excluded")),
                    "Correction asset-plan identity/inclusion differs from frozen inventory at ordinal " + ordinal + ".");
                row.semanticCluster = AssetCell(values, "art_cluster");
                row.clusterRole = AssetCell(values, "cluster_role");
                row.sourceVisualLocalEuler = ParseVector3(AssetCell(values, "source_visual_local_euler_deg"));
                row.visualLift = ParseFloat(AssetCell(values, "visual_lift_m"));
                row.proofPriority = AssetCell(values, "proof_priority");
            }

            // The source-parity plan explicitly binds the intact launch composite to the service-yard pad.
            // This direct correction supersedes the stale far-west draft coordinate while retaining IMP-10 membership.
            var launchComposite = result[192];
            var launchPad = result[317];
            launchComposite.position = new Vector3(52.350f, SupportTopY, 40.725f);
            launchComposite.artZone = "East launch service yard / intact source launch diorama";
            var launchCompositeDistance = Vector2.Distance(
                new Vector2(launchComposite.position.x, launchComposite.position.z),
                new Vector2(launchPad.position.x, launchPad.position.z));
            Require(launchCompositeDistance >= 4f && launchCompositeDistance <= 6f,
                "DAPA-193 must remain 4-6 m from DAPA-318 launch pad.");

            // The reviewed production route must be independently clearable from a fresh session. The
            // authoritative plan's first 19 tier-1 bodies contribute 19 half-units, below the 30-half-unit
            // level-2 threshold, so its T2/T3/T4 capstones made a full IMP-01 cycle impossible without
            // abandoning the route. Keep every source, scale, orientation and semantic cluster unchanged,
            // but exchange those three placement/membership assignments with the three tier-1 tail bodies
            // of the urban road group. This preserves 1x22 + 19x21 while making the saved IMP-01 route a
            // continuous 22-body ordinary-controls cycle.
            ApplyPlayableImp01CycleCorrection(result);

            Require(result.Select(item => item.ordinal).SequenceEqual(Enumerable.Range(1, ImportedBodyCount)),
                "Manifest ordinals are not the exact 1..421 sequence.");
            Require(result.Select(item => item.sourceGuid).Distinct(StringComparer.Ordinal).Count() == ImportedBodyCount &&
                    result.Select(item => item.sourceFile).Distinct(StringComparer.Ordinal).Count() == ImportedBodyCount &&
                    result.Select(item => item.stableInstanceId).Distinct(StringComparer.Ordinal).Count() == ImportedBodyCount &&
                    result.Select(item => item.plannedInstance).Distinct(StringComparer.Ordinal).Count() == ImportedBodyCount,
                "Manifest direct identity is not globally one-to-one.");
            Require(result.All(item => item.directInstanceCount == 1 && !item.excluded),
                "Frozen manifest requires direct_instance_count=1 and EXCLUDED=0.");
            Require(result.All(item => Mathf.Abs(item.position.y - SupportTopY) <= PositionEpsilon),
                "Manifest wrapper Y must remain the production support top.");
            Require(result.Count(item => item.visualLift > PositionEpsilon) == 41 &&
                    result.Where(item => item.visualLift > PositionEpsilon)
                        .All(item => Mathf.Abs(item.visualLift - 0.020f) <= PositionEpsilon),
                "Correction asset plan must lift exactly 41 thin VisualPivots by 0.020 m.");
            Require(ApproximatelyEuler(result[316].sourceVisualLocalEuler, new Vector3(-90f, 0f, 0f)) &&
                    ApproximatelyEuler(result[317].sourceVisualLocalEuler, Vector3.zero) &&
                    ApproximatelyEuler(result[318].sourceVisualLocalEuler, new Vector3(-90f, 180f, 0f)) &&
                    ApproximatelyEuler(result[319].sourceVisualLocalEuler, new Vector3(-90f, 180f, 0f)) &&
                    result.Where(item => item.ordinal != 317 && item.ordinal != 319 && item.ordinal != 320)
                        .All(item => ApproximatelyEuler(item.sourceVisualLocalEuler, Vector3.zero)),
                "Correction asset-plan launch source orientations drifted.");
            Require(result.GroupBy(item => item.semanticCluster).Count() == 34 &&
                    result.Count(item => item.proofPriority == "P0") == 78 &&
                    result.Count(item => item.proofPriority == "P1") == 92 &&
                    result.Count(item => item.proofPriority == "P2") == 251,
                "Correction asset-plan semantic cluster/proof distribution drifted.");
            Require(result.All(item => item.tier >= 1 && item.tier <= 7 && item.targetCaptureDiameter > 0f),
                "Manifest contains an invalid tier or target diameter.");
            foreach (var package in Packages)
                Require(result.Count(item => item.packageId == package.id) == package.expectedPrefabCount,
                    package.id + " manifest count mismatch.");
            for (var route = 1; route <= ImportedMicroSceneCount; route++)
            {
                var id = $"IMP-{route:00}";
                var expected = route == 1 ? 22 : 21;
                Require(result.Count(item => item.routeMicroScene == id) == expected,
                    id + " receipt size mismatch.");
            }
            var tierDiameters = result.GroupBy(item => item.tier).OrderBy(group => group.Key)
                .Select(group => group.Select(item => item.targetCaptureDiameter).Distinct().Single()).ToArray();
            Require(tierDiameters.Length == 7 && tierDiameters.Zip(tierDiameters.Skip(1), (left, right) => right > left)
                        .All(value => value), "Manifest capture-diameter tier ladder is not strictly monotonic.");
            return result.ToArray();
        }

        private static void ApplyPlayableImp01CycleCorrection(IList<ManifestRow> rows)
        {
            Require(rows.Count == ImportedBodyCount, "Playable route correction requires the full inventory.");
            SwapPlacementAssignment(rows[0], rows[189]); // DAPA-001 <-> DAPA-190
            SwapPlacementAssignment(rows[1], rows[188]); // DAPA-002 <-> DAPA-189
            SwapPlacementAssignment(rows[2], rows[187]); // DAPA-003 <-> DAPA-188

            for (var ordinal = 4; ordinal <= 22; ordinal++) rows[ordinal - 1].groupSlot = ordinal - 3;
            rows[187].groupSlot = 20;
            rows[188].groupSlot = 21;
            rows[189].groupSlot = 22;
            rows[2].groupSlot = 19;
            rows[1].groupSlot = 20;
            rows[0].groupSlot = 21;

            foreach (var row in rows.Take(3).Concat(rows.Skip(187).Take(3)))
                row.plannedInstance = $"{GeneratedRootName}/{row.packageId}/{row.routeMicroScene}/" +
                                      $"{row.wrapperName}/VisualPivot/SourceVisual";

            var imp01 = rows.Where(item => item.routeMicroScene == "IMP-01")
                .OrderBy(item => item.groupSlot).ToArray();
            Require(imp01.Length == 22 && imp01.Select(item => item.groupSlot)
                        .SequenceEqual(Enumerable.Range(1, 22)) && imp01.All(item => item.tier == 1),
                "IMP-01 playable-cycle correction must resolve to 22 ordered tier-1 bodies.");
        }

        private static void SwapPlacementAssignment(ManifestRow left, ManifestRow right)
        {
            (left.routeMicroScene, right.routeMicroScene) = (right.routeMicroScene, left.routeMicroScene);
            (left.groupSlot, right.groupSlot) = (right.groupSlot, left.groupSlot);
            (left.artZone, right.artZone) = (right.artZone, left.artZone);
            (left.routeSpine, right.routeSpine) = (right.routeSpine, left.routeSpine);
            (left.placementRole, right.placementRole) = (right.placementRole, left.placementRole);
            (left.compositionLayer, right.compositionLayer) = (right.compositionLayer, left.compositionLayer);
            (left.levelPlanPosition, right.levelPlanPosition) = (right.levelPlanPosition, left.levelPlanPosition);
            (left.position, right.position) = (right.position, left.position);
            (left.yaw, right.yaw) = (right.yaw, left.yaw);
        }

        private static void ValidateAssetDatabaseInventory(IEnumerable<ManifestRow> rows)
        {
            var expectedPaths = rows.Select(item => item.sourceFile).ToHashSet(StringComparer.Ordinal);
            var actualPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var package in Packages)
            {
                Require(AssetDatabase.IsValidFolder(package.sourceRoot),
                    "Imported source root is missing: " + package.sourceRoot);
                var paths = AssetDatabase.FindAssets("t:Prefab", new[] { package.sourceRoot })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.Ordinal).ToArray();
                Require(paths.Length == package.expectedPrefabCount,
                    $"{package.id} contains {paths.Length} source prefabs; expected {package.expectedPrefabCount}.");
                foreach (var path in paths) Require(actualPaths.Add(path), "Duplicate source path: " + path);
            }
            Require(actualPaths.SetEquals(expectedPaths),
                "AssetDatabase source-prefab inventory differs from the frozen 421-row manifest.");
        }

        private static VendorPackageReceipt[] ValidateVendorTrees()
        {
            var receipts = new List<VendorPackageReceipt>(Packages.Length);
            foreach (var package in Packages)
            {
                var tree = VendorTreeDigest(package.vendorTreeRoot);
                Require(tree.fileCount == package.vendorDiskFileCount,
                    $"{package.id} vendor disk-file count {tree.fileCount} != {package.vendorDiskFileCount}.");
                Require(string.Equals(tree.sha256, package.vendorTreeSha256, StringComparison.Ordinal),
                    package.id + " vendor bytes differ from exact donor candidate 0bd3944.");
                receipts.Add(new VendorPackageReceipt
                {
                    packageId = package.id,
                    sourceRoot = package.sourceRoot,
                    pathnameRecords = package.pathnameRecords,
                    sourcePrefabCount = package.expectedPrefabCount,
                    cachedPackageBytes = package.cachedPackageBytes,
                    cachedPackageSha256 = package.cachedPackageSha256,
                    vendorDiskFileCount = tree.fileCount,
                    vendorTreeSha256 = tree.sha256,
                    byteIdenticalToDonorCandidate = true
                });
            }
            Require(receipts.Sum(item => item.pathnameRecords) == 1074,
                "Frozen package pathname-record total is not 1,074.");
            return receipts.ToArray();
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

        private static string MappingDigest(IEnumerable<ProductionPlacementReceipt> placements)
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
                    .Append(item.compositionLayer).Append('|')
                    .Append(FormatVector(item.resolvedPosition)).Append('|')
                    .Append(item.wrapperYaw.ToString("F6", CultureInfo.InvariantCulture)).Append('|')
                    .Append(FormatVector(item.sourceVisualLocalEuler)).Append('|')
                    .Append(item.visualLift.ToString("F6", CultureInfo.InvariantCulture)).Append('|')
                    .Append(item.uniformScale.ToString("F9", CultureInfo.InvariantCulture)).Append('|')
                    .Append(FormatVector(item.colliderDimensions)).Append('|').Append(item.definitionPath).Append('|')
                    .Append(string.Join(";", item.materialMappings ?? Array.Empty<string>())).Append('\n');
            }
            return Sha256(Encoding.UTF8.GetBytes(builder.ToString()));
        }

        private static string ReadPreviousMappingDigest()
        {
            var path = AbsoluteAssetPath(ReceiptPath);
            if (!File.Exists(path)) return string.Empty;
            try
            {
                var receipt = JsonUtility.FromJson<ProductionReceipt>(File.ReadAllText(path, Encoding.UTF8));
                if (receipt == null || receipt.correctionLevelPlanSha256 != CorrectionLevelPlanSha256 ||
                    receipt.correctionAssetPlanSha256 != CorrectionAssetPlanSha256 ||
                    receipt.bakeRecipeRevision != BakeRecipeRevision ||
                    receipt.imp01PlayableCyclePolicy != Imp01PlayableCyclePolicy)
                    return string.Empty;
                return receipt.mappingSha256 ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void WriteReceipt(ProductionReceipt receipt)
        {
            File.WriteAllText(AbsoluteAssetPath(ReceiptPath), JsonUtility.ToJson(receipt, true),
                new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ReceiptPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private static List<List<string>> ParseCsv(string text)
        {
            var rows = new List<List<string>>();
            var row = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            for (var index = 0; index < text.Length; index++)
            {
                var character = text[index];
                if (quoted)
                {
                    if (character == '"' && index + 1 < text.Length && text[index + 1] == '"')
                    {
                        cell.Append('"');
                        index++;
                    }
                    else if (character == '"') quoted = false;
                    else cell.Append(character);
                    continue;
                }
                if (character == '"') quoted = true;
                else if (character == ',')
                {
                    row.Add(cell.ToString());
                    cell.Clear();
                }
                else if (character == '\n' || character == '\r')
                {
                    if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                    row.Add(cell.ToString());
                    cell.Clear();
                    if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                    row = new List<string>();
                }
                else cell.Append(character);
            }
            Require(!quoted, "CSV ended inside a quoted cell.");
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                rows.Add(row);
            }
            return rows;
        }

        private static Dictionary<string, int> Header(IReadOnlyList<List<string>> rows, string label)
        {
            Require(rows.Count > 0 && rows[0].Count > 0, label + " has no header.");
            Require(rows[0].Distinct(StringComparer.Ordinal).Count() == rows[0].Count,
                label + " contains duplicate header names.");
            return rows[0].Select((value, index) => new { value, index })
                .ToDictionary(item => item.value, item => item.index, StringComparer.Ordinal);
        }

        private static string CsvCell(
            IReadOnlyList<string> values,
            IReadOnlyDictionary<string, int> header,
            string name,
            string label)
        {
            Require(header.TryGetValue(name, out var index) && index < values.Count,
                label + " is missing column " + name + ".");
            return values[index];
        }

        private static Vector3 ParseVector3(string value)
        {
            var parts = value.Split(',');
            Require(parts.Length == 3, "Expected a three-component vector: " + value);
            return new Vector3(ParseFloat(parts[0]), ParseFloat(parts[1]), ParseFloat(parts[2]));
        }

        private static bool ApproximatelyEuler(Vector3 actual, Vector3 expected) =>
            Mathf.Abs(Mathf.DeltaAngle(actual.x, expected.x)) <= PositionEpsilon &&
            Mathf.Abs(Mathf.DeltaAngle(actual.y, expected.y)) <= PositionEpsilon &&
            Mathf.Abs(Mathf.DeltaAngle(actual.z, expected.z)) <= PositionEpsilon;

        private static void SetObjectReferenceList(
            SerializedObject serializedObject,
            string propertyName,
            IReadOnlyList<RuntimeCollectibleBody> values)
        {
            var property = serializedObject.FindProperty(propertyName);
            Require(property != null && property.isArray, "Missing serialized list " + propertyName + ".");
            property.arraySize = values.Count;
            for (var index = 0; index < values.Count; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject CreateChild(Transform parent, string name)
        {
            var result = new GameObject(name);
            result.transform.SetParent(parent, false);
            return result;
        }

        private static void EnsureFolder(string folder)
        {
            Require(!string.IsNullOrEmpty(folder) && folder.StartsWith("Assets/", StringComparison.Ordinal),
                "Invalid project-owned folder: " + folder);
            var parts = folder.Split('/');
            var current = parts[0];
            for (var index = 1; index < parts.Length; index++)
            {
                var next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }

        private static string SourceObjectKey(UnityEngine.Object source)
        {
            Require(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out var guid, out long localId),
                "Unable to resolve source asset identity: " + source.name);
            return guid + ":" + localId;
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

        private static string FormatVector(Vector3 value)
        {
            return value.x.ToString("F6", CultureInfo.InvariantCulture) + "," +
                   value.y.ToString("F6", CultureInfo.InvariantCulture) + "," +
                   value.z.ToString("F6", CultureInfo.InvariantCulture);
        }

        private static float HorizontalDiagonal(Vector3 size) =>
            Mathf.Sqrt(size.x * size.x + size.z * size.z);

        private static int ParseInt(string value) =>
            int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

        private static float ParseFloat(string value) =>
            float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static string AbsoluteAssetPath(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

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

        private sealed class PackageDefinition
        {
            public readonly string id;
            public readonly string sourceRoot;
            public readonly string vendorTreeRoot;
            public readonly int expectedPrefabCount;
            public readonly int pathnameRecords;
            public readonly int cachedPackageBytes;
            public readonly string cachedPackageSha256;
            public readonly int vendorDiskFileCount;
            public readonly string vendorTreeSha256;

            public PackageDefinition(
                string id,
                string sourceRoot,
                string vendorTreeRoot,
                int expectedPrefabCount,
                int pathnameRecords,
                int cachedPackageBytes,
                string cachedPackageSha256,
                int vendorDiskFileCount,
                string vendorTreeSha256)
            {
                this.id = id;
                this.sourceRoot = sourceRoot;
                this.vendorTreeRoot = vendorTreeRoot;
                this.expectedPrefabCount = expectedPrefabCount;
                this.pathnameRecords = pathnameRecords;
                this.cachedPackageBytes = cachedPackageBytes;
                this.cachedPackageSha256 = cachedPackageSha256;
                this.vendorDiskFileCount = vendorDiskFileCount;
                this.vendorTreeSha256 = vendorTreeSha256;
            }
        }

        private sealed class ManifestRow
        {
            public int ordinal;
            public string packageId;
            public string sourceGuid;
            public string sourceFile;
            public string plannedInstance;
            public string wrapperName;
            public string stableInstanceId;
            public string routeMicroScene;
            public string artZone;
            public string placementRole;
            public string semanticCluster;
            public string clusterRole;
            public string compositionLayer;
            public string routeSpine;
            public int groupSlot;
            public Vector3 levelPlanPosition;
            public Vector3 position;
            public float yaw;
            public Vector3 sourceVisualLocalEuler;
            public float visualLift;
            public string proofPriority;
            public int tier;
            public float targetCaptureDiameter;
            public float previousUniformScale;
            public int directInstanceCount;
            public bool excluded;
        }

        private readonly struct PlacementObstacle
        {
            public readonly Vector2 position;
            public readonly float radius;
            public readonly string id;

            public PlacementObstacle(Vector2 position, float radius, string id)
            {
                this.position = position;
                this.radius = radius;
                this.id = id;
            }
        }

        private readonly struct BodyResult
        {
            public readonly RuntimeCollectibleBody body;
            public readonly ProductionPlacementReceipt receipt;

            public BodyResult(RuntimeCollectibleBody body, ProductionPlacementReceipt receipt)
            {
                this.body = body;
                this.receipt = receipt;
            }
        }

        private readonly struct LivingBodyResult
        {
            public readonly LivingTrafficAgent agent;
            public readonly LivingTrafficBakeContract.LivingTrafficAgentReceipt receipt;

            public LivingBodyResult(
                LivingTrafficAgent agent,
                LivingTrafficBakeContract.LivingTrafficAgentReceipt receipt)
            {
                this.agent = agent;
                this.receipt = receipt;
            }
        }

        private sealed class PreservedBodyState
        {
            public RuntimeCollectibleBody body;
            public string stableId;
            public Transform parent;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
            public bool active;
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

        [Serializable]
        internal sealed class ProductionReceipt
        {
            public string schema;
            public string scene;
            public string manifestSha256;
            public string riskManifestSha256;
            public string correctionLevelPlanSha256;
            public string correctionAssetPlanSha256;
            public string generatedRoot;
            public int existingBodyCount;
            public int importedBodyCount;
            public int productionBodyCount;
            public int existingMicroSceneCount;
            public int importedMicroSceneCount;
            public int productionMicroSceneCount;
            public int materialAdapterCount;
            public float visualOuterApronDiameterMetres;
            public string bakeRecipeRevision;
            public string imp01PlayableCyclePolicy;
            public string mappingSha256;
            public VendorPackageReceipt[] vendorPackages;
            public ProductionPlacementReceipt[] placements;
        }

        [Serializable]
        internal sealed class VendorPackageReceipt
        {
            public string packageId;
            public string sourceRoot;
            public int pathnameRecords;
            public int sourcePrefabCount;
            public int cachedPackageBytes;
            public string cachedPackageSha256;
            public int vendorDiskFileCount;
            public string vendorTreeSha256;
            public bool byteIdenticalToDonorCandidate;
        }

        [Serializable]
        internal sealed class ProductionPlacementReceipt
        {
            public int ordinal;
            public string packageId;
            public string sourceGuid;
            public string sourcePath;
            public string connectedInstancePath;
            public string wrapperPath;
            public string stableInstanceId;
            public string routeMicroScene;
            public int groupSlot;
            public string artZone;
            public string placementRole;
            public string semanticCluster;
            public string compositionLayer;
            public Vector3 manifestPosition;
            public Vector3 resolvedPosition;
            public float wrapperYaw;
            public Vector3 sourceVisualLocalEuler;
            public float visualLift;
            public float uniformScale;
            public Vector3 rendererDimensions;
            public Vector3 colliderDimensions;
            public int tier;
            public float mass;
            public int valueHalfUnits;
            public float effectiveSize;
            public float requiredCaptureDiameter;
            public float placementClearanceRadius;
            public string definitionPath;
            public string[] materialMappings;
            public int sourceColliderCount;
            public int sourceCollider2DCount;
            public int sourceRendererCount;
            public bool connected;
        }
    }
}
