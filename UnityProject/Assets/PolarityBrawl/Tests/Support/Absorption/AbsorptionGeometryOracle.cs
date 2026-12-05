using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Collections;
using UnityEditor;
#endif

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Shared rendered-geometry measurement for the regression harness. Measures the
    /// same source vertices the production <see cref="CollectibleCaptureGeometry"/>
    /// consumes — MeshFilter source vertices and SkinnedMeshRenderer baked poses —
    /// never renderer bounds or collider proxies.
    /// </summary>
    public static class AbsorptionGeometryOracle
    {
        /// <summary>World-space vertices of every active rendered mesh under the body.</summary>
        public static List<Vector3> VisiblePoints(RuntimeCollectibleBody body)
        {
            var result = new List<Vector3>();
            foreach (var filter in body.GetComponentsInChildren<MeshFilter>())
            {
                // Same ownership rule as CollectibleCaptureGeometry: a nested
                // collectible's meshes belong to that body, not to this one.
                if (filter.GetComponentInParent<RuntimeCollectibleBody>() != body) continue;
                var renderer = filter.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
#if UNITY_EDITOR
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                using var vertices = new NativeArray<Vector3>(snapshot[0].vertexCount, Allocator.Temp);
                snapshot[0].GetVertices(vertices);
                result.AddRange(vertices.ToArray().Select(filter.transform.TransformPoint));
#else
                result.AddRange(mesh.vertices.Select(filter.transform.TransformPoint));
#endif
            }
            foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skin.GetComponentInParent<RuntimeCollectibleBody>() != body) continue;
                if (!skin.enabled || skin.sharedMesh == null) continue;
                var baked = new Mesh();
                // Unity 6.3 compensates renderer scale only with useScale=true;
                // TransformPoint below then applies that scale exactly once.
                skin.BakeMesh(baked, true);
                result.AddRange(baked.vertices.Select(skin.transform.TransformPoint));
                Object.Destroy(baked);
            }
            return result;
        }

        public static Bounds VisibleBounds(RuntimeCollectibleBody body)
        {
            var points = VisiblePoints(body);
            Assert.That(points.Count, Is.GreaterThan(0),
                $"Visible-geometry oracle found no rendered vertices for {body.StableInstanceId}.");
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) bounds.Encapsulate(point);
            return bounds;
        }

        /// <summary>
        /// Maximum horizontal (XZ) distance from <paramref name="centreXZ"/> across all
        /// rendered vertices — the solid radius the opening must clear.
        /// </summary>
        public static float SolidRadius(List<Vector3> points, Vector2 centreXZ)
        {
            var radius = 0f;
            foreach (var point in points)
            {
                var distance = new Vector2(point.x - centreXZ.x, point.z - centreXZ.y).magnitude;
                if (distance > radius) radius = distance;
            }
            return radius;
        }

        /// <summary>
        /// Radius of the near-surface section: vertices at or below
        /// <paramref name="surfaceY"/> + band, plus edge-plane intersections are
        /// approximated by sampling every vertex of the lower band. For a
        /// vertical-sided footprint this equals the silhouette radius.
        /// </summary>
        public static float SurfaceSectionRadius(List<Vector3> points, Vector2 centreXZ,
            float surfaceY, float band = 0.04f)
        {
            var radius = 0f;
            foreach (var point in points)
            {
                if (point.y > surfaceY + band) continue;
                var distance = new Vector2(point.x - centreXZ.x, point.z - centreXZ.y).magnitude;
                if (distance > radius) radius = distance;
            }
            return radius;
        }

        /// <summary>
        /// Worst-case solid-ground penetration: how far a rendered vertex has sunk
        /// below <paramref name="surfaceY"/> while horizontally outside the opening.
        /// </summary>
        public static float SolidGroundPenetration(List<Vector3> points, Vector3 apertureCentre,
            float apertureRadius, float surfaceY)
        {
            var depth = 0f;
            foreach (var point in points)
            {
                if (point.y >= surfaceY) continue;
                var outside = new Vector2(point.x - apertureCentre.x, point.z - apertureCentre.z).magnitude
                              - apertureRadius;
                depth = Mathf.Max(depth, Mathf.Min(surfaceY - point.y, outside));
            }
            return depth;
        }
    }
}
