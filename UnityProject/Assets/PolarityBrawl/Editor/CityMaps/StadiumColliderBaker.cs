using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Editor.CityMaps
{
    // Collision-only decomposition. The saved render mesh/capture geometry never changes.
    public static class StadiumColliderBaker
    {
        private const string Folder = StadiumPartsBaker.AssetRoot + "/CollisionRefined";
        public static void RebuildSaved()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Mode required.");
            if (AssetDatabase.IsValidFolder(Folder)) throw new InvalidOperationException("Collision assets already exist; refusing overwrite.");
            var scene = EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            var parts = Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsSortMode.None)
                .Where(b => b.IsIndependentStadiumSection).OrderBy(b => b.StableInstanceId).ToArray();
            if(parts.Length != 16) throw new InvalidOperationException("Sixteen saved stadium sections required.");
            Directory.CreateDirectory(Folder); AssetDatabase.Refresh();
            var report = new List<string> { "section,colliders,convexMeshes,boxes" };
            foreach (var body in parts)
            {
                RebuildBody(body, Folder);
                report.Add($"{body.StableInstanceId},{body.GetComponents<Collider>().Length},{body.GetComponents<MeshCollider>().Length},{body.GetComponents<BoxCollider>().Length}");
            }
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save stadium collision shapes.");
            var output = Path.GetFullPath(Path.Combine(Application.dataPath,"../../docs/tasks/stadium-qa-fixes/evidence/resume-collision-shapes/collider-refined-bake.csv"));
            File.WriteAllLines(output,report); Debug.Log("STADIUM_COLLIDER_BAKE parts=16; "+output);
        }
        public static void RebuildBody(RuntimeCollectibleBody body, string outputFolder)
        {
            body.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.Body.interpolation = RigidbodyInterpolation.Interpolate;
            var mesh = body.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var groups = new List<List<int>>();
            var details = new Dictionary<Vector3Int, List<int>>();
            foreach (var island in CollisionIslands(mesh))
            {
                var b = BoundsOf(vertices, island);
                if (Mathf.Max(b.size.x, b.size.y, b.size.z) >= 2f) groups.Add(island.ToList());
                else
                {
                    // Cluster tiny net/light details locally, never into a full-height wall.
                    var key = Vector3Int.FloorToInt((b.center - mesh.bounds.min) / 2f);
                    if(!details.TryGetValue(key, out var group)) details.Add(key, group = new List<int>());
                    group.AddRange(island);
                }
            }
            groups.AddRange(details.OrderBy(x=>x.Key.x).ThenBy(x=>x.Key.y).ThenBy(x=>x.Key.z).Select(x=>x.Value));
            foreach (var old in body.GetComponents<Collider>()) Object.DestroyImmediate(old);
            for (var i = 0; i < groups.Count; i++) CreateShape(body, vertices, groups[i], i, outputFolder);
        }
        private static IEnumerable<int[]> CollisionIslands(Mesh mesh)
        {
            // A low field slab and its raised billboard are connected visually,
            // but their union is concave. A single hull invents a ramp over the pitch.
            if (mesh.bounds.size.y >= 3f) return StadiumColliderShapeAudit.Islands(mesh);
            var vertices = mesh.vertices; var triangles = mesh.triangles;
            var slab = new List<int>(); var raised = new List<int>();
            var top = mesh.bounds.min.y + .20f;
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var destination = vertices[triangles[i]].y <= top && vertices[triangles[i+1]].y <= top &&
                    vertices[triangles[i+2]].y <= top ? slab : raised;
                destination.Add(triangles[i]); destination.Add(triangles[i+1]); destination.Add(triangles[i+2]);
            }
            var result = new List<int[]>();
            if (slab.Count != 0) result.Add(slab.ToArray());
            if (raised.Count == 0) return result;
            var temporary = new Mesh();
            try
            {
                temporary.vertices = vertices; temporary.triangles = raised.ToArray();
                result.AddRange(StadiumColliderShapeAudit.Islands(temporary));
            }
            finally { Object.DestroyImmediate(temporary); }
            return result;
        }
        private static Bounds BoundsOf(Vector3[] vertices, IEnumerable<int> indices)
        {
            var b = new Bounds(vertices[indices.First()], Vector3.zero);
            foreach (var index in indices) b.Encapsulate(vertices[index]);
            return b;
        }
        private static void CreateShape(RuntimeCollectibleBody body, Vector3[] source, List<int> indices, int ordinal, string outputFolder)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>();
            var remap = new Dictionary<Vector3, int>();
            foreach (var i in indices)
            {
                var point = source[i];
                if (!remap.TryGetValue(point, out var index))
                { index = vertices.Count; vertices.Add(point); remap.Add(point, index); }
                triangles.Add(index);
            }
            if (vertices.Count < 3) throw new InvalidOperationException("Degenerate collision island.");
            var normal = Vector3.zero;
            for (var i = 2; i < vertices.Count && normal.sqrMagnitude < .00000001f; i++)
                normal = Vector3.Cross(vertices[1]-vertices[0], vertices[i]-vertices[0]);
            normal.Normalize();
            if (normal == Vector3.zero) throw new InvalidOperationException("Collinear collision island.");
            if (vertices.All(p => Mathf.Abs(Vector3.Dot(p-vertices[0], normal)) < .0001f))
            {
                // Give paper-thin faces 1 cm thickness along their actual normal.
                var count = vertices.Count; var original = vertices.ToArray();
                var faces = triangles.ToArray();
                for (var i = 0; i < count; i++) vertices[i] = original[i] + normal * .005f;
                for (var i = 0; i < count; i++) vertices.Add(original[i] - normal * .005f);
                for (var i = 0; i < faces.Length; i += 3)
                { triangles.Add(faces[i]+count); triangles.Add(faces[i+2]+count); triangles.Add(faces[i+1]+count); }
            }
            var shape = new Mesh { name = body.name + "_Collision_" + ordinal.ToString("00") };
            shape.SetVertices(vertices); shape.SetTriangles(triangles, 0); shape.RecalculateBounds();
            AssetDatabase.CreateAsset(shape, outputFolder + "/" + body.StableInstanceId + "-" + ordinal.ToString("00") + ".asset");
            Physics.BakeMesh(shape.GetInstanceID(), true);
            var collider = body.gameObject.AddComponent<MeshCollider>();
            collider.convex = true; collider.sharedMesh = shape;
            collider.contactOffset = .005f;
        }
    }
}
