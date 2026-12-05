using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [CreateAssetMenu(menuName = "Polarity Brawl/Visual Theme")]
    public sealed class VisualThemeAsset : ScriptableObject
    {
        [Header("Palette")]
        public Color sandBase;
        public Color sandLight;
        public Color lagoon;
        public Color lagoonDeep;
        public Color sky;
        public Color coral;
        public Color mint;
        public Color warmYellow;
        public Color warmWhite;
        public Color foliage;
        public Color foliageDark;
        public Color pull;
        public Color push;

        [Header("Shared URP Materials")]
        public List<Material> sharedMaterials = new List<Material>();

        [Header("Lighting")]
        public Color sunColor;
        [Range(0f, 2f)] public float sunIntensity = 1f;
        [Range(0f, 1f)] public float shadowStrength = 0.33f;
    }
}
