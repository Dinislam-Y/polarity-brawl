using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Placement-independent production asset gate. The curated catalog and generated composite parts have
    /// intentionally different authoring contracts, so they are inventoried and validated separately.
    /// Scene population remains an owner-authored concern and is deliberately outside this validator.
    /// </summary>
    internal static class ProductionAssetCatalogValidator
    {
        private const string DefinitionInventoryRoot = "Assets/PolarityBrawl/Settings/Collectibles";
        private const string DefinitionRoot = DefinitionInventoryRoot;
        private const string CompositeDefinitionRoot = DefinitionInventoryRoot + "/CompositeParts";
        private const string WrapperRoot = "Assets/PolarityBrawl/Prefabs/Collectibles";
        private const string GameplayInventoryRoot = "Assets/PolarityBrawl/Prefabs/Gameplay";
        private const string GameplayRoot = GameplayInventoryRoot;
        private const string CompositeGameplayRoot = GameplayInventoryRoot + "/CompositeParts";
        private const string GameplayNonBodyPrefabPath =
            "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_Aperture.prefab";
        private const string MaterialRoot = "Assets/PolarityBrawl/Materials/";
        private const string CollectiblePhysicsMaterialPath =
            "Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset";
        private const string EvidenceRelativePath =
            "../../docs/release-candidate/evidence/asset-normalization/Production_Asset_Catalog.json";
        private const string LicenseRegistryRelativePath = "../../docs/licenses/THIRD_PARTY_ASSETS.md";
        private const int ExpectedCatalogCount = 213;
        private const int ExpectedCompositePartCount = 76;
        private const float BoundsTolerance = 0.04f;
        private const float GroundTolerance = 0.012f;
        internal const float GameplayLinearDamping = 0.18f;
        internal const float GameplayAngularDamping = 0.32f;
        private const float CuratedGameplayAngularDamping = 0.48f;
        internal const RigidbodyInterpolation GameplayInterpolation = RigidbodyInterpolation.Interpolate;
        internal const CollisionDetectionMode GameplayCollisionDetection = CollisionDetectionMode.ContinuousDynamic;

        private static readonly HashSet<string> HighAngularDampingLegacyIds = new HashSet<string>(
            new[] { "huge-ferris-wheel", "huge-house-sa1", "huge-house-sa2", "huge-market" },
            StringComparer.Ordinal);

        private static readonly LicenseContract[] LicenseContracts =
        {
            new LicenseContract(
                "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/",
                "Quaternius", "CC0-1.0", "## Quaternius Fantasy RTS buildings and props"),
            new LicenseContract(
                "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/",
                "Yughues", "CC0-1.0", "## Yughues / Nobiax HandPainted Plants 2"),
            new LicenseContract(
                "Assets/PolarityBrawl/Art/ThirdParty/VNB/Original/",
                "VNBP — Leo", "CC-BY-4.0", "## VNB Low Poly 3D Park Set"),
            new LicenseContract(
                "Assets/PolarityBrawl/Art/ThirdParty/GuardianBeachProps/Original/",
                "Guardian", "Guardian-Custom", "## Guardian Beach Props Asset Pack"),
            new LicenseContract(
                "Assets/PolarityBrawl/Art/ThirdParty/PolyPizza/FerrisWheel/Original/",
                "Poly by Google", "CC-BY-3.0", "## Ferris wheel by Poly by Google, via Poly Pizza")
        };

        [MenuItem("Polarity Brawl/Validation/Validate Production Asset Catalog")]
        public static void ValidateProductionAssetCatalog()
        {
            var evidence = new List<string>();
            ValidateAndWrite(evidence);
            Debug.Log("PB PRODUCTION ASSET CATALOG PASS\n" + string.Join("\n", evidence));
        }

        internal static void ValidateAndWrite(List<string> evidence = null)
        {
            var report = new ProductionAssetCatalogReport
            {
                schema = "pb-production-asset-catalog-v2",
                status = "RUNNING",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                placementScope = "NOT_VALIDATED: scene composition and placement are owner-authored"
            };
            WriteReport(report);
            try
            {
                ValidateLicenseRegistry();
                var definitionPaths = AssetDatabase.FindAssets("t:CollectibleDefinitionAsset", new[] { DefinitionRoot })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => !path.StartsWith(CompositeDefinitionRoot + "/", StringComparison.Ordinal))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                var definitions = definitionPaths
                    .Select(path => AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path)).ToArray();
                var wrapperPaths = PrefabPaths(WrapperRoot, "PB_COL_");
                var gameplayPaths = PrefabPaths(GameplayRoot, "PB_GAME_BODY_");
                var definitionDiskPaths = DiskAssetPaths(DefinitionRoot, "*.asset")
                    .Where(path => !path.StartsWith(CompositeDefinitionRoot + "/", StringComparison.Ordinal))
                    .ToArray();
                var wrapperDiskPaths = DiskAssetPaths(WrapperRoot, "*.prefab");
                var gameplayDiskPaths = DiskAssetPaths(GameplayRoot, "*.prefab")
                    .Where(path => Path.GetFileName(path).StartsWith("PB_GAME_BODY_", StringComparison.Ordinal))
                    .ToArray();
                Require(definitions.Length == ExpectedCatalogCount,
                    $"Production definition inventory is {definitions.Length}, expected {ExpectedCatalogCount}.");
                Require(wrapperPaths.Length == ExpectedCatalogCount,
                    $"Production wrapper inventory is {wrapperPaths.Length}, expected {ExpectedCatalogCount}.");
                Require(gameplayPaths.Length == ExpectedCatalogCount,
                    $"Production gameplay inventory is {gameplayPaths.Length}, expected {ExpectedCatalogCount}.");
                Require(definitionDiskPaths.Length == ExpectedCatalogCount &&
                        new HashSet<string>(definitionDiskPaths, StringComparer.Ordinal)
                            .SetEquals(definitionPaths),
                    "Definition files on disk and imported definition assets are not the same 213-file set.");
                Require(wrapperDiskPaths.Length == ExpectedCatalogCount &&
                        new HashSet<string>(wrapperDiskPaths, StringComparer.Ordinal)
                            .SetEquals(wrapperPaths),
                    "Wrapper files on disk and imported production wrappers are not the same 213-file set.");
                Require(gameplayDiskPaths.Length == ExpectedCatalogCount &&
                        new HashSet<string>(gameplayDiskPaths, StringComparer.Ordinal).SetEquals(gameplayPaths),
                    "Curated gameplay files on disk and imported body variants are not the same 213-file set.");
                Require(AssetDatabase.LoadAssetAtPath<GameObject>(GameplayNonBodyPrefabPath) != null,
                    "The allowlisted gameplay aperture prefab is missing or unimportable.");
                Require(definitions.All(definition => definition != null),
                    "Production definition inventory contains an unimportable asset.");
                Require(definitions.Select(definition => definition.stableId)
                        .Distinct(StringComparer.Ordinal).Count() == ExpectedCatalogCount,
                    "Production definition stable ids are not one-to-one.");

                var definitionByWrapperPath = new Dictionary<string, CollectibleDefinitionAsset>(StringComparer.Ordinal);
                foreach (var definition in definitions)
                {
                    Require(definition.wrapperPrefab != null,
                        definition.stableId + " has no wrapper prefab.");
                    var wrapperPath = Normalize(AssetDatabase.GetAssetPath(definition.wrapperPrefab));
                    Require(wrapperPath.StartsWith(WrapperRoot + "/", StringComparison.Ordinal),
                        definition.stableId + " wrapper is outside the production wrapper root: " + wrapperPath);
                    Require(definitionByWrapperPath.TryAdd(wrapperPath, definition),
                        "Multiple definitions point to the same wrapper: " + wrapperPath);
                }
                Require(new HashSet<string>(wrapperPaths, StringComparer.Ordinal)
                        .SetEquals(definitionByWrapperPath.Keys),
                    "Wrapper files and definition wrapper references are not the same one-to-one set.");

                var gameplayByDefinition = ValidateGameplayVariants(gameplayPaths);
                Require(gameplayByDefinition.Count == ExpectedCatalogCount &&
                        definitions.All(gameplayByDefinition.ContainsKey),
                    "Every definition must resolve to exactly one gameplay variant.");

                var rows = definitions.OrderBy(definition => definition.stableId, StringComparer.Ordinal)
                    .Select(definition => ValidateDefinitionAndWrapper(
                        definition,
                        gameplayByDefinition[definition],
                        Normalize(AssetDatabase.GetAssetPath(definition.wrapperPrefab))))
                    .ToArray();
                Require(rows.Length == ExpectedCatalogCount && rows.All(row => row.contractPass),
                    "Production asset catalog did not produce 213 passing rows.");
                var compositeRows = ValidateCompositePartCatalog();
                var allDefinitionDiskPaths = DiskAssetPaths(DefinitionInventoryRoot, "*.asset");
                var expectedDefinitionDiskPaths = new HashSet<string>(definitionDiskPaths, StringComparer.Ordinal);
                expectedDefinitionDiskPaths.UnionWith(compositeRows.Select(row => row.definitionAssetPath));
                Require(allDefinitionDiskPaths.Length == ExpectedCatalogCount + ExpectedCompositePartCount &&
                        expectedDefinitionDiskPaths.SetEquals(allDefinitionDiskPaths),
                    "Collectible definition inventory contains files outside the curated/composite contracts.");
                var allGameplayDiskPaths = DiskAssetPaths(GameplayInventoryRoot, "*.prefab");
                var expectedGameplayDiskPaths = new HashSet<string>(gameplayDiskPaths, StringComparer.Ordinal)
                {
                    GameplayNonBodyPrefabPath
                };
                expectedGameplayDiskPaths.UnionWith(compositeRows.Select(row => row.gameplayPrefabPath));
                Require(allGameplayDiskPaths.Length == ExpectedCatalogCount + ExpectedCompositePartCount + 1 &&
                        expectedGameplayDiskPaths.SetEquals(allGameplayDiskPaths),
                    "Gameplay prefab inventory contains files outside the curated/composite/aperture contracts.");
                Require(rows.SelectMany(row => row.sourceAssetPaths)
                        .All(path => AssetDatabase.LoadMainAssetAtPath(path) != null),
                    "Production asset catalog contains an unimportable source asset.");
                var usedLicenses = rows.GroupBy(row => row.licenseId, StringComparer.Ordinal)
                    .OrderBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => new LicenseSummary
                    {
                        licenseId = group.Key,
                        provider = string.Join(" + ", group.Select(row => row.provider)
                            .Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal)),
                        wrapperCount = group.Count(),
                        sourceAssetCount = group.SelectMany(row => row.sourceAssetPaths)
                            .Distinct(StringComparer.Ordinal).Count()
                    }).ToArray();
                Require(usedLicenses.Length == 4,
                    "Expected four distinct production asset license identifiers; found " + usedLicenses.Length + ".");
                Require(rows.Select(row => row.provider).Distinct(StringComparer.Ordinal).Count() == 5,
                    "Expected five production asset providers in the normalized catalog.");

                report.status = "PASS";
                report.definitionCount = definitions.Length;
                report.wrapperPrefabCount = wrapperPaths.Length;
                report.gameplayPrefabCount = gameplayPaths.Length;
                report.diskDefinitionFileCount = definitionDiskPaths.Length;
                report.diskWrapperPrefabCount = wrapperDiskPaths.Length;
                report.diskGameplayBodyPrefabCount = gameplayDiskPaths.Length;
                report.allowlistedGameplayNonBodyPrefabCount = 1;
                report.uniqueStableIdCount = definitions.Select(definition => definition.stableId)
                    .Distinct(StringComparer.Ordinal).Count();
                var materialPaths = rows.SelectMany(row => row.materialPaths)
                    .Distinct(StringComparer.Ordinal).ToArray();
                report.materialPathCount = materialPaths.Length;
                report.projectMaterialPathCount = materialPaths.Count(path =>
                    path.StartsWith(MaterialRoot, StringComparison.Ordinal));
                report.licensedSourceMaterialPathCount = materialPaths.Length - report.projectMaterialPathCount;
                report.sourceAssetCount = rows.SelectMany(row => row.sourceAssetPaths)
                    .Distinct(StringComparer.Ordinal).Count();
                report.providerCount = rows.Select(row => row.provider).Distinct(StringComparer.Ordinal).Count();
                report.licenseCount = usedLicenses.Length;
                report.directSourceReceiptCount = rows.Count(row => row.directSourceReceipt);
                report.compositeDefinitionCount = compositeRows.Length;
                report.compositeGameplayPrefabCount = compositeRows.Length;
                report.compositeUniqueStableIdCount = compositeRows.Select(row => row.stableId)
                    .Distinct(StringComparer.Ordinal).Count();
                report.compositeContract =
                    "generated independent physical elements; regular prefab is both wrapper and gameplay body";
                report.rows = rows;
                report.compositeRows = compositeRows;
                report.licenses = usedLicenses;
                WriteReport(report);
                evidence?.Add(
                    $"Production asset catalog: {ExpectedCatalogCount} definitions = {ExpectedCatalogCount} wrappers = " +
                    $"{ExpectedCatalogCount} gameplay variants; unique stable ids, balance, gameplay physics, " +
                    "and physical contracts PASS");
                evidence?.Add(
                    "Production asset files: disk/import sets identical; 213 definitions, 213 wrappers, " +
                    "213 body variants, and one allowlisted aperture prefab");
                evidence?.Add(
                    $"Composite part catalog: {ExpectedCompositePartCount} definitions = " +
                    $"{ExpectedCompositePartCount} regular physical gameplay prefabs; separate contract PASS");
                evidence?.Add(
                    $"Production asset provenance: {report.sourceAssetCount} source FBX assets, " +
                    $"{report.providerCount} providers, {report.licenseCount} license identifiers, " +
                    $"{report.directSourceReceiptCount} direct curated receipts; registry PASS");
                evidence?.Add(
                    $"Production asset materials: {report.materialPathCount} non-missing material source paths " +
                    $"({report.projectMaterialPathCount} project-owned, " +
                    $"{report.licensedSourceMaterialPathCount} licensed source paths); provenance PASS");
            }
            catch (Exception exception)
            {
                report.status = "FAIL";
                report.failure = exception.GetType().Name + ": " + exception.Message;
                WriteReport(report);
                throw;
            }
        }

        private static CompositePartCatalogRow[] ValidateCompositePartCatalog()
        {
            var definitionPaths = AssetDatabase.FindAssets(
                    "t:CollectibleDefinitionAsset", new[] { CompositeDefinitionRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var definitions = definitionPaths
                .Select(path => AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path))
                .ToArray();
            var gameplayPaths = PrefabPaths(CompositeGameplayRoot, "PB_Composite_");
            var definitionDiskPaths = DiskAssetPaths(CompositeDefinitionRoot, "*.asset");
            var gameplayDiskPaths = DiskAssetPaths(CompositeGameplayRoot, "*.prefab");

            Require(definitions.Length == ExpectedCompositePartCount &&
                    definitions.All(definition => definition != null),
                $"Composite definition inventory is {definitions.Length}, expected {ExpectedCompositePartCount}.");
            Require(gameplayPaths.Length == ExpectedCompositePartCount,
                $"Composite gameplay inventory is {gameplayPaths.Length}, expected {ExpectedCompositePartCount}.");
            Require(definitionDiskPaths.Length == ExpectedCompositePartCount &&
                    new HashSet<string>(definitionDiskPaths, StringComparer.Ordinal).SetEquals(definitionPaths),
                "Composite definition files on disk and imported assets are not the same 76-file set.");
            Require(gameplayDiskPaths.Length == ExpectedCompositePartCount &&
                    new HashSet<string>(gameplayDiskPaths, StringComparer.Ordinal).SetEquals(gameplayPaths),
                "Composite gameplay files on disk and imported prefabs are not the same 76-file set.");
            Require(definitions.Select(definition => definition.stableId)
                    .Distinct(StringComparer.Ordinal).Count() == ExpectedCompositePartCount,
                "Composite definition stable ids are not one-to-one.");

            var definitionByGameplayPath = new Dictionary<string, CollectibleDefinitionAsset>(StringComparer.Ordinal);
            foreach (var definition in definitions)
            {
                Require(!string.IsNullOrWhiteSpace(definition.stableId) &&
                        definition.stableId.StartsWith("composite-", StringComparison.Ordinal),
                    "Composite definition has an invalid stable id: " + AssetDatabase.GetAssetPath(definition));
                Require(definition.wrapperPrefab != null,
                    definition.stableId + " has no generated composite prefab.");
                var gameplayPath = Normalize(AssetDatabase.GetAssetPath(definition.wrapperPrefab));
                Require(gameplayPath.StartsWith(CompositeGameplayRoot + "/", StringComparison.Ordinal),
                    definition.stableId + " prefab is outside the composite gameplay root: " + gameplayPath);
                Require(definitionByGameplayPath.TryAdd(gameplayPath, definition),
                    "Multiple composite definitions point to the same prefab: " + gameplayPath);
            }
            Require(new HashSet<string>(gameplayPaths, StringComparer.Ordinal)
                    .SetEquals(definitionByGameplayPath.Keys),
                "Composite definitions and gameplay prefabs are not the same one-to-one set.");

            return gameplayPaths.Select(path => ValidateCompositePartPrefab(
                    definitionByGameplayPath[path], path))
                .OrderBy(row => row.stableId, StringComparer.Ordinal)
                .ToArray();
        }

        private static CompositePartCatalogRow ValidateCompositePartPrefab(
            CollectibleDefinitionAsset definition,
            string gameplayPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(gameplayPath);
            Require(asset != null && PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Regular,
                "Composite gameplay asset must be a regular generated prefab: " + gameplayPath);
            Require(definition.wrapperPrefab == asset,
                definition.stableId + " does not reference its matching generated prefab.");
            Require(definition.tier >= 1 && definition.tier <= 7 && definition.value >= 1 &&
                    definition.mass >= 0.01f && definition.normalizedDimensions.x > 0f &&
                    definition.normalizedDimensions.y > 0f && definition.normalizedDimensions.z > 0f,
                definition.stableId + " has invalid physical metadata.");
            Require(!string.IsNullOrWhiteSpace(definition.semanticRole) &&
                    !string.IsNullOrWhiteSpace(definition.semanticClass) &&
                    !string.IsNullOrWhiteSpace(definition.balanceRationale) &&
                    definition.hierarchyRank >= 1,
                definition.stableId + " lacks generated semantic metadata.");

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(gameplayPath);
                Require(IdentityPose(root.transform), "Composite prefab root pose is not identity: " + gameplayPath);
                var runtimeBodies = root.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                var authoring = root.GetComponentsInChildren<CollectibleAuthoring>(true);
                var rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
                Require(runtimeBodies.Length == 1 && runtimeBodies[0].gameObject == root &&
                        authoring.Length == 1 && authoring[0].gameObject == root &&
                        authoring[0].definition == definition &&
                        rigidbodies.Length == 1 && rigidbodies[0].gameObject == root,
                    "Composite prefab root runtime/authoring/rigidbody contract drifted: " + gameplayPath);

                var runtime = runtimeBodies[0];
                var rigidbody = rigidbodies[0];
                Require(!rigidbody.isKinematic && rigidbody.useGravity &&
                        Mathf.Abs(rigidbody.mass - definition.mass) <= 0.01f &&
                        Mathf.Abs(rigidbody.linearDamping - GameplayLinearDamping) <= 0.0001f &&
                        Mathf.Abs(rigidbody.angularDamping - CuratedGameplayAngularDamping) <= 0.0001f &&
                        rigidbody.interpolation == GameplayInterpolation &&
                        rigidbody.collisionDetectionMode == GameplayCollisionDetection,
                    "Composite prefab Rigidbody contract drifted: " + gameplayPath);
                Require(runtime.CapturePolicy == CapturePolicy.PhysicalAperture &&
                        runtime.RequiredCaptureDiameterOverride <= 0f &&
                        string.Equals(runtime.StableInstanceId,
                            ExpectedTemplateStableId(definition), StringComparison.Ordinal),
                    "Composite prefab capture/template contract drifted: " + gameplayPath);
                runtime.ValidateOrThrow();

                var renderers = root.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
                var colliders = SolidColliders(root).ToArray();
                Require(renderers.Length == 1 && colliders.Length == 1,
                    "Composite prefab must have one visible renderer and one solid collider: " + gameplayPath);
                Require(colliders.All(collider => Normalize(AssetDatabase.GetAssetPath(collider.sharedMaterial)) ==
                                                  CollectiblePhysicsMaterialPath),
                    "Composite prefab does not use the shared collectible physics material: " + gameplayPath);
                var meshPaths = renderers.Select(RendererMesh)
                    .Where(mesh => mesh != null)
                    .Select(mesh => Normalize(AssetDatabase.GetAssetPath(mesh)))
                    .Distinct(StringComparer.Ordinal).ToArray();
                Require(meshPaths.Length == 1 &&
                        meshPaths[0].StartsWith("Assets/PolarityBrawl/Art/Project/CompositeParts/",
                            StringComparison.Ordinal),
                    "Composite prefab does not reference one generated project mesh: " + gameplayPath);
                var materialPaths = renderers.SelectMany(renderer => renderer.sharedMaterials)
                    .Select(material => material == null ? string.Empty : Normalize(AssetDatabase.GetAssetPath(material)))
                    .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                Require(materialPaths.Length > 0 && materialPaths.All(path => !string.IsNullOrWhiteSpace(path)),
                    "Composite prefab has a missing material reference: " + gameplayPath);

                var rendererBounds = ProductionScaleAuditValidator.ExactRendererBoundsInRootSpace(root);
                var colliderBounds = ProductionScaleAuditValidator.ExactColliderBoundsInRootSpace(root);
                var physicalDimensions = PhysicalDimensions(rendererBounds, colliderBounds);
                var effectiveSize = Mathf.Max(XzDiagonal(rendererBounds.size), XzDiagonal(colliderBounds.size));
                Require(Vector3.Distance(definition.normalizedDimensions, physicalDimensions) <= BoundsTolerance &&
                        Mathf.Abs(definition.effectiveSize - effectiveSize) <= BoundsTolerance,
                    definition.stableId + " dimensions differ from its generated prefab bounds.");
                Require(Mathf.Abs(definition.requiredCaptureDiameter -
                                  (effectiveSize + ProductionBalanceCatalog.CaptureMargin)) <= BoundsTolerance &&
                        Mathf.Abs(definition.placementClearanceRadius -
                                  (effectiveSize * 0.5f + ProductionBalanceCatalog.PlacementMargin)) <= BoundsTolerance,
                    definition.stableId + " generated capture/placement metadata drifted.");
                Require(definition.requiredCaptureDiameter <=
                        GrowthCurve.DiameterForAuthoredTier(definition.tier) *
                        RuntimeCollectibleBody.CaptureFitClearanceRatio + 0.0001f,
                    definition.stableId + " cannot pass the ordinary aperture at its authored tier.");

                return new CompositePartCatalogRow
                {
                    stableId = definition.stableId,
                    definitionAssetPath = Normalize(AssetDatabase.GetAssetPath(definition)),
                    gameplayPrefabPath = gameplayPath,
                    gameplayTemplateStableId = runtime.StableInstanceId,
                    generatedMeshPath = meshPaths[0],
                    materialPaths = materialPaths,
                    tier = definition.tier,
                    mass = definition.mass,
                    valueHalfUnits = definition.value,
                    requiredCaptureDiameter = definition.requiredCaptureDiameter,
                    placementClearanceRadius = definition.placementClearanceRadius,
                    contractPass = true
                };
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Dictionary<CollectibleDefinitionAsset, GameplayVariantAudit> ValidateGameplayVariants(
            IEnumerable<string> gameplayPaths)
        {
            var result = new Dictionary<CollectibleDefinitionAsset, GameplayVariantAudit>();
            var templateIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in gameplayPaths)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(asset != null && PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Variant,
                    "Gameplay asset must be a prefab variant: " + path);
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    Require(IdentityPose(root.transform), "Gameplay root pose is not identity: " + path);
                    var runtime = root.GetComponent<RuntimeCollectibleBody>();
                    var authoring = root.GetComponent<CollectibleAuthoring>();
                    var rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
                    Require(runtime != null && authoring != null && authoring.definition != null,
                        "Gameplay variant lacks its root runtime/authoring contract: " + path);
                    Require(rigidbodies.Length == 1 && rigidbodies[0].gameObject == root,
                        "Gameplay variant must have exactly one root Rigidbody: " + path);
                    Require(!rigidbodies[0].isKinematic && rigidbodies[0].useGravity,
                        "Gameplay variant Rigidbody must be dynamic and gravity-driven: " + path);
                    Require(Mathf.Abs(rigidbodies[0].mass - authoring.definition.mass) <= 0.01f,
                        "Gameplay Rigidbody mass differs from its definition: " + path);
                    var expectedAngularDamping = ExpectedAngularDamping(authoring.definition, path);
                    Require(Mathf.Abs(rigidbodies[0].linearDamping - GameplayLinearDamping) <= 0.0001f &&
                            Mathf.Abs(rigidbodies[0].angularDamping - expectedAngularDamping) <= 0.0001f &&
                            rigidbodies[0].interpolation == GameplayInterpolation &&
                            rigidbodies[0].collisionDetectionMode == GameplayCollisionDetection,
                        "Gameplay Rigidbody damping/interpolation/collision contract drifted: " + path);
                    Require(runtime.CapturePolicy == CapturePolicy.PhysicalAperture &&
                            runtime.RequiredCaptureDiameterOverride <= 0f,
                        "Gameplay variant changed the ordinary physical-capture policy: " + path);
                    Require(string.Equals(runtime.StableInstanceId,
                            ExpectedTemplateStableId(authoring.definition), StringComparison.Ordinal),
                        "Gameplay template stable id does not match its definition: " + path);
                    Require(templateIds.Add(runtime.StableInstanceId),
                        "Duplicate gameplay template stable id: " + runtime.StableInstanceId);
                    runtime.ValidateOrThrow();
                    var colliders = SolidColliders(root).ToArray();
                    Require(colliders.Length > 0 && colliders.All(collider =>
                            Normalize(AssetDatabase.GetAssetPath(collider.sharedMaterial)) ==
                            CollectiblePhysicsMaterialPath),
                        "Gameplay colliders do not all use the shared collectible physics material: " + path);
                    Require(result.TryAdd(authoring.definition, new GameplayVariantAudit(
                            path,
                            runtime.StableInstanceId,
                            rigidbodies[0].linearDamping,
                            rigidbodies[0].angularDamping,
                            rigidbodies[0].interpolation.ToString(),
                            rigidbodies[0].collisionDetectionMode.ToString())),
                        "Multiple gameplay variants point to definition " + authoring.definition.stableId + ".");
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return result;
        }

        private static ProductionAssetCatalogRow ValidateDefinitionAndWrapper(
            CollectibleDefinitionAsset definition,
            GameplayVariantAudit gameplay,
            string wrapperPath)
        {
            Require(!string.IsNullOrWhiteSpace(definition.stableId),
                "Definition has an empty stable id: " + AssetDatabase.GetAssetPath(definition));
            Require(definition.tier >= 1 && definition.tier <= 7 && definition.value >= 1 &&
                    definition.mass >= 0.01f,
                definition.stableId + " has invalid tier/value/mass metadata.");
            Require(!string.IsNullOrWhiteSpace(definition.semanticRole) &&
                    !string.IsNullOrWhiteSpace(definition.semanticClass) &&
                    !string.IsNullOrWhiteSpace(definition.balanceRationale) &&
                    definition.hierarchyRank >= 1,
                definition.stableId + " lacks normalized semantic metadata.");

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(wrapperPath);
                Require(IdentityPose(root.transform), "Wrapper root pose is not identity: " + wrapperPath);
                var authoring = root.GetComponentsInChildren<CollectibleAuthoring>(true);
                Require(authoring.Length == 1 && authoring[0].gameObject == root &&
                        authoring[0].definition == definition,
                    "Wrapper authoring/definition link is not one-to-one at the root: " + wrapperPath);
                var groundContacts = root.GetComponentsInChildren<Transform>(true)
                    .Where(item => item.name == "GroundContact").ToArray();
                var attachmentSockets = root.GetComponentsInChildren<Transform>(true)
                    .Where(item => item.name == "AttachmentSocket").ToArray();
                var vfxSockets = root.GetComponentsInChildren<Transform>(true)
                    .Where(item => item.name == "VFXSocket").ToArray();
                Require(groundContacts.Length == 1 && groundContacts[0].parent == root.transform &&
                        Vector3.Distance(groundContacts[0].localPosition, Vector3.zero) <= 0.001f,
                    "Wrapper ground-contact pivot is missing or offset: " + wrapperPath);
                Require(attachmentSockets.Length == 1 && attachmentSockets[0].parent == root.transform &&
                        vfxSockets.Length == 1 && vfxSockets[0].parent == root.transform,
                    "Wrapper attachment/VFX sockets are not normalized root children: " + wrapperPath);

                var renderers = root.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
                var colliders = SolidColliders(root).ToArray();
                Require(renderers.Length > 0 && colliders.Length > 0,
                    "Wrapper requires visible geometry and an enabled solid collider: " + wrapperPath);
                var rendererBounds = ProductionScaleAuditValidator.ExactRendererBoundsInRootSpace(root);
                var colliderBounds = ProductionScaleAuditValidator.ExactColliderBoundsInRootSpace(root);
                var allowedVisualBaseGap = Mathf.Max(0.10f, rendererBounds.size.y * 0.05f);
                Require(rendererBounds.min.y >= -GroundTolerance &&
                        rendererBounds.min.y <= allowedVisualBaseGap &&
                        Mathf.Abs(colliderBounds.min.y) <= GroundTolerance,
                    $"Wrapper does not meet its zero-height physical pivot: {wrapperPath}; " +
                    $"rendererMinY={rendererBounds.min.y:F4}, colliderMinY={colliderBounds.min.y:F4}.");
                var physicalDimensions = PhysicalDimensions(rendererBounds, colliderBounds);
                Require(Vector3.Distance(definition.normalizedDimensions, physicalDimensions) <= BoundsTolerance,
                    definition.stableId + " normalized dimensions differ from physical wrapper bounds: " +
                    definition.normalizedDimensions + "/" + physicalDimensions);
                var effectiveSize = Mathf.Max(XzDiagonal(rendererBounds.size), XzDiagonal(colliderBounds.size));
                Require(Mathf.Abs(definition.effectiveSize - effectiveSize) <= BoundsTolerance,
                    $"{definition.stableId} effective size is {definition.effectiveSize:F3}m, measured {effectiveSize:F3}m.");
                Require(definition.requiredCaptureDiameter + BoundsTolerance >=
                        effectiveSize + ProductionBalanceCatalog.CaptureMargin,
                    definition.stableId + " capture diameter is smaller than footprint plus margin.");
                Require(definition.placementClearanceRadius + BoundsTolerance >=
                        effectiveSize * 0.5f + ProductionBalanceCatalog.PlacementMargin,
                    definition.stableId + " placement clearance is smaller than footprint radius plus margin.");
                Require(definition.requiredCaptureDiameter <=
                        GrowthCurve.DiameterForAuthoredTier(definition.tier) *
                        RuntimeCollectibleBody.CaptureFitClearanceRatio + 0.0001f,
                    definition.stableId + " cannot pass the ordinary aperture at its authored tier.");

                var materialPaths = renderers.SelectMany(renderer => renderer.sharedMaterials)
                    .Select(material => material == null ? string.Empty : Normalize(AssetDatabase.GetAssetPath(material)))
                    .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                Require(materialPaths.Length > 0 && materialPaths.All(path => !string.IsNullOrWhiteSpace(path)),
                    "Wrapper has a missing material reference: " + wrapperPath);
                var sourcePaths = renderers.Select(RendererMesh)
                    .Where(mesh => mesh != null)
                    .Select(mesh => Normalize(AssetDatabase.GetAssetPath(mesh)))
                    .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                Require(sourcePaths.Length > 0, "Wrapper has no source mesh asset: " + wrapperPath);
                var contracts = sourcePaths.Select(LicenseForSource).Distinct().ToArray();
                Require(contracts.Length == 1,
                    "Wrapper combines source meshes governed by different provider contracts: " + wrapperPath);
                var license = contracts[0];
                Require(materialPaths.All(path => path.StartsWith(MaterialRoot, StringComparison.Ordinal) ||
                                                  license.MatchesPath(path)),
                    "Wrapper material is neither project-owned nor covered by its source license: " + wrapperPath);
                var profile = ProductionBalanceCatalog.Resolve(definition.stableId, sourcePaths[0]);
                Require(string.Equals(definition.semanticClass, profile.semanticClass, StringComparison.Ordinal) &&
                        definition.hierarchyRank == profile.hierarchyRank &&
                        Mathf.Abs(definition.effectiveSize - profile.effectiveSize) <= BoundsTolerance &&
                        definition.tier == profile.tier && definition.value == profile.valueHalfUnits &&
                        Mathf.Abs(definition.mass - profile.mass) <= 0.01f &&
                        Mathf.Abs(definition.requiredCaptureDiameter - profile.requiredCaptureDiameter) <= 0.001f &&
                        Mathf.Abs(definition.placementClearanceRadius - profile.placementClearanceRadius) <= 0.001f &&
                        string.Equals(definition.balanceRationale, profile.rationale, StringComparison.Ordinal),
                    definition.stableId + " definition does not match the semantic production balance catalog.");
                var receipts = root.GetComponentsInChildren<CuratedSourceReceipt>(true);
                Require(receipts.Length <= 1, "Wrapper has multiple source receipts: " + wrapperPath);
                if (receipts.Length == 1)
                {
                    var receiptPath = Normalize(receipts[0].SourceAssetPath);
                    Require(sourcePaths.Contains(receiptPath, StringComparer.Ordinal) &&
                            license.ProviderMatches(receipts[0].Provider) &&
                            !string.IsNullOrWhiteSpace(receipts[0].ReferenceDecision),
                        "Wrapper source receipt does not match its renderer mesh/license provider: " + wrapperPath);
                }

                return new ProductionAssetCatalogRow
                {
                    stableId = definition.stableId,
                    definitionAssetPath = Normalize(AssetDatabase.GetAssetPath(definition)),
                    wrapperPrefabPath = wrapperPath,
                    gameplayPrefabPath = gameplay.path,
                    gameplayTemplateStableId = gameplay.templateStableId,
                    gameplayLinearDamping = gameplay.linearDamping,
                    gameplayAngularDamping = gameplay.angularDamping,
                    gameplayInterpolation = gameplay.interpolation,
                    gameplayCollisionDetection = gameplay.collisionDetection,
                    provider = license.provider,
                    licenseId = license.licenseId,
                    licenseRegistrySection = license.registrySection,
                    directSourceReceipt = receipts.Length == 1,
                    sourceAssetPaths = sourcePaths,
                    materialPaths = materialPaths,
                    rendererBounds = BoundsRecord.From(rendererBounds),
                    colliderBounds = BoundsRecord.From(colliderBounds),
                    normalizedDimensions = VectorRecord.From(definition.normalizedDimensions),
                    effectiveSize = definition.effectiveSize,
                    collectibleClass = definition.collectibleClass.ToString(),
                    semanticRole = definition.semanticRole,
                    semanticClass = definition.semanticClass,
                    hierarchyRank = definition.hierarchyRank,
                    balanceRationale = definition.balanceRationale,
                    tier = definition.tier,
                    mass = definition.mass,
                    valueHalfUnits = definition.value,
                    points = definition.value * 0.5f,
                    requiredCaptureDiameter = definition.requiredCaptureDiameter,
                    placementClearanceRadius = definition.placementClearanceRadius,
                    contractPass = true
                };
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string[] PrefabPaths(string root, string prefix) =>
            AssetDatabase.FindAssets("t:Prefab", new[] { root })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();

        private static string[] DiskAssetPaths(string root, string searchPattern)
        {
            var projectRoot = Normalize(Path.GetFullPath(Path.Combine(Application.dataPath, "..")))
                .TrimEnd('/') + "/";
            var absoluteRoot = Path.GetFullPath(Path.Combine(projectRoot, root));
            Require(Directory.Exists(absoluteRoot), "Production asset directory is missing: " + absoluteRoot);
            return Directory.GetFiles(absoluteRoot, searchPattern, SearchOption.AllDirectories)
                .Select(path =>
                {
                    var fullPath = Normalize(Path.GetFullPath(path));
                    Require(fullPath.StartsWith(projectRoot, StringComparison.Ordinal),
                        "Production asset escaped the Unity project root: " + fullPath);
                    Require(File.Exists(fullPath + ".meta"),
                        "Production asset has no committed meta file: " + fullPath);
                    return fullPath.Substring(projectRoot.Length);
                })
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        private static IEnumerable<Collider> SolidColliders(GameObject root) =>
            root.GetComponentsInChildren<Collider>(true)
                .Where(collider => collider.enabled && !collider.isTrigger && collider.gameObject.activeInHierarchy);

        private static float ExpectedAngularDamping(CollectibleDefinitionAsset definition, string gameplayPath) =>
            gameplayPath.Contains("/CompleteCurated/", StringComparison.Ordinal) ||
            HighAngularDampingLegacyIds.Contains(definition.stableId)
                ? CuratedGameplayAngularDamping
                : GameplayAngularDamping;

        private static string ExpectedTemplateStableId(CollectibleDefinitionAsset definition)
        {
            const string curatedPrefix = "curated-";
            return definition.stableId.StartsWith(curatedPrefix, StringComparison.Ordinal)
                ? "template-complete-" + definition.stableId.Substring(curatedPrefix.Length)
                : "template-" + definition.stableId;
        }

        private static Mesh RendererMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            return renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }

        private static Vector3 PhysicalDimensions(Bounds rendererBounds, Bounds colliderBounds) => new Vector3(
            rendererBounds.size.x > 0.0001f ? rendererBounds.size.x : colliderBounds.size.x,
            rendererBounds.size.y > 0.0001f ? rendererBounds.size.y : colliderBounds.size.y,
            rendererBounds.size.z > 0.0001f ? rendererBounds.size.z : colliderBounds.size.z);

        private static float XzDiagonal(Vector3 size) =>
            Mathf.Sqrt(size.x * size.x + size.z * size.z);

        private static bool IdentityPose(Transform transform) =>
            Vector3.Distance(transform.localPosition, Vector3.zero) <= 0.0001f &&
            Quaternion.Angle(transform.localRotation, Quaternion.identity) <= 0.001f &&
            Vector3.Distance(transform.localScale, Vector3.one) <= 0.0001f;

        private static LicenseContract LicenseForSource(string sourcePath)
        {
            var matches = LicenseContracts.Where(contract => contract.MatchesPath(sourcePath)).ToArray();
            Require(matches.Length == 1, "Source asset has no unambiguous license mapping: " + sourcePath);
            return matches[0];
        }

        private static void ValidateLicenseRegistry()
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, LicenseRegistryRelativePath));
            Require(File.Exists(path), "Third-party asset license registry is missing: " + path);
            var registry = File.ReadAllText(path);
            foreach (var contract in LicenseContracts)
                Require(registry.Contains(contract.registrySection, StringComparison.Ordinal),
                    "License registry is missing the provider section: " + contract.registrySection);
        }

        private static void WriteReport(ProductionAssetCatalogReport report)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, EvidenceRelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ??
                                      throw new InvalidOperationException("Asset catalog evidence path is invalid."));
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        }

        private static string Normalize(string path) => (path ?? string.Empty).Replace('\\', '/');

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct GameplayVariantAudit
        {
            internal readonly string path;
            internal readonly string templateStableId;
            internal readonly float linearDamping;
            internal readonly float angularDamping;
            internal readonly string interpolation;
            internal readonly string collisionDetection;

            internal GameplayVariantAudit(
                string path,
                string templateStableId,
                float linearDamping,
                float angularDamping,
                string interpolation,
                string collisionDetection)
            {
                this.path = path;
                this.templateStableId = templateStableId;
                this.linearDamping = linearDamping;
                this.angularDamping = angularDamping;
                this.interpolation = interpolation;
                this.collisionDetection = collisionDetection;
            }
        }

        private sealed class LicenseContract : IEquatable<LicenseContract>
        {
            internal readonly string sourceRoot;
            internal readonly string provider;
            internal readonly string licenseId;
            internal readonly string registrySection;

            internal LicenseContract(string sourceRoot, string provider, string licenseId, string registrySection)
            {
                this.sourceRoot = sourceRoot;
                this.provider = provider;
                this.licenseId = licenseId;
                this.registrySection = registrySection;
            }

            internal bool MatchesPath(string path) => path.StartsWith(sourceRoot, StringComparison.Ordinal);
            internal bool ProviderMatches(string value) =>
                !string.IsNullOrWhiteSpace(value) &&
                (string.Equals(provider, value, StringComparison.OrdinalIgnoreCase) ||
                 provider.StartsWith(value, StringComparison.OrdinalIgnoreCase));

            public bool Equals(LicenseContract other) => ReferenceEquals(this, other);
            public override bool Equals(object obj) => ReferenceEquals(this, obj);
            public override int GetHashCode() => sourceRoot.GetHashCode();
        }

        [Serializable]
        private sealed class ProductionAssetCatalogReport
        {
            public string schema;
            public string status;
            public string generatedUtc;
            public string unityVersion;
            public string placementScope;
            public int definitionCount;
            public int wrapperPrefabCount;
            public int gameplayPrefabCount;
            public int diskDefinitionFileCount;
            public int diskWrapperPrefabCount;
            public int diskGameplayBodyPrefabCount;
            public int allowlistedGameplayNonBodyPrefabCount;
            public int uniqueStableIdCount;
            public int materialPathCount;
            public int projectMaterialPathCount;
            public int licensedSourceMaterialPathCount;
            public int sourceAssetCount;
            public int providerCount;
            public int licenseCount;
            public int directSourceReceiptCount;
            public int compositeDefinitionCount;
            public int compositeGameplayPrefabCount;
            public int compositeUniqueStableIdCount;
            public string compositeContract;
            public ProductionAssetCatalogRow[] rows = Array.Empty<ProductionAssetCatalogRow>();
            public CompositePartCatalogRow[] compositeRows = Array.Empty<CompositePartCatalogRow>();
            public LicenseSummary[] licenses = Array.Empty<LicenseSummary>();
            public string failure = string.Empty;
        }

        [Serializable]
        private sealed class ProductionAssetCatalogRow
        {
            public string stableId;
            public string definitionAssetPath;
            public string wrapperPrefabPath;
            public string gameplayPrefabPath;
            public string gameplayTemplateStableId;
            public float gameplayLinearDamping;
            public float gameplayAngularDamping;
            public string gameplayInterpolation;
            public string gameplayCollisionDetection;
            public string provider;
            public string licenseId;
            public string licenseRegistrySection;
            public bool directSourceReceipt;
            public string[] sourceAssetPaths;
            public string[] materialPaths;
            public BoundsRecord rendererBounds;
            public BoundsRecord colliderBounds;
            public VectorRecord normalizedDimensions;
            public float effectiveSize;
            public string collectibleClass;
            public string semanticRole;
            public string semanticClass;
            public int hierarchyRank;
            public string balanceRationale;
            public int tier;
            public float mass;
            public int valueHalfUnits;
            public float points;
            public float requiredCaptureDiameter;
            public float placementClearanceRadius;
            public bool contractPass;
        }

        [Serializable]
        private sealed class CompositePartCatalogRow
        {
            public string stableId;
            public string definitionAssetPath;
            public string gameplayPrefabPath;
            public string gameplayTemplateStableId;
            public string generatedMeshPath;
            public string[] materialPaths;
            public int tier;
            public float mass;
            public int valueHalfUnits;
            public float requiredCaptureDiameter;
            public float placementClearanceRadius;
            public bool contractPass;
        }

        [Serializable]
        private sealed class LicenseSummary
        {
            public string licenseId;
            public string provider;
            public int wrapperCount;
            public int sourceAssetCount;
        }

        [Serializable]
        private struct VectorRecord
        {
            public float x;
            public float y;
            public float z;

            internal static VectorRecord From(Vector3 value) => new VectorRecord
            {
                x = value.x,
                y = value.y,
                z = value.z
            };
        }

        [Serializable]
        private struct BoundsRecord
        {
            public VectorRecord center;
            public VectorRecord size;

            internal static BoundsRecord From(Bounds value) => new BoundsRecord
            {
                center = VectorRecord.From(value.center),
                size = VectorRecord.From(value.size)
            };
        }
    }
}
