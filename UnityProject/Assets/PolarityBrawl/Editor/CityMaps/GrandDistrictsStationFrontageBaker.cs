using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsStationFrontageBaker
    {
        [Serializable] private class Road { public string arm; public float[] sourceCentre; }
        [Serializable] private class Geometry { public float longitudinalLow, longitudinalHigh, perpendicularBase, perpendicularOffsetAmplitude, asphaltWidth, sidewalkTotalWidth; public int segments; }
        [Serializable] private class Plan { public int revision; public Road[] roads; public Geometry roadGeometry; }
        private const int Segments = 96;
        private static Vector2 World(string arm, float u, float v)
        {
            switch (arm)
            {
                case "west": return new Vector2(-u, -v);
                case "east": return new Vector2(u, -v);
                case "north": return new Vector2(-v, u);
                case "south": return new Vector2(-v, -u);
                default: throw new InvalidOperationException("Unknown station arm: " + arm);
            }
        }
        private static Vector2 Offset(float u, float offset)
        {
            float t = Mathf.PI * (u - 139.2f) / 57.6f;
            float slope = 7.5f * Mathf.PI / 57.6f * Mathf.Sin(2 * t);
            float norm = Mathf.Sqrt(1 + slope * slope);
            return new Vector2(u - slope / norm * offset, 24 + 7.5f * Mathf.Sin(t) * Mathf.Sin(t) + offset / norm);
        }
        private static Vector3 Point(string arm, Vector2 uv, float y)
        { var p = World(arm, uv.x, uv.y); return new Vector3(p.x, y, p.y); }
        private static void Triangle(List<Vector3> vertices, List<int> triangles, int a, int b, int c)
        {
            triangles.Add(a);
            if (Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]).y > 0) { triangles.Add(b); triangles.Add(c); }
            else { triangles.Add(c); triangles.Add(b); }
        }
        private static void Quad(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = vertices.Count; vertices.AddRange(new[] { a, b, c, d });
            Triangle(vertices, triangles, i, i + 1, i + 2); Triangle(vertices, triangles, i, i + 2, i + 3);
        }
        private static Mesh WriteMesh(string name, Transform holder, List<Vector3> vertices, List<int> triangles)
        {
            string path = P.AssetRoot + "/" + name + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh, path); }
            mesh.Clear(); mesh.name = name; mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices.Select(holder.InverseTransformPoint).ToList()); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); EditorUtility.SetDirty(mesh); return mesh;
        }
        private static void Strip(Renderer renderer, string arm, float width, string name)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>(); float y = renderer.bounds.center.y;
            for (int i = 0; i <= Segments; i++)
            {
                float u = 139.2f + 57.6f * i / Segments;
                vertices.Add(Point(arm, Offset(u, width / 2), y)); vertices.Add(Point(arm, Offset(u, -width / 2), y));
            }
            for (int i = 0; i < Segments; i++)
            { int a = i * 2; Triangle(vertices, triangles, a, a + 2, a + 1); Triangle(vertices, triangles, a + 2, a + 3, a + 1); }
            renderer.GetComponent<MeshFilter>().sharedMesh = WriteMesh(name, renderer.transform, vertices, triangles);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
        private static Transform MeshHolder(Transform root, string name, Material material)
        {
            var holder = new GameObject(name).transform; holder.SetParent(root, false);
            holder.gameObject.AddComponent<MeshFilter>(); var renderer = holder.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material; renderer.shadowCastingMode = ShadowCastingMode.Off; return holder;
        }
        public static object Bake(string path)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(path)); var g = plan.roadGeometry;
            if (plan.revision != 32 || plan.roads == null || plan.roads.Length != 4 || plan.roads.Select(r => r.arm).Distinct().Count() != 4 || g == null || g.segments != Segments || g.longitudinalLow != 139.2f || g.longitudinalHigh != 196.8f || g.perpendicularBase != 24 || g.perpendicularOffsetAmplitude != 7.5f || g.asphaltWidth != 7 || g.sidewalkTotalWidth != 13)
                throw new InvalidOperationException("Expected frozen SPEC32 station frontage geometry.");
            var allTransforms = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            var root = allTransforms.Single(t => t.name == "PermanentSurfaces");
            if (root.Find("StationPocketRoadMarkings") != null) throw new InvalidOperationException("Station frontage already authored.");
            var allRoads = root.GetComponentsInChildren<Renderer>().Where(r => r.name == "RoadSurface").ToArray();
            var surfaces = root.GetComponentsInChildren<Renderer>().Where(r => r.name == "RoadSurface" || r.name == "SidewalkAndBridgeSupport").ToArray();
            var selected = new Dictionary<string, Renderer[]>();
            foreach (var r in plan.roads)
            {
                var expected = World(r.arm, 168, 24);
                if (r.sourceCentre == null || r.sourceCentre.Length != 2 || Vector2.Distance(expected, new Vector2(r.sourceCentre[0], r.sourceCentre[1])) > .001f)
                    throw new InvalidOperationException("Unexpected road centre: " + r.arm);
                var pair = surfaces.Where(s => Vector2.Distance(new Vector2(s.bounds.center.x, s.bounds.center.z), expected) < .01f).ToArray();
                if (pair.Length != 2 || pair.Count(s => s.name == "RoadSurface") != 1 || pair.Any(s => s.GetComponents<Collider>().Length != 0 || s.GetComponent<MeshFilter>().sharedMesh.vertexCount != 4 || s.sharedMaterial == null))
                    throw new InvalidOperationException("Unexpected source surface: " + r.arm);
                foreach (var s in pair)
                { var b = s.bounds; if (Mathf.Abs(Mathf.Max(b.size.x, b.size.z) - 57.6f) > .02f || Mathf.Abs(Mathf.Min(b.size.x, b.size.z) - (s.name == "RoadSurface" ? 7 : 13)) > .02f) throw new InvalidOperationException("Source road dimensions changed."); }
                selected.Add(r.arm, pair);
            }
            var platforms = allTransforms.Where(t => t.name == "StationPlatform").ToArray();
            var oldApproaches = allTransforms.Where(t => t.name.StartsWith("StationApproach_", StringComparison.Ordinal)).ToArray();
            if (platforms.Length != 4 || oldApproaches.Length != 4 || platforms.Any(t => t.GetComponentsInChildren<Collider>().Length != 0)) throw new InvalidOperationException("Unexpected station platforms/approaches.");
            var platformMaterial = platforms[0].GetComponent<Renderer>().sharedMaterial;
            var sidewalkMaterial = selected["west"].Single(r => r.name == "SidewalkAndBridgeSupport").sharedMaterial;
            var paintMaterial = AssetDatabase.LoadAssetAtPath<Material>(P.AssetRoot + "/Materials/LanePaint.mat");
            if (platformMaterial == null || paintMaterial == null) throw new InvalidOperationException("Station surface material missing.");

            // Body preflight runs before any scene mutation. Save once after every surface is ready.
            var bodyResult = GrandDistrictsStationFrontageBodiesBaker.Bake(path, false);
            foreach (var r in plan.roads)
                foreach (var s in selected[r.arm]) Strip(s, r.arm, s.name == "RoadSurface" ? 7 : 13, "StationPocket_" + r.arm + "_" + s.name);
            foreach (var t in platforms.Concat(oldApproaches)) Object.DestroyImmediate(t.gameObject);
            var paintVertices = new List<Vector3>(); var paintTriangles = new List<int>();
            foreach (var r in plan.roads)
            {
                var center = World(r.arm, 168, 13.45f); bool horizontal = r.arm == "west" || r.arm == "east";
                P.Surface(root, "StationPlatform", center, horizontal ? new Vector2(25.8f, 13.7f) : new Vector2(13.7f, 25.8f), .145f, platformMaterial);
                var access = MeshHolder(root, "StationApproach_" + r.arm, sidewalkMaterial);
                var av = new List<Vector3>(); var at = new List<int>();
                // The entire street-side platform edge connects to the sidewalk, including both source stairs.
                for (int i = 0; i <= 48; i++)
                {
                    float u = Mathf.Lerp(155.1f, 180.9f, i / 48f), lo = 139.2f, hi = 196.8f;
                    for (int k = 0; k < 24; k++) { float mid = (lo + hi) / 2; if (Offset(mid, -6.5f).x < u) lo = mid; else hi = mid; }
                    var edge = Offset((lo + hi) / 2, -6.5f);
                    av.Add(Point(r.arm, new Vector2(u, 20.28f), .143f)); av.Add(Point(r.arm, new Vector2(u, edge.y + .02f), .143f));
                }
                for (int i = 0; i < 48; i++) { int a = i * 2; Triangle(av, at, a, a + 2, a + 1); Triangle(av, at, a + 2, a + 3, a + 1); }
                access.GetComponent<MeshFilter>().sharedMesh = WriteMesh("StationPocket_" + r.arm + "_Access", access, av, at);
                var ownRoad = selected[r.arm].Single(s => s.name == "RoadSurface");
                for (int i = 0; i < Segments; i++)
                {
                    float u0 = 139.2f + 57.6f * i / Segments, u1 = 139.2f + 57.6f * (i + 1) / Segments;
                    foreach (float offset in new[] { -3.1f, 0f, 3.1f })
                    {
                        if (offset == 0 && Mathf.Repeat((u0 + u1) / 2 + 640, 7) >= 3) continue;
                        var mid = Point(r.arm, Offset((u0 + u1) / 2, offset), .152f);
                        if (allRoads.Any(other => other != ownRoad && mid.x >= other.bounds.min.x - .4f && mid.x <= other.bounds.max.x + .4f && mid.z >= other.bounds.min.z - .4f && mid.z <= other.bounds.max.z + .4f)) continue;
                        Quad(paintVertices, paintTriangles, Point(r.arm, Offset(u0, offset - .11f), .152f), Point(r.arm, Offset(u1, offset - .11f), .152f), Point(r.arm, Offset(u1, offset + .11f), .152f), Point(r.arm, Offset(u0, offset + .11f), .152f));
                    }
                }
            }
            var paint = MeshHolder(root, "StationPocketRoadMarkings", paintMaterial);
            paint.GetComponent<MeshFilter>().sharedMesh = WriteMesh("StationPocketRoadMarkings", paint, paintVertices, paintTriangles);
            GrandDistrictsRoadMarkingsBaker.Bake(false);
            Object.FindFirstObjectByType<ArenaSceneBindings>().ValidateOrThrow();
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Station frontage scene save failed.");
            return new { bodyResult, roads = 4, sidewalks = 4, platforms = 4, stairForecourts = 4, paintQuads = paintVertices.Count / 4, addedColliders = 0 };
        }
    }
}
