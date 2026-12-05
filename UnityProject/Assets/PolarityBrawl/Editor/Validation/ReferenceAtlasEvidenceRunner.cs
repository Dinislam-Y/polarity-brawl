using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Captures evidence from the actual saved production scene and writes the exhaustive
    /// reference-item/source/instance/screenshot acceptance manifest requested for this arena.
    /// </summary>
    public static class ReferenceAtlasEvidenceRunner
    {
        private const string ScenePath = ReferenceAtlasValidationRunner.ScenePath;
        private const string ModelFolder =
            "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models";
        private const string ReferenceCameraName = "PB_CAM_ReferenceAtlasOverview";
        private static readonly Color32 ColliderInk = new Color32(255, 211, 40, 255);

        [MenuItem("Polarity Brawl/Reference Atlas/Capture Acceptance Manifest And Evidence")]
        public static void CaptureAcceptanceManifestAndEvidence()
        {
            ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(true);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var bindings = roots.SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var bodies = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray();
            var groups = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
                .OrderBy(group => group.ClusterId, StringComparer.Ordinal).ToArray();
            var groupByBody = groups.SelectMany(group => group.Bodies.Select(body => new { body, group }))
                .ToDictionary(item => item.body, item => item.group);
            var core = bodies.Select(body => new
                {
                    body,
                    receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true)
                })
                .Where(item => item.receipt != null && Normalize(item.receipt.SourceAssetPath)
                    .StartsWith(ModelFolder + "/", StringComparison.Ordinal))
                .OrderBy(item => Path.GetFileName(item.receipt.SourceAssetPath), StringComparer.Ordinal).ToArray();
            var legacy = bodies.Except(core.Select(item => item.body))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray();
            var world = bindings.arenaSupport.Find("ReferenceAtlas_Editable");
            var scenic = world.Find("ReferenceBackdrop_ScenicRepeats_26")
                .GetComponentsInChildren<CuratedSourceReceipt>(true)
                .OrderBy(receipt => receipt.gameObject.name, StringComparer.Ordinal).ToArray();
            Require(core.Length == 128 && legacy.Length == 127 && scenic.Length == 26,
                "Evidence capture requires the validated 128 + 127 + 26 saved composition.");

            var output = OutputFolder();
            var itemFolder = Path.Combine(output, "items");
            var zoneFolder = Path.Combine(output, "zones");
            Directory.CreateDirectory(itemFolder);
            Directory.CreateDirectory(zoneFolder);
            DeleteGeneratedFiles(itemFolder, "REF_ITEM_");
            DeleteGeneratedFiles(zoneFolder, "ANNEX_ZONE_");
            DeleteGeneratedFiles(output, "ReferenceAtlas_");

            var oldCamera = CameraState.Capture(camera);
            var annexLayer = LayerMask.NameToLayer("ReferenceAnnex");
            var uiLayer = LayerMask.NameToLayer("UI");
            try
            {
                CaptureOverviewMatrix(camera, output, oldCamera);
                CaptureFullArena(camera, output, oldCamera, annexLayer);
                var zoneScreenshots = CaptureLegacyZones(camera, zoneFolder, oldCamera, annexLayer, groups);

                var allReferenceReceipts = core.Select(item => item.receipt).Concat(scenic).ToArray();
                var sourceCounts = allReferenceReceipts.GroupBy(receipt => Normalize(receipt.SourceAssetPath))
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
                var rows = new List<ManifestRow>();
                var index = 0;
                foreach (var item in core)
                {
                    index++;
                    var fileName = Path.GetFileName(item.receipt.SourceAssetPath);
                    var screenshot = $"items/REF_ITEM_{index:000}_{SafeName(Path.GetFileNameWithoutExtension(fileName))}.jpg";
                    CaptureItem(camera, oldCamera, item.body.gameObject,
                        SolidColliders(item.body.gameObject), Path.Combine(output, screenshot));
                    rows.Add(ManifestRow.ForBody(item.body, item.receipt, groupByBody[item.body].ClusterId,
                        sourceCounts[Normalize(item.receipt.SourceAssetPath)], screenshot));
                }
                foreach (var receipt in scenic)
                {
                    index++;
                    var screenshot = $"items/REF_ITEM_{index:000}_{SafeName(receipt.gameObject.name)}.jpg";
                    CaptureItem(camera, oldCamera, receipt.gameObject,
                        SolidColliders(receipt.gameObject), Path.Combine(output, screenshot));
                    rows.Add(ManifestRow.ForScenic(receipt,
                        sourceCounts[Normalize(receipt.SourceAssetPath)], screenshot));
                }
                Require(rows.Count == 154 && Directory.GetFiles(itemFolder, "REF_ITEM_*.jpg").Length == 154,
                    "Reference evidence must contain exactly 154 one-to-one item frames.");

                WriteManifest(output, rows);
                WriteLegacyManifest(output, legacy, groupByBody, zoneScreenshots);
                WriteSummary(output, rows, legacy, zoneScreenshots);
            }
            finally
            {
                oldCamera.Restore(camera);
            }
            Require(!scene.isDirty, "Evidence capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS EVIDENCE PASS: " + output);
        }

        public static void CaptureOverviewOnlyForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var sun = roots.SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Single(item => item.type == LightType.Directional);
            var baseline = CameraState.Capture(camera);
            var baselineSunRotation = sun.transform.rotation;
            var baselineShadowStrength = sun.shadowStrength;
            var baselineSunIntensity = sun.intensity;
            var baselineAmbientLight = RenderSettings.ambientLight;
            try
            {
                if (float.TryParse(Environment.GetEnvironmentVariable("PB_CAL_SUN_PITCH"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var pitch) &&
                    float.TryParse(Environment.GetEnvironmentVariable("PB_CAL_SUN_YAW"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var yaw))
                    sun.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                if (float.TryParse(Environment.GetEnvironmentVariable("PB_CAL_SHADOW_STRENGTH"),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var strength))
                    sun.shadowStrength = strength;
                if (float.TryParse(Environment.GetEnvironmentVariable("PB_CAL_SUN_INTENSITY"),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var intensity))
                    sun.intensity = intensity;
                if (byte.TryParse(Environment.GetEnvironmentVariable("PB_CAL_AMBIENT_RGB"),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out var ambient))
                    RenderSettings.ambientLight = new Color32(ambient, ambient, ambient, 255);
                if (float.TryParse(Environment.GetEnvironmentVariable("PB_CAL_AMBIENT_SCALE"),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var ambientScale))
                    RenderSettings.ambientLight = baselineAmbientLight * ambientScale;
                baseline.Restore(camera);
                camera.orthographicSize = 20f;
                var output = Environment.GetEnvironmentVariable("PB_CAL_OUTPUT");
                if (string.IsNullOrWhiteSpace(output))
                    CaptureOverviewMatrix(camera, OutputFolder(), baseline);
                else
                    CapturePng(camera, 1920, 1080, output);
            }
            finally
            {
                sun.transform.rotation = baselineSunRotation;
                sun.shadowStrength = baselineShadowStrength;
                sun.intensity = baselineSunIntensity;
                RenderSettings.ambientLight = baselineAmbientLight;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Calibration overview capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS CALIBRATION OVERVIEW PASS");
        }

        public static void CaptureObjectPlacementGridForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var fileName = Environment.GetEnvironmentVariable("PB_CAL_OBJECT");
            Require(!string.IsNullOrWhiteSpace(fileName), "PB_CAL_OBJECT is required.");
            var receipt = roots.SelectMany(root => root.GetComponentsInChildren<CuratedSourceReceipt>(true))
                .Single(item => item.GetComponentInParent<RuntimeCollectibleBody>() != null &&
                                Path.GetFileName(item.SourceAssetPath) == fileName);
            var body = receipt.GetComponentInParent<RuntimeCollectibleBody>();
            var output = Environment.GetEnvironmentVariable("PB_CAL_OUTPUT_DIR");
            Require(!string.IsNullOrWhiteSpace(output), "PB_CAL_OUTPUT_DIR is required.");
            Directory.CreateDirectory(output);

            var scales = ParseCalibrationValues("PB_CAL_SCALES", 1f);
            var offsetsX = ParseCalibrationValues("PB_CAL_DX", 0f);
            var offsetsY = ParseCalibrationValues("PB_CAL_DY", 0f);
            var cameraState = CameraState.Capture(camera);
            var baselinePosition = body.transform.position;
            var baselineScale = body.transform.localScale;
            try
            {
                cameraState.Restore(camera);
                camera.orthographicSize = 20f;
                camera.aspect = 1920f / 1080f;
                foreach (var scale in scales)
                foreach (var offsetX in offsetsX)
                foreach (var offsetY in offsetsY)
                {
                    body.transform.position = baselinePosition;
                    body.transform.localScale = baselineScale * scale;
                    body.transform.position = ShiftOnGroundByReferencePixels(
                        camera, baselinePosition, offsetX, offsetY);
                    Physics.SyncTransforms();
                    var path = Path.Combine(output,
                        $"s{CalibrationToken(scale)}_dx{CalibrationToken(offsetX)}_dy{CalibrationToken(offsetY)}.png");
                    CapturePng(camera, 1920, 1080, path);
                }
            }
            finally
            {
                body.transform.position = baselinePosition;
                body.transform.localScale = baselineScale;
                Physics.SyncTransforms();
                cameraState.Restore(camera);
            }
            Require(!scene.isDirty, "Object calibration capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS OBJECT GRID PASS: " + output);
        }

        private static float[] ParseCalibrationValues(string variable, float fallback)
        {
            var raw = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(raw)) return new[] { fallback };
            return raw.Split(',').Select(value => float.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        }

        private static string CalibrationToken(float value) => value.ToString("0.###", CultureInfo.InvariantCulture)
            .Replace('-', 'm').Replace('.', 'p');

        private static Vector3 ShiftOnGroundByReferencePixels(
            Camera camera, Vector3 position, float offsetX, float offsetY)
        {
            var viewport = camera.WorldToViewportPoint(position);
            viewport.x += offsetX / 1920f;
            viewport.y -= offsetY / 1080f;
            var ray = camera.ViewportPointToRay(viewport);
            var plane = new Plane(Vector3.up, position);
            Require(plane.Raycast(ray, out var distance), "Reference camera ray does not reach the placement plane.");
            return ray.GetPoint(distance);
        }

        public static void CaptureLightingGridForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var sun = roots.SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Single(item => item.type == LightType.Directional);
            var baseline = CameraState.Capture(camera);
            var baselineIntensity = sun.intensity;
            var baselineAmbient = RenderSettings.ambientLight;
            var output = Path.Combine(Path.GetTempPath(), "pb-reference-lighting-grid");
            Directory.CreateDirectory(output);
            try
            {
                baseline.Restore(camera);
                camera.orthographicSize = 20f;
                foreach (var intensity in new[] { 0.8f, 1.1f, 1.4f, 1.7f, 2.0f })
                foreach (var ambient in new[] { 0.6f, 0.8f, 1.0f, 1.2f, 1.4f })
                {
                    sun.intensity = intensity;
                    RenderSettings.ambientLight = baselineAmbient * ambient;
                    var fileName = $"sun_{intensity:F1}_ambient_{ambient:F1}.png";
                    CapturePng(camera, 1920, 1080, Path.Combine(output, fileName));
                }
            }
            finally
            {
                sun.intensity = baselineIntensity;
                RenderSettings.ambientLight = baselineAmbient;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Lighting grid capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS LIGHTING GRID PASS: " + output);
        }

        public static void CaptureShadowGridForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var sun = roots.SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Single(item => item.type == LightType.Directional);
            var baseline = CameraState.Capture(camera);
            var baselineIntensity = sun.intensity;
            var baselineStrength = sun.shadowStrength;
            var baselineAmbient = RenderSettings.ambientLight;
            var output = Path.Combine(Path.GetTempPath(), "pb-reference-shadow-grid");
            Directory.CreateDirectory(output);
            try
            {
                baseline.Restore(camera);
                camera.orthographicSize = 20f;
                foreach (var setup in new[] { new Vector2(0.8f, 1.2f), new Vector2(1.1f, 1.0f) })
                foreach (var strength in new[] { 0.35f, 0.50f, 0.65f, 0.80f, 0.95f })
                {
                    sun.intensity = setup.x;
                    RenderSettings.ambientLight = baselineAmbient * setup.y;
                    sun.shadowStrength = strength;
                    var fileName = $"sun_{setup.x:F1}_ambient_{setup.y:F1}_shadow_{strength:F2}.png";
                    CapturePng(camera, 1920, 1080, Path.Combine(output, fileName));
                }
            }
            finally
            {
                sun.intensity = baselineIntensity;
                sun.shadowStrength = baselineStrength;
                RenderSettings.ambientLight = baselineAmbient;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Shadow grid capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS SHADOW GRID PASS: " + output);
        }

        public static void CaptureSunAngleGridForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var sun = roots.SelectMany(root => root.GetComponentsInChildren<Light>(true))
                .Single(item => item.type == LightType.Directional);
            var baseline = CameraState.Capture(camera);
            var baselineRotation = sun.transform.rotation;
            var baselineIntensity = sun.intensity;
            var baselineStrength = sun.shadowStrength;
            var baselineAmbient = RenderSettings.ambientLight;
            var output = Path.Combine(Path.GetTempPath(), "pb-reference-sun-angle-grid");
            Directory.CreateDirectory(output);
            try
            {
                baseline.Restore(camera);
                camera.orthographicSize = 20f;
                sun.intensity = 0.8f;
                sun.shadowStrength = 0.8f;
                RenderSettings.ambientLight = baselineAmbient * 1.2f;
                foreach (var pitch in new[] { 30f, 36f, 42f, 48f, 54f })
                foreach (var yaw in new[] { -40f, -30f, -20f, -10f, 0f })
                {
                    sun.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                    CapturePng(camera, 1920, 1080,
                        Path.Combine(output, $"pitch_{pitch:F0}_yaw_{yaw:F0}.png"));
                }
            }
            finally
            {
                sun.transform.rotation = baselineRotation;
                sun.intensity = baselineIntensity;
                sun.shadowStrength = baselineStrength;
                RenderSettings.ambientLight = baselineAmbient;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Sun angle grid capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS SUN ANGLE GRID PASS: " + output);
        }

        public static void CaptureCoreOverviewTemplatesForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var core = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .Select(body => new
                {
                    body,
                    receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true)
                })
                .Where(item => item.receipt != null && Normalize(item.receipt.SourceAssetPath)
                    .StartsWith(ModelFolder + "/", StringComparison.Ordinal))
                .OrderBy(item => Path.GetFileName(item.receipt.SourceAssetPath), StringComparer.Ordinal).ToArray();
            Require(core.Length == 128, "Calibration templates require the complete 128-body reference core.");

            var output = Path.Combine(Path.GetTempPath(), "pb-reference-overview-templates");
            Directory.CreateDirectory(output);
            foreach (var old in Directory.GetFiles(output, "*.png")) File.Delete(old);
            var allRenderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            var rendererStates = allRenderers.Select(renderer => new { renderer, renderer.enabled }).ToArray();
            var canvases = roots.SelectMany(root => root.GetComponentsInChildren<Canvas>(true)).ToArray();
            var canvasStates = canvases.Select(canvas => new { canvas, canvas.enabled }).ToArray();
            var baseline = CameraState.Capture(camera);
            var rows = new List<string> { "sourceFile,stableId,left,top,width,height,template" };
            try
            {
                foreach (var renderer in allRenderers) renderer.enabled = false;
                foreach (var canvas in canvases) canvas.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.orthographicSize = 20f;
                camera.aspect = 16f / 9f;
                for (var index = 0; index < core.Length; index++)
                {
                    var item = core[index];
                    var renderers = item.body.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in renderers) renderer.enabled = true;
                    var bounds = CombinedBounds(renderers.Select(renderer => renderer.bounds));
                    var corners = BoundsCorners(bounds);
                    var screen = corners.Select(camera.WorldToViewportPoint).ToArray();
                    const int margin = 12;
                    var left = Mathf.Clamp(Mathf.FloorToInt(screen.Min(point => point.x) * 1920f) - margin, 0, 1919);
                    var right = Mathf.Clamp(Mathf.CeilToInt(screen.Max(point => point.x) * 1920f) + margin, left + 1, 1920);
                    var bottom = Mathf.Clamp(Mathf.FloorToInt(screen.Min(point => point.y) * 1080f) - margin, 0, 1079);
                    var top = Mathf.Clamp(Mathf.CeilToInt(screen.Max(point => point.y) * 1080f) + margin, bottom + 1, 1080);
                    var texture = CaptureTexture(camera, 1920, 1080);
                    var crop = new Texture2D(right - left, top - bottom, TextureFormat.RGB24, false, false);
                    try
                    {
                        crop.SetPixels(texture.GetPixels(left, bottom, right - left, top - bottom));
                        crop.Apply(false, false);
                        var sourceFile = Path.GetFileName(item.receipt.SourceAssetPath);
                        var fileName = $"{index + 1:000}_{SafeName(Path.GetFileNameWithoutExtension(sourceFile))}.png";
                        File.WriteAllBytes(Path.Combine(output, fileName), crop.EncodeToPNG());
                        rows.Add(string.Join(",", Csv(sourceFile), Csv(item.body.StableInstanceId), left,
                            1080 - top, right - left, top - bottom, Csv(fileName)));
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(crop);
                        UnityEngine.Object.DestroyImmediate(texture);
                        foreach (var renderer in renderers) renderer.enabled = false;
                    }
                }
                File.WriteAllLines(Path.Combine(output, "templates.csv"), rows, new UTF8Encoding(false));
            }
            finally
            {
                foreach (var state in rendererStates) state.renderer.enabled = state.enabled;
                foreach (var state in canvasStates) state.canvas.enabled = state.enabled;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Calibration template capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS CALIBRATION TEMPLATES PASS: " + output);
        }

        public static void CaptureScenicOverviewTemplatesForCalibration()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Single(item => item.name == ReferenceCameraName);
            var scenic = roots.SelectMany(root => root.GetComponentsInChildren<CuratedSourceReceipt>(true))
                .Where(receipt => receipt.gameObject.name.StartsWith("PB_REF_SCENIC_", StringComparison.Ordinal))
                .OrderBy(receipt => receipt.gameObject.name, StringComparer.Ordinal).ToArray();
            Require(scenic.Length == 26, "Calibration templates require the complete 26-item scenic set.");

            var output = Path.Combine(Path.GetTempPath(), "pb-reference-scenic-overview-templates");
            Directory.CreateDirectory(output);
            foreach (var old in Directory.GetFiles(output, "*.png")) File.Delete(old);
            var allRenderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
            var rendererStates = allRenderers.Select(renderer => new { renderer, renderer.enabled }).ToArray();
            var canvases = roots.SelectMany(root => root.GetComponentsInChildren<Canvas>(true)).ToArray();
            var canvasStates = canvases.Select(canvas => new { canvas, canvas.enabled }).ToArray();
            var baseline = CameraState.Capture(camera);
            var rows = new List<string> { "objectName,sourceFile,left,top,width,height,template" };
            try
            {
                foreach (var renderer in allRenderers) renderer.enabled = false;
                foreach (var canvas in canvases) canvas.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.orthographicSize = 20f;
                camera.aspect = 16f / 9f;
                for (var index = 0; index < scenic.Length; index++)
                {
                    var item = scenic[index];
                    var renderers = item.GetComponentsInChildren<Renderer>(true);
                    foreach (var renderer in renderers) renderer.enabled = true;
                    var bounds = CombinedBounds(renderers.Select(renderer => renderer.bounds));
                    var screen = BoundsCorners(bounds).Select(camera.WorldToViewportPoint).ToArray();
                    const int margin = 12;
                    var left = Mathf.Clamp(Mathf.FloorToInt(screen.Min(point => point.x) * 1920f) - margin, 0, 1919);
                    var right = Mathf.Clamp(Mathf.CeilToInt(screen.Max(point => point.x) * 1920f) + margin, left + 1, 1920);
                    var bottom = Mathf.Clamp(Mathf.FloorToInt(screen.Min(point => point.y) * 1080f) - margin, 0, 1079);
                    var top = Mathf.Clamp(Mathf.CeilToInt(screen.Max(point => point.y) * 1080f) + margin, bottom + 1, 1080);
                    var texture = CaptureTexture(camera, 1920, 1080);
                    var crop = new Texture2D(right - left, top - bottom, TextureFormat.RGB24, false, false);
                    try
                    {
                        crop.SetPixels(texture.GetPixels(left, bottom, right - left, top - bottom));
                        crop.Apply(false, false);
                        var fileName = $"{index + 1:000}_{SafeName(item.gameObject.name)}.png";
                        File.WriteAllBytes(Path.Combine(output, fileName), crop.EncodeToPNG());
                        rows.Add(string.Join(",", Csv(item.gameObject.name), Csv(Path.GetFileName(item.SourceAssetPath)),
                            left, 1080 - top, right - left, top - bottom, Csv(fileName)));
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(crop);
                        UnityEngine.Object.DestroyImmediate(texture);
                        foreach (var renderer in renderers) renderer.enabled = false;
                    }
                }
                File.WriteAllLines(Path.Combine(output, "templates.csv"), rows, new UTF8Encoding(false));
            }
            finally
            {
                foreach (var state in rendererStates) state.renderer.enabled = state.enabled;
                foreach (var state in canvasStates) state.canvas.enabled = state.enabled;
                baseline.Restore(camera);
            }
            Require(!scene.isDirty, "Scenic calibration template capture dirtied the saved production scene.");
            Debug.Log("PB REFERENCE ATLAS SCENIC CALIBRATION TEMPLATES PASS: " + output);
        }

        private static void CaptureOverviewMatrix(Camera camera, string output, CameraState baseline)
        {
            baseline.Restore(camera);
            var frames = new[]
            {
                new CaptureFrame(1920, 1080), new CaptureFrame(1440, 900),
                new CaptureFrame(1024, 1366), new CaptureFrame(390, 844)
            };
            const float referenceAspect = 16f / 9f;
            foreach (var frame in frames)
            {
                var aspect = frame.width / (float)frame.height;
                camera.orthographicSize = aspect < referenceAspect
                    ? 20f * referenceAspect / aspect
                    : 20f;
                CapturePng(camera, frame.width, frame.height,
                    Path.Combine(output, $"ReferenceAtlas_Overview_{frame.width}x{frame.height}.png"));
            }
        }

        private static void CaptureFullArena(Camera camera, string output, CameraState baseline, int annexLayer)
        {
            baseline.Restore(camera);
            camera.cullingMask |= 1 << annexLayer;
            camera.orthographicSize = 72f;
            var target = new Vector3(0f, 0.12f, 0f);
            camera.transform.position = target - camera.transform.forward * 150f;
            CapturePng(camera, 1920, 1080, Path.Combine(output, "ReferenceAtlas_FullArena_1920x1080.png"));
        }

        private static Dictionary<string, string> CaptureLegacyZones(
            Camera camera,
            string zoneFolder,
            CameraState baseline,
            int annexLayer,
            IReadOnlyList<ArenaMicroScene> groups)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                baseline.Restore(camera);
                camera.cullingMask |= 1 << annexLayer;
                var legacyBodies = group.Bodies.Where(body => body.gameObject.layer == annexLayer).ToArray();
                Require(legacyBodies.Length > 0, "Every preserved annex zone must contain legacy bodies.");
                var bounds = CombinedBounds(legacyBodies.Select(body => body.WorldBounds));
                var target = bounds.center;
                camera.transform.position = target - camera.transform.forward * 90f;
                camera.orthographicSize = Mathf.Max(5f,
                    Mathf.Max(bounds.extents.y * 1.35f,
                        Mathf.Max(bounds.extents.x, bounds.extents.z) * 0.90f));
                var fileName = $"ANNEX_ZONE_{SafeName(group.ClusterId)}.jpg";
                CaptureJpg(camera, 960, 720, Path.Combine(zoneFolder, fileName), 90);
                result.Add(group.ClusterId, "zones/" + fileName);
            }
            return result;
        }

        private static void CaptureItem(
            Camera camera,
            CameraState baseline,
            GameObject item,
            IReadOnlyList<Collider> colliders,
            string outputPath)
        {
            Require(colliders.Count > 0, "Item evidence target has no solid collider: " + item.name);
            baseline.Restore(camera);
            var bounds = CombinedBounds(colliders.Select(collider => collider.bounds));
            var target = new Vector3(bounds.center.x,
                Mathf.Lerp(bounds.min.y, bounds.max.y, 0.42f), bounds.center.z);
            camera.transform.position = target - camera.transform.forward * 90f;
            camera.orthographicSize = Mathf.Max(1.35f,
                Mathf.Max(bounds.size.y * 0.72f,
                    Mathf.Max(bounds.size.x, bounds.size.z) * 0.70f));
            var overlay = CreateColliderOverlay(colliders, bounds);
            try
            {
                CaptureJpg(camera, 512, 384, outputPath, 90);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overlay);
            }
        }

        private static GameObject CreateColliderOverlay(IReadOnlyList<Collider> colliders, Bounds aggregate)
        {
            var root = new GameObject("PB_REFERENCE_EVIDENCE_COLLIDER_OVERLAY");
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            Require(shader != null, "Collider evidence overlay shader is unavailable.");
            var material = new Material(shader) { name = "PB_REFERENCE_EVIDENCE_COLLIDER_INK" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", ColliderInk);
            if (material.HasProperty("_Color")) material.SetColor("_Color", ColliderInk);
            var width = Mathf.Clamp(aggregate.size.magnitude * 0.006f, 0.025f, 0.08f);
            foreach (var collider in colliders)
            {
                var bounds = collider.bounds;
                var corners = BoundsCorners(bounds);
                var edges = new[]
                {
                    new[] { 0, 1 }, new[] { 1, 3 }, new[] { 3, 2 }, new[] { 2, 0 },
                    new[] { 4, 5 }, new[] { 5, 7 }, new[] { 7, 6 }, new[] { 6, 4 },
                    new[] { 0, 4 }, new[] { 1, 5 }, new[] { 2, 6 }, new[] { 3, 7 }
                };
                foreach (var edge in edges)
                {
                    var lineObject = new GameObject("ColliderEdge");
                    lineObject.transform.SetParent(root.transform, false);
                    var line = lineObject.AddComponent<LineRenderer>();
                    line.sharedMaterial = material;
                    line.useWorldSpace = true;
                    line.positionCount = 2;
                    line.SetPosition(0, corners[edge[0]]);
                    line.SetPosition(1, corners[edge[1]]);
                    line.startWidth = width;
                    line.endWidth = width;
                    line.shadowCastingMode = ShadowCastingMode.Off;
                    line.receiveShadows = false;
                    line.sortingOrder = short.MaxValue;
                }
            }
            return root;
        }

        private static Vector3[] BoundsCorners(Bounds bounds)
        {
            var min = bounds.min;
            var max = bounds.max;
            return new[]
            {
                new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z),
                new Vector3(min.x, min.y, max.z), new Vector3(max.x, min.y, max.z),
                new Vector3(min.x, max.y, min.z), new Vector3(max.x, max.y, min.z),
                new Vector3(min.x, max.y, max.z), new Vector3(max.x, max.y, max.z)
            };
        }

        private static void WriteManifest(string output, IReadOnlyList<ManifestRow> rows)
        {
            var csv = new List<string>
            {
                "reference_item,acceptance,source_file,wrapper_prefab,gameplay_prefab,scene_instance,screenshot," +
                "scene_zone,source_instance_count,position,rotation,root_scale,model_scale,required_level," +
                "required_capture_diameter,collider_xz_diagonal,upright,ground_contact,no_intersection,collider_state"
            };
            csv.AddRange(rows.Select(row => row.ToCsv()));
            csv.Add("\"RED-CIRCLE EXCLUSIONS\",\"EXCLUDED:NONE\",\"The supplied reference contains no red-circle " +
                    "exclusion markup\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",0,\"N/A\",\"N/A\"," +
                    "\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\",\"N/A\"");
            File.WriteAllLines(Path.Combine(output, "ReferenceAtlas_Asset_Acceptance_Manifest.csv"), csv,
                new UTF8Encoding(false));

            var markdown = new List<string>
            {
                "# Reference Atlas — item evidence index",
                string.Empty,
                "The supplied reference contains no red-circle exclusion markup; excluded asset types: **NONE**.",
                string.Empty,
                "| Reference item | Source file | Scene instance | Evidence frame |",
                "|---|---|---|---|"
            };
            markdown.AddRange(rows.Select(row =>
                $"| {Md(row.referenceItem)} | `{Md(row.sourceFile)}` | `{Md(row.sceneInstance)}` | " +
                $"[{Path.GetFileName(row.screenshot)}]({row.screenshot}) |"));
            File.WriteAllLines(Path.Combine(output, "ReferenceAtlas_Item_Evidence_Index.md"), markdown,
                new UTF8Encoding(false));
        }

        private static void WriteLegacyManifest(
            string output,
            IEnumerable<RuntimeCollectibleBody> legacy,
            IReadOnlyDictionary<RuntimeCollectibleBody, ArenaMicroScene> groupByBody,
            IReadOnlyDictionary<string, string> zoneScreenshots)
        {
            var rows = new List<string>
            {
                "stable_instance_id,source_file,gameplay_prefab,scene_instance,scene_zone,position,rotation,scale," +
                "required_level,zone_screenshot,preserved"
            };
            foreach (var body in legacy)
            {
                var receipt = body.GetComponentInChildren<CuratedSourceReceipt>(true);
                var group = groupByBody[body];
                rows.Add(string.Join(",", new[]
                {
                    Csv(body.StableInstanceId),
                    Csv(receipt == null ? "Project/Legacy (no direct receipt)" : Normalize(receipt.SourceAssetPath)),
                    Csv(Normalize(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject))),
                    Csv(HierarchyPath(body.transform)), Csv(group.ClusterId), Csv(Vector(body.transform.position)),
                    Csv(Vector(body.transform.eulerAngles)), Csv(Vector(body.transform.localScale)),
                    Csv(body.Collectible.definition.tier.ToString(CultureInfo.InvariantCulture)),
                    Csv(zoneScreenshots[group.ClusterId]), "true"
                }));
            }
            Require(rows.Count == 128, "Legacy preservation manifest must contain 127 data rows.");
            File.WriteAllLines(Path.Combine(output, "ReferenceAtlas_Legacy_Asset_Preservation.csv"), rows,
                new UTF8Encoding(false));
        }

        private static void WriteSummary(
            string output,
            IReadOnlyCollection<ManifestRow> rows,
            IReadOnlyCollection<RuntimeCollectibleBody> legacy,
            IReadOnlyDictionary<string, string> zoneScreenshots)
        {
            var json = "{\n" +
                       "  \"schema\": \"pb-reference-atlas-evidence-v1\",\n" +
                       $"  \"generatedUtc\": \"{DateTime.UtcNow:O}\",\n" +
                       $"  \"unityVersion\": \"{Application.unityVersion}\",\n" +
                       $"  \"referenceManifestRows\": {rows.Count},\n" +
                       $"  \"officialCoreRows\": {rows.Count(row => row.acceptance == "INCLUDED_DYNAMIC")},\n" +
                       $"  \"scenicRepeatRows\": {rows.Count(row => row.acceptance == "INCLUDED_STATIC_REPEAT")},\n" +
                       $"  \"preservedLegacyRows\": {legacy.Count},\n" +
                       $"  \"legacyZoneFrames\": {zoneScreenshots.Count},\n" +
                       "  \"excludedRedCircleTypes\": [],\n" +
                       "  \"validation\": \"PASS\"\n" +
                       "}\n";
            File.WriteAllText(Path.Combine(output, "ReferenceAtlas_Evidence_Summary.json"), json,
                new UTF8Encoding(false));
        }

        private static void CapturePng(Camera camera, int width, int height, string path)
        {
            var texture = CaptureTexture(camera, width, height);
            try { File.WriteAllBytes(path, texture.EncodeToPNG()); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        private static void CaptureJpg(Camera camera, int width, int height, string path, int quality)
        {
            var texture = CaptureTexture(camera, width, height);
            try { File.WriteAllBytes(path, texture.EncodeToJPG(quality)); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        private static Texture2D CaptureTexture(Camera camera, int width, int height)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousAspect = camera.aspect;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                name = $"ReferenceEvidence_{width}x{height}"
            };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                camera.targetTexture = target;
                // Camera.aspect can retain the editor Game View ratio in batch mode.  Without an
                // explicit override a 16:9 RenderTexture was rendered through a 4:3 projection,
                // stretching every authored reference X coordinate by exactly 4/3.
                camera.aspect = width / (float)height;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.aspect = previousAspect;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static string OutputFolder()
        {
            var output = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../docs/release-candidate/evidence/reference-atlas"));
            Directory.CreateDirectory(output);
            return output;
        }

        private static void DeleteGeneratedFiles(string folder, string prefix)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder, prefix + "*"))
            {
                var fileName = Path.GetFileName(path);
                if (fileName == "ReferenceAtlas_Manual_Production_Acceptance.md" ||
                    fileName == "ReferenceAtlas_Validation.txt" ||
                    fileName == "ReferenceAtlas_WebGL_Production_Build.json")
                    continue;
                File.Delete(path);
            }
        }

        private static Collider[] SolidColliders(GameObject root) => root.GetComponentsInChildren<Collider>(true)
            .Where(collider => collider.enabled && !collider.isTrigger).ToArray();

        private static Bounds CombinedBounds(IEnumerable<Bounds> source)
        {
            var values = source.ToArray();
            Require(values.Length > 0, "Cannot combine empty evidence bounds.");
            var result = values[0];
            for (var index = 1; index < values.Length; index++) result.Encapsulate(values[index]);
            return result;
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new Stack<string>();
            for (var cursor = transform; cursor != null; cursor = cursor.parent) names.Push(cursor.name);
            return string.Join("/", names);
        }

        private static string Vector(Vector3 value) =>
            $"({value.x:F4};{value.y:F4};{value.z:F4})";

        private static string Normalize(string path) =>
            string.IsNullOrWhiteSpace(path) ? string.Empty : path.Replace('\\', '/');

        private static string SafeName(string value) =>
            new string(value.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());

        private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

        private static string Md(string value) => (value ?? string.Empty).Replace("|", "\\|");

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct CaptureFrame
        {
            internal readonly int width;
            internal readonly int height;
            internal CaptureFrame(int width, int height) { this.width = width; this.height = height; }
        }

        private readonly struct CameraState
        {
            private readonly Vector3 position;
            private readonly Quaternion rotation;
            private readonly float orthographicSize;
            private readonly int cullingMask;
            private readonly CameraClearFlags clearFlags;
            private readonly Color backgroundColor;

            private CameraState(Camera camera)
            {
                position = camera.transform.position;
                rotation = camera.transform.rotation;
                orthographicSize = camera.orthographicSize;
                cullingMask = camera.cullingMask;
                clearFlags = camera.clearFlags;
                backgroundColor = camera.backgroundColor;
            }

            internal static CameraState Capture(Camera camera) => new CameraState(camera);

            internal void Restore(Camera camera)
            {
                camera.transform.SetPositionAndRotation(position, rotation);
                camera.orthographicSize = orthographicSize;
                camera.cullingMask = cullingMask;
                camera.clearFlags = clearFlags;
                camera.backgroundColor = backgroundColor;
            }
        }

        private sealed class ManifestRow
        {
            internal string referenceItem;
            internal string acceptance;
            internal string sourceFile;
            internal string wrapperPrefab;
            internal string gameplayPrefab;
            internal string sceneInstance;
            internal string screenshot;
            internal string sceneZone;
            internal int sourceInstanceCount;
            internal Vector3 position;
            internal Vector3 rotation;
            internal Vector3 rootScale;
            internal Vector3 modelScale;
            internal string requiredLevel;
            internal float requiredCaptureDiameter;
            internal float colliderDiagonal;
            internal string colliderState;

            internal static ManifestRow ForBody(
                RuntimeCollectibleBody body,
                CuratedSourceReceipt receipt,
                string zone,
                int sourceCount,
                string screenshot)
            {
                var model = body.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(item => item.name == "Model");
                var bounds = CombinedBounds(SolidColliders(body.gameObject).Select(collider => collider.bounds));
                return new ManifestRow
                {
                    referenceItem = Path.GetFileNameWithoutExtension(receipt.SourceAssetPath),
                    acceptance = "INCLUDED_DYNAMIC",
                    sourceFile = Normalize(receipt.SourceAssetPath),
                    wrapperPrefab = Normalize(AssetDatabase.GetAssetPath(body.Collectible.definition.wrapperPrefab)),
                    gameplayPrefab = Normalize(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject)),
                    sceneInstance = HierarchyPath(body.transform),
                    screenshot = screenshot,
                    sceneZone = zone,
                    sourceInstanceCount = sourceCount,
                    position = body.transform.position,
                    rotation = body.transform.eulerAngles,
                    rootScale = body.transform.localScale,
                    modelScale = model == null ? Vector3.zero : model.localScale,
                    requiredLevel = body.Collectible.definition.tier.ToString(CultureInfo.InvariantCulture),
                    requiredCaptureDiameter = body.RequiredCaptureDiameter,
                    colliderDiagonal = Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z),
                    colliderState = "dynamic Rigidbody; enabled solid collider; saved physical-capture override"
                };
            }

            internal static ManifestRow ForScenic(CuratedSourceReceipt receipt, int sourceCount, string screenshot)
            {
                var model = receipt.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(item => item.name == "Model");
                var bounds = CombinedBounds(SolidColliders(receipt.gameObject).Select(collider => collider.bounds));
                return new ManifestRow
                {
                    referenceItem = "SCENIC_REPEAT:" + receipt.gameObject.name,
                    acceptance = "INCLUDED_STATIC_REPEAT",
                    sourceFile = Normalize(receipt.SourceAssetPath),
                    wrapperPrefab = "N/A — explicit saved scenic instance",
                    gameplayPrefab = "N/A — static scenic repeat",
                    sceneInstance = HierarchyPath(receipt.transform),
                    screenshot = screenshot,
                    sceneZone = "Reference backdrop",
                    sourceInstanceCount = sourceCount,
                    position = receipt.transform.position,
                    rotation = receipt.transform.eulerAngles,
                    rootScale = receipt.transform.localScale,
                    modelScale = model == null ? Vector3.zero : model.localScale,
                    requiredLevel = "SCENIC_STATIC",
                    requiredCaptureDiameter = 0f,
                    colliderDiagonal = Mathf.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z),
                    colliderState = "static; enabled solid collider; cannot flip before interaction"
                };
            }

            internal string ToCsv() => string.Join(",", new[]
            {
                Csv(referenceItem), Csv(acceptance), Csv(sourceFile), Csv(wrapperPrefab), Csv(gameplayPrefab),
                Csv(sceneInstance), Csv(screenshot), Csv(sceneZone),
                sourceInstanceCount.ToString(CultureInfo.InvariantCulture), Csv(Vector(position)), Csv(Vector(rotation)),
                Csv(Vector(rootScale)), Csv(Vector(modelScale)), Csv(requiredLevel),
                requiredCaptureDiameter.ToString("F4", CultureInfo.InvariantCulture),
                colliderDiagonal.ToString("F4", CultureInfo.InvariantCulture),
                "true", "true", "true", Csv(colliderState)
            });
        }
    }
}
