using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Editor.CityMaps
{
    // Editor-only cutting: runtime receives ordinary saved meshes and bodies.
    public static class StadiumMeshPartitioner
    {
        public sealed class Part
        {
            public Mesh Mesh;
            public Vector3 Origin;
            public int Column, Row;
        }
        private struct Vertex { public Vector3 P, W; }
        private sealed class Source
        {
            public Vector3[] Positions, Normals;
            public Vector4[] Tangents;
            public Color[] Colors;
            public readonly Vector4[][] Uvs = new Vector4[8][];
            public readonly List<int[]> Indices = new List<int[]>();
            public Bounds Bounds;
            public Source(Mesh mesh, Matrix4x4 matrix)
            {
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var data = snapshot[0];
                using var p = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
                data.GetVertices(p); Positions = p.ToArray();
                for (var i = 0; i < Positions.Length; i++) Positions[i] = matrix.MultiplyPoint3x4(Positions[i]);
                Bounds = new Bounds(Positions[0], Vector3.zero);
                foreach (var point in Positions) Bounds.Encapsulate(point);
                if (data.HasVertexAttribute(VertexAttribute.Normal))
                {
                    data.GetNormals(p); Normals = p.ToArray();
                    var normalMatrix = matrix.inverse.transpose;
                    for (var i = 0; i < Normals.Length; i++) Normals[i] = normalMatrix.MultiplyVector(Normals[i]).normalized;
                }
                using var v4 = new NativeArray<Vector4>(data.vertexCount, Allocator.Temp);
                if (data.HasVertexAttribute(VertexAttribute.Tangent))
                {
                    data.GetTangents(v4); Tangents = v4.ToArray();
                    for (var i = 0; i < Tangents.Length; i++)
                    {
                        var direction = matrix.MultiplyVector((Vector3)Tangents[i]).normalized;
                        Tangents[i] = new Vector4(direction.x, direction.y, direction.z, Tangents[i].w);
                    }
                }
                for (var channel = 0; channel < 8; channel++)
                    if (data.HasVertexAttribute((VertexAttribute)((int)VertexAttribute.TexCoord0 + channel)))
                    { data.GetUVs(channel, v4); Uvs[channel] = v4.ToArray(); }
                if (data.HasVertexAttribute(VertexAttribute.Color))
                {
                    using var colors = new NativeArray<Color>(data.vertexCount, Allocator.Temp);
                    data.GetColors(colors); Colors = colors.ToArray();
                }
                for (var sub = 0; sub < data.subMeshCount; sub++)
                {
                    var descriptor = data.GetSubMesh(sub);
                    if (descriptor.topology != MeshTopology.Triangles) throw new InvalidOperationException("Triangle topology required.");
                    using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                    data.GetIndices(indices, sub, true); Indices.Add(indices.ToArray());
                }
            }
        }
        private sealed class Output
        {
            public readonly List<Vector3> Positions = new List<Vector3>(), Normals = new List<Vector3>();
            public readonly List<Vector4> Tangents = new List<Vector4>();
            public readonly List<Color> Colors = new List<Color>();
            public readonly List<Vector4>[] Uvs = Enumerable.Range(0, 8).Select(_ => new List<Vector4>()).ToArray();
            public readonly List<int>[] Indices;
            public Output(int submeshes) { Indices = Enumerable.Range(0, submeshes).Select(_ => new List<int>()).ToArray(); }
            public void Add(Vertex v, Source s, int a, int b, int c, int sub)
            {
                Indices[sub].Add(Positions.Count); Positions.Add(v.P);
                var w = v.W;
                if (s.Normals != null) Normals.Add(s.Normals[a] * w.x + s.Normals[b] * w.y + s.Normals[c] * w.z);
                if (s.Tangents != null) Tangents.Add(s.Tangents[a] * w.x + s.Tangents[b] * w.y + s.Tangents[c] * w.z);
                if (s.Colors != null) Colors.Add(s.Colors[a] * w.x + s.Colors[b] * w.y + s.Colors[c] * w.z);
                for (var channel = 0; channel < 8; channel++)
                    if (s.Uvs[channel] != null) Uvs[channel].Add(s.Uvs[channel][a] * w.x + s.Uvs[channel][b] * w.y + s.Uvs[channel][c] * w.z);
            }
            public Part Finish(int column, int row)
            {
                if (Positions.Count == 0) throw new InvalidOperationException($"Empty stadium section {column},{row}.");
                var bounds = new Bounds(Positions[0], Vector3.zero);
                foreach (var p in Positions) bounds.Encapsulate(p);
                var origin = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                for (var i = 0; i < Positions.Count; i++) Positions[i] -= origin;
                var mesh = new Mesh { name = $"Stadium_Section_{row * 4 + column + 1:00}", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(Positions);
                if (Normals.Count > 0) mesh.SetNormals(Normals);
                if (Tangents.Count > 0) mesh.SetTangents(Tangents);
                if (Colors.Count > 0) mesh.SetColors(Colors);
                for (var ch = 0; ch < 8; ch++) if (Uvs[ch].Count > 0) mesh.SetUVs(ch, Uvs[ch]);
                mesh.subMeshCount = Indices.Length;
                for (var sub = 0; sub < Indices.Length; sub++) mesh.SetTriangles(Indices[sub], sub, false);
                mesh.RecalculateBounds();
                return new Part { Mesh = mesh, Origin = origin, Column = column, Row = row };
            }
        }
        public static Part[] Split(Mesh mesh, Matrix4x4 localToWorld, int columns = 4, int rows = 4)
        {
            if (mesh == null || mesh.vertexCount == 0 || columns <= 0 || rows <= 0 || localToWorld.determinant <= 0)
                throw new ArgumentException("Nonempty mesh, positive grid and non-mirrored transform required.");
            var source = new Source(mesh, localToWorld);
            var result = new List<Part>();
            try
            {
                for (var row = 0; row < rows; row++) for (var col = 0; col < columns; col++)
                {
                    var minX = Mathf.Lerp(source.Bounds.min.x, source.Bounds.max.x, col / (float)columns);
                    var maxX = Mathf.Lerp(source.Bounds.min.x, source.Bounds.max.x, (col + 1f) / columns);
                    var minZ = Mathf.Lerp(source.Bounds.min.z, source.Bounds.max.z, row / (float)rows);
                    var maxZ = Mathf.Lerp(source.Bounds.min.z, source.Bounds.max.z, (row + 1f) / rows);
                    var output = new Output(source.Indices.Count);
                    for (var sub = 0; sub < source.Indices.Count; sub++)
                    {
                        var indices = source.Indices[sub];
                        for (var t = 0; t < indices.Length; t += 3)
                        {
                            var a = indices[t]; var b = indices[t + 1]; var c = indices[t + 2];
                            var polygon = new List<Vertex> {
                                new Vertex { P = source.Positions[a], W = Vector3.right },
                                new Vertex { P = source.Positions[b], W = Vector3.up },
                                new Vertex { P = source.Positions[c], W = Vector3.forward } };
                            // Assign original coplanar faces to only one cell, never two.
                            if (col < columns - 1 && Coplanar(polygon, 0, maxX) || row < rows - 1 && Coplanar(polygon, 2, maxZ)) continue;
                            polygon = Clip(Clip(Clip(Clip(polygon, 0, minX, true), 0, maxX, false), 2, minZ, true), 2, maxZ, false);
                            for (var j = 1; j + 1 < polygon.Count; j++)
                            {
                                if (Vector3.Cross(polygon[j].P - polygon[0].P, polygon[j + 1].P - polygon[0].P).sqrMagnitude < 1e-12f) continue;
                                output.Add(polygon[0], source, a, b, c, sub);
                                output.Add(polygon[j], source, a, b, c, sub);
                                output.Add(polygon[j + 1], source, a, b, c, sub);
                            }
                        }
                    }
                    result.Add(output.Finish(col, row));
                }
                return result.ToArray();
            }
            catch { foreach (var part in result) UnityEngine.Object.DestroyImmediate(part.Mesh); throw; }
        }
        private static bool Coplanar(List<Vertex> polygon, int axis, float plane) => polygon.All(v => Mathf.Abs(v.P[axis] - plane) < 1e-6f);
        private static List<Vertex> Clip(List<Vertex> input, int axis, float plane, bool keepGreater)
        {
            var output = new List<Vertex>();
            if (input.Count == 0) return output;
            var previous = input[input.Count - 1];
            var pd = (previous.P[axis] - plane) * (keepGreater ? 1 : -1);
            foreach (var current in input)
            {
                var cd = (current.P[axis] - plane) * (keepGreater ? 1 : -1);
                if ((pd >= 0) != (cd >= 0))
                {
                    var t = pd / (pd - cd);
                    output.Add(new Vertex { P = Vector3.LerpUnclamped(previous.P, current.P, t), W = Vector3.LerpUnclamped(previous.W, current.W, t) });
                }
                if (cd >= 0) output.Add(current);
                previous = current; pd = cd;
            }
            return output;
        }
        public static double SurfaceArea(Mesh mesh, Matrix4x4 matrix)
        {
            var source = new Source(mesh, matrix);
            double area = 0;
            foreach (var indices in source.Indices)
                for (var t = 0; t < indices.Length; t += 3)
                    area += .5 * Vector3.Cross(source.Positions[indices[t + 1]] - source.Positions[indices[t]],
                        source.Positions[indices[t + 2]] - source.Positions[indices[t]]).magnitude;
            return area;
        }
    }
}
