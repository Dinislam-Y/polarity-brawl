using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    // Saved, visual-only pavement markings. No collectible or collision ownership.
    public static class GrandDistrictsRoadMarkingsBaker
    {
        public static object Bake(bool saveScene = true)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || (saveScene && scene.isDirty) || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts scene in Edit Mode required.");
            var root = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                .Single(t => t.name == "PermanentSurfaces");
            var roadRenderers = root.GetComponentsInChildren<Renderer>().Where(r => r.name == "RoadSurface").ToArray();
            var roads = roadRenderers.Select(r => r.bounds).ToArray();
            // Curved station pockets provide their own tangent-following paint.
            var straightRoads = roadRenderers.Where(r => r.GetComponent<MeshFilter>().sharedMesh.vertexCount == 4).Select(r => r.bounds).ToArray();
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var occupied = new HashSet<string>();
            var strips = new Dictionary<(bool vertical, float cross), List<Vector2>>();
            foreach (var road in straightRoads)
            {
                if(Mathf.Abs(road.size.x-road.size.z)<.01f) continue;
                bool vertical = road.size.z > road.size.x;
                float width = vertical ? road.size.x : road.size.z;
                float low = vertical ? road.min.z : road.min.x;
                float high = vertical ? road.max.z : road.max.x;
                float centre = vertical ? road.center.x : road.center.z;
                bool arterial = width >= 16;
                var edge = width / 2 - .4f;
                var laneWidth = width / 4;
                var offsets = arterial ? new[] { -.3f, .3f, -laneWidth, laneWidth, -edge, edge } : new[] { 0f, -edge, edge };
                foreach (float offset in offsets)
                {
                    bool dashed = arterial ? Mathf.Abs(Mathf.Abs(offset) - laneWidth) < .01f : offset == 0;
                    // Half-metre cells keep all paint clear of perpendicular crossings.
                    for (float a = Mathf.Ceil((low + .5f) * 2) / 2; a < high - .5f; a += .5f)
                    {
                        if (dashed && Mathf.Repeat(a + 640, 7) >= 3) continue;
                        var x = vertical ? centre + offset : a;
                        var z = vertical ? a : centre + offset;
                        var key = $"{Mathf.RoundToInt(x * 100)}:{Mathf.RoundToInt(z * 100)}:{vertical}";
                        if (occupied.Contains(key)) continue;
                        bool crossing = roads.Any(other =>
                            ((other.size.z > other.size.x) != vertical || Mathf.Abs(other.size.x-other.size.z)<.01f) &&
                            x >= other.min.x - .4f && x <= other.max.x + .4f &&
                            z >= other.min.z - .4f && z <= other.max.z + .4f);
                        // Wider parallel arterials supersede coincident local-road markings.
                        bool covered = !arterial && roads.Any(other =>
                            (other.size.z > other.size.x) == vertical &&
                            (vertical ? other.size.x : other.size.z) > width + 1 &&
                            x > other.min.x && x < other.max.x && z > other.min.z && z < other.max.z);
                        if (crossing || covered) continue;
                        occupied.Add(key);
                        var stripKey = (vertical, Mathf.Round((centre + offset) * 100) / 100);
                        if (!strips.TryGetValue(stripKey, out var spans)) strips[stripKey] = spans = new List<Vector2>();
                        spans.Add(new Vector2(a - .25f, a + .25f));
                    }
                }
            }
            foreach (var strip in strips)
            {
                var spans = strip.Value.OrderBy(v => v.x).ToArray();
                float low = spans[0].x, high = spans[0].y;
                void Emit()
                {
                    bool vertical = strip.Key.vertical;
                    float x = vertical ? strip.Key.cross : (low + high) / 2;
                    float z = vertical ? (low + high) / 2 : strip.Key.cross;
                    float hx = vertical ? .11f : (high - low) / 2;
                    float hz = vertical ? (high - low) / 2 : .11f;
                    int i = vertices.Count;
                    vertices.Add(new Vector3(x-hx,.152f,z-hz)); vertices.Add(new Vector3(x-hx,.152f,z+hz));
                    vertices.Add(new Vector3(x+hx,.152f,z+hz)); vertices.Add(new Vector3(x+hx,.152f,z-hz));
                    triangles.AddRange(new[] { i,i+1,i+2,i,i+2,i+3 });
                }
                foreach (var span in spans.Skip(1))
                {
                    if (span.x <= high + .01f) high = Mathf.Max(high, span.y);
                    else { Emit(); low = span.x; high = span.y; }
                }
                Emit();
            }
            const string asset = GrandDistrictsAuthoringPrimitives.AssetRoot + "/RoadMarkings.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(asset);
            if (mesh == null) { mesh = new Mesh(); AssetDatabase.CreateAsset(mesh,asset); }
            mesh.Clear(); mesh.name = "GrandDistrictsRoadMarkings"; mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles,0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            var holder = root.Find("RoadMarkings_VisualOnly");
            if (holder == null) { holder = new GameObject("RoadMarkings_VisualOnly").transform; holder.SetParent(root,false); }
            var filter = holder.GetComponent<MeshFilter>();
            if (filter == null) filter = holder.gameObject.AddComponent<MeshFilter>();
            var renderer = holder.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = holder.gameObject.AddComponent<MeshRenderer>();
            filter.sharedMesh = mesh;
            renderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(GrandDistrictsAuthoringPrimitives.AssetRoot + "/Materials/LanePaint.mat");
            if (renderer.sharedMaterial == null) throw new InvalidOperationException("Existing lane-paint material missing.");
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            EditorSceneManager.MarkSceneDirty(scene);
            if (saveScene)
            {
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Scene save failed.");
            }
            return new { roads=roads.Length, paintQuads=vertices.Count/4, renderers=1, colliders=0 };
        }
    }
}
