using UnityEngine;

namespace PolarityBrawl.Runtime.DownloadedAssets
{
    /// <summary>
    /// Saved provenance and placement receipt for one production collectible wrapper.
    /// The referenced vendor prefab remains a connected child instance.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DownloadedAssetPlacementMarker : MonoBehaviour
    {
        [SerializeField] private int ordinal;
        [SerializeField] private string packageId;
        [SerializeField] private string sourceGuid;
        [SerializeField] private string sourceAssetPath;
        [SerializeField] private GameObject sourcePrefab;
        [SerializeField] private string routeMicroScene;
        [SerializeField] private string artZone;
        [SerializeField] private string placementRole;
        [SerializeField] private string semanticCluster;
        [SerializeField] private string compositionLayer;
        [SerializeField] private Vector3 manifestPosition;
        [SerializeField] private float manifestYaw;
        [SerializeField] private Vector3 resolvedPosition;
        [SerializeField] private Vector3 sourceVisualLocalEuler;
        [SerializeField] private float visualLift;
        [SerializeField] private float uniformScale;
        [SerializeField] private float targetCaptureDiameter;
        [SerializeField] private Vector3 normalizedRendererDimensions;
        [SerializeField] private string[] materialMappings;

        public int Ordinal => ordinal;
        public string PackageId => packageId;
        public string SourceGuid => sourceGuid;
        public string SourceAssetPath => sourceAssetPath;
        public GameObject SourcePrefab => sourcePrefab;
        public string RouteMicroScene => routeMicroScene;
        public string ArtZone => artZone;
        public string PlacementRole => placementRole;
        public string SemanticCluster => semanticCluster;
        public string CompositionLayer => compositionLayer;
        public Vector3 ManifestPosition => manifestPosition;
        public float ManifestYaw => manifestYaw;
        public Vector3 ResolvedPosition => resolvedPosition;
        public Vector3 SourceVisualLocalEuler => sourceVisualLocalEuler;
        public float VisualLift => visualLift;
        public float UniformScale => uniformScale;
        public float TargetCaptureDiameter => targetCaptureDiameter;
        public Vector3 NormalizedRendererDimensions => normalizedRendererDimensions;
        public string[] MaterialMappings => materialMappings;

        public void Configure(
            int sourceOrdinal,
            string package,
            string guid,
            string assetPath,
            GameObject prefab,
            string route,
            string zone,
            string role,
            string cluster,
            string layer,
            Vector3 authoredPosition,
            float authoredYaw,
            Vector3 finalPosition,
            Vector3 correctedSourceEuler,
            float correctedVisualLift,
            float scale,
            float captureDiameter,
            Vector3 rendererDimensions,
            string[] mappings)
        {
            ordinal = sourceOrdinal;
            packageId = package;
            sourceGuid = guid;
            sourceAssetPath = assetPath;
            sourcePrefab = prefab;
            routeMicroScene = route;
            artZone = zone;
            placementRole = role;
            semanticCluster = cluster;
            compositionLayer = layer;
            manifestPosition = authoredPosition;
            manifestYaw = authoredYaw;
            resolvedPosition = finalPosition;
            sourceVisualLocalEuler = correctedSourceEuler;
            visualLift = correctedVisualLift;
            uniformScale = scale;
            targetCaptureDiameter = captureDiameter;
            normalizedRendererDimensions = rendererDimensions;
            materialMappings = mappings ?? System.Array.Empty<string>();
        }
    }
}
