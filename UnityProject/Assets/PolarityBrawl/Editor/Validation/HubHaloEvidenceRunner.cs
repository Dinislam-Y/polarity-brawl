using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Captures the saved hub-and-halo arena through the production gameplay camera.
    /// This is an explicit editor command; authoring or validation never launches it implicitly.
    /// </summary>
    public static class HubHaloEvidenceRunner
    {
        private const string ScenePath = ReferenceAtlasValidationRunner.ScenePath;
        private const string OutputFolderRelative =
            "../../docs/release-candidate/evidence/hub-halo-arena";

        private static readonly HubExpectation[] Hubs =
        {
            new HubExpectation("hub-food-pavilion", "hub-food-pavilion-centre"),
            new HubExpectation("hub-beach-umbrella", "hub-beach-umbrella-centre"),
            new HubExpectation("hub-playground-slide", "hub-play-slide-centre"),
            new HubExpectation("hub-outcrop-mountain", "hub-outcrop-mountain-centre"),
            new HubExpectation("hub-harbour-port", "hub-harbour-port-centre"),
            new HubExpectation("hub-ferris-plaza", "hub-ferris-wheel-centre")
        };

        [MenuItem("Polarity Brawl/Item Arena/Capture Hub And Halo Evidence")]
        public static void CaptureSavedHubAndHaloEvidence()
        {
            ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(true);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var bindings = roots.SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var receipts = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
                .ToDictionary(receipt => receipt.ClusterId, receipt => receipt, StringComparer.Ordinal);
            var outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, OutputFolderRelative));
            Directory.CreateDirectory(outputFolder);
            foreach (var stale in Directory.GetFiles(outputFolder, "Hub_Halo_*.png")) File.Delete(stale);

            var camera = bindings.gameplayCamera;
            var cameraState = CameraState.Capture(camera);
            var frames = new List<CaptureReceipt>();
            try
            {
                CaptureProductionFrame(bindings, outputFolder, frames, 1440, 900, "desktop");
                CaptureProductionFrame(bindings, outputFolder, frames, 1024, 1366, "tablet-web-viewport");
                CaptureProductionFrame(bindings, outputFolder, frames, 390, 844, "mobile-web-viewport");

                foreach (var expectation in Hubs)
                {
                    // Every close frame starts from the same saved production-camera state.
                    // Accumulating per-hub offsets would drift later captures toward the arena edge
                    // and show a different location than the declared receipt centre.
                    cameraState.Restore(camera);
                    Require(receipts.TryGetValue(expectation.ReceiptId, out var receipt),
                        "Missing hub receipt for evidence: " + expectation.ReceiptId);
                    var centre = receipt.Bodies.SingleOrDefault(body =>
                        body.StableInstanceId == expectation.CentreStableId);
                    Require(centre != null, "Missing declared hub centre: " + expectation.CentreStableId);
                    CaptureHubFrame(bindings, receipt, centre, outputFolder, frames);
                }

                var manifest = new EvidenceManifest
                {
                    schema = "pb-hub-halo-evidence-v1",
                    generatedUtc = DateTime.UtcNow.ToString("O"),
                    unityVersion = Application.unityVersion,
                    scene = ScenePath,
                    productionCamera = camera.name,
                    productionCameraRotation = cameraState.rotation.eulerAngles,
                    portraitOrthographicSize = bindings.followCamera.PortraitOrthographicSize,
                    landscapeOrthographicSize = bindings.followCamera.LandscapeOrthographicSize,
                    receiptCount = receipts.Count,
                    bodyCount = receipts.Values.Sum(receipt => receipt.Bodies.Count),
                    frames = frames.ToArray(),
                    validation = "PASS"
                };
                File.WriteAllText(Path.Combine(outputFolder, "Hub_Halo_Evidence_Manifest.json"),
                    JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
            }
            finally
            {
                cameraState.Restore(camera);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Require(frames.Count == 9, "Hub-and-halo evidence requires three viewport frames and six hub frames.");
            Require(Directory.GetFiles(outputFolder, "Hub_Halo_*.png").Length == 9,
                "Hub-and-halo evidence did not write the exact nine expected PNG files.");
            Debug.Log("PB HUB-AND-HALO EVIDENCE PASS: " + outputFolder);
        }

        private static void CaptureProductionFrame(
            ArenaSceneBindings bindings,
            string outputFolder,
            ICollection<CaptureReceipt> frames,
            int width,
            int height,
            string viewportKind)
        {
            var camera = bindings.gameplayCamera;
            camera.aspect = width / (float)height;
            bindings.followCamera.ApplyResponsiveFraming(width, height, true);
            var fileName = $"Hub_Halo_ProductionCamera_{width}x{height}.png";
            CapturePng(camera, width, height, Path.Combine(outputFolder, fileName));
            frames.Add(new CaptureReceipt
            {
                file = fileName,
                view = "production-spawn",
                viewportKind = viewportKind,
                width = width,
                height = height,
                cameraOrthographicSize = camera.orthographicSize,
                hubId = string.Empty,
                centreStableId = string.Empty,
                memberCount = 0
            });
        }

        private static void CaptureHubFrame(
            ArenaSceneBindings bindings,
            ArenaMicroScene receipt,
            RuntimeCollectibleBody centre,
            string outputFolder,
            ICollection<CaptureReceipt> frames)
        {
            const int width = 1440;
            const int height = 900;
            var camera = bindings.gameplayCamera;
            camera.aspect = width / (float)height;
            bindings.followCamera.ApplyResponsiveFraming(width, height, true);
            camera.transform.position += centre.transform.position - bindings.aperture.position;

            foreach (var body in receipt.Bodies)
            {
                var viewport = camera.WorldToViewportPoint(body.WorldBounds.center);
                Require(viewport.z > 0f && viewport.x >= 0.02f && viewport.x <= 0.98f &&
                        viewport.y >= 0.02f && viewport.y <= 0.98f,
                    $"{receipt.ClusterId} member {body.StableInstanceId} leaves its close evidence frame.");
            }

            var fileName = "Hub_Halo_Close_" + SafeName(receipt.ClusterId) + "_1440x900.png";
            CapturePng(camera, width, height, Path.Combine(outputFolder, fileName));
            frames.Add(new CaptureReceipt
            {
                file = fileName,
                view = "hub-close",
                viewportKind = "desktop",
                width = width,
                height = height,
                cameraOrthographicSize = camera.orthographicSize,
                hubId = receipt.ClusterId,
                centreStableId = centre.StableInstanceId,
                memberCount = receipt.Bodies.Count
            });
        }

        private static void CapturePng(Camera camera, int width, int height, string outputPath)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 2,
                name = $"PB_HubHaloEvidence_{width}x{height}"
            };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                Require(target.Create() && target.IsCreated(), "Could not create hub-and-halo evidence target.");
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                Require(ColorRange(texture) >= 0.08f, "Evidence capture appears blank: " + outputPath);
                File.WriteAllBytes(outputPath, texture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static float ColorRange(Texture2D texture)
        {
            var pixels = texture.GetPixels32();
            byte minimum = 255;
            byte maximum = 0;
            var stride = Math.Max(1, pixels.Length / 4096);
            for (var index = 0; index < pixels.Length; index += stride)
            {
                var pixel = pixels[index];
                var value = (byte)((pixel.r + pixel.g + pixel.b) / 3);
                if (value < minimum) minimum = value;
                if (value > maximum) maximum = value;
            }
            return (maximum - minimum) / 255f;
        }

        private static string SafeName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct HubExpectation
        {
            public HubExpectation(string receiptId, string centreStableId)
            {
                ReceiptId = receiptId;
                CentreStableId = centreStableId;
            }

            public string ReceiptId { get; }
            public string CentreStableId { get; }
        }

        private readonly struct CameraState
        {
            private CameraState(
                Vector3 position,
                Quaternion rotation,
                float orthographicSize,
                float aspect,
                RenderTexture targetTexture)
            {
                this.position = position;
                this.rotation = rotation;
                this.orthographicSize = orthographicSize;
                this.aspect = aspect;
                this.targetTexture = targetTexture;
            }

            private readonly Vector3 position;
            public readonly Quaternion rotation;
            private readonly float orthographicSize;
            private readonly float aspect;
            private readonly RenderTexture targetTexture;

            public static CameraState Capture(Camera camera) => new CameraState(
                camera.transform.position,
                camera.transform.rotation,
                camera.orthographicSize,
                camera.aspect,
                camera.targetTexture);

            public void Restore(Camera camera)
            {
                camera.transform.SetPositionAndRotation(position, rotation);
                camera.orthographicSize = orthographicSize;
                camera.aspect = aspect;
                camera.targetTexture = targetTexture;
            }
        }

        [Serializable]
        private sealed class EvidenceManifest
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public string productionCamera;
            public Vector3 productionCameraRotation;
            public float portraitOrthographicSize;
            public float landscapeOrthographicSize;
            public int receiptCount;
            public int bodyCount;
            public CaptureReceipt[] frames;
            public string validation;
        }

        [Serializable]
        private sealed class CaptureReceipt
        {
            public string file;
            public string view;
            public string viewportKind;
            public int width;
            public int height;
            public float cameraOrthographicSize;
            public string hubId;
            public string centreStableId;
            public int memberCount;
        }
    }
}
