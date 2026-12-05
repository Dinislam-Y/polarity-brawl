using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Produces provisional Editor-only visual evidence without entering Play Mode or modifying the saved scene.
    /// Dynamic acceptance still requires a later directly authorized Player run.
    /// </summary>
    public static class NaturalFugitiveMotionEvidenceRunner
    {
        private const int Width = 1440;
        private const int Height = 900;
        private const int EvidenceLayer = 30;
        private static readonly Color Background = new Color32(184, 218, 235, 255);
        private static readonly Color Ground = new Color32(181, 206, 215, 255);

        [MenuItem("Polarity Brawl/Living Traffic/Capture Natural Motion Editor Evidence")]
        public static void CaptureEditorEvidence()
        {
            var outputRoot = Environment.GetEnvironmentVariable("PB_NFM_EVIDENCE_OUTPUT");
            Require(!string.IsNullOrWhiteSpace(outputRoot),
                "PB_NFM_EVIDENCE_OUTPUT must name an empty task-owned evidence directory.");
            outputRoot = Path.GetFullPath(outputRoot);
            Require(!Directory.Exists(outputRoot) || !Directory.EnumerateFileSystemEntries(outputRoot).Any(),
                "Natural-motion evidence output must be empty: " + outputRoot);
            Directory.CreateDirectory(outputRoot);

            var sceneDiskPath = AbsoluteAssetPath(DownloadedAssetsProductionArenaBaker.ScenePath);
            var sceneShaBefore = Sha256(sceneDiskPath);
            var scene = EditorSceneManager.OpenScene(
                DownloadedAssetsProductionArenaBaker.ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded && !scene.isDirty,
                "Natural-motion evidence requires the clean saved production scene.");
            var generatedRoot = scene.GetRootGameObjects().Single(item =>
                item.name == DownloadedAssetsProductionArenaBaker.GeneratedRootName);
            var markers = generatedRoot.GetComponentsInChildren<DownloadedAssetPlacementMarker>(true)
                .ToDictionary(item => item.Ordinal);
            Require(markers.Count == DownloadedAssetsProductionArenaBaker.ImportedBodyCount,
                "Natural-motion evidence requires all 421 imported markers.");

            var files = new List<EvidenceFile>();
            CaptureActor(markers[150], "NFM_CurrentCandidate_NativeVehicle_1440x900.png",
                0.44f, -24f, 3.6f, outputRoot, files);
            CaptureActor(markers[164], "NFM_CurrentCandidate_ProxyVehicle_1440x900.png",
                0.44f, 24f, 3.6f, outputRoot, files);
            CaptureActor(markers[128], "NFM_CurrentCandidate_ArticulatedRunner_1440x900.png",
                0.40f, 0f, 2.0f, outputRoot, files);
            CaptureSceneOverview(scene, outputRoot, files);
            Require(files.Select(item => item.sha256).Distinct(StringComparer.Ordinal).Count() == files.Count,
                "Editor evidence contains duplicate frames; a working graphics context is required.");

            // Show both halves of the stride/steer cycle and the restored source pose. These
            // are sampled rig poses, deliberately not evidence of physics or gameplay timing.
            CaptureActor(markers[150], "NFM_NativeVehicle_OppositeSteer_1440x900.png",
                0.88f, 24f, 3.6f, outputRoot, files);
            CaptureActor(markers[164], "NFM_ProxyVehicle_OppositeSteer_1440x900.png",
                0.88f, -24f, 3.6f, outputRoot, files);
            CaptureActor(markers[128], "NFM_Runner_OppositeStride_1440x900.png",
                1.20f, 0f, 2.0f, outputRoot, files);
            CaptureActor(markers[128], "NFM_Runner_PausedPose_1440x900.png",
                0.40f, 0f, 2.0f, outputRoot, files, false, true);
            foreach (var ordinal in new[] { 150, 164, 128 })
                CaptureActor(markers[ordinal], $"NFM_ResetPose_{ordinal}_1440x900.png",
                    0.40f, 24f, 2f, outputRoot, files, true);
            foreach (var ordinal in new[] { 150, 184, 128 })
                CaptureUprightRecovery(markers[ordinal], outputRoot, files);

            Directory.CreateDirectory(Path.Combine(outputRoot, "roster"));
            foreach (var marker in markers.Values.OrderBy(item => item.Ordinal))
            {
                var actor = marker.GetComponent<LivingTrafficAgent>();
                if (actor == null) continue;
                CaptureActor(marker, $"roster/NFM_Actor_{marker.Ordinal:D3}.png",
                    0.40f, 20f, actor.Profile.CruiseSpeed, outputRoot, files);
            }
            CaptureGaitPreview(markers[128], outputRoot, files);

            Require(!scene.isDirty && Sha256(sceneDiskPath) == sceneShaBefore,
                "Editor evidence changed the saved production scene.");
            var candidate = GitHead();
            var manifest = new EvidenceManifest
            {
                schema = "pb-natural-fugitive-motion-editor-evidence-v1",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                candidateSha = candidate,
                scene = DownloadedAssetsProductionArenaBaker.ScenePath,
                sceneSha256 = sceneShaBefore,
                scope = "EDITOR_ONLY_NO_PLAY_MODE_NO_PLAYER_BUILD",
                livingAgentCount = LivingTrafficBakeContract.AgentCount,
                vehicleCount = LivingTrafficBakeContract.VehicleCount,
                personCount = LivingTrafficBakeContract.PersonCount,
                nativeWheelRigCount = LivingTrafficBakeContract.NativeWheelRigCount,
                proxyWheelRigCount = LivingTrafficBakeContract.ProxyWheelRigCount,
                humanoidRigCount = LivingTrafficBakeContract.HumanoidRigCount,
                rejectedBaselineMotionSha256 =
                    "e20463fe81d4a8c862147b8e4d8cbca406b364fb7d234ca9d45029083d92648e",
                rejectedBaselinePersonSha256 =
                    "a83a96dc3c4d0eccf9be349f1910bbc7c2ba97f38ab2b916dfa49cd018334a00",
                rejectedBaselineTrafficSha256 =
                    "c83cfa29e150ae71d27893e358ddcb6e326660b10c5a2712f9d5a7ba4f0e5c3b",
                proxyWheelGeometry = markers.Values
                    .Where(item => item.GetComponent<LivingTrafficMotionRig>()?.Kind ==
                                   LivingTrafficMotionRigKind.VehicleProxyWheels)
                    .OrderBy(item => item.Ordinal)
                    .Select(item => new ProxyFitEvidence
                    {
                        ordinal = item.Ordinal,
                        sourceGuid = item.SourceGuid,
                        fit = LivingTrafficMotionRigBaker.FitProxyWheels(
                            item.transform, item.transform.Find("VisualPivot/SourceVisual"))
                    }).ToArray(),
                files = files.ToArray()
            };
            var manifestPath = Path.Combine(outputRoot, "NFM_EditorEvidenceManifest.json");
            File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true),
                new System.Text.UTF8Encoding(false));
            Debug.Log("PB NATURAL FUGITIVE MOTION EDITOR EVIDENCE PASS\n" +
                      $"candidate={candidate}\nsceneSha256={sceneShaBefore}\nfiles={files.Count}\n" +
                      $"output={outputRoot}");
        }

        [MenuItem("Polarity Brawl/Living Traffic/Bake And Validate Natural Motion Candidate")]
        public static void BakeAndValidateCandidate()
        {
            DownloadedAssetsProductionArenaBaker.BakeSavedProductionArena();
            DownloadedAssetsProductionArenaValidationRunner.ValidateSavedProductionArena();
            Debug.Log("PB NATURAL FUGITIVE MOTION EDITOR PIPELINE PASS");
        }

        private static void CaptureActor(
            DownloadedAssetPlacementMarker marker,
            string fileName,
            float measuredDistance,
            float steeringDegrees,
            float speed,
            string outputRoot,
            ICollection<EvidenceFile> files,
            bool resetPose = false,
            bool pausedPose = false)
        {
            Require(marker != null, "Natural-motion actor marker is missing.");
            var evidenceScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var clone = Object.Instantiate(marker.gameObject);
                clone.name = marker.gameObject.name + "_EDITOR_EVIDENCE";
                SceneManager.MoveGameObjectToScene(clone, evidenceScene);
                clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                SetLayerRecursively(clone.transform, EvidenceLayer);
                var rig = clone.GetComponent<LivingTrafficMotionRig>();
                var agent = clone.GetComponent<LivingTrafficAgent>();
                Require(rig != null && agent != null, "Evidence actor lacks its serialized motion rig.");
                rig.ValidateOrThrow(agent.Role);
                if (agent.Role == LivingTrafficRole.Vehicle)
                {
                    InvokeRig(rig, "ApplyVehicleVisuals",
                        measuredDistance, steeringDegrees, speed, 0.2f);
                }
                else
                {
                    InvokeRig(rig, "ApplyPersonVisuals",
                        measuredDistance, speed, agent.Profile.FleeSpeed, 0.2f);
                }
                if (resetPose) InvokeRig(rig, "ResetVisualPose");
                if (pausedPose)
                {
                    var pause = typeof(LivingTrafficAgent).GetMethod(
                        "PauseMotor", BindingFlags.Instance | BindingFlags.NonPublic);
                    Require(pause != null, "Evidence cannot resolve the production pause method.");
                    pause.Invoke(agent, null);
                }

                var renderers = clone.GetComponentsInChildren<Renderer>(true)
                    .Where(item => item.enabled && !(item is ParticleSystemRenderer)).ToArray();
                Require(renderers.Length > 0, "Evidence actor has no active renderer.");
                var bounds = renderers[0].bounds;
                for (var index = 1; index < renderers.Length; index++) bounds.Encapsulate(renderers[index].bounds);
                var camera = CreateEvidenceCamera(evidenceScene, bounds);
                SceneManager.SetActiveScene(evidenceScene);
                CreateGround(evidenceScene, bounds);
                CreateLight(evidenceScene);
                var path = Path.Combine(outputRoot, fileName);
                WritePng(camera, path);
                var description = Describe(path, marker.Ordinal,
                    resetPose ? "restored-authored-pose" :
                    pausedPose ? "paused-preserved-pose" :
                    agent.Role == LivingTrafficRole.Person ? "articulated-humanoid-pose" :
                    rig.Kind == LivingTrafficMotionRigKind.VehicleProxyWheels
                        ? "proxy-wheel-steering-pose"
                        : "native-wheel-steering-pose");
                description.file = fileName;
                files.Add(description);
            }
            finally
            {
                EditorSceneManager.CloseScene(evidenceScene, true);
            }
        }

        private static void CaptureSceneOverview(
            Scene scene,
            string outputRoot,
            ICollection<EvidenceFile> files)
        {
            var bindings = scene.GetRootGameObjects()
                .SelectMany(item => item.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            Require(bindings.gameplayCamera != null, "Saved gameplay camera is missing.");
            var path = Path.Combine(outputRoot, "NFM_CurrentCandidate_TrafficOverview_1440x900.png");
            WritePng(bindings.gameplayCamera, path);
            files.Add(Describe(path, 0, "saved-scene-roster-overview"));
        }

        private static void CaptureUprightRecovery(
            DownloadedAssetPlacementMarker marker, string outputRoot, ICollection<EvidenceFile> files)
        {
            var evidenceScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var clone = Object.Instantiate(marker.gameObject);
                SceneManager.MoveGameObjectToScene(clone, evidenceScene);
                SceneManager.SetActiveScene(evidenceScene);
                clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                SetLayerRecursively(clone.transform, EvidenceLayer);
                var agent = clone.GetComponent<LivingTrafficAgent>();
                var rig = clone.GetComponent<LivingTrafficMotionRig>();
                agent.Body.position = Vector3.zero;
                agent.Body.rotation = Quaternion.identity;
                agent.Body.PublishTransform();
                var initialize = typeof(LivingTrafficAgent).GetMethod(
                    "InitializeIfNeeded", BindingFlags.Instance | BindingFlags.NonPublic);
                var recover = typeof(LivingTrafficAgent).GetMethod(
                    "ApplyGroundedUprightConstraints", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(initialize != null && recover != null, "Upright recovery evidence methods are missing.");
                initialize.Invoke(agent, null);
                foreach (var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    skin.forceMatrixRecalculationPerRender = true;
                var renderers = clone.GetComponentsInChildren<Renderer>(true).Where(item => item.enabled).ToArray();
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var camera = CreateEvidenceCamera(evidenceScene, bounds);
                CreateGround(evidenceScene, bounds);
                CreateLight(evidenceScene);

                // A supplied input pose isolates the ownership hand-off; no capture,
                // collision, force integration, or other gameplay is simulated here.
                var tilted = Quaternion.Euler(38f, 25f, 47f);
                clone.transform.rotation = tilted;
                agent.Body.rotation = tilted;
                var forwardBefore = rig.WorldPlanarForward(tilted);
                var positionBefore = agent.Body.position;
                var beforeName = $"NFM_UprightInput_{marker.Ordinal}_1440x900.png";
                var beforePath = Path.Combine(outputRoot, beforeName);
                WritePng(camera, beforePath);
                var before = Describe(beforePath, marker.Ordinal, "editor-supplied-tilt-input-no-physics");
                before.file = beforeName;
                files.Add(before);

                recover.Invoke(agent, null);
                // Normally physics publishes this pose at the end of a step. Publish
                // only the transform here, without advancing or simulating physics.
                agent.Body.PublishTransform();
                // Exercise the same later rim-policy setter that the session calls
                // after the motor step, before recording the composed final pose.
                agent.CollectibleBody.SetUprightRimLock(true);
                agent.CollectibleBody.SetUprightRimLock(false);
                Require(Vector3.Angle(agent.Body.rotation * Vector3.up, Vector3.up) < 0.01f &&
                        Vector3.Angle(clone.transform.up, Vector3.up) < 0.01f &&
                        Vector3.Angle(forwardBefore, rig.WorldPlanarForward(agent.Body.rotation)) < 0.01f &&
                        Vector3.Distance(positionBefore, agent.Body.position) < 0.00001f,
                    "Upright hand-off changed heading/position or retained tilt.");
                var locks = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
                Require((agent.Body.constraints & locks) == locks,
                    "Rim-policy update removed the living actor's upright constraints.");
                var afterName = $"NFM_UprightRestored_{marker.Ordinal}_1440x900.png";
                var afterPath = Path.Combine(outputRoot, afterName);
                WritePng(camera, afterPath);
                var after = Describe(afterPath, marker.Ordinal, "editor-upright-handoff-result-no-physics");
                after.file = afterName;
                files.Add(after);
            }
            finally
            {
                EditorSceneManager.CloseScene(evidenceScene, true);
            }
        }

        private static void CaptureGaitPreview(
            DownloadedAssetPlacementMarker marker, string outputRoot, ICollection<EvidenceFile> files)
        {
            var previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var clone = Object.Instantiate(marker.gameObject);
                SceneManager.MoveGameObjectToScene(clone, previewScene);
                SceneManager.SetActiveScene(previewScene);
                clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                SetLayerRecursively(clone.transform, EvidenceLayer);
                var rig = clone.GetComponent<LivingTrafficMotionRig>();
                var renderers = clone.GetComponentsInChildren<Renderer>(true).Where(item => item.enabled).ToArray();
                // These captures share one Editor update. Recompute skinning for every
                // render so successive production bone poses are not a cached first frame.
                foreach (var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    skin.forceMatrixRecalculationPerRender = true;
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
                var camera = CreateEvidenceCamera(previewScene, bounds);
                CreateGround(previewScene, bounds);
                CreateLight(previewScene);
                Directory.CreateDirectory(Path.Combine(outputRoot, "gait-preview"));
                InvokeRig(rig, "ApplyPersonVisuals", 0f, 2f, 2.6f, 0.2f);
                for (var frame = 0; frame < 48; frame++)
                {
                    InvokeRig(rig, "ApplyPersonVisuals", 2f / 30f, 2f, 2.6f, 1f / 30f);
                    var relative = $"gait-preview/frame-{frame:D3}.png";
                    var path = Path.Combine(outputRoot, relative);
                    WritePng(camera, path);
                    var description = Describe(path, marker.Ordinal, "editor-rig-preview-no-physics");
                    description.file = relative;
                    files.Add(description);
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(previewScene, true);
            }
        }

        private static Camera CreateEvidenceCamera(Scene scene, Bounds bounds)
        {
            var cameraObject = new GameObject("NFM_EditorEvidenceCamera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = 30f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.aspect = (float)Width / Height;
            camera.enabled = false;
            camera.useOcclusionCulling = false;
            camera.cullingMask = 1 << EvidenceLayer;
            cameraObject.layer = EvidenceLayer;
            var extent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            var direction = new Vector3(1f, 0.72f, 1f).normalized;
            camera.transform.position = bounds.center + direction * Mathf.Max(2.4f, extent * 3.2f);
            camera.transform.LookAt(bounds.center + Vector3.up * bounds.extents.y * 0.04f);
            return camera;
        }

        private static void CreateGround(Scene scene, Bounds bounds)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "NFM_EditorEvidenceGround";
            SceneManager.MoveGameObjectToScene(ground, scene);
            ground.layer = EvidenceLayer;
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.position = new Vector3(bounds.center.x, bounds.min.y - 0.006f, bounds.center.z);
            var extent = Mathf.Max(2.5f, Mathf.Max(bounds.size.x, bounds.size.z) * 1.6f);
            ground.transform.localScale = new Vector3(extent * 0.2f, 1f, extent * 0.2f);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null, "URP Lit shader is unavailable for Editor evidence.");
            var material = new Material(shader) { name = "NFM_EditorEvidenceGround_Material" };
            material.SetColor("_BaseColor", Ground);
            material.SetFloat("_Smoothness", 0.08f);
            ground.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static void CreateLight(Scene scene)
        {
            var lightObject = new GameObject("NFM_EditorEvidenceLight");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.25f;
            light.color = new Color(1f, 0.96f, 0.88f, 1f);
            light.cullingMask = 1 << EvidenceLayer;
            light.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (var index = 0; index < root.childCount; index++)
                SetLayerRecursively(root.GetChild(index), layer);
        }

        private static void InvokeRig(LivingTrafficMotionRig rig, string methodName, params object[] arguments)
        {
            var method = typeof(LivingTrafficMotionRig).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Require(method != null, "Evidence cannot resolve motion-rig method " + methodName + ".");
            method.Invoke(rig, arguments);
        }

        private static void WritePng(Camera camera, string path)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousBatching = GraphicsSettings.useScriptableRenderPipelineBatching;
            var renderTexture = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            try
            {
                camera.targetTexture = renderTexture;
                renderTexture.Create();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = renderTexture };
                // Prime Metal's material buffers before capturing a newly created off-screen scene.
                GraphicsSettings.useScriptableRenderPipelineBatching = false;
                RenderPipeline.SubmitRenderRequest(camera, request);
                GraphicsSettings.useScriptableRenderPipelineBatching = previousBatching;
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0, false);
                texture.Apply(false, false);
                RequireVisibleVariation(texture, path);
                File.WriteAllBytes(path, ImageConversion.EncodeToPNG(texture));
            }
            finally
            {
                camera.targetTexture = previousTarget;
                GraphicsSettings.useScriptableRenderPipelineBatching = previousBatching;
                RenderTexture.active = previousActive;
                renderTexture.Release();
                Object.DestroyImmediate(renderTexture);
                Object.DestroyImmediate(texture);
            }
        }

        private static void RequireVisibleVariation(Texture2D texture, string path)
        {
            var pixels = texture.GetPixels32();
            Require(pixels.Length == Width * Height, "Editor evidence readback size drifted: " + path);
            var reference = pixels[0];
            var variedSamples = 0;
            const int sampleStride = 113;
            for (var index = sampleStride; index < pixels.Length; index += sampleStride)
            {
                var sample = pixels[index];
                var delta = Mathf.Abs(sample.r - reference.r) + Mathf.Abs(sample.g - reference.g) +
                            Mathf.Abs(sample.b - reference.b);
                if (delta > 12) variedSamples++;
            }
            Require(variedSamples >= 24,
                "Editor evidence frame is blank or visually uniform; run Unity with a graphics context: " + path);
        }

        private static EvidenceFile Describe(string path, int ordinal, string role)
        {
            return new EvidenceFile
            {
                file = Path.GetFileName(path),
                width = Width,
                height = Height,
                dapaOrdinal = ordinal,
                role = role,
                sha256 = Sha256(path),
                sizeBytes = new FileInfo(path).Length
            };
        }

        private static string GitHead()
        {
            var configured = Environment.GetEnvironmentVariable("PB_NFM_CANDIDATE_SHA");
            Require(!string.IsNullOrWhiteSpace(configured) && configured.Length == 40,
                "PB_NFM_CANDIDATE_SHA must bind Editor evidence to the exact candidate.");
            configured = configured.Trim();
            Require(Git("rev-parse", "HEAD") == configured,
                "PB_NFM_CANDIDATE_SHA does not match the checked-out commit.");
            Require(string.IsNullOrEmpty(Git("status", "--porcelain")),
                "Editor evidence requires the clean immutable candidate.");
            return configured;
        }

        private static string Git(params string[] arguments)
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "/usr/bin/git",
                WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..")),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(startInfo);
            Require(process != null, "Unable to start git for Editor evidence provenance.");
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Require(process.ExitCode == 0, "Git provenance command failed: " + error.Trim());
            return output.Trim();
        }

        private static string AbsoluteAssetPath(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static string Sha256(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class EvidenceManifest
        {
            public string schema;
            public string generatedUtc;
            public string candidateSha;
            public string scene;
            public string sceneSha256;
            public string scope;
            public int livingAgentCount;
            public int vehicleCount;
            public int personCount;
            public int nativeWheelRigCount;
            public int proxyWheelRigCount;
            public int humanoidRigCount;
            public string rejectedBaselineMotionSha256;
            public string rejectedBaselinePersonSha256;
            public string rejectedBaselineTrafficSha256;
            public ProxyFitEvidence[] proxyWheelGeometry;
            public EvidenceFile[] files;
        }

        [Serializable]
        private sealed class ProxyFitEvidence
        {
            public int ordinal;
            public string sourceGuid;
            public LivingTrafficMotionRigBaker.ProxyWheelFit fit;
        }

        [Serializable]
        private sealed class EvidenceFile
        {
            public string file;
            public int width;
            public int height;
            public int dapaOrdinal;
            public string role;
            public string sha256;
            public long sizeBytes;
        }
    }
}
