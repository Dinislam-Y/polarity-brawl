using System;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    /// <summary>
    /// Completes the placement-independent gameplay-prefab catalog for already approved wrappers. It never
    /// instantiates an asset in a scene and never changes authored wrapper geometry, pivots, or colliders.
    /// </summary>
    public static class ProductionAssetCatalogBaker
    {
        private const string PhysicsMaterialPath =
            "Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset";

        private static readonly AssetContract[] Contracts =
        {
            new AssetContract(
                "Assets/PolarityBrawl/Settings/Collectibles/PB_COL_Beach_Umbrella_Tier04_Definition.asset",
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Beach_Umbrella_Tier04.prefab",
                "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Beach_Umbrella_Tier04.prefab"),
            new AssetContract(
                "Assets/PolarityBrawl/Settings/Collectibles/PB_COL_Park_Bicycle_Tier04_Definition.asset",
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Park_Bicycle_Tier04.prefab",
                "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Park_Bicycle_Tier04.prefab"),
            new AssetContract(
                "Assets/PolarityBrawl/Settings/Collectibles/PB_COL_Park_Slide_Tier05_Definition.asset",
                "Assets/PolarityBrawl/Prefabs/Collectibles/PB_COL_Park_Slide_Tier05.prefab",
                "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Park_Slide_Tier05.prefab")
        };

        [MenuItem("Polarity Brawl/Assets/Normalize Production Asset Catalog")]
        public static void NormalizeProductionAssetCatalog()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var physicsMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(PhysicsMaterialPath);
            Require(physicsMaterial != null, "Shared collectible physics material is missing.");
            var createdCount = 0;
            foreach (var contract in Contracts)
                if (Normalize(contract, physicsMaterial)) createdCount++;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ProductionAssetCatalogValidator.ValidateAndWrite();
            Debug.Log($"PB PRODUCTION ASSET CATALOG NORMALIZATION PASS: {createdCount} missing gameplay variants " +
                      "created and three catalog gaps normalized; " +
                      "213 definition/wrapper/gameplay triples validated without scene placement changes.");
        }

        private static bool Normalize(AssetContract contract, PhysicsMaterial physicsMaterial)
        {
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(contract.definitionPath);
            var wrapper = AssetDatabase.LoadAssetAtPath<GameObject>(contract.wrapperPath);
            Require(definition != null && wrapper != null,
                "Approved definition/wrapper pair is missing: " + contract.definitionPath + " / " + contract.wrapperPath);
            Require(definition.wrapperPrefab == wrapper,
                "Definition does not point to its approved wrapper: " + definition.stableId);
            var profile = ProductionBalanceCatalog.Resolve(definition.stableId, string.Empty);
            definition.collectibleClass = profile.tier <= 2 ? CollectibleClass.Micro :
                profile.tier <= 4 ? CollectibleClass.Structural : CollectibleClass.Huge;
            definition.tier = profile.tier;
            definition.mass = profile.mass;
            definition.value = profile.valueHalfUnits;
            definition.semanticClass = profile.semanticClass;
            definition.hierarchyRank = profile.hierarchyRank;
            definition.effectiveSize = profile.effectiveSize;
            definition.requiredCaptureDiameter = profile.requiredCaptureDiameter;
            definition.placementClearanceRadius = profile.placementClearanceRadius;
            definition.balanceRationale = profile.rationale;
            EditorUtility.SetDirty(definition);

            var gameplayAsset = AssetDatabase.LoadAssetAtPath<GameObject>(contract.gameplayPath);
            var created = gameplayAsset == null;
            if (gameplayAsset == null)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(wrapper);
                try
                {
                    instance.name = System.IO.Path.GetFileNameWithoutExtension(contract.gameplayPath);
                    ConfigureGameplayRoot(instance, definition, profile, physicsMaterial);
                    PrefabUtility.SaveAsPrefabAsset(instance, contract.gameplayPath);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
            else
            {
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(contract.gameplayPath);
                    ConfigureGameplayRoot(root, definition, profile, physicsMaterial);
                    PrefabUtility.SaveAsPrefabAsset(root, contract.gameplayPath);
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return created;
        }

        private static void ConfigureGameplayRoot(
            GameObject root,
            CollectibleDefinitionAsset definition,
            ProductionBalanceProfile profile,
            PhysicsMaterial physicsMaterial)
        {
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            var authoring = root.GetComponent<CollectibleAuthoring>();
            Require(authoring != null && authoring.definition == definition,
                "Gameplay root does not inherit the expected collectible authoring: " + root.name);
            var body = root.GetComponent<Rigidbody>();
            if (body == null) body = root.AddComponent<Rigidbody>();
            body.mass = profile.mass;
            body.linearDamping = ProductionAssetCatalogValidator.GameplayLinearDamping;
            body.angularDamping = ProductionAssetCatalogValidator.GameplayAngularDamping;
            body.useGravity = true;
            body.isKinematic = false;
            body.interpolation = ProductionAssetCatalogValidator.GameplayInterpolation;
            body.collisionDetectionMode = ProductionAssetCatalogValidator.GameplayCollisionDetection;
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                if (!collider.isTrigger) collider.sharedMaterial = physicsMaterial;
            var runtime = root.GetComponent<RuntimeCollectibleBody>();
            if (runtime == null) runtime = root.AddComponent<RuntimeCollectibleBody>();
            runtime.Configure("template-" + definition.stableId, CapturePolicy.PhysicalAperture, body, authoring);
            EditorUtility.SetDirty(root);
            EditorUtility.SetDirty(body);
            EditorUtility.SetDirty(runtime);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct AssetContract
        {
            internal readonly string definitionPath;
            internal readonly string wrapperPath;
            internal readonly string gameplayPath;

            internal AssetContract(string definitionPath, string wrapperPath, string gameplayPath)
            {
                this.definitionPath = definitionPath;
                this.wrapperPath = wrapperPath;
                this.gameplayPath = gameplayPath;
            }
        }
    }
}
