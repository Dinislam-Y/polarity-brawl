using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>Permanent saved-state proof for the complete 215-body production scale and balance contract.</summary>
    internal static class ProductionScaleAuditValidator
    {
        private const string OutputFolderRelative =
            "../../docs/release-candidate/evidence/production-body-audit";
        private const string BaselineFileName = "PB_Production_Body_Baseline_v2.json";
        private const string MatrixFileName = "PB_Production_Body_Audit_Matrix.json";
        private const float BoundsTolerance = 0.025f;
        private const float GroundTolerance = 0.01f;
        private const float SavedLayoutMargin = 0.075f;

        internal static void ValidateAndWrite(
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyList<ArenaMicroScene> microScenes,
            float supportTop,
            List<string> evidence)
        {
            Require(bodies != null && bodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount,
                "Production balance audit requires exactly 215 saved bodies.");
            Require(bodies.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count() == bodies.Count,
                "Production balance audit stable ids are not one-to-one.");
            var groupIds = microScenes.SelectMany(group => group.Bodies.Select(body => new { body, group.ClusterId }))
                .ToDictionary(item => item.body, item => item.ClusterId);
            Require(groupIds.Count == bodies.Count && bodies.All(groupIds.ContainsKey),
                "Production balance audit group receipt is not one-to-one with the 215 bodies.");

            var baseline = LoadBaseline();
            var baselineById = baseline.rows.ToDictionary(row => row.stableInstanceId, StringComparer.Ordinal);
            Require(baselineById.Count == bodies.Count && bodies.All(body => baselineById.ContainsKey(body.StableInstanceId)),
                "Production baseline stable-id set differs from the saved scene.");

            var definitionAudits = BuildDefinitionAudits(bodies, supportTop);
            Require(definitionAudits.Count == 170, $"Production scene resolves to {definitionAudits.Count} definitions, expected 170.");
            ValidateNoEqualSizeAcrossDifferentSemanticClasses(definitionAudits);
            ValidateGlobalMonotonicBalance(definitionAudits);
            ValidateDevelopmentFamilies(definitionAudits);
            ValidateExactHierarchyAnchors(definitionAudits);
            ValidateSavedLayout(bodies);
            var progression = ValidateProgression(bodies);

            var rows = bodies.OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).Select(body =>
            {
                var definition = body.Collectible.definition;
                var audit = definitionAudits[definition];
                var baselineRow = baselineById[body.StableInstanceId];
                var worldRendererBounds = CombinedRendererBounds(body.gameObject);
                var worldColliderBounds = CombinedColliderBounds(body.gameObject);
                var placementDisplacement = HorizontalDistance(body.transform.position, baselineRow.authoredPosition);
                var baselineEffective = Mathf.Max(baselineRow.authoredXzDiagonal, baselineRow.colliderXzDiagonal);
                if (body.StableInstanceId == "ferris-east-01")
                {
                    var baselineVisualDiagonal = XzDiagonal(baselineRow.rendererBounds.size);
                    baselineEffective = Mathf.Max(baselineEffective, baselineVisualDiagonal);
                }
                Require(baselineEffective > 0.001f, body.StableInstanceId + " has no measurable baseline size.");
                var receipt = body.GetComponentsInChildren<CuratedSourceReceipt>(true).SingleOrDefault();
                return new ProductionBodyAuditRow
                {
                    stableInstanceId = body.StableInstanceId,
                    groupId = groupIds[body],
                    definitionId = definition.stableId,
                    definitionAssetPath = Normalize(AssetDatabase.GetAssetPath(definition)),
                    wrapperPrefabPath = Normalize(AssetDatabase.GetAssetPath(definition.wrapperPrefab)),
                    scenePrefabPath = Normalize(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject)),
                    curated = receipt != null,
                    provider = receipt == null ? audit.provider : receipt.Provider,
                    sourceAssetPath = audit.sourcePath,
                    sourceAssetExists = AssetDatabase.LoadMainAssetAtPath(audit.sourcePath) != null,
                    semanticClass = audit.profile.semanticClass,
                    hierarchyRank = audit.profile.hierarchyRank,
                    baselineWorldRendererBounds = baselineRow.rendererBounds,
                    baselineWorldColliderBounds = baselineRow.colliderBounds,
                    baselineEffectiveSize = baselineEffective,
                    currentWorldRendererBounds = BoundsRecord.From(worldRendererBounds),
                    currentWorldColliderBounds = BoundsRecord.From(worldColliderBounds),
                    currentRootSpaceRendererBounds = BoundsRecord.From(audit.localRendererBounds),
                    currentRootSpaceColliderBounds = BoundsRecord.From(audit.localColliderBounds),
                    wrapperRootSpaceRendererBounds = BoundsRecord.From(audit.wrapperRendererBounds),
                    wrapperRootSpaceColliderBounds = BoundsRecord.From(audit.wrapperColliderBounds),
                    gameplayPrefabRootSpaceRendererBounds = BoundsRecord.From(audit.gameplayRendererBounds),
                    gameplayPrefabRootSpaceColliderBounds = BoundsRecord.From(audit.gameplayColliderBounds),
                    exactWrapperGameplaySceneConsistencyPass = true,
                    targetDimensions = VectorRecord.From(definition.normalizedDimensions),
                    targetEffectiveSize = audit.profile.effectiveSize,
                    uniformScaleFactorFromBaseline = audit.profile.effectiveSize / baselineEffective,
                    tier = definition.tier,
                    mass = body.Body.mass,
                    valueHalfUnits = body.ValueHalfUnits,
                    points = body.ValueHalfUnits * 0.5f,
                    requiredCaptureDiameter = body.RequiredCaptureDiameter,
                    placementClearanceRadius = body.PlacementClearanceRadius,
                    authoredPosition = VectorRecord.From(body.transform.position),
                    authoredYawDegrees = body.transform.eulerAngles.y,
                    placementChangedFromBaseline = placementDisplacement > 0.01f,
                    placementDisplacement = placementDisplacement,
                    boundaryEdgeClearance = baselineRow.stableInstanceId == body.StableInstanceId
                        ? ColliderBoundaryClearance(body)
                        : float.NaN,
                    developmentFamily = audit.profile.developmentFamily,
                    developmentLevel = audit.profile.developmentLevel,
                    rationale = audit.profile.rationale
                };
            }).ToArray();

            Require(rows.Length == 215 && rows.Select(row => row.stableInstanceId)
                    .Distinct(StringComparer.Ordinal).Count() == 215,
                "Production audit matrix does not contain every stable id exactly once.");
            Require(rows.Select(row => row.definitionId).Distinct(StringComparer.Ordinal).Count() == 170,
                "Production audit matrix does not contain the exact 170 definition combinations.");
            Require(rows.All(row => !string.IsNullOrWhiteSpace(row.sourceAssetPath)),
                "Production audit matrix contains a body without a validated source asset path.");
            Require(rows.All(row => row.sourceAssetExists),
                "Production audit matrix contains a body whose resolved source asset does not exist.");
            Require(rows.Count(row => row.curated) == 155 &&
                    rows.Count(row => row.curated && string.Equals(row.provider, "Quaternius", StringComparison.OrdinalIgnoreCase)) == 88 &&
                    rows.Count(row => row.curated && string.Equals(row.provider, "Yughues", StringComparison.OrdinalIgnoreCase)) == 67,
                "Production audit matrix curated receipt split is not 155 = 88 + 67.");

            var report = new ProductionBodyAuditReport
            {
                schema = "pb-production-body-audit-matrix-v1",
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                scene = ReleaseCandidateValidationRunner.ScenePath,
                automatedPass = true,
                productionBodyCount = rows.Length,
                uniqueDefinitionCount = rows.Select(row => row.definitionId).Distinct(StringComparer.Ordinal).Count(),
                curatedReceiptCount = rows.Count(row => row.curated),
                quaterniusReceiptCount = rows.Count(row => row.curated && string.Equals(row.provider, "Quaternius", StringComparison.OrdinalIgnoreCase)),
                yughuesReceiptCount = rows.Count(row => row.curated && string.Equals(row.provider, "Yughues", StringComparison.OrdinalIgnoreCase)),
                stableIdDuplicateCount = rows.Length - rows.Select(row => row.stableInstanceId).Distinct(StringComparer.Ordinal).Count(),
                minimumDevelopmentRatio = ProductionBalanceCatalog.MinimumDevelopmentRatio,
                hierarchyContract =
                    "ground decor < bench/small crate < table/large crate < small hut < HouseSmall < HouseLarge < windmill/watchtower < castle/town-center/wonder/Ferris",
                progression = progression,
                rows = rows
            };
            var outputFolder = OutputFolder();
            Directory.CreateDirectory(outputFolder);
            var path = Path.Combine(outputFolder, MatrixFileName);
            File.WriteAllText(path, JsonUtility.ToJson(report, true));
            var roundTrip = JsonUtility.FromJson<ProductionBodyAuditReport>(File.ReadAllText(path));
            Require(roundTrip != null && roundTrip.automatedPass && roundTrip.rows != null &&
                    roundTrip.rows.Length == 215 && roundTrip.rows.Select(row => row.stableInstanceId)
                        .Distinct(StringComparer.Ordinal).Count() == 215,
                "Saved production audit matrix failed its 215-row round trip.");
            evidence?.Add($"Production scale audit: 215/215 bodies, 170/170 definition combinations, 155 curated receipts, semantic hierarchy and 1.25x development contract at {path}");
        }

        private static Dictionary<CollectibleDefinitionAsset, DefinitionAudit> BuildDefinitionAudits(
            IEnumerable<RuntimeCollectibleBody> bodies,
            float supportTop)
        {
            var result = new Dictionary<CollectibleDefinitionAsset, DefinitionAudit>();
            var measurements = bodies.GroupBy(body => body.Collectible.definition).Select(group =>
            {
                var definition = group.Key;
                Require(definition != null, "Production body has no definition.");
                var sourcePath = ResolveSourcePath(definition, group);
                var profile = ProductionBalanceCatalog.Resolve(definition.stableId, sourcePath);
                var representative = group.First();
                var gameplayPrefabPath = Normalize(
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(representative.gameObject));
                var gameplayPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(gameplayPrefabPath);
                Require(gameplayPrefab != null,
                    definition.stableId + " has no saved gameplay prefab at " + gameplayPrefabPath + ".");
                Require(definition.wrapperPrefab != null,
                    definition.stableId + " has no saved definition wrapper prefab.");
                var localRendererBounds = ExactRendererBoundsInRootSpace(representative.gameObject);
                var localColliderBounds = ExactColliderBoundsInRootSpace(representative.gameObject);
                var actualEffective = Mathf.Max(XzDiagonal(localRendererBounds.size), XzDiagonal(localColliderBounds.size));
                return new
                {
                    definition,
                    sourcePath,
                    profile,
                    bodies = group.ToArray(),
                    gameplayPrefabPath,
                    localRendererBounds,
                    localColliderBounds,
                    wrapperRendererBounds = ExactRendererBoundsInRootSpace(definition.wrapperPrefab),
                    wrapperColliderBounds = ExactColliderBoundsInRootSpace(definition.wrapperPrefab),
                    gameplayRendererBounds = ExactRendererBoundsInRootSpace(gameplayPrefab),
                    gameplayColliderBounds = ExactColliderBoundsInRootSpace(gameplayPrefab),
                    actualEffective
                };
            }).ToArray();

            var exactPreflightFailures = new List<string>();
            foreach (var item in measurements)
            {
                if (!BoundsMatch(item.wrapperRendererBounds, item.gameplayRendererBounds) ||
                    !BoundsMatch(item.gameplayRendererBounds, item.localRendererBounds))
                    exactPreflightFailures.Add(
                        $"{item.definition.stableId}: renderer wrapper/gameplay/scene mismatch; " +
                        $"wrapper={FormatBounds(item.wrapperRendererBounds)}, " +
                        $"gameplay={FormatBounds(item.gameplayRendererBounds)}, " +
                        $"scene={FormatBounds(item.localRendererBounds)}, gameplayPath={item.gameplayPrefabPath}");
                if (!BoundsMatch(item.wrapperColliderBounds, item.gameplayColliderBounds) ||
                    !BoundsMatch(item.gameplayColliderBounds, item.localColliderBounds))
                    exactPreflightFailures.Add(
                        $"{item.definition.stableId}: collider wrapper/gameplay/scene mismatch; " +
                        $"wrapper={FormatBounds(item.wrapperColliderBounds)}, " +
                        $"gameplay={FormatBounds(item.gameplayColliderBounds)}, " +
                        $"scene={FormatBounds(item.localColliderBounds)}, gameplayPath={item.gameplayPrefabPath}");
                if (Mathf.Abs(item.actualEffective - item.profile.effectiveSize) > BoundsTolerance)
                    exactPreflightFailures.Add(
                        $"{item.definition.stableId}: exact effective={item.actualEffective:F6}m, " +
                        $"target={item.profile.effectiveSize:F6}m, " +
                        $"renderer={FormatBounds(item.localRendererBounds)}, " +
                        $"collider={FormatBounds(item.localColliderBounds)}");
                var physicalDimensions = PhysicalDimensions(item.localRendererBounds, item.localColliderBounds);
                if (Vector3.Distance(item.definition.normalizedDimensions, physicalDimensions) > 0.04f)
                    exactPreflightFailures.Add(
                        $"{item.definition.stableId}: definition dimensions {item.definition.normalizedDimensions} " +
                        $"do not match exact physical dimensions {physicalDimensions}.");
            }
            Require(exactPreflightFailures.Count == 0,
                "Exact 170-definition wrapper/gameplay/scene consistency preflight failed:\n" +
                string.Join("\n", exactPreflightFailures));

            foreach (var measurement in measurements)
            {
                var definition = measurement.definition;
                var sourcePath = measurement.sourcePath;
                var profile = measurement.profile;
                var localRendererBounds = measurement.localRendererBounds;
                var localColliderBounds = measurement.localColliderBounds;
                var actualEffective = measurement.actualEffective;

                Require(string.Equals(definition.semanticClass, profile.semanticClass, StringComparison.Ordinal) &&
                        definition.hierarchyRank == profile.hierarchyRank &&
                        Mathf.Abs(definition.effectiveSize - profile.effectiveSize) <= BoundsTolerance &&
                        definition.tier == profile.tier && definition.value == profile.valueHalfUnits &&
                        Mathf.Abs(definition.mass - profile.mass) <= 0.01f &&
                        Mathf.Abs(definition.requiredCaptureDiameter - profile.requiredCaptureDiameter) <= 0.001f &&
                        Mathf.Abs(definition.placementClearanceRadius - profile.placementClearanceRadius) <= 0.001f &&
                        string.Equals(definition.balanceRationale, profile.rationale, StringComparison.Ordinal),
                    definition.stableId + " definition does not match the semantic production catalog.");
                Require(Mathf.Abs(actualEffective - profile.effectiveSize) <= BoundsTolerance,
                    $"{definition.stableId} measured effective size is {actualEffective:F3}m, target {profile.effectiveSize:F3}m.");
                var physicalDimensions = PhysicalDimensions(localRendererBounds, localColliderBounds);
                Require(Vector3.Distance(definition.normalizedDimensions, physicalDimensions) <= 0.04f,
                    $"{definition.stableId} target dimensions do not match saved physical bounds: " +
                    $"{definition.normalizedDimensions}/{physicalDimensions} " +
                    $"(renderer={localRendererBounds.size}, collider={localColliderBounds.size}).");
                Require(profile.requiredCaptureDiameter + 0.001f >= actualEffective + ProductionBalanceCatalog.CaptureMargin,
                    definition.stableId + " capture requirement is smaller than measured footprint plus margin.");
                Require(profile.placementClearanceRadius + 0.001f >=
                        actualEffective * 0.5f + ProductionBalanceCatalog.PlacementMargin,
                    definition.stableId + " placement clearance is smaller than the measured footprint radius.");
                Require(profile.requiredCaptureDiameter <=
                        GrowthCurve.DiameterForAuthoredTier(profile.tier) * RuntimeCollectibleBody.CaptureFitClearanceRatio + 0.0001f,
                    definition.stableId + " does not fit its authored tier through the ordinary capture rule.");
                foreach (var body in measurement.bodies)
                {
                    Require(body.RequiredCaptureDiameterOverride == 0f,
                        body.StableInstanceId + " carries a forbidden instance capture override.");
                    Require(Mathf.Abs(body.Body.mass - profile.mass) <= 0.01f &&
                            body.ValueHalfUnits == profile.valueHalfUnits &&
                            body.IsCaptureEligible(GrowthCurve.DiameterForAuthoredTier(profile.tier)),
                        body.StableInstanceId + " runtime mass/value/tier eligibility drifted from its definition.");
                    var rendererBounds = CombinedRendererBounds(body.gameObject);
                    var colliderBounds = CombinedColliderBounds(body.gameObject);
                    Require(Mathf.Abs(rendererBounds.min.y - supportTop) <= GroundTolerance,
                        $"{body.StableInstanceId} renderer is floating/buried by {rendererBounds.min.y - supportTop:F4}m.");
                    Require(Mathf.Abs(colliderBounds.min.y - supportTop) <= GroundTolerance,
                        $"{body.StableInstanceId} collider is floating/buried by {colliderBounds.min.y - supportTop:F4}m.");
                }
                var provider = ProviderForSourcePath(sourcePath);
                result.Add(definition, new DefinitionAudit(
                    profile, sourcePath, provider, localRendererBounds, localColliderBounds,
                    measurement.wrapperRendererBounds, measurement.wrapperColliderBounds,
                    measurement.gameplayRendererBounds, measurement.gameplayColliderBounds));
            }
            return result;
        }

        /// <summary>
        /// Resolves the real model source for every production definition. Some legacy definitions put a
        /// receipt on only one of several scene instances, while older project-authored wrappers have no
        /// receipt at all. The only allowed fallback is the single mesh asset path actually rendered by all
        /// sibling instances and by the saved wrapper prefab.
        /// </summary>
        internal static string ResolveSourcePath(
            CollectibleDefinitionAsset definition,
            IEnumerable<RuntimeCollectibleBody> definitionBodies)
        {
            Require(definition != null, "Cannot resolve a source for a null production definition.");
            var bodies = definitionBodies?.Where(body => body != null).ToArray() ?? Array.Empty<RuntimeCollectibleBody>();
            Require(bodies.Length > 0, definition.stableId + " has no production body instances.");
            Require(bodies.All(body => body.Collectible != null && body.Collectible.definition == definition),
                definition.stableId + " source resolver received a body from another definition.");

            var receipts = bodies.SelectMany(body => body.GetComponentsInChildren<CuratedSourceReceipt>(true))
                .Select(receipt => Normalize(receipt.SourceAssetPath)).ToArray();
            Require(receipts.All(path => !string.IsNullOrWhiteSpace(path)),
                definition.stableId + " contains an empty curated source receipt.");
            var receiptPaths = receipts.Distinct(StringComparer.Ordinal).ToArray();
            Require(receiptPaths.Length <= 1,
                definition.stableId + " resolves to multiple curated source paths: " + string.Join(", ", receiptPaths));

            var rendererPathsByBody = bodies.ToDictionary(
                body => body,
                body => RendererMeshAssetPaths(body.gameObject));
            foreach (var pair in rendererPathsByBody)
                Require(pair.Value.Length > 0,
                    pair.Key.StableInstanceId + " has no real Renderer mesh asset path.");
            var actualPaths = rendererPathsByBody.Values.SelectMany(paths => paths)
                .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();

            string sourcePath;
            if (receiptPaths.Length == 1)
            {
                sourcePath = receiptPaths[0];
            }
            else
            {
                Require(actualPaths.Length == 1,
                    definition.stableId + " has no receipt and does not resolve to one unique rendered mesh asset: " +
                    string.Join(", ", actualPaths));
                sourcePath = actualPaths[0];
            }

            Require(!string.IsNullOrWhiteSpace(sourcePath),
                definition.stableId + " resolved an empty source asset path.");
            Require(AssetDatabase.LoadMainAssetAtPath(sourcePath) != null,
                definition.stableId + " resolved a source path that does not exist in AssetDatabase: " + sourcePath);
            foreach (var pair in rendererPathsByBody)
                Require(pair.Value.Contains(sourcePath, StringComparer.Ordinal),
                    pair.Key.StableInstanceId + " does not render its definition source " + sourcePath + ".");

            Require(definition.wrapperPrefab != null, definition.stableId + " has no wrapper prefab.");
            var wrapperPaths = RendererMeshAssetPaths(definition.wrapperPrefab);
            Require(wrapperPaths.Contains(sourcePath, StringComparer.Ordinal),
                definition.stableId + " wrapper prefab does not render its resolved source " + sourcePath + ".");
            return sourcePath;
        }

        private static string[] RendererMeshAssetPaths(GameObject root)
        {
            return root.GetComponentsInChildren<Renderer>(true)
                .Select(RendererMeshAssetPath)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        private static string RendererMeshAssetPath(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
                return Normalize(AssetDatabase.GetAssetPath(skinned.sharedMesh));
            var filter = renderer == null ? null : renderer.GetComponent<MeshFilter>();
            return Normalize(AssetDatabase.GetAssetPath(filter == null ? null : filter.sharedMesh));
        }

        private static string ProviderForSourcePath(string sourcePath)
        {
            if (sourcePath.Contains("QuaterniusFantasyRTS", StringComparison.Ordinal)) return "Quaternius";
            if (sourcePath.Contains("YughuesPlants2", StringComparison.Ordinal)) return "Yughues";
            if (sourcePath.Contains("GuardianBeachProps", StringComparison.Ordinal)) return "Guardian Beach Props";
            if (sourcePath.Contains("/VNB/", StringComparison.Ordinal)) return "VNB";
            if (sourcePath.Contains("/PolyPizza/", StringComparison.Ordinal)) return "PolyPizza";
            if (sourcePath.Contains("/Art/Project/", StringComparison.Ordinal)) return "Project";
            return "Project/Legacy";
        }

        private static void ValidateNoEqualSizeAcrossDifferentSemanticClasses(
            IReadOnlyDictionary<CollectibleDefinitionAsset, DefinitionAudit> audits)
        {
            var collisions = audits.Select(pair => new
                {
                    id = pair.Key.stableId,
                    semantic = pair.Value.profile.semanticClass,
                    sizeKey = Mathf.RoundToInt(pair.Value.profile.effectiveSize * 1000f)
                })
                .GroupBy(item => item.sizeKey)
                .Where(group => group.Select(item => item.semantic).Distinct(StringComparer.Ordinal).Count() > 1)
                .Select(group => string.Join(",", group.Select(item => item.id + ":" + item.semantic)))
                .ToArray();
            Require(collisions.Length == 0,
                "Semantically different production classes share an identical effective size: " +
                string.Join(" | ", collisions));
        }

        private static void ValidateGlobalMonotonicBalance(
            IReadOnlyDictionary<CollectibleDefinitionAsset, DefinitionAudit> audits)
        {
            var ordered = audits.Select(pair => pair.Value.profile)
                .OrderBy(profile => profile.effectiveSize).ToArray();
            for (var i = 1; i < ordered.Length; i++)
            {
                var previous = ordered[i - 1];
                var current = ordered[i];
                Require(current.mass + 0.001f >= previous.mass &&
                        current.valueHalfUnits >= previous.valueHalfUnits &&
                        current.requiredCaptureDiameter + 0.001f >= previous.requiredCaptureDiameter &&
                        current.tier >= previous.tier,
                    $"Global balance is not monotonic at {previous.semanticClass} {previous.effectiveSize:F2}m -> " +
                    $"{current.semanticClass} {current.effectiveSize:F2}m.");
            }
        }

        private static void ValidateDevelopmentFamilies(
            IReadOnlyDictionary<CollectibleDefinitionAsset, DefinitionAudit> audits)
        {
            foreach (var family in audits.Where(pair => !string.IsNullOrEmpty(pair.Value.profile.developmentFamily))
                         .GroupBy(pair => pair.Value.profile.developmentFamily, StringComparer.Ordinal))
            {
                var levels = family.OrderBy(pair => pair.Value.profile.developmentLevel).ToArray();
                Require(levels.Select(pair => pair.Value.profile.developmentLevel).Distinct().Count() == levels.Length,
                    family.Key + " repeats a development level.");
                for (var i = 1; i < levels.Length; i++)
                {
                    var previous = levels[i - 1].Value.profile;
                    var current = levels[i].Value.profile;
                    Require(current.developmentLevel > previous.developmentLevel &&
                            current.effectiveSize + 0.001f >=
                            previous.effectiveSize * ProductionBalanceCatalog.MinimumDevelopmentRatio &&
                            current.valueHalfUnits > previous.valueHalfUnits &&
                            current.mass > previous.mass &&
                            current.requiredCaptureDiameter > previous.requiredCaptureDiameter,
                        $"{family.Key} Level{previous.developmentLevel}->Level{current.developmentLevel} violates the " +
                        $"project 1.25x size and strictly increasing balance contract.");
                }
            }
        }

        private static void ValidateExactHierarchyAnchors(
            IReadOnlyDictionary<CollectibleDefinitionAsset, DefinitionAudit> audits)
        {
            ProductionBalanceProfile Profile(string id) => audits.Single(pair => pair.Key.stableId == id).Value.profile;
            var ground = Profile("micro-soda-can");
            var bench = Profile("huge-bench");
            var table = Profile("huge-picnic-table");
            var hut = Profile("structural-pavilion");
            var smallHouse = Profile("huge-house-sa1");
            var largeHouse = Profile("huge-house-sa2");
            var windmill = Profile("curated-q-windmill-firstage");
            var watchtower = Profile("curated-q-watchtower-firstage-level1");
            var castle = Profile("curated-q-wonder-secondage-level3");
            var ferris = Profile("huge-ferris-wheel");

            Require(bench.effectiveSize > ground.effectiveSize && table.effectiveSize >= bench.effectiveSize * 1.20f &&
                    hut.effectiveSize >= table.effectiveSize * 1.20f &&
                    smallHouse.effectiveSize >= hut.effectiveSize * 1.20f,
                "Ground/bench/table/hut/HouseSmall anchor ladder lost its visible 20% minimum gaps.");
            Require(largeHouse.effectiveSize + 0.001f >= smallHouse.effectiveSize * 1.25f,
                $"HouseLarge/HouseSmall is {largeHouse.effectiveSize / smallHouse.effectiveSize:F3}x, below 1.25x.");
            Require(windmill.effectiveSize + 0.001f >= largeHouse.effectiveSize * 1.25f &&
                    watchtower.effectiveSize + 0.001f >= largeHouse.effectiveSize * 1.25f,
                "First windmill and watchtower must each be at least 1.25x HouseLarge.");
            Require(castle.effectiveSize >= Mathf.Max(windmill.effectiveSize, watchtower.effectiveSize) * 1.20f &&
                    ferris.effectiveSize > castle.effectiveSize,
                "Top castle/Ferris landmark ladder is not visibly above windmill/watchtower.");
            RequireStrictBalanceIncrease(bench, smallHouse, "bench -> HouseSmall");
            RequireStrictBalanceIncrease(smallHouse, largeHouse, "HouseSmall -> HouseLarge");
            RequireStrictBalanceIncrease(largeHouse, windmill, "HouseLarge -> windmill");
            RequireStrictBalanceIncrease(largeHouse, watchtower, "HouseLarge -> watchtower");
            RequireStrictBalanceIncrease(windmill, castle, "windmill -> castle");
        }

        private static void RequireStrictBalanceIncrease(
            ProductionBalanceProfile smaller,
            ProductionBalanceProfile larger,
            string label)
        {
            Require(larger.effectiveSize > smaller.effectiveSize && larger.mass > smaller.mass &&
                    larger.valueHalfUnits > smaller.valueHalfUnits &&
                    larger.requiredCaptureDiameter > smaller.requiredCaptureDiameter,
                label + " must strictly increase size, mass, points and capture requirement.");
        }

        private static ProgressionBudgetRow[] ValidateProgression(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            var rows = new List<ProgressionBudgetRow>();
            var previousEligible = 0;
            for (var level = 1; level <= GrowthCurve.ThresholdHalfUnits.Count; level++)
            {
                var diameter = GrowthCurve.DiameterForLevel(level);
                var eligible = bodies.Where(body => body.IsCaptureEligible(diameter)).Sum(body => body.ValueHalfUnits);
                var nextThreshold = level < GrowthCurve.ThresholdHalfUnits.Count
                    ? GrowthCurve.ThresholdHalfUnits[level]
                    : GrowthCurve.ThresholdHalfUnits[GrowthCurve.ThresholdHalfUnits.Count - 1];
                var reachable = level == GrowthCurve.ThresholdHalfUnits.Count || eligible >= nextThreshold;
                Require(reachable,
                    $"Progression deadlock at L{level}: eligible={eligible}, nextThreshold={nextThreshold} half-units.");
                rows.Add(new ProgressionBudgetRow
                {
                    level = level,
                    captureDiameter = diameter,
                    cumulativeEligibleHalfUnits = eligible,
                    newlyEligibleHalfUnits = eligible - previousEligible,
                    nextThresholdHalfUnits = nextThreshold,
                    nextLevelReachable = reachable
                });
                previousEligible = eligible;
            }
            return rows.ToArray();
        }

        private static void ValidateSavedLayout(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            var bounds = bodies.ToDictionary(body => body, body => CombinedColliderBounds(body.gameObject));
            for (var first = 0; first < bodies.Count; first++)
            for (var second = first + 1; second < bodies.Count; second++)
            {
                var separation = HorizontalSeparation(bounds[bodies[first]], bounds[bodies[second]]);
                Require(separation >= SavedLayoutMargin - 0.002f,
                    $"Saved production placement overlaps: {bodies[first].StableInstanceId}/" +
                    $"{bodies[second].StableInstanceId}, horizontal separation={separation:F3}m.");
            }
        }

        private static BaselineContract LoadBaseline()
        {
            var path = Path.Combine(OutputFolder(), BaselineFileName);
            Require(File.Exists(path), "Production pre-bake baseline is missing: " + path);
            var result = JsonUtility.FromJson<BaselineContract>(File.ReadAllText(path));
            Require(result != null && result.rows != null && result.rows.Length == 215 &&
                    result.rows.Select(row => row.stableInstanceId).Distinct(StringComparer.Ordinal).Count() == 215,
                "Production pre-bake baseline does not contain 215 unique stable-id rows.");
            return result;
        }

        private static Bounds CombinedRendererBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            Require(renderers.Length > 0, root.name + " has no enabled renderer.");
            var result = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) result.Encapsulate(renderer.bounds);
            return result;
        }

        private static Bounds CombinedColliderBounds(GameObject root)
        {
            var colliders = root.GetComponentsInChildren<Collider>(true)
                .Where(collider => collider.enabled && !collider.isTrigger && collider.gameObject.activeInHierarchy).ToArray();
            Require(colliders.Length > 0, root.name + " has no enabled solid collider.");
            var result = colliders[0].bounds;
            foreach (var collider in colliders.Skip(1)) result.Encapsulate(collider.bounds);
            return result;
        }

        internal static Bounds ExactRendererBoundsInRootSpace(GameObject root)
        {
            var found = false;
            var result = default(Bounds);
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<Renderer>();
                var mesh = filter.sharedMesh;
                if (renderer == null || !renderer.enabled || !IsActiveWithinRoot(renderer.transform, root.transform) || mesh == null)
                    continue;
                using var meshData = Mesh.AcquireReadOnlyMeshData(mesh);
                using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
                meshData[0].GetVertices(vertices);
                foreach (var vertex in vertices)
                {
                    var point = root.transform.InverseTransformPoint(filter.transform.TransformPoint(vertex));
                    if (!found)
                    {
                        result = new Bounds(point, Vector3.zero);
                        found = true;
                    }
                    else result.Encapsulate(point);
                }
            }
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!skinned.enabled || !IsActiveWithinRoot(skinned.transform, root.transform)) continue;
                foreach (var corner in BoundsCorners(skinned.localBounds))
                {
                    var point = root.transform.InverseTransformPoint(skinned.transform.TransformPoint(corner));
                    if (!found)
                    {
                        result = new Bounds(point, Vector3.zero);
                        found = true;
                    }
                    else result.Encapsulate(point);
                }
            }
            Require(found, root.name + " has no measurable exact renderer vertices.");
            return result;
        }

        internal static Bounds ExactColliderBoundsInRootSpace(GameObject root)
        {
            var colliders = root.GetComponentsInChildren<Collider>(true)
                .Where(collider => collider.enabled && !collider.isTrigger &&
                                   IsActiveWithinRoot(collider.transform, root.transform)).ToArray();
            return RootSpaceBounds(root.transform, colliders.SelectMany(ColliderWorldCorners));
        }

        private static bool IsActiveWithinRoot(Transform target, Transform root)
        {
            for (var current = target; current != null; current = current.parent)
            {
                if (!current.gameObject.activeSelf) return false;
                if (current == root) return true;
            }
            return false;
        }

        private static Vector3 PhysicalDimensions(Bounds rendererBounds, Bounds colliderBounds) => new Vector3(
            rendererBounds.size.x > 0.0001f ? rendererBounds.size.x : colliderBounds.size.x,
            rendererBounds.size.y > 0.0001f ? rendererBounds.size.y : colliderBounds.size.y,
            rendererBounds.size.z > 0.0001f ? rendererBounds.size.z : colliderBounds.size.z);

        private static bool BoundsMatch(Bounds first, Bounds second) =>
            Vector3.Distance(first.center, second.center) <= 0.003f &&
            Vector3.Distance(first.size, second.size) <= 0.003f;

        private static string FormatBounds(Bounds bounds) =>
            $"center={bounds.center},size={bounds.size}";

        private static Bounds RootSpaceBounds(Transform root, IEnumerable<Vector3> worldPoints)
        {
            var found = false;
            var result = default(Bounds);
            foreach (var worldPoint in worldPoints)
            {
                var point = root.InverseTransformPoint(worldPoint);
                if (!found)
                {
                    result = new Bounds(point, Vector3.zero);
                    found = true;
                }
                else result.Encapsulate(point);
            }
            Require(found, root.name + " has no measurable root-space bounds.");
            return result;
        }

        private static IEnumerable<Vector3> ColliderWorldCorners(Collider collider)
        {
            Bounds localBounds;
            switch (collider)
            {
                case BoxCollider box:
                    localBounds = new Bounds(box.center, box.size);
                    break;
                case SphereCollider sphere:
                    localBounds = new Bounds(sphere.center, Vector3.one * (sphere.radius * 2f));
                    break;
                case CapsuleCollider capsule:
                    var size = Vector3.one * (capsule.radius * 2f);
                    size[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2f);
                    localBounds = new Bounds(capsule.center, size);
                    break;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    localBounds = mesh.sharedMesh.bounds;
                    break;
                default:
                    foreach (var corner in BoundsCorners(collider.bounds)) yield return corner;
                    yield break;
            }
            foreach (var corner in BoundsCorners(localBounds)) yield return collider.transform.TransformPoint(corner);
        }

        private static IEnumerable<Vector3> BoundsCorners(Bounds bounds)
        {
            for (var corner = 0; corner < 8; corner++)
                yield return new Vector3(
                    (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
        }

        private static float HorizontalSeparation(Bounds first, Bounds second)
        {
            var dx = Mathf.Max(first.min.x - second.max.x, second.min.x - first.max.x);
            var dz = Mathf.Max(first.min.z - second.max.z, second.min.z - first.max.z);
            if (dx >= 0f && dz >= 0f) return Mathf.Sqrt(dx * dx + dz * dz);
            return Mathf.Max(dx, dz);
        }

        private static float HorizontalDistance(Vector3 first, Vector3 second)
        {
            var dx = first.x - second.x;
            var dz = first.z - second.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float ColliderBoundaryClearance(RuntimeCollectibleBody body)
        {
            // The baker already validates all four world AABB corners against the same octagonal boundary.
            // Keep a machine-readable conservative distance to the +/-56m outer square here.
            var bounds = CombinedColliderBounds(body.gameObject);
            return Mathf.Min(56f - Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x)),
                56f - Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z)));
        }

        private static float XzDiagonal(Vector3 size) => Mathf.Sqrt(size.x * size.x + size.z * size.z);
        private static float XzDiagonal(VectorRecord size) => Mathf.Sqrt(size.x * size.x + size.z * size.z);
        private static string Normalize(string value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Replace('\\', '/');
        private static string OutputFolder() => Path.GetFullPath(Path.Combine(Application.dataPath, OutputFolderRelative));
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private sealed class DefinitionAudit
        {
            internal readonly ProductionBalanceProfile profile;
            internal readonly string sourcePath;
            internal readonly string provider;
            internal readonly Bounds localRendererBounds;
            internal readonly Bounds localColliderBounds;
            internal readonly Bounds wrapperRendererBounds;
            internal readonly Bounds wrapperColliderBounds;
            internal readonly Bounds gameplayRendererBounds;
            internal readonly Bounds gameplayColliderBounds;

            internal DefinitionAudit(
                ProductionBalanceProfile profile,
                string sourcePath,
                string provider,
                Bounds localRendererBounds,
                Bounds localColliderBounds,
                Bounds wrapperRendererBounds,
                Bounds wrapperColliderBounds,
                Bounds gameplayRendererBounds,
                Bounds gameplayColliderBounds)
            {
                this.profile = profile;
                this.sourcePath = sourcePath;
                this.provider = provider;
                this.localRendererBounds = localRendererBounds;
                this.localColliderBounds = localColliderBounds;
                this.wrapperRendererBounds = wrapperRendererBounds;
                this.wrapperColliderBounds = wrapperColliderBounds;
                this.gameplayRendererBounds = gameplayRendererBounds;
                this.gameplayColliderBounds = gameplayColliderBounds;
            }
        }

        [Serializable]
        private sealed class ProductionBodyAuditReport
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public bool automatedPass;
            public int productionBodyCount;
            public int uniqueDefinitionCount;
            public int curatedReceiptCount;
            public int quaterniusReceiptCount;
            public int yughuesReceiptCount;
            public int stableIdDuplicateCount;
            public float minimumDevelopmentRatio;
            public string hierarchyContract;
            public ProgressionBudgetRow[] progression;
            public ProductionBodyAuditRow[] rows;
        }

        [Serializable]
        private sealed class ProductionBodyAuditRow
        {
            public string stableInstanceId;
            public string groupId;
            public string definitionId;
            public string definitionAssetPath;
            public string wrapperPrefabPath;
            public string scenePrefabPath;
            public bool curated;
            public string provider;
            public string sourceAssetPath;
            public bool sourceAssetExists;
            public string semanticClass;
            public int hierarchyRank;
            public BoundsRecord baselineWorldRendererBounds;
            public BoundsRecord baselineWorldColliderBounds;
            public float baselineEffectiveSize;
            public BoundsRecord currentWorldRendererBounds;
            public BoundsRecord currentWorldColliderBounds;
            public BoundsRecord currentRootSpaceRendererBounds;
            public BoundsRecord currentRootSpaceColliderBounds;
            public BoundsRecord wrapperRootSpaceRendererBounds;
            public BoundsRecord wrapperRootSpaceColliderBounds;
            public BoundsRecord gameplayPrefabRootSpaceRendererBounds;
            public BoundsRecord gameplayPrefabRootSpaceColliderBounds;
            public bool exactWrapperGameplaySceneConsistencyPass;
            public VectorRecord targetDimensions;
            public float targetEffectiveSize;
            public float uniformScaleFactorFromBaseline;
            public int tier;
            public float mass;
            public int valueHalfUnits;
            public float points;
            public float requiredCaptureDiameter;
            public float placementClearanceRadius;
            public VectorRecord authoredPosition;
            public float authoredYawDegrees;
            public bool placementChangedFromBaseline;
            public float placementDisplacement;
            public float boundaryEdgeClearance;
            public string developmentFamily;
            public int developmentLevel;
            public string rationale;
        }

        [Serializable]
        private sealed class ProgressionBudgetRow
        {
            public int level;
            public float captureDiameter;
            public int cumulativeEligibleHalfUnits;
            public int newlyEligibleHalfUnits;
            public int nextThresholdHalfUnits;
            public bool nextLevelReachable;
        }

        [Serializable]
        private sealed class BaselineContract
        {
            public BaselineBodyRow[] rows;
        }

        [Serializable]
        private sealed class BaselineBodyRow
        {
            public string stableInstanceId;
            public string definitionId;
            public float authoredXzDiagonal;
            public float colliderXzDiagonal;
            public Vector3 authoredPosition;
            public BoundsRecord rendererBounds;
            public BoundsRecord colliderBounds;
        }

        [Serializable]
        private sealed class BoundsRecord
        {
            public VectorRecord center;
            public VectorRecord size;
            public VectorRecord min;
            public VectorRecord max;

            public static BoundsRecord From(Bounds bounds)
            {
                return new BoundsRecord
                {
                    center = VectorRecord.From(bounds.center),
                    size = VectorRecord.From(bounds.size),
                    min = VectorRecord.From(bounds.min),
                    max = VectorRecord.From(bounds.max)
                };
            }
        }

        [Serializable]
        private sealed class VectorRecord
        {
            public float x;
            public float y;
            public float z;

            public static VectorRecord From(Vector3 value) => new VectorRecord { x = value.x, y = value.y, z = value.z };
        }
    }
}
