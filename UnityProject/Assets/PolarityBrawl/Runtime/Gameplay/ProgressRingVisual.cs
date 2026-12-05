using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Runtime
{
    /// <summary>Shared, collider-free presentation meshes; source prefab assets remain untouched.</summary>
    public static class ProgressRingVisual
    {
        private const string OutlineName = "IndicatorOutline";
        private static Mesh fillMesh, outlineMesh;
        private static Material outlineMaterial;

        public static void Apply(Transform segment)
        {
            ApertureVisualContract.ApplyProgressTransform(segment);
            var filter = segment.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null || (fillMesh != null && filter.sharedMesh == fillMesh)) return;
            var renderer = segment.GetComponent<MeshRenderer>();
            if (renderer == null) return;
            if (fillMesh == null)
            {
                fillMesh = CreateMesh(filter.sharedMesh, false);
                outlineMesh = CreateMesh(filter.sharedMesh, true);
            }
            filter.sharedMesh = fillMesh;
            if (segment.Find(OutlineName) != null) return;
            if (outlineMaterial == null)
            {
                outlineMaterial = new Material(renderer.sharedMaterial)
                { name = "Growth indicator black outline", hideFlags = HideFlags.HideAndDontSave };
                if (outlineMaterial.HasProperty("_BaseColor")) outlineMaterial.SetColor("_BaseColor", Color.black);
                if (outlineMaterial.HasProperty("_Color")) outlineMaterial.SetColor("_Color", Color.black);
                if (outlineMaterial.HasProperty("_EmissionColor")) outlineMaterial.SetColor("_EmissionColor", Color.black);
            }
            var outline = new GameObject(OutlineName) { layer = segment.gameObject.layer };
            outline.transform.SetParent(segment, false);
            outline.transform.localPosition = new Vector3(0, -.001f, 0);
            outline.AddComponent<MeshFilter>().sharedMesh = outlineMesh;
            var border = outline.AddComponent<MeshRenderer>();
            border.sharedMaterial = outlineMaterial;
            border.shadowCastingMode = ShadowCastingMode.Off;
            border.receiveShadows = false;
        }

        private static Mesh CreateMesh(Mesh source, bool outline)
        {
            var vertices = source.vertices;
            var minRadius = float.PositiveInfinity;
            var maxRadius = 0f;
            var minAngle = float.PositiveInfinity;
            var maxAngle = float.NegativeInfinity;
            foreach (var vertex in vertices)
            {
                var radius = new Vector2(vertex.x, vertex.z).magnitude;
                var angle = Mathf.Atan2(vertex.x, vertex.z);
                minRadius = Mathf.Min(minRadius, radius); maxRadius = Mathf.Max(maxRadius, radius);
                minAngle = Mathf.Min(minAngle, angle); maxAngle = Mathf.Max(maxAngle, angle);
            }
            var midRadius = (minRadius + maxRadius) * .5f;
            for (var i = 0; i < vertices.Length; i++)
            {
                var radius = new Vector2(vertices[i].x, vertices[i].z).magnitude;
                var angle = Mathf.Atan2(vertices[i].x, vertices[i].z);
                var mapped = ApertureVisualContract.RimOuterRadius + (radius - minRadius) * ApertureVisualContract.ProgressScale;
                if (outline)
                {
                    mapped += radius < midRadius ? -.006f : .006f;
                    angle = Mathf.Lerp(minAngle - .35f * Mathf.Deg2Rad, maxAngle + .35f * Mathf.Deg2Rad,
                        Mathf.InverseLerp(minAngle, maxAngle, angle));
                }
                vertices[i] = new Vector3(Mathf.Sin(angle) * mapped, vertices[i].y, Mathf.Cos(angle) * mapped);
            }
            var mesh = Object.Instantiate(source);
            mesh.name = outline ? "Growth segment outline" : "Growth segment attached";
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
