using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// Supporting pictures of the real catalog presentation in Edit Mode. No match, scene navigation,
    /// Player build, browser, or runtime interaction is exercised. Every scene change is discarded.
    /// </summary>
    public static class CityMapCatalogEvidence
    {
        private static readonly Vector2Int[] Viewports =
        {
            new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844)
        };
        private static readonly string[] Locales = { "ru", "en" };
        private const int CaptureLayer = 31;

        [MenuItem("Polarity Brawl/City Maps/Capture Catalog Editor Views")]
        public static void CaptureAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Catalog evidence requires Edit Mode; it never enters Play Mode.");
            for (var index = 0; index < SceneManager.sceneCount; index++)
                if (SceneManager.GetSceneAt(index).isDirty)
                    throw new InvalidOperationException("Catalog capture cannot discard an already modified open scene.");

            var output = Environment.GetEnvironmentVariable("PB_CITY_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(output))
                output = Path.GetFullPath(Path.Combine(Application.dataPath,
                    "../../artifacts/city-map-collection/editor/catalog"));
            else output = Path.GetFullPath(output);
            Directory.CreateDirectory(output);
            var previousSetup = EditorSceneManager.GetSceneManagerSetup();
            var sourcePath = CityMapSceneCatalog.DowntownScenePath;
            var sourceDigest = HashFile(AbsoluteAssetPath(sourcePath));
            var originalDigest = HashFile(AbsoluteAssetPath(CityMapSceneCatalog.OriginalScenePath));
            var records = new List<CaptureRecord>();
            var availableScenes = EditorBuildSettings.scenes.Where(item => item.enabled)
                .Select(item => item.path).Where(path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                .Distinct(StringComparer.Ordinal).ToArray();
            var receipt = new CaptureReceipt
            {
                schema = "pb-city-catalog-editor-evidence-v1",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                sourceScene = sourcePath,
                sourceSceneSha256 = sourceDigest,
                originalSceneSha256 = originalDigest,
                scope = "Supporting Edit Mode rendering of CityMapCatalogController.ShowForEditorPreview. " +
                        "Other HUD graphics and the world are hidden; the saved scene is never changed. " +
                        "No Play Mode, Player build, browser/device verification, or interaction verification.",
                renderMethod = "RenderPipeline.SubmitRenderRequest / UniversalRenderPipeline.SingleCameraRequest",
                availabilitySource = "Editor preview only: enabled EditorBuildSettings scenes whose saved SceneAsset exists. " +
                                       "This does not assert that a Player contains those scenes.",
                availableSavedScenePaths = availableScenes
            };
            try
            {
                foreach (var locale in Locales)
                foreach (var size in Viewports)
                {
                    // Open afresh for each image so a previous viewport/locale cannot donate hidden layout state.
                    var scene = EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
                    records.Add(Capture(scene, locale, size, output, availableScenes));
                }
            }
            finally
            {
                // Reopen the clean saved scene before restoring the original scene setup; no SaveScene call exists.
                EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
                if (previousSetup.Length > 0 && previousSetup.All(item => !string.IsNullOrEmpty(item.path)))
                    EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }

            receipt.sourceSceneSha256After = HashFile(AbsoluteAssetPath(sourcePath));
            receipt.originalSceneSha256After = HashFile(AbsoluteAssetPath(CityMapSceneCatalog.OriginalScenePath));
            receipt.captures = records.ToArray();
            if (!string.Equals(sourceDigest, receipt.sourceSceneSha256After, StringComparison.Ordinal) ||
                !string.Equals(originalDigest, receipt.originalSceneSha256After, StringComparison.Ordinal))
                throw new InvalidOperationException("A saved scene changed during temporary catalog rendering.");
            File.WriteAllText(Path.Combine(output, "catalog-editor-receipt.json"), JsonUtility.ToJson(receipt, true));
            Debug.Log("PB CITY CATALOG EDITOR EVIDENCE " + output + " images=" + records.Count);
        }

        private static CaptureRecord Capture(Scene scene, string locale, Vector2Int size, string output,
            string[] availableScenes)
        {
            var roots = scene.GetRootGameObjects();
            var hud = roots.SelectMany(root => root.GetComponentsInChildren<GameplayHudPresenter>(true)).Single();
            var frontend = hud.GetComponent<FrontendFlowController>();
            if (frontend == null || hud.Canvas == null || hud.SafeAreaFitter == null || hud.UiLocalization == null)
                throw new InvalidOperationException("The saved Downtown HUD has incomplete catalog dependencies.");
            var canvas = hud.Canvas;
            var cameraObject = new GameObject("CityCatalogEditorCaptureCamera")
            { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(24, 45, 58, 255);
            camera.orthographic = true;
            camera.orthographicSize = size.y * 0.5f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.cullingMask = 1 << CaptureLayer;
            camera.transform.SetPositionAndRotation(new Vector3(0, 0, -10), Quaternion.identity);
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = false;
            cameraData.requiresColorOption = CameraOverrideOption.Off;
            cameraData.requiresDepthOption = CameraOverrideOption.Off;

            var texture = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB)
            { antiAliasing = 1, name = "CityCatalogEditorFrame", hideFlags = HideFlags.HideAndDontSave };
            var previousActiveTexture = RenderTexture.active;
            Texture2D pixels = null;
            CityMapCatalogController controller = null;
            try
            {
                texture.Create();
                camera.targetTexture = texture;
                camera.aspect = (float)size.x / size.y;
                foreach (var other in roots.SelectMany(root => root.GetComponentsInChildren<Canvas>(true)))
                    other.enabled = other == canvas;
                canvas.enabled = true;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                hud.SafeAreaFitter.SetSimulatedSafeArea(new Rect(0, 0, size.x, size.y), size.x, size.y);
                hud.UiLocalization.SetLocale(locale);
                hud.ApplyResponsiveMetrics(size.x, size.y);
                // CanvasScaler normally follows the Game view. Pin the same runtime scale to this offscreen size.
                if (hud.CanvasScaler != null) hud.CanvasScaler.enabled = false;
                canvas.scaleFactor = GameplayHudPresenter.ExpectedCanvasScale(size.x, size.y);
                canvas.referencePixelsPerUnit = 100f;
                Canvas.ForceUpdateCanvases();

                var hiddenGraphics = canvas.GetComponentsInChildren<Graphic>(true);
                foreach (var graphic in hiddenGraphics) graphic.enabled = false;
                controller = frontend.gameObject.AddComponent<CityMapCatalogController>();
                controller.hideFlags = HideFlags.DontSave;
                controller.ShowForEditorPreview(size.x, size.y, availableScenes);
                foreach (var transform in canvas.GetComponentsInChildren<Transform>(true))
                    transform.gameObject.layer = CaptureLayer;
                foreach (var text in controller.EditorPreviewRoot.GetComponentsInChildren<Text>(true))
                {
                    if (text.font != null && text.font.dynamic)
                        text.font.RequestCharactersInTexture(text.text, text.fontSize, text.fontStyle);
                    text.SetAllDirty();
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(controller.EditorPreviewRoot);
                Canvas.ForceUpdateCanvases();
                // Submit twice for current font-atlas uploads and UI batching; do not warm unrelated shaders.
                RenderPipeline.SubmitRenderRequest(camera,
                    new UniversalRenderPipeline.SingleCameraRequest { destination = texture });
                Canvas.ForceUpdateCanvases();
                RenderPipeline.SubmitRenderRequest(camera,
                    new UniversalRenderPipeline.SingleCameraRequest { destination = texture });

                pixels = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, false);
                RenderTexture.active = texture;
                pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0, false);
                pixels.Apply(false, false);
                var filename = "catalog-" + locale + "-" + size.x + "x" + size.y + ".png";
                var path = Path.Combine(output, filename);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
                var labelRecords = controller.EditorPreviewRoot.GetComponentsInChildren<Text>(true)
                    .Select(text => new LabelRecord
                    {
                        name = text.name, text = text.text, fontSize = text.fontSize,
                        width = text.rectTransform.rect.width, height = text.rectTransform.rect.height,
                        preferredHeight = text.preferredHeight,
                        generatedVisibleCharacterCount = text.cachedTextGenerator.characterCountVisible,
                        mayClipVertically = text.preferredHeight > text.rectTransform.rect.height + 0.01f
                    }).ToArray();
                return new CaptureRecord
                {
                    locale = locale, width = size.x, height = size.y, file = filename,
                    sha256 = HashFile(path), selectedMap = "downtown", hiddenOtherGraphicCount = hiddenGraphics.Length,
                    canvasScale = canvas.scaleFactor,
                    canvasWidth = ((RectTransform)canvas.transform).rect.width,
                    canvasHeight = ((RectTransform)canvas.transform).rect.height,
                    catalogWidth = controller.EditorPreviewRoot.rect.width,
                    catalogHeight = controller.EditorPreviewRoot.rect.height,
                    labels = labelRecords
                };
            }
            finally
            {
                if (controller != null) Object.DestroyImmediate(controller);
                camera.targetTexture = null;
                RenderTexture.active = previousActiveTexture;
                if (pixels != null) Object.DestroyImmediate(pixels);
                texture.Release();
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(cameraObject);
            }
        }

        private static string AbsoluteAssetPath(string path) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", path));

        private static string HashFile(string path)
        {
            using var hash = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        [Serializable]
        private sealed class CaptureReceipt
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public string sourceScene;
            public string sourceSceneSha256;
            public string sourceSceneSha256After;
            public string originalSceneSha256;
            public string originalSceneSha256After;
            public string scope;
            public string renderMethod;
            public string availabilitySource;
            public string[] availableSavedScenePaths;
            public CaptureRecord[] captures;
        }

        [Serializable]
        private sealed class CaptureRecord
        {
            public string locale;
            public int width;
            public int height;
            public string file;
            public string sha256;
            public string selectedMap;
            public int hiddenOtherGraphicCount;
            public float canvasScale;
            public float canvasWidth;
            public float canvasHeight;
            public float catalogWidth;
            public float catalogHeight;
            public LabelRecord[] labels;
        }

        [Serializable]
        private sealed class LabelRecord
        {
            public string name;
            public string text;
            public int fontSize;
            public float width;
            public float height;
            public float preferredHeight;
            public int generatedVisibleCharacterCount;
            public bool mayClipVertically;
        }
    }
}
