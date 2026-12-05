using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class WavePlayModeTests
    {
        [UnityTest]
        public IEnumerator ProductionSceneLoadsOneFrameWithoutMutation()
        {
            var load = SceneManager.LoadSceneAsync("CoastalResort_Prototype", LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null, "Production scene did not begin loading from build settings.");
            while (!load.isDone) yield return null;

            var scene = SceneManager.GetActiveScene();
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True);
            Assert.That(scene.name, Is.EqualTo("CoastalResort_Prototype"));
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<SceneBindings>(true)).Single();
            bindings.ValidateOrThrow();
            Assert.That(bindings.districtRoots.Count, Is.EqualTo(9));
            Assert.That(bindings.presentationObjects, Is.Not.Null);
            Assert.That(bindings.presentationObjects.Count, Is.EqualTo(2));
            Assert.That(bindings.presentationObjects.All(item => item != null && item.scene == scene), Is.True,
                "Wave 0-1 presentation objects must remain direct serialized scene references.");
            Assert.That(scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Canvas>(true)), Is.Empty,
                "Wave 0-1 intentionally excludes a production HUD; runtime must not recreate one.");
            var cameraId = bindings.gameplayCamera.GetInstanceID();
            var districtIds = bindings.districtRoots.Select(root => root.GetInstanceID()).ToArray();
            var before = ComputeSceneHierarchyHash(scene);

            yield return null;

            var camera = bindings.gameplayCamera;
            var savedPosition = camera.transform.position;
            var savedRotation = camera.transform.rotation;
            var savedSize = camera.orthographicSize;
            var testOutputDirectory = PrepareOrdinaryTestOutputDirectory();
            try
            {
                Capture(camera, testOutputDirectory, "05_CoastalResort_Play_Start_360x640.png", 360, 640);
                Capture(camera, testOutputDirectory, "07_CoastalResort_Play_Desktop_1920x1080.png", 1920, 1080);

                var central = bindings.districtRoots.Single(root => root.name == "PB_CHUNK_11_CentralPlayArea");
                var micro = FindUnique(central, "PB_COL_Food_Burger_Tier01");
                var structural = FindUnique(central, "PB_POLISH_Structural_PicnicBasket_Ring");
                var huge = FindUnique(central, "PB_POLISH_Huge_Bench");
                camera.transform.rotation = Quaternion.LookRotation(
                    (new Vector3(-4f, 0f, -6f) - camera.transform.position).normalized,
                    Vector3.up);
                camera.orthographicSize = 13f;
                AssertThreeClassEvidence(camera, micro, structural, huge);
                Capture(camera, testOutputDirectory, "06_CoastalResort_Play_ThreeClasses_360x640.png", 360, 640);

                var renderers = bindings.ferrisWheelLandmark.GetComponentsInChildren<Renderer>(true);
                Assert.That(renderers.Length, Is.GreaterThan(0));
                var ferrisBounds = renderers[0].bounds;
                foreach (var renderer in renderers.Skip(1)) ferrisBounds.Encapsulate(renderer.bounds);
                camera.transform.rotation = Quaternion.LookRotation((ferrisBounds.center - camera.transform.position).normalized, Vector3.up);
                camera.orthographicSize = 8.2f;
                Capture(camera, testOutputDirectory, "08_CoastalResort_Play_FerrisWheel.png", 960, 960);
                AssertTemporaryPngRoundTrip(testOutputDirectory,
                    "05_CoastalResort_Play_Start_360x640.png", 360, 640);
                AssertTemporaryPngRoundTrip(testOutputDirectory,
                    "06_CoastalResort_Play_ThreeClasses_360x640.png", 360, 640);
                AssertTemporaryPngRoundTrip(testOutputDirectory,
                    "07_CoastalResort_Play_Desktop_1920x1080.png", 1920, 1080);
                AssertTemporaryPngRoundTrip(testOutputDirectory,
                    "08_CoastalResort_Play_FerrisWheel.png", 960, 960);
            }
            finally
            {
                camera.transform.position = savedPosition;
                camera.transform.rotation = savedRotation;
                camera.orthographicSize = savedSize;
                CleanOrdinaryTestOutputDirectory(testOutputDirectory);
            }

            yield return null;

            Assert.That(bindings.gameplayCamera.GetInstanceID(), Is.EqualTo(cameraId));
            CollectionAssert.AreEqual(districtIds, bindings.districtRoots.Select(root => root.GetInstanceID()).ToArray());
            Assert.That(ComputeSceneHierarchyHash(scene), Is.EqualTo(before));
            Assert.That(Directory.Exists(testOutputDirectory), Is.False,
                "Ordinary PlayMode capture output was not cleaned from the application temporary cache.");
        }

        private static void Capture(Camera camera, string outputDirectory, string fileName, int width, int height)
        {
            ValidateOrdinaryTestOutputDirectory(outputDirectory);
            var output = Path.Combine(outputDirectory, fileName);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousAspect = camera.aspect;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 1,
                name = "PB_EditorPlayModeEvidence"
            };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                camera.aspect = width / (float)height;
                camera.targetTexture = renderTexture;
                // The first explicit render in a fresh batch PlayMode process can
                // be shader/lighting warm-up only. Render once before the evidence
                // frame so capture 05 cannot record that transient dark buffer.
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                File.WriteAllBytes(output, texture.EncodeToPNG());
                Debug.Log($"PB PLAY MODE TEMP CAPTURE: {output} ({width}x{height})");
            }
            finally
            {
                camera.aspect = previousAspect;
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                DestroySafely(texture);
                renderTexture.Release();
                DestroySafely(renderTexture);
            }
        }

        private static string PrepareOrdinaryTestOutputDirectory()
        {
            var outputDirectory = Path.GetFullPath(Path.Combine(Application.temporaryCachePath,
                "PolarityBrawl.WavePlayModeTests", nameof(ProductionSceneLoadsOneFrameWithoutMutation)));
            ValidateOrdinaryTestOutputDirectory(outputDirectory);
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
            Directory.CreateDirectory(outputDirectory);
            return outputDirectory;
        }

        private static void CleanOrdinaryTestOutputDirectory(string outputDirectory)
        {
            ValidateOrdinaryTestOutputDirectory(outputDirectory);
            if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
        }

        private static void ValidateOrdinaryTestOutputDirectory(string outputDirectory)
        {
            var expectedRoot = Path.GetFullPath(Path.Combine(Application.temporaryCachePath,
                "PolarityBrawl.WavePlayModeTests"));
            var repositoryRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            var fullOutput = Path.GetFullPath(outputDirectory);
            Assert.That(IsPathWithin(fullOutput, expectedRoot), Is.True,
                $"Ordinary PlayMode output must stay below the deterministic application temp root: {fullOutput}");
            Assert.That(IsPathWithin(fullOutput, repositoryRoot), Is.False,
                $"Ordinary PlayMode output must never target the repository or docs evidence: {fullOutput}");
        }

        private static bool IsPathWithin(string candidate, string root)
        {
            var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                                 Path.DirectorySeparatorChar;
            return candidate.StartsWith(normalizedRoot, StringComparison.Ordinal);
        }

        private static void AssertTemporaryPngRoundTrip(string outputDirectory, string fileName, int width, int height)
        {
            ValidateOrdinaryTestOutputDirectory(outputDirectory);
            var path = Path.Combine(outputDirectory, fileName);
            Assert.That(File.Exists(path), Is.True, "Temporary capture is missing: " + path);
            Assert.That(new FileInfo(path).Length, Is.GreaterThan(0), "Temporary capture is empty: " + path);
            var decoded = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(decoded, File.ReadAllBytes(path), false), Is.True,
                    "Temporary capture did not decode as PNG: " + path);
                Assert.That(decoded.width, Is.EqualTo(width));
                Assert.That(decoded.height, Is.EqualTo(height));
            }
            finally
            {
                DestroySafely(decoded);
            }
        }

        private static GameObject FindUnique(Transform hierarchyRoot, string objectName)
        {
            var matches = hierarchyRoot.GetComponentsInChildren<Transform>(true)
                .Where(transform => transform.name == objectName)
                .ToArray();
            Assert.That(matches.Length, Is.EqualTo(1), $"Expected one {objectName} representative.");
            return matches[0].gameObject;
        }

        private static void AssertThreeClassEvidence(Camera camera, GameObject micro, GameObject structural, GameObject huge)
        {
            var previousAspect = camera.aspect;
            camera.aspect = 360f / 640f;
            try
            {
                var microPixels = AssertRepresentative(camera, micro, CollectibleClass.Micro, 6f);
                var structuralPixels = AssertRepresentative(camera, structural, CollectibleClass.Structural, 14f);
                var hugePixels = AssertRepresentative(camera, huge, CollectibleClass.Huge, 42f);
                Debug.Log(
                    $"PB THREE CLASS EVIDENCE PASS target=(-4,0,-6) ortho=13 " +
                    $"Micro={micro.name}/{microPixels:F1}px " +
                    $"Structural={structural.name}/{structuralPixels:F1}px " +
                    $"Huge={huge.name}/{hugePixels:F1}px");
            }
            finally
            {
                camera.aspect = previousAspect;
            }
        }

        private static float AssertRepresentative(Camera camera, GameObject representative, CollectibleClass expectedClass, float minimumPixels)
        {
            Assert.That(representative.transform.localScale, Is.EqualTo(Vector3.one),
                $"Evidence representative root must remain identity scale: {representative.name}");
            var authoring = representative.GetComponent<CollectibleAuthoring>();
            Assert.That(authoring, Is.Not.Null, $"Evidence representative lacks CollectibleAuthoring: {representative.name}");
            Assert.That(authoring.definition, Is.Not.Null, $"Evidence representative lacks definition: {representative.name}");
            Assert.That(authoring.definition.collectibleClass, Is.EqualTo(expectedClass),
                $"Wrong evidence class for {representative.name}");

            var rect = ProjectBounds(camera, CalculateBounds(representative), 360, 640);
            Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(0f), $"{representative.name} is clipped on the left.");
            Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(0f), $"{representative.name} is clipped at the bottom.");
            Assert.That(rect.xMax, Is.LessThanOrEqualTo(360f), $"{representative.name} is clipped on the right.");
            Assert.That(rect.yMax, Is.LessThanOrEqualTo(640f), $"{representative.name} is clipped at the top.");
            var pixels = Mathf.Max(rect.width, rect.height);
            Assert.That(pixels, Is.GreaterThanOrEqualTo(minimumPixels),
                $"{expectedClass} representative {representative.name} resolves to only {pixels:F1}px.");
            return pixels;
        }

        private static Bounds CalculateBounds(GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            Assert.That(renderers.Length, Is.GreaterThan(0), $"No renderers below {target.name}.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static Rect ProjectBounds(Camera camera, Bounds bounds, int width, int height)
        {
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                var viewport = camera.WorldToViewportPoint(corner);
                Assert.That(viewport.z, Is.GreaterThan(0f), $"Bounds corner behind camera for {bounds}.");
                var pixel = new Vector2(viewport.x * width, viewport.y * height);
                min = Vector2.Min(min, pixel);
                max = Vector2.Max(max, pixel);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static string ComputeSceneHierarchyHash(Scene scene)
        {
            var builder = new StringBuilder();
            foreach (var root in scene.GetRootGameObjects().OrderBy(go => go.name, StringComparer.Ordinal))
            {
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    builder.Append(GetHierarchyPath(transform)).Append('|')
                        .Append(transform.localPosition.ToString("F4")).Append('|')
                        .Append(transform.localRotation.eulerAngles.ToString("F4")).Append('|')
                        .Append(transform.localScale.ToString("F4")).Append('|')
                        .Append(transform.gameObject.activeSelf).Append('\n');
                }
            }

            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString())))
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static string GetHierarchyPath(Transform transform)
        {
            var parts = new Stack<string>();
            while (transform != null)
            {
                parts.Push(transform.name);
                transform = transform.parent;
            }

            return string.Join("/", parts);
        }

        private static void DestroySafely(UnityEngine.Object value)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
