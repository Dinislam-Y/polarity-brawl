using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    /// <summary>
    /// Read-only diagnostics over the same renderer meshes used by production capture.
    /// These helpers never touch RuntimeCollectibleBody's lazy capture cache and never
    /// add, remove, enable or resize physics components.
    /// </summary>
    public static partial class WorkshopGeometry
    {
        sealed class VisualAdminCaptureSample
        {
            public Vector3[] world;
            public int[] triangles;
        }

        public static List<Vector3> CaptureVerticesReadOnly(RuntimeCollectibleBody owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            return CaptureSamples(owner).SelectMany(x => x.world).ToList();
        }

        public static float ProjectedDiameterReadOnly(RuntimeCollectibleBody owner)
        {
            var vertices = CaptureVerticesReadOnly(owner);
            if (vertices.Count == 0) return float.PositiveInfinity;
            var bounds = Bounds(vertices);
            float radiusSquared = 0f;
            foreach (var point in vertices)
            {
                var delta = point - bounds.center;
                radiusSquared = Mathf.Max(radiusSquared, delta.x * delta.x + delta.z * delta.z);
            }
            return 2f * Mathf.Sqrt(radiusSquared);
        }

        public static float CopyCaptureSectionReadOnly(RuntimeCollectibleBody owner, float surfaceY,
            List<Vector3> segments)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (segments == null) throw new ArgumentNullException(nameof(segments));
            if (!float.IsFinite(surfaceY)) throw new ArgumentOutOfRangeException(nameof(surfaceY));
            segments.Clear();
            var samples = CaptureSamples(owner);
            var all = samples.SelectMany(x => x.world).ToArray();
            if (all.Length == 0) return surfaceY;
            var bounds = Bounds(all);
            float plane = bounds.min.y > surfaceY ? surfaceY + .04f : surfaceY;
            foreach (var sample in samples)
            {
                var triangles = sample.triangles;
                var world = sample.world;
                for (int index = 0; index + 2 < triangles.Length; index += 3)
                {
                    int aIndex = triangles[index];
                    int bIndex = triangles[index + 1];
                    int cIndex = triangles[index + 2];
                    if (aIndex < 0 || bIndex < 0 || cIndex < 0 ||
                        aIndex >= world.Length || bIndex >= world.Length || cIndex >= world.Length)
                        continue;
                    Vector3 first = default, second = default;
                    int count = 0;
                    Cross(world[aIndex], world[bIndex]);
                    Cross(world[bIndex], world[cIndex]);
                    Cross(world[cIndex], world[aIndex]);
                    if (count >= 2)
                    {
                        segments.Add(first);
                        segments.Add(second);
                    }

                    void Cross(Vector3 p, Vector3 q)
                    {
                        if ((p.y <= plane) == (q.y <= plane)) return;
                        Vector3 value = p + (q - p) * ((plane - p.y) / (q.y - p.y));
                        if (count++ == 0) first = value;
                        else if (count == 2) second = value;
                    }
                }
            }
            return plane;
        }

        static List<VisualAdminCaptureSample> CaptureSamples(RuntimeCollectibleBody owner)
        {
            var result = new List<VisualAdminCaptureSample>();
            foreach (var filter in owner.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || filter.GetComponentInParent<RuntimeCollectibleBody>() != owner)
                    continue;
                var renderer = filter.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy)
                    continue;
                var mesh = ReadMesh(filter.sharedMesh);
                var matrix = filter.transform.localToWorldMatrix;
                result.Add(new VisualAdminCaptureSample
                {
                    world = mesh.vertices.Select(matrix.MultiplyPoint3x4).ToArray(),
                    triangles = mesh.triangles
                });
            }
            foreach (var skin in owner.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.sharedMesh == null || skin.GetComponentInParent<RuntimeCollectibleBody>() != owner ||
                    !skin.enabled || !skin.gameObject.activeInHierarchy)
                    continue;
                var baked = new Mesh { name = "Visual Admin capture sample", hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    skin.BakeMesh(baked, true);
                    var vertices = new List<Vector3>();
                    baked.GetVertices(vertices);
                    var matrix = skin.transform.localToWorldMatrix;
                    result.Add(new VisualAdminCaptureSample
                    {
                        world = vertices.Select(matrix.MultiplyPoint3x4).ToArray(),
                        triangles = ReadMesh(skin.sharedMesh).triangles
                    });
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }
            }
            return result;
        }
    }
}
