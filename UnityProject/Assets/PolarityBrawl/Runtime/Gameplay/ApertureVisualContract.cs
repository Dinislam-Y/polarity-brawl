using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Shared authored-asset contract for the aperture bowl. Keeping these values in the runtime
    /// assembly lets the baker, saved-scene validator, and tests verify one identical specification.
    /// </summary>
    public static class ApertureVisualContract
    {
        public const string PrefabPath = "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_Aperture.prefab";
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public const string MeshPath =
            "Assets/PolarityBrawl/Art/Project/ArenaMeshes/PB_MESH_ApertureCavity.asset";
        public const string RimMeshPath =
            "Assets/PolarityBrawl/Art/Project/ArenaMeshes/PB_MESH_ApertureRim.asset";
        public const string VoidMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_ApertureVoid.mat";
        public const string WallMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ApertureCavityWall.mat";
        public const string StencilMaskMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ApertureStencilMask.mat";
        public const string StencilMaskShaderName = "PolarityBrawl/Aperture Stencil Mask";
        public const string CavityWallShaderName = "PolarityBrawl/Aperture Cavity Wall";
        public const string MaskedSurfaceShaderName = "PolarityBrawl/Aperture Masked Lit";
        public const string ShadowCutShaderPropertyName = "_PBApertureCenterRadius";
        public const string StencilMaskName = "SurfaceStencilMask";
        public static readonly string[] SurfaceSourceMaterialPaths =
        {
            "Assets/PolarityBrawl/Materials/PB_MAT_Paving.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_BoardwalkWood.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_SandLight.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrass.mat"
        };
        public static readonly string[] MaskedSurfaceMaterialPaths =
        {
            "Assets/PolarityBrawl/Materials/PB_MAT_Paving_ApertureMasked.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_BoardwalkWood_ApertureMasked.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_SandLight_ApertureMasked.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep_ApertureMasked.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrass_ApertureMasked.mat"
        };

        public const int SegmentCount = 64;
        public const int ExpectedVertexCount = (SegmentCount + 1) * 2;
        public const int ExpectedTriangleIndexCount = SegmentCount * 6;
        public const float OuterRadius = 0.59f;
        public const float InnerRadius = OuterRadius;
        public const float RimOuterRadius = 0.70f;
        // The stencil uses the saved opening disc, whose authored radius matches OuterRadius.
        // Scale it through the complete rim footprint so the support surface can never compete
        // with the coplanar rim in the depth buffer.
        public const float StencilMaskScale = RimOuterRadius / OuterRadius;
        // The Visual root is anchored to the 0.12 m support plane while the aperture root stays at 0.138 m.
        // Horizontal growth does not stretch the cavity vertically. The stencil cuts
        // the support surfaces; the wall and bottom occupy actual depth below them.
        public const float VisualSurfaceOffsetY = -0.018f;
        public const float BowlDepth = 4f;
        public const float WallTopY = 0f;
        public const float BowlBottomY = -BowlDepth;
        // Keep the legacy anchor stable for serialized references and offset the planar rim mesh itself.
        // The rendered surface therefore participates in normal depth occlusion below grounded props.
        public const float RimAnchorY = 0.070f;
        // The floor is removed by stencil beneath the complete rim footprint, so the rim can live on the
        // actual support plane. Keeping this at zero prevents aperture growth from lifting the rim
        // over thin props at later levels.
        public const float RimSurfaceY = 0f;
        public const float RimMeshVerticalOffset = RimSurfaceY - RimAnchorY;
        // Above the ground, pavement and rail surface layers on every map.
        public const float ProgressY = 0.081f;
        public const float ProgressScale = 1.5f;

        public static void ApplyProgressTransform(Transform segment)
        {
            var position = segment.localPosition;
            position.y = ProgressY;
            segment.localPosition = position;
            segment.localScale = Vector3.one;
        }
        public const float StencilMaskY = 0.001f;
        public const float BottomDiscOverlap = 0.015f;
        public const float BottomDiscScale = (InnerRadius + BottomDiscOverlap) / OuterRadius;

        public static readonly Color VoidColor = Color.black;
        // Authored wall tint after the e057c1b1 cavity-darkening pass: near-black
        // with a faint blue cast; the shader's depth/facing shading lifts the result.
        public static readonly Color WallColor = new Color(.09f, .09f, .10f, 1f);

        public static float DepthForOpening(float diameter) => Mathf.Max(BowlDepth, diameter * 2f);
    }
}
