using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    /// <summary>Keeps 9-sliced Warm Paper corners at a fixed visual radius across CanvasScaler sizes.</summary>
    public static class WarmPaperUiGeometry
    {
        public const float CardRadiusPixels = 24f;
        public const float ActionRadiusPixels = 18f;
        public const float RowRadiusPixels = 16f;
        public const float AppBarRadiusPixels = 18f;
        public const float TrackRadiusPixels = 6f;

        public static void ApplySlicedRadius(Image image, float visualRadiusPixels,
            float visualCanvasScale)
        {
            if (image == null || image.sprite == null || image.type != Image.Type.Sliced ||
                visualRadiusPixels <= 0f) return;

            var sourceRadiusPixels = SourceRadiusPixels(image.sprite);
            if (sourceRadiusPixels <= 0f) return;

            var canvas = image.canvas;
            var referencePixelsPerUnit = canvas == null ? 100f : canvas.referencePixelsPerUnit;
            var spritePixelsPerUnit = Mathf.Max(0.0001f, image.sprite.pixelsPerUnit);
            var scale = Mathf.Max(0.0001f, visualCanvasScale);
            var nativeCanvasRadius = sourceRadiusPixels * referencePixelsPerUnit / spritePixelsPerUnit;
            var targetCanvasRadius = visualRadiusPixels / scale;
            image.pixelsPerUnitMultiplier = Mathf.Max(0.01f, nativeCanvasRadius / targetCanvasRadius);
        }

        public static void ApplyButtonRadius(Button button, float visualRadiusPixels,
            float visualCanvasScale)
        {
            if (button == null) return;
            foreach (var image in button.GetComponentsInChildren<Image>(true))
            {
                switch (image.name)
                {
                    case "WarmShadow":
                    case "WarmBody":
                    case "WarmHighlight":
                    case "WarmOutline":
                        ApplySlicedRadius(image, visualRadiusPixels, visualCanvasScale);
                        break;
                }
            }
        }

        public static float EstimateVisualRadius(Image image, float visualCanvasScale)
        {
            if (image == null || image.sprite == null || image.type != Image.Type.Sliced)
                return 0f;

            var sourceRadiusPixels = SourceRadiusPixels(image.sprite);
            if (sourceRadiusPixels <= 0f) return 0f;
            var canvas = image.canvas;
            var referencePixelsPerUnit = canvas == null ? 100f : canvas.referencePixelsPerUnit;
            var spritePixelsPerUnit = Mathf.Max(0.0001f, image.sprite.pixelsPerUnit);
            var multiplier = Mathf.Max(0.0001f, image.pixelsPerUnitMultiplier);
            return sourceRadiusPixels * referencePixelsPerUnit /
                   (spritePixelsPerUnit * multiplier) * Mathf.Max(0.0001f, visualCanvasScale);
        }

        private static float SourceRadiusPixels(Sprite sprite)
        {
            var border = sprite.border;
            var radius = float.MaxValue;
            if (border.x > 0f) radius = Mathf.Min(radius, border.x);
            if (border.y > 0f) radius = Mathf.Min(radius, border.y);
            if (border.z > 0f) radius = Mathf.Min(radius, border.z);
            if (border.w > 0f) radius = Mathf.Min(radius, border.w);
            return radius == float.MaxValue ? 0f : radius;
        }
    }
}
