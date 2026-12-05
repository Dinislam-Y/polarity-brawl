using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class CaptureGeometryLibraryBaker
    {
        public static void Bake()
        {
            var meshes = new HashSet<Mesh>();
            foreach (var scene in EditorBuildSettings.scenes.Where(scene => scene.enabled))
            {
                EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
                foreach (var body in Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    foreach (var filter in body.GetComponentsInChildren<MeshFilter>(true))
                        if (filter.sharedMesh != null) meshes.Add(filter.sharedMesh);
                    foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (skin.sharedMesh != null) meshes.Add(skin.sharedMesh);
                }
            }
            var entries = new List<CaptureGeometryLibrary.Entry>();
            foreach (var mesh in meshes.OrderBy(mesh => AssetDatabase.GetAssetPath(mesh)).ThenBy(mesh => mesh.name))
            {
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                var data = snapshot[0];
                using var vertices = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
                data.GetVertices(vertices);
                var triangles = new List<int>();
                for (var submesh = 0; submesh < data.subMeshCount; submesh++)
                {
                    var descriptor = data.GetSubMesh(submesh);
                    if (descriptor.topology != MeshTopology.Triangles)
                        throw new System.InvalidOperationException("Unsupported capture mesh topology: " + mesh.name);
                    using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp);
                    data.GetIndices(indices, submesh, true);
                    triangles.AddRange(indices.ToArray());
                }
                entries.Add(new CaptureGeometryLibrary.Entry { source = mesh, vertices = vertices.ToArray(), triangles = triangles.ToArray() });
            }
            const string path = "Assets/PolarityBrawl/Resources/PolarityBrawl/CaptureGeometry.asset";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AssetDatabase.Refresh();
            var library = AssetDatabase.LoadAssetAtPath<CaptureGeometryLibrary>(path);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<CaptureGeometryLibrary>();
                AssetDatabase.CreateAsset(library, path);
            }
            library.entries = entries.ToArray();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            Debug.Log($"PB CAPTURE LIBRARY meshes={entries.Count} vertices={entries.Sum(entry => entry.vertices.Length)} indices={entries.Sum(entry => entry.triangles.Length)} bytes={new FileInfo(path).Length}");
        }
    }
}
