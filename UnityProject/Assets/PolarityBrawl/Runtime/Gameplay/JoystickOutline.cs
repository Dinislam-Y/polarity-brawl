using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>Resolution-independent, transparent-centred joystick outline.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class JoystickOutline : UnityEngine.UI.MaskableGraphic
    {
        protected override void OnPopulateMesh(UnityEngine.UI.VertexHelper mesh)
        {
            mesh.Clear();
            const int segments = 128;
            var rect = GetPixelAdjustedRect();
            var radius = Mathf.Min(rect.width, rect.height) * .5f;
            var stroke = radius * .036f;
            var aa = Mathf.Min(stroke * .25f, 1f / Mathf.Max(.001f, canvas == null ? 1f : canvas.scaleFactor));
            var radii = new[] { radius, radius - aa, radius - stroke + aa, radius - stroke };
            for (var band = 0; band < radii.Length; band++)
            for (var i = 0; i <= segments; i++)
            {
                var angle = i * Mathf.PI * 2f / segments;
                var tint = color;
                if (band == 0 || band == 3) tint.a = 0f;
                mesh.AddVert(rect.center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radii[band], tint, Vector2.zero);
            }
            for (var band = 0; band < 3; band++)
            for (var i = 0; i < segments; i++)
            {
                var a = band * (segments + 1) + i;
                var b = a + segments + 1;
                mesh.AddTriangle(a, a + 1, b);
                mesh.AddTriangle(a + 1, b + 1, b);
            }
        }
    }
}
