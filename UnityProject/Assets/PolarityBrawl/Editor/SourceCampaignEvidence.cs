using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolarityBrawl.Editor
{
    public static class SourceCampaignEvidence
    {
        public static void ImportUiSprites()
        {
            var paths = new[] { "crown", "coins" }.Select(name => "Assets/PolarityBrawl/Art/SourceCampaign/U13Ui/" + name + ".png")
                .Concat(Enumerable.Range(1, 12).Select(frame => "Assets/PolarityBrawl/Art/SourceCampaign/U13Announcement/frame_" + frame.ToString("00") + ".png"))
                .Concat(new[] { "Assets/PolarityBrawl/Art/SourceCampaign/U13Success/next_map_island.png" })
                .Concat(Enumerable.Range(1, 12).Select(frame => "Assets/PolarityBrawl/Art/SourceCampaign/U13Success/confetti_" + frame.ToString("00") + ".png")).ToArray();
            foreach (var path in paths)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) throw new System.InvalidOperationException("Source UI image is missing: " + path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
                if (path.Contains("/U13Announcement/") || path.Contains("/U13Success/")) importer.textureCompression = TextureImporterCompression.Uncompressed;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                if (AssetDatabase.LoadAssetAtPath<Sprite>(path) == null)
                    throw new System.InvalidOperationException("Source UI sprite failed import: " + path);
            }
            Debug.Log("PB_SOURCE_UI_IMPORT_PASS sprites=" + paths.Length);
        }

        public static void RegisterFiveScenes()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            foreach (var id in PolarityBrawl.Runtime.SourceCampaign.SourceCampaignCatalog.LevelIds)
            {
                var path = PolarityBrawl.Runtime.SourceCampaign.SourceCampaignCatalog.ScenePath(id);
                if (!File.Exists(path)) throw new InvalidOperationException("Missing saved source level " + path);
                if (!scenes.Any(s => s.path == path)) scenes.Add(new EditorBuildSettingsScene(path, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("PB_SOURCE_SCENE_ROSTER registered=5 legacyPreserved=true");
        }

        public static void CaptureBefore()
        {
            var output = Environment.GetEnvironmentVariable("PB_SOURCE_EVIDENCE_DIR");
            if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("Evidence directory required.");
            Directory.CreateDirectory(output);
            foreach (var path in new[] { CityMapSceneCatalog.DowntownScenePath, CityMapSceneCatalog.GardensScenePath })
            {
                var scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    var bindings = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
                    CityMaps.CityMapEvidenceCapture.PreparePreviewScene(scene, bindings);
                    var camera = bindings.gameplayCamera;
                    var name = Path.GetFileNameWithoutExtension(path);
                    Capture(camera, 1280, 720, Path.Combine(output, name + "-spawn.png"));
                    File.WriteAllText(Path.Combine(output, name + "-spawn.json"), JsonUtility.ToJson(new Receipt
                    {
                        scene = path, state = "saved technical shell before source campaign authoring;not a preexisting L001",
                        position = camera.transform.position, rotation = camera.transform.rotation,
                        orthographicSize = camera.orthographicSize, unity = Application.unityVersion
                    }, true));
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
        }

        public static void CaptureSavedAdditiveAfter()
        {
            var output = Environment.GetEnvironmentVariable("PB_SOURCE_EVIDENCE_DIR");
            var beforePath = Environment.GetEnvironmentVariable("PB_SOURCE_BEFORE_RECEIPT");
            if (string.IsNullOrEmpty(output) || string.IsNullOrEmpty(beforePath))
                throw new InvalidOperationException("Output and matching saved BEFORE receipt are required.");
            var before = JsonUtility.FromJson<Receipt>(File.ReadAllText(beforePath));
            if (before.scene != CityMapSceneCatalog.DowntownScenePath || before.unity != Application.unityVersion)
                throw new InvalidOperationException("BEFORE scene/Unity version does not match.");
            const string worldPath = "Assets/PolarityBrawl/Prefabs/SourceCampaign/SourceL001_World.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(worldPath);
            if (prefab == null) throw new InvalidOperationException("Saved L001 world is missing.");
            var dependencies = AssetDatabase.GetDependencies(new[] { before.scene, worldPath }, true)
                .Where(File.Exists).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var hashes = dependencies.Select(FileHash).ToArray();
            Directory.CreateDirectory(output);
            var scene = EditorSceneManager.OpenPreviewScene(before.scene);
            try
            {
                // Both captures use saved authoring state, with no gameplay/traffic steps.
                // This temporary preview reads the final prefab and never saves the map.
                PrefabUtility.InstantiatePrefab(prefab, scene);
                var bindings = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
                CityMaps.CityMapEvidenceCapture.PreparePreviewScene(scene, bindings);
                var camera = bindings.gameplayCamera;
                camera.transform.SetPositionAndRotation(before.position, before.rotation);
                camera.orthographicSize = before.orthographicSize;
                Capture(camera, 1280, 720, Path.Combine(output, "CityDowntown-source-L001-spawn.png"));
                File.WriteAllText(Path.Combine(output, "CityDowntown-source-L001-spawn.json"), JsonUtility.ToJson(new Receipt
                {
                    scene = before.scene, state = "saved technical shell plus final authored SourceL001_World;no simulation;HUD disabled;matching BEFORE camera",
                    position = camera.transform.position, rotation = camera.transform.rotation,
                    orthographicSize = camera.orthographicSize, unity = Application.unityVersion,
                    comparedBefore = beforePath, addedWorld = worldPath, dependencyCount = dependencies.Length
                }, true));
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            if (!hashes.SequenceEqual(dependencies.Select(FileHash)))
                throw new InvalidOperationException("Saved-preview capture changed a scene/asset dependency.");
            File.WriteAllLines(Path.Combine(output, "saved-preview-inputs.sha256"), dependencies.Select((path, index) => hashes[index] + "  " + path));
            Debug.Log("PB_SOURCE_SAVED_AFTER_PASS unchangedDependencies=" + dependencies.Length + ";sameBeforeCamera=true;simulation=false;HUD=false");
        }

        private static string FileHash(string path)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        public static void Capture(Camera camera, int width, int height, string path)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Camera render requires graphics;do not use -nographics.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var target = camera.targetTexture;
            var active = RenderTexture.active;
            var aspect = camera.aspect;
            var batching = GraphicsSettings.useScriptableRenderPipelineBatching;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                camera.aspect = width / (float)height;
                camera.targetTexture = rt;
                GraphicsSettings.useScriptableRenderPipelineBatching = false;
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = rt });
                GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = rt });
                RenderTexture.active = rt;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = target;
                camera.aspect = aspect;
                RenderTexture.active = active;
                GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        [Serializable] private sealed class Receipt
        {
            public string scene, state, unity;
            public string comparedBefore, addedWorld;
            public int dependencyCount;
            public Vector3 position;
            public Quaternion rotation;
            public float orthographicSize;
        }
    }
}
