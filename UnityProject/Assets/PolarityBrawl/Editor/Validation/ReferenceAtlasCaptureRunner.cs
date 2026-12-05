using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    internal static class ReferenceAtlasCaptureRunner
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string CameraName = "PB_CAM_ReferenceAtlasOverview";

        public static void CaptureOverview()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == CameraName);
            var projectRoot = Directory.GetParent(Application.dataPath);
            if (projectRoot == null) throw new InvalidOperationException("Unity project root is unavailable.");
            var folder = Path.Combine(projectRoot.FullName,
                "Artifacts", "ReferenceAtlas");
            Directory.CreateDirectory(folder);
            Capture(camera, 1920, 1080, Path.Combine(folder, "REF_Atlas_Overview_1920x1080.png"));
            Capture(camera, 1440, 900, Path.Combine(folder, "REF_Atlas_Overview_1440x900.png"));
            Debug.Log("PB REFERENCE ATLAS CAPTURE PASS: " + folder);
        }

        public static void CaptureFullArenaOverview()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == CameraName);
            var projectRoot = Directory.GetParent(Application.dataPath);
            if (projectRoot == null) throw new InvalidOperationException("Unity project root is unavailable.");
            var folder = Path.Combine(projectRoot.FullName, "Artifacts", "ReferenceAtlas");
            Directory.CreateDirectory(folder);

            var annexLayer = LayerMask.NameToLayer("ReferenceAnnex");
            var oldMask = camera.cullingMask;
            var oldSize = camera.orthographicSize;
            var oldPosition = camera.transform.position;
            try
            {
                camera.cullingMask |= 1 << annexLayer;
                camera.orthographicSize = 72f;
                var target = new Vector3(0f, 0.12f, 0f);
                camera.transform.position = target - camera.transform.forward * 150f;
                Capture(camera, 1920, 1080, Path.Combine(folder, "ANNEX_FullArena_Overview_1920x1080.png"));
            }
            finally
            {
                camera.cullingMask = oldMask;
                camera.orthographicSize = oldSize;
                camera.transform.position = oldPosition;
            }
            Debug.Log("PB FULL REFERENCE ARENA CAPTURE PASS: " + folder);
        }

        public static void CaptureArchitectureCloseups()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == CameraName);
            var bodies = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true)).ToArray();
            var renderers = bodies.SelectMany(body => body.GetComponentsInChildren<Renderer>(true)).ToArray();
            var enabledStates = renderers.Select(renderer => renderer.enabled).ToArray();
            var projectRoot = Directory.GetParent(Application.dataPath);
            if (projectRoot == null) throw new InvalidOperationException("Unity project root is unavailable.");
            var folder = Path.Combine(projectRoot.FullName, "Artifacts", "ReferenceAtlas", "ArchitectureCloseups");
            Directory.CreateDirectory(folder);

            try
            {
                foreach (var body in bodies)
                {
                    var receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true);
                    var fileName = receipt == null ? string.Empty : Path.GetFileName(receipt.SourceAssetPath);
                    if (!fileName.StartsWith("Temple_", StringComparison.Ordinal) &&
                        !fileName.StartsWith("TownCenter_", StringComparison.Ordinal) &&
                        !fileName.StartsWith("Wonder_", StringComparison.Ordinal)) continue;
                    foreach (var renderer in renderers) renderer.enabled = renderer.transform.IsChildOf(body.transform);
                    var bounds = body.WorldBounds;
                    var target = new Vector3(bounds.center.x, bounds.center.y * 0.72f, bounds.center.z);
                    camera.transform.rotation = Quaternion.Euler(32f, 35f, 0f);
                    camera.transform.position = target - camera.transform.forward * 60f;
                    camera.orthographicSize = Mathf.Max(1.5f, bounds.size.magnitude * 0.60f);
                    Capture(camera, 640, 480, Path.Combine(folder,
                        Path.GetFileNameWithoutExtension(fileName) + ".png"));
                }
            }
            finally
            {
                for (var index = 0; index < renderers.Length; index++) renderers[index].enabled = enabledStates[index];
            }
            Debug.Log("PB REFERENCE ARCHITECTURE CLOSEUPS PASS: " + folder);
        }

        /// <summary>
        /// Diagnostic, registered object renders used to compare every official instance directly against
        /// the supplied atlas. Files stay under ignored Artifacts and are never runtime dependencies.
        /// </summary>
        public static void CaptureRegisteredCoreTemplates()
        {
            const string modelFolder =
                "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/";
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == CameraName);
            var bodies = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .Select(body => new
                {
                    body,
                    receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true)
                })
                .Where(item => item.receipt != null &&
                               item.receipt.SourceAssetPath.Replace('\\', '/').StartsWith(modelFolder,
                                   StringComparison.Ordinal))
                .OrderBy(item => Path.GetFileName(item.receipt.SourceAssetPath), StringComparer.Ordinal)
                .ToArray();
            if (bodies.Length != 128) throw new InvalidOperationException("Registered capture requires 128 core bodies.");

            var projectRoot = Directory.GetParent(Application.dataPath) ??
                              throw new InvalidOperationException("Unity project root is unavailable.");
            var folder = Path.Combine(projectRoot.FullName, "Artifacts", "ReferenceAtlas", "RegisteredCore");
            Directory.CreateDirectory(folder);
            foreach (var path in Directory.GetFiles(folder, "*.png")) File.Delete(path);

            var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            var enabled = renderers.Select(renderer => renderer.enabled).ToArray();
            var oldClearFlags = camera.clearFlags;
            var oldBackground = camera.backgroundColor;
            var oldHdr = camera.allowHDR;
            var oldMsaa = camera.allowMSAA;
            var texture = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            try
            {
                foreach (var renderer in renderers) renderer.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(1f, 0f, 1f, 1f);
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.targetTexture = texture;

                foreach (var item in bodies)
                {
                    var subjectRenderers = item.body.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in subjectRenderers) renderer.enabled = true;
                    camera.Render();
                    RenderTexture.active = texture;
                    readback.ReadPixels(new Rect(0f, 0f, 1920f, 1080f), 0, 0, false);
                    readback.Apply(false, false);
                    var name = Path.GetFileNameWithoutExtension(item.receipt.SourceAssetPath);
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), readback.EncodeToPNG());
                    foreach (var renderer in subjectRenderers) renderer.enabled = false;
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = null;
                camera.clearFlags = oldClearFlags;
                camera.backgroundColor = oldBackground;
                camera.allowHDR = oldHdr;
                camera.allowMSAA = oldMsaa;
                for (var index = 0; index < renderers.Length; index++) renderers[index].enabled = enabled[index];
                UnityEngine.Object.DestroyImmediate(readback);
                texture.Release();
                UnityEngine.Object.DestroyImmediate(texture);
            }
            Debug.Log("PB REGISTERED CORE TEMPLATE CAPTURE PASS: " + folder);
        }

        public static void AuditCaptureFit()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bodies = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray();
            var failures = new List<string>();
            foreach (var body in bodies)
            {
                var colliders = body.GetComponentsInChildren<Collider>(true)
                    .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var bounds = colliders[0].bounds;
                foreach (var collider in colliders.Skip(1)) bounds.Encapsulate(collider.bounds);
                var diagonal = Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z);
                if (diagonal > body.RequiredCaptureDiameter + 0.02f)
                    failures.Add($"{body.StableInstanceId}|collider={diagonal:F3}|required={body.RequiredCaptureDiameter:F3}");
            }
            Debug.Log($"PB REFERENCE CAPTURE FIT AUDIT: failures={failures.Count}/{bodies.Length}\n" +
                      string.Join("\n", failures));
        }

        public static void CaptureSourceCatalog()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var camera = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == CameraName);
            var bodies = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .Select(body => new
                {
                    body,
                    receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true)
                })
                .Where(item => item.receipt != null &&
                               item.receipt.SourceAssetPath.Contains("QuaterniusFantasyRTS", StringComparison.Ordinal))
                .OrderBy(item => Path.GetFileName(item.receipt.SourceAssetPath), StringComparer.Ordinal)
                .ToArray();
            if (bodies.Length != 128)
                throw new InvalidOperationException($"Reference source catalog expected 128 bodies; found {bodies.Length}.");

            var projectRoot = Directory.GetParent(Application.dataPath);
            if (projectRoot == null) throw new InvalidOperationException("Unity project root is unavailable.");
            var folder = Path.Combine(projectRoot.FullName, "Artifacts", "ReferenceAtlas", "SourceCatalog");
            Directory.CreateDirectory(folder);
            foreach (var stale in Directory.GetFiles(folder, "REF_SourceCatalog_*")) File.Delete(stale);

            var allRenderers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            var rendererStates = allRenderers.Select(renderer => renderer.enabled).ToArray();
            var oldMask = camera.cullingMask;
            var oldClear = camera.clearFlags;
            var oldBackground = camera.backgroundColor;
            var oldRotation = camera.transform.rotation;
            var oldPosition = camera.transform.position;
            var oldSize = camera.orthographicSize;
            var rows = new List<string> { "index,source_file,stable_instance_id" };
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(61, 80, 83, 255);
                camera.cullingMask = ~0;
                camera.transform.rotation = Quaternion.Euler(32f, 35f, 0f);
                for (var sheetIndex = 0; sheetIndex < 8; sheetIndex++)
                {
                    var sheet = NewFilledTexture(1024, 1024, new Color32(20, 31, 34, 255));
                    try
                    {
                        for (var cardIndex = 0; cardIndex < 16; cardIndex++)
                        {
                            var index = sheetIndex * 16 + cardIndex;
                            var item = bodies[index];
                            foreach (var renderer in allRenderers)
                                renderer.enabled = renderer.transform.IsChildOf(item.body.transform);
                            var bounds = item.body.WorldBounds;
                            var target = new Vector3(bounds.center.x,
                                Mathf.Lerp(bounds.min.y, bounds.max.y, 0.45f), bounds.center.z);
                            camera.transform.position = target - camera.transform.forward * 80f;
                            camera.orthographicSize = Mathf.Max(1.25f,
                                Mathf.Max(bounds.size.y * 0.62f,
                                    Mathf.Max(bounds.size.x, bounds.size.z) * 0.58f));
                            var card = CaptureTexture(camera, 256, 232);
                            try
                            {
                                var column = cardIndex % 4;
                                var rowFromTop = cardIndex / 4;
                                var x = column * 256;
                                var y = 1024 - (rowFromTop + 1) * 256;
                                sheet.SetPixels32(x, y + 24, 256, 232, card.GetPixels32());
                                var fileName = Path.GetFileNameWithoutExtension(item.receipt.SourceAssetPath);
                                DrawText(sheet, x + 4, y + 9,
                                    $"{index + 1:000} {Truncate(fileName, 34)}", new Color32(244, 248, 241, 255));
                                rows.Add($"{index + 1},{Csv(Path.GetFileName(item.receipt.SourceAssetPath))}," +
                                         Csv(item.body.StableInstanceId));
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(card);
                            }
                        }
                        sheet.Apply(false, false);
                        File.WriteAllBytes(Path.Combine(folder, $"REF_SourceCatalog_{sheetIndex + 1:00}.png"),
                            sheet.EncodeToPNG());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(sheet);
                    }
                }
                File.WriteAllLines(Path.Combine(folder, "REF_SourceCatalog_Index.csv"), rows);
            }
            finally
            {
                for (var index = 0; index < allRenderers.Length; index++)
                    allRenderers[index].enabled = rendererStates[index];
                camera.cullingMask = oldMask;
                camera.clearFlags = oldClear;
                camera.backgroundColor = oldBackground;
                camera.transform.rotation = oldRotation;
                camera.transform.position = oldPosition;
                camera.orthographicSize = oldSize;
            }
            Debug.Log("PB REFERENCE SOURCE CATALOG PASS: " + folder);
        }

        private static void Capture(Camera camera, int width, int height, string outputPath)
        {
            var texture = CaptureTexture(camera, width, height);
            try
            {
                File.WriteAllBytes(outputPath, texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static Texture2D CaptureTexture(Camera camera, int width, int height)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                name = $"ReferenceAtlas_{width}x{height}"
            };
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static Texture2D NewFilledTexture(int width, int height, Color32 color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            texture.SetPixels32(Enumerable.Repeat(color, width * height).ToArray());
            return texture;
        }

        private static void DrawText(Texture2D texture, int x, int y, string text, Color32 color)
        {
            var normalized = text.ToUpperInvariant();
            for (var index = 0; index < normalized.Length; index++)
            {
                var glyph = BitmapGlyph(normalized[index]) ?? BitmapGlyph(' ');
                for (var row = 0; row < 7; row++)
                for (var column = 0; column < 5; column++)
                {
                    if (glyph[row * 5 + column] != '1') continue;
                    var px = x + index * 6 + column;
                    var py = y + 6 - row;
                    if (px >= 0 && px < texture.width && py >= 0 && py < texture.height)
                        texture.SetPixel(px, py, color);
                }
            }
        }

        private static string BitmapGlyph(char value)
        {
            switch (value)
            {
                case 'A': return "01110100011000111111100011000110001";
                case 'B': return "11110100011000111110100011000111110";
                case 'C': return "01111100001000010000100001000001111";
                case 'D': return "11110100011000110001100011000111110";
                case 'E': return "11111100001000011110100001000011111";
                case 'F': return "11111100001000011110100001000010000";
                case 'G': return "01111100001000010111100011000101111";
                case 'H': return "10001100011000111111100011000110001";
                case 'I': return "11111001000010000100001000010011111";
                case 'J': return "00111000100001000010100101001001100";
                case 'K': return "10001100101010011000101001001010001";
                case 'L': return "10000100001000010000100001000011111";
                case 'M': return "10001110111010110101100011000110001";
                case 'N': return "10001110011010110011100011000110001";
                case 'O': return "01110100011000110001100011000101110";
                case 'P': return "11110100011000111110100001000010000";
                case 'Q': return "01110100011000110001101011001001101";
                case 'R': return "11110100011000111110101001001010001";
                case 'S': return "01111100001000001110000010000111110";
                case 'T': return "11111001000010000100001000010000100";
                case 'U': return "10001100011000110001100011000101110";
                case 'V': return "10001100011000110001100010101000100";
                case 'W': return "10001100011000110101101011101110001";
                case 'X': return "10001100010101000100010101000110001";
                case 'Y': return "10001100010101000100001000010000100";
                case 'Z': return "11111000010001000100010001000011111";
                case '0': return "01110100011001110101110011000101110";
                case '1': return "00100011000010000100001000010001110";
                case '2': return "01110100010000100010001000100011111";
                case '3': return "11110000010000101110000010000111110";
                case '4': return "00010001100101010010111110001000010";
                case '5': return "11111100001000011110000010000111110";
                case '6': return "01110100001000011110100011000101110";
                case '7': return "11111000010001000100010000100001000";
                case '8': return "01110100011000101110100011000101110";
                case '9': return "01110100011000101111000010000111110";
                case '_': return "00000000000000000000000000000011111";
                case '-': return "00000000000000011111000000000000000";
                case ' ': return "00000000000000000000000000000000000";
                default: return null;
            }
        }

        private static string Truncate(string value, int max) => value.Length <= max ? value : value.Substring(0, max);

        private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
