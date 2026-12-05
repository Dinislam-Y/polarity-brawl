using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsPortalBaker
    {
        public const string SourcePath = "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusModularDungeon/Original/Arch.fbx";
        public const string RootName = "GrandDistrictsPortals";

        public static object ApplyTrainPresentation()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Grand Districts Edit Mode required.");
            var shader = Shader.Find("PolarityBrawl/Grand Districts Portal Lit");
            if (shader == null || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Portal shader unavailable.");
            var railway = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<GrandDistrictsRailway>(true)).Single();
            var renderers = railway.Consists.SelectMany(c => c.parts).SelectMany(p => p.body.GetComponentsInChildren<Renderer>(true)).ToArray();
            const string path = "Assets/PolarityBrawl/Art/Project/GrandDistricts/FullMap/Materials/PortalTrain.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var originals = renderers.SelectMany(r => r.sharedMaterials).Distinct().ToArray();
                if (originals.Length != 1) throw new InvalidOperationException("Expected one verified train source material.");
                material = new Material(originals[0]) { shader = shader, name = "PortalTrain" };
                AssetDatabase.CreateAsset(material, path);
            }
            foreach (var renderer in renderers)
                renderer.sharedMaterials = renderer.sharedMaterials.Select(_ => material).ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Train presentation save failed.");
            return new { saved = true, renderers = renderers.Length };
        }

        public static object ApplyStonePalette()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
            var layout = UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            var root = layout.transform.Find(RootName);
            if (root == null || root.childCount != 4) throw new InvalidOperationException("Four authored portals required.");
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var names = new[] { "Wall_Dark", "Wall_Highlights", "Wall_Medium" };
            var colors = new[] { new Color(.60f,.64f,.69f), new Color(.91f,.93f,.96f), new Color(.76f,.79f,.83f) };
            var materials = new Material[3];
            var source = AssetDatabase.LoadAllAssetsAtPath(SourcePath).OfType<Material>().ToArray();
            for (var i = 0; i < names.Length; i++)
            {
                var original = source.Single(m => m.name == names[i]);
                var path = "Assets/PolarityBrawl/Art/Project/GrandDistricts/FullMap/Materials/PortalStone_" + names[i] + ".mat";
                materials[i] = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (materials[i] == null)
                {
                    materials[i] = new Material(original) { name = "PortalStone_" + names[i] };
                    AssetDatabase.CreateAsset(materials[i], path);
                }
                materials[i].SetColor("_BaseColor", colors[i]);
                EditorUtility.SetDirty(materials[i]);
            }
            foreach (var renderer in renderers)
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m =>
                {
                    var index = Array.FindIndex(names, n => m.name == n || m.name == "PortalStone_" + n);
                    if (index < 0) throw new InvalidOperationException("Unexpected portal material " + m.name);
                    return materials[index];
                }).ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Portal palette save failed.");
            return new { portals = 4, materials = 3, geometryChanged = false };
        }

        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Grand Districts Edit Mode required.");
            var layout = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            if (layout.transform.Find(RootName) != null)
                throw new InvalidOperationException("Portals already authored; inspect existing instances before replacing them.");
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if (source == null) throw new InvalidOperationException("Approved arch source missing.");
            var root = new GameObject(RootName);
            root.transform.SetParent(layout.transform, false);
            foreach (var anchor in layout.PortalAnchors)
            {
                var placement = new GameObject("Portal_" + (Mathf.Abs(anchor.x) > 1 ? (anchor.x > 0 ? "East" : "West") : (anchor.z > 0 ? "North" : "South")));
                placement.transform.SetParent(root.transform, false);
                placement.transform.SetPositionAndRotation(anchor, Quaternion.Euler(0, Mathf.Abs(anchor.x) > 1 ? 90 : 0, 0));
                placement.transform.localScale = Vector3.one * 6;
                // Keep the FBX's native unit/axis conversion on its own root.
                var arch = (GameObject)PrefabUtility.InstantiatePrefab(source, placement.transform);
                // Static triangle geometry retains the real opening; a convex hull
                // or a single box would silently seal both railway tracks.
                foreach (var mesh in arch.GetComponentsInChildren<MeshFilter>(true))
                {
                    var collider = mesh.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = mesh.sharedMesh;
                    collider.convex = false;
                }
            }
            var manifest = Path.GetFullPath(Path.Combine(Application.dataPath, "../../docs/tasks/fourth-map/FULL_MAP_LAYOUT.json"));
            using (var sha = SHA256.Create())
                layout.Configure(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(manifest))).Replace("-", "").ToLowerInvariant(), layout.SpawnAnchors.ToArray(), layout.Instances.ToArray(), layout.PortalAnchors.ToArray());
            Physics.SyncTransforms();
            layout.ValidateOrThrow();
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Portal scene save failed.");
            return new { saved = true, portals = root.transform.childCount, scale = 6 };
        }
    }
}
