using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [CreateAssetMenu(menuName = "Polarity Brawl/Collectible Definition")]
    public sealed class CollectibleDefinitionAsset : ScriptableObject
    {
        public string stableId;
        public CollectibleClass collectibleClass;
        [Min(1)] public int tier = 1;
        public Vector3 normalizedDimensions = Vector3.one;
        [Min(0.01f)] public float mass = 1f;
        [Min(1)] public int value = 1;
        public string semanticRole;
        [Header("Production scale and balance audit")]
        public string semanticClass;
        [Min(1)] public int hierarchyRank = 1;
        [Min(0.01f)] public float effectiveSize = 1f;
        [Min(0.01f)] public float requiredCaptureDiameter;
        [Min(0.01f)] public float placementClearanceRadius;
        [TextArea] public string balanceRationale;
        public GameObject wrapperPrefab;
        [Tooltip("Explicit Workshop mass opt-in; legacy definitions retain saved Rigidbody policy.")]
        public bool workshopUseDefinitionBalance;

        public CollectibleDto ToCore()
        {
            return new CollectibleDto(
                new StableId(stableId),
                collectibleClass,
                new DimensionsDto(normalizedDimensions.x, normalizedDimensions.y, normalizedDimensions.z),
                mass,
                value,
                semanticRole);
        }
    }
}
