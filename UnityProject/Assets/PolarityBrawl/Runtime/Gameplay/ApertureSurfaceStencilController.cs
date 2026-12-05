using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Applies saved stencil-aware material assets only to the arena support and authored surface patches.
    /// Collectible renderers keep their original materials, so a prop remains fully painted while it falls
    /// through the moving floor cutout.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ApertureSurfaceStencilController : MonoBehaviour
    {
        private static readonly int ApertureCenterRadiusProperty =
            Shader.PropertyToID(ApertureVisualContract.ShadowCutShaderPropertyName);

        [SerializeField] private Material[] sourceMaterials = Array.Empty<Material>();
        [SerializeField] private Material[] maskedSurfaceMaterials = Array.Empty<Material>();

        private readonly Dictionary<Renderer, Material[]> originalMaterials = new();
        private readonly Dictionary<Material, Material> replacements = new();
        private Transform visualRoot;
        private Transform cavityWall;
        private Transform cavityBottom;
        private Renderer cavityRenderer;
        private MaterialPropertyBlock cavityProperties;
        private float lastCavityDepth = float.NaN;
        private float lastCavityRadius = float.NaN;
        private float lastSurfaceY = float.NaN;
        private static readonly int SurfaceYProperty = Shader.PropertyToID("_SurfaceY");
        private static readonly int FadeDepthProperty = Shader.PropertyToID("_FadeDepth");
        private bool isBound;

        public int BoundRendererCount => originalMaterials.Count;
        public int ConfiguredMaterialPairCount => Mathf.Min(sourceMaterials.Length, maskedSurfaceMaterials.Length);
        public bool HasCompleteSavedConfiguration =>
            sourceMaterials.Length == ApertureVisualContract.SurfaceSourceMaterialPaths.Length &&
            maskedSurfaceMaterials.Length == ApertureVisualContract.MaskedSurfaceMaterialPaths.Length &&
            Array.TrueForAll(sourceMaterials, material => material != null) &&
            Array.TrueForAll(maskedSurfaceMaterials, material =>
                material != null && material.shader != null &&
                material.shader.name == ApertureVisualContract.MaskedSurfaceShaderName);

        private void Awake()
        {
            visualRoot = transform.Find("Visual");
            UpdateShadowCutShaderProperty();
        }

        private void LateUpdate()
        {
            UpdateShadowCutShaderProperty();
        }

        public void Configure(Material[] sources, Material[] masked)
        {
            sourceMaterials = sources ?? Array.Empty<Material>();
            maskedSurfaceMaterials = masked ?? Array.Empty<Material>();
        }

        public void SetCavityDepth(float depth)
        {
            if (visualRoot == null) visualRoot = transform.Find("Visual");
            if (visualRoot == null) return;
            var radius = ApertureVisualContract.OuterRadius * Mathf.Abs(visualRoot.lossyScale.x);
            var surfaceY = visualRoot.position.y;
            if (lastCavityDepth == depth && lastCavityRadius == radius && lastSurfaceY == surfaceY) return;
            lastCavityDepth = depth;
            lastCavityRadius = radius;
            lastSurfaceY = surfaceY;
            if (cavityWall == null) cavityWall = visualRoot.Find("CavityInnerWall");
            if (cavityBottom == null) cavityBottom = visualRoot.Find("DarkOpening");
            if (cavityWall != null)
                cavityWall.localScale = new Vector3(1f, depth / ApertureVisualContract.BowlDepth, 1f);
            if (cavityBottom != null)
                cavityBottom.localPosition = new Vector3(0f, -depth, 0f);
            if (cavityRenderer == null && cavityWall != null) cavityRenderer = cavityWall.GetComponent<Renderer>();
            if (cavityRenderer != null)
            {
                cavityProperties ??= new MaterialPropertyBlock();
                cavityProperties.SetFloat(SurfaceYProperty, surfaceY);
                cavityProperties.SetFloat(FadeDepthProperty, Mathf.Max(.15f, radius * .7f));
                cavityRenderer.SetPropertyBlock(cavityProperties);
            }
        }

        public void Bind(Collider supportCollider, IReadOnlyList<ArenaMicroScene> microScenes)
        {
            if (isBound) return;
            isBound = true;
            replacements.Clear();
            var count = Mathf.Min(sourceMaterials.Length, maskedSurfaceMaterials.Length);
            for (var index = 0; index < count; index++)
            {
                var source = sourceMaterials[index];
                var masked = maskedSurfaceMaterials[index];
                if (source != null && masked != null) replacements[source] = masked;
            }

            if (supportCollider != null)
            {
                var fixtureRoot = supportCollider.transform.parent;
                var fixtureRenderers = fixtureRoot == null
                    ? supportCollider.GetComponents<Renderer>()
                    : fixtureRoot.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in fixtureRenderers) Apply(renderer);
            }
            if (microScenes == null) return;
            for (var index = 0; index < microScenes.Count; index++)
            {
                var microScene = microScenes[index];
                if (microScene == null || microScene.SurfacePatch == null) continue;
                foreach (var renderer in microScene.SurfacePatch.GetComponentsInChildren<Renderer>(true)) Apply(renderer);
            }
        }

        private void OnDestroy()
        {
            foreach (var pair in originalMaterials)
                if (pair.Key != null) pair.Key.sharedMaterials = pair.Value;
            originalMaterials.Clear();
            replacements.Clear();
            Shader.SetGlobalVector(ApertureCenterRadiusProperty, new Vector4(0f, 0f, 0f, -1f));
        }

        private void UpdateShadowCutShaderProperty()
        {
            if (visualRoot == null) visualRoot = transform.Find("Visual");
            if (visualRoot == null) return;
            var scale = visualRoot.lossyScale;
            var radius = ApertureVisualContract.OuterRadius *
                         Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var center = visualRoot.position;
            Shader.SetGlobalVector(ApertureCenterRadiusProperty,
                new Vector4(center.x, center.z, radius, radius * radius));
        }

        private void Apply(Renderer renderer)
        {
            if (renderer == null || originalMaterials.ContainsKey(renderer)) return;
            var materials = renderer.sharedMaterials;
            var replaced = false;
            var updated = (Material[])materials.Clone();
            for (var index = 0; index < updated.Length; index++)
            {
                if (!replacements.TryGetValue(updated[index], out var replacement)) continue;
                updated[index] = replacement;
                replaced = true;
            }
            if (!replaced) return;
            originalMaterials.Add(renderer, materials);
            renderer.sharedMaterials = updated;
        }
    }
}
