using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Editor
{
    /// <summary>One-shot authoring utility. Gameplay never depends on this class at runtime.</summary>
    public static class CrossPlatformControlsBaker
    {
        private const string HudPrefabPath = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string AperturePrefabPath = "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_Aperture.prefab";
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string ControlsFolder = "Assets/PolarityBrawl/Art/Project/Controls";
        private const string ChevronMeshPath = ControlsFolder + "/PB_MESH_ControlChevron.asset";
        private const string ChevronMaterialPath = ControlsFolder + "/PB_MAT_ControlChevronCyan.mat";
        private const string UnderlayMaterialPath = ControlsFolder + "/PB_MAT_ControlChevronUnderlay.mat";
        private const string WindMaterialPath = ControlsFolder + "/PB_MAT_BoostWind.mat";
        private const string DiscTexturePath = ControlsFolder + "/PB_TEX_ControlDisc.asset";
        private const string DiscSpritePath = ControlsFolder + "/PB_SPR_ControlDisc.asset";
        private const string RingTexturePath = ControlsFolder + "/PB_TEX_HoldRing.asset";
        private const string RingSpritePath = ControlsFolder + "/PB_SPR_HoldRing.asset";
        private const string TurboBoltTexturePath = ControlsFolder + "/PB_TEX_TurboBolt.asset";
        private const string TurboBoltSpritePath = ControlsFolder + "/PB_SPR_TurboBolt.asset";
        private const string RoundedUiSpritePath = "Assets/PolarityBrawl/Art/Project/UI/PB_UI_Rounded64.png";

        private static readonly Color32 Deep = new Color32(55, 81, 91, 255);
        private static readonly Color32 Cyan = new Color32(32, 185, 221, 255);
        private static readonly Color32 DirectionGray = new Color32(112, 118, 120, 140);
        private static readonly Color32 DirectionUnderlayGray = new Color32(68, 72, 74, 40);
        private static readonly Color32 WindLightCyan = new Color32(181, 225, 231, 255);
        private static readonly Color32 WarmWhite = new Color32(255, 248, 232, 255);
        private static readonly Color32 WarmYellow = new Color32(246, 201, 90, 255);

        [MenuItem("Polarity Brawl/Release Candidate/Bake Cross-Platform Controls")]
        public static void Bake()
        {
            EnsureFolder(ControlsFolder);
            var disc = EnsureControlSprite(DiscTexturePath, DiscSpritePath, false);
            var ring = EnsureControlSprite(RingTexturePath, RingSpritePath, true);
            var turboBolt = EnsureTurboBoltSprite();
            var roundedUi = AssetDatabase.LoadAssetAtPath<Sprite>(RoundedUiSpritePath);
            Require(roundedUi != null, "Project-owned rounded UI sprite is missing.");
            var mesh = EnsureChevronMesh();
            var chevronMaterial = EnsureTransparentMaterial(ChevronMaterialPath,
                "Universal Render Pipeline/Unlit", DirectionGray);
            var underlayMaterial = EnsureTransparentMaterial(UnderlayMaterialPath,
                "Universal Render Pipeline/Unlit", DirectionUnderlayGray);
            var windMaterial = EnsureTransparentMaterial(WindMaterialPath,
                "Universal Render Pipeline/Particles/Unlit", WarmWhite);

            BakeHudPrefab(disc, ring);
            BakeTurboIndicatorPrefab(roundedUi, turboBolt);
            BakeAperturePrefab(mesh, chevronMaterial, underlayMaterial, windMaterial);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            BakeSceneBindings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB CROSS-PLATFORM CONTROLS BAKE PASS");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Bake Compact Direction Chevron")]
        public static void BakeDirectionChevron()
        {
            EnsureFolder(ControlsFolder);
            var mesh = EnsureChevronMesh();
            var chevronMaterial = EnsureTransparentMaterial(ChevronMaterialPath,
                "Universal Render Pipeline/Unlit", DirectionGray);
            var underlayMaterial = EnsureTransparentMaterial(UnderlayMaterialPath,
                "Universal Render Pipeline/Unlit", DirectionUnderlayGray);
            UpdateApertureChevronPrefab(mesh, chevronMaterial, underlayMaterial);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB COMPACT DIRECTION CHEVRON BAKE PASS");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Bake Turbo Indicator")]
        public static void BakeTurboIndicator()
        {
            EnsureFolder(ControlsFolder);
            var turboBolt = EnsureTurboBoltSprite();
            var roundedUi = AssetDatabase.LoadAssetAtPath<Sprite>(RoundedUiSpritePath);
            Require(roundedUi != null, "Project-owned rounded UI sprite is missing.");
            BakeTurboIndicatorPrefab(roundedUi, turboBolt);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB TURBO INDICATOR BAKE PASS");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture Cross-Platform Control Views")]
        public static void CaptureControlViews()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                .Single();
            bindings.ValidateOrThrow();
            var outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../.codex-tmp/control-captures"));
            Directory.CreateDirectory(outputFolder);
            CaptureControlView(bindings, outputFolder, "desktop-1280x720.png", 1280, 720, false, 0f, false);
            CaptureControlView(bindings, outputFolder, "desktop-feedback-900x900.png", 900, 900, false, 4f, true, true);
            CaptureControlView(bindings, outputFolder, "desktop-boost-1280x720.png", 1280, 720, false, 0f, true, true);
            CaptureControlView(bindings, outputFolder, "mobile-portrait-360x640.png", 360, 640, true, 0f, false);
            CaptureControlView(bindings, outputFolder, "mobile-portrait-half-hold-360x640.png", 360, 640, true, 0f,
                false, false, true);
            CaptureControlView(bindings, outputFolder, "mobile-landscape-640x360.png", 640, 360, true, 0f, false);
            CaptureControlView(bindings, outputFolder, "mobile-landscape-boost-640x360.png", 640, 360, true, 0f,
                true, true);
            CaptureControlView(bindings, outputFolder, "mobile-safe-inset-390x844.png", 390, 844, true, 0f, false,
                false, false, new Rect(0f, 34f, 390f, 756f));
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("PB CONTROL CAPTURES PASS: " + outputFolder);
        }

        private static void CaptureControlView(
            ArenaSceneBindings bindings,
            string outputFolder,
            string fileName,
            int width,
            int height,
            bool mobile,
            float orthographicOverride,
            bool simulateWind,
            bool showBoost = false,
            bool halfHold = false,
            Rect? safeAreaOverride = null)
        {
            var camera = bindings.gameplayCamera;
            var canvas = bindings.canvas;
            var controls = bindings.mobileControls;
            var session = bindings.session;
            var particles = bindings.session.WindBoostParticles;
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var originalAspect = camera.aspect;
            var originalOrtho = camera.orthographicSize;
            var originalRenderMode = canvas.renderMode;
            var originalWorldCamera = canvas.worldCamera;
            var originalPlaneDistance = canvas.planeDistance;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB) { antiAliasing = 2, name = "PB_ControlCapture_" + fileName };
            var readback = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                session.SetControlModeOverrideForValidation(
                    mobile ? ControlModeOverride.ForceMobile : ControlModeOverride.ForceDesktop);
                controls.SetMobileMode(mobile);
                controls.SetGameplayActive(true);
                var captureSafeArea = safeAreaOverride ?? new Rect(0f, 0f, width, height);
                bindings.hud.SafeAreaFitter.SetSimulatedSafeArea(captureSafeArea, width, height);
                bindings.hud.ApplyResponsiveMetrics(width, height);
                camera.aspect = width / (float)height;
                bindings.followCamera.ApplyResponsiveFraming(width, height, true);
                bindings.followCamera.Snap();
                if (orthographicOverride > 0f) camera.orthographicSize = orthographicOverride;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                camera.targetTexture = renderTexture;
                Canvas.ForceUpdateCanvases();
                session.SetMoveIntentOverride(width > height ? Vector2.right : new Vector2(0.55f, 0.84f));
                if (showBoost)
                    session.SetTurboRequestForValidation(true);
                session.SetApertureDiameterForValidation(session.VisualDiameter);
                controls.SetBoostActive(showBoost);
                if (halfHold)
                {
                    var contactPosition = new Vector2(
                        captureSafeArea.xMin + captureSafeArea.width * 0.72f,
                        captureSafeArea.yMin + captureSafeArea.height * 0.38f);
                    Require(controls.TryBeginFreeZone(701, contactPosition, 1f, 1f),
                        "Capture harness could not claim the free-zone contact.");
                    controls.SetFreeZoneIntent(701, new Vector2(0.6f, 0.8f));
                    Require(!controls.AdvanceBoostGesture(0.275f),
                        "Half-hold capture unexpectedly fired the gesture.");
                    // The evidence canvas is temporarily ScreenSpaceCamera-rendered into an RT, unlike the
                    // saved/runtime Overlay canvas. Place the already-tested runtime ring in equivalent safe-area
                    // logical coordinates so the evidence point remains exactly 72%W / 38%H.
                    var captureScale = GameplayHudPresenter.ExpectedCanvasScale(width, height);
                    var contactLocal = (contactPosition - captureSafeArea.center) / captureScale;
                    controls.ContactProgressRing.rectTransform.localPosition =
                        new Vector3(contactLocal.x, contactLocal.y, 0f);
                }
                if (simulateWind)
                    particles.Simulate(0.18f, true, true, true);
                else
                    particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                readback.Apply(false, false);
                File.WriteAllBytes(Path.Combine(outputFolder, fileName), readback.EncodeToPNG());
                Debug.Log($"PB CONTROL CAPTURE: {fileName} ({width}x{height}, mobile={mobile})");
            }
            finally
            {
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                controls.ResetInput();
                controls.SetBoostActive(false);
                controls.SetMobileMode(false);
                session.SetTurboRequestForValidation(false);
                session.ClearTurboRequestOverrideForValidation();
                session.ResetTurboForValidation();
                session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
                session.ClearMoveIntentOverride();
                bindings.hud.SafeAreaFitter.ClearSimulatedSafeArea();
                canvas.renderMode = originalRenderMode;
                canvas.worldCamera = originalWorldCamera;
                canvas.planeDistance = originalPlaneDistance;
                camera.aspect = originalAspect;
                camera.orthographicSize = originalOrtho;
                camera.targetTexture = originalTarget;
                RenderTexture.active = originalActive;
                UnityEngine.Object.DestroyImmediate(readback);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private static void BakeHudPrefab(Sprite disc, Sprite ring)
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(HudPrefabPath);
            try
            {
                var safeArea = FindDescendant(prefabRoot.transform, "SafeAreaRoot") as RectTransform;
                var hud = prefabRoot.GetComponent<GameplayHudPresenter>();
                var canvas = prefabRoot.GetComponent<Canvas>();
                Require(safeArea != null && hud != null && canvas != null, "HUD prefab primary bindings are missing.");

                var previous = FindDescendant(safeArea, "MobileControlsRoot");
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);

                var mobileRoot = CreateRect("MobileControlsRoot", safeArea);
                Stretch(mobileRoot);

                var target = CreateRect("JoystickTouchTarget", mobileRoot);
                target.anchorMin = Vector2.zero;
                target.anchorMax = Vector2.zero;
                target.pivot = new Vector2(0.5f, 0.5f);
                // The saved prefab keeps the touch-landscape authoring profile. Runtime selects and
                // converts phone/tablet portrait CSS geometry after the safe area is known.
                target.anchoredPosition = MobileControlSurface.LandscapeCenter;
                target.sizeDelta = Vector2.one * MobileControlSurface.TouchTargetSize;
                var targetImage = target.gameObject.AddComponent<Image>();
                targetImage.color = new Color(1f, 1f, 1f, 0f);
                targetImage.raycastTarget = true;

                var baseRect = CreateRect("JoystickBase", target);
                Center(baseRect, MobileControlSurface.BaseSize);
                var baseImage = baseRect.gameObject.AddComponent<Image>();
                baseImage.sprite = disc;
                baseImage.color = WithAlpha(Deep, 0.82f);
                baseImage.raycastTarget = false;

                var ringRect = CreateRect("HoldProgressRing", target);
                Center(ringRect, MobileControlSurface.HoldRingSize);
                var ringImage = ringRect.gameObject.AddComponent<Image>();
                ringImage.sprite = ring;
                ringImage.color = WarmYellow;
                ringImage.raycastTarget = false;
                ringImage.type = Image.Type.Filled;
                ringImage.fillMethod = Image.FillMethod.Radial360;
                ringImage.fillOrigin = (int)Image.Origin360.Top;
                ringImage.fillClockwise = true;
                ringImage.fillAmount = 0f;

                var contactRingRect = CreateRect("ContactProgressRing", mobileRoot);
                Center(contactRingRect, MobileControlSurface.HoldRingSize);
                var contactRingImage = contactRingRect.gameObject.AddComponent<Image>();
                contactRingImage.sprite = ring;
                contactRingImage.color = WarmYellow;
                contactRingImage.raycastTarget = false;
                contactRingImage.type = Image.Type.Filled;
                contactRingImage.fillMethod = Image.FillMethod.Radial360;
                contactRingImage.fillOrigin = (int)Image.Origin360.Top;
                contactRingImage.fillClockwise = true;
                contactRingImage.fillAmount = 0f;
                contactRingImage.gameObject.SetActive(false);

                var handleRect = CreateRect("JoystickHandle", target);
                Center(handleRect, MobileControlSurface.HandleSize);
                var handleImage = handleRect.gameObject.AddComponent<Image>();
                handleImage.sprite = disc;
                handleImage.color = Cyan;
                handleImage.raycastTarget = false;

                var highlight = CreateRect("HandleHighlight", handleRect);
                Center(highlight, 14f);
                highlight.anchoredPosition = new Vector2(-7f, 7f);
                var highlightImage = highlight.gameObject.AddComponent<Image>();
                highlightImage.sprite = disc;
                highlightImage.color = WithAlpha(WarmWhite, 0.88f);
                highlightImage.raycastTarget = false;

                var surface = target.gameObject.AddComponent<MobileControlSurface>();
                surface.Configure(mobileRoot.gameObject, canvas, target, baseRect, handleRect, ringImage,
                    contactRingImage);
                surface.ApplyLayout(360, 640);

                var hudSerialized = new SerializedObject(hud);
                hudSerialized.FindProperty("mobileControls").objectReferenceValue = surface;
                hudSerialized.ApplyModifiedPropertiesWithoutUndo();

                // Desktop is the persisted preview/default. Runtime profile detection reveals this saved object
                // only on native mobile or touch-capable WebGL (or the explicit validation override).
                mobileRoot.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, HudPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void BakeTurboIndicatorPrefab(Sprite roundedUi, Sprite turboBolt)
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(HudPrefabPath);
            try
            {
                var safeArea = FindDescendant(prefabRoot.transform, "SafeAreaRoot") as RectTransform;
                var hud = prefabRoot.GetComponent<GameplayHudPresenter>();
                Require(safeArea != null && hud != null, "HUD prefab turbo bindings are missing.");

                var previous = FindDescendant(safeArea, "TurboIndicatorRoot");
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);

                var root = CreateRect("TurboIndicatorRoot", safeArea);
                root.anchorMin = new Vector2(0.5f, 1f);
                root.anchorMax = new Vector2(0.5f, 1f);
                root.pivot = new Vector2(0.5f, 1f);
                root.anchoredPosition = new Vector2(0f, -90f);
                root.sizeDelta = new Vector2(156f, 24f);
                var canvasGroup = root.gameObject.AddComponent<CanvasGroup>();
                canvasGroup.alpha = 0.62f;
                canvasGroup.interactable = false;
                canvasGroup.blocksRaycasts = false;

                var iconRect = CreateRect("TurboBolt", root);
                iconRect.anchorMin = new Vector2(0f, 0.5f);
                iconRect.anchorMax = new Vector2(0f, 0.5f);
                iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.anchoredPosition = new Vector2(10f, 0f);
                iconRect.sizeDelta = new Vector2(18f, 22f);
                var icon = iconRect.gameObject.AddComponent<Image>();
                icon.sprite = turboBolt;
                icon.color = GameplayHudPresenter.TurboReadyColor;
                icon.preserveAspect = true;
                icon.raycastTarget = false;

                var trackRect = CreateRect("TurboTrack", root);
                trackRect.anchorMin = new Vector2(0f, 0.5f);
                trackRect.anchorMax = new Vector2(1f, 0.5f);
                trackRect.pivot = new Vector2(0.5f, 0.5f);
                trackRect.anchoredPosition = new Vector2(13f, 0f);
                trackRect.sizeDelta = new Vector2(-30f, 18f);
                var track = trackRect.gameObject.AddComponent<Image>();
                track.sprite = roundedUi;
                track.type = Image.Type.Sliced;
                track.color = WithAlpha(Deep, 0.88f);
                track.raycastTarget = false;

                var fillRect = CreateRect("TurboFill", trackRect);
                Stretch(fillRect);
                fillRect.offsetMin = new Vector2(3f, 3f);
                fillRect.offsetMax = new Vector2(-3f, -3f);
                var fill = fillRect.gameObject.AddComponent<Image>();
                fill.sprite = roundedUi;
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Horizontal;
                fill.fillOrigin = (int)Image.OriginHorizontal.Left;
                fill.fillAmount = 1f;
                fill.color = GameplayHudPresenter.TurboReadyColor;
                fill.raycastTarget = false;

                for (var index = 1; index < 4; index++)
                {
                    var divider = CreateRect("SecondDivider_" + index, trackRect);
                    divider.anchorMin = new Vector2(index / 4f, 0.5f);
                    divider.anchorMax = divider.anchorMin;
                    divider.pivot = new Vector2(0.5f, 0.5f);
                    divider.anchoredPosition = Vector2.zero;
                    divider.sizeDelta = new Vector2(1f, 8f);
                    var dividerImage = divider.gameObject.AddComponent<Image>();
                    dividerImage.color = WithAlpha(WarmWhite, 0.34f);
                    dividerImage.raycastTarget = false;
                }

                var hudSerialized = new SerializedObject(hud);
                SetReference(hudSerialized, "turboIndicatorRoot", root);
                SetReference(hudSerialized, "turboIndicatorCanvasGroup", canvasGroup);
                SetReference(hudSerialized, "turboTrack", track);
                SetReference(hudSerialized, "turboFill", fill);
                SetReference(hudSerialized, "turboIcon", icon);
                hudSerialized.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, HudPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void BakeAperturePrefab(
            Mesh chevronMesh,
            Material chevronMaterial,
            Material underlayMaterial,
            Material windMaterial)
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(AperturePrefabPath);
            try
            {
                var visual = FindDescendant(prefabRoot.transform, "Visual");
                Require(visual != null && visual.parent == prefabRoot.transform,
                    "Aperture Visual must remain a direct child of the aperture root.");

                var oldArc = FindDescendant(prefabRoot.transform, "MoveIntentArc_25deg");
                if (oldArc != null) UnityEngine.Object.DestroyImmediate(oldArc.gameObject);
                var previous = FindDescendant(prefabRoot.transform, "ControlFeedbackRoot");
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);

                var feedback = new GameObject("ControlFeedbackRoot").transform;
                feedback.SetParent(prefabRoot.transform, false);
                // The aperture body is authored 18 mm above the support surface. Keep the feedback
                // origin on that surface so the child Y values remain literal support offsets.
                feedback.localPosition = new Vector3(0f, -0.018f, 0f);
                feedback.localRotation = Quaternion.identity;
                feedback.localScale = Vector3.one;

                var underlay = CreateMeshObject("ChevronUnderlay", feedback, chevronMesh, underlayMaterial);
                underlay.transform.localPosition = new Vector3(0f, 0.069f, 1.25f);
                underlay.transform.localScale = Vector3.one * 1.08f;
                var chevron = CreateMeshObject("DirectionalChevron", feedback, chevronMesh, chevronMaterial);
                chevron.transform.localPosition = new Vector3(0f, 0.072f, 1.25f);

                var windObject = new GameObject("BoostWindVFX");
                windObject.transform.SetParent(feedback, false);
                windObject.transform.localPosition = new Vector3(
                    0f, 0.065f, -(GrowthCurve.BaseDiameter * 0.5f + 0.22f));
                windObject.transform.localRotation = Quaternion.identity;
                var particles = windObject.AddComponent<ParticleSystem>();
                ConfigureWindParticles(particles, windMaterial);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, AperturePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void UpdateApertureChevronPrefab(
            Mesh chevronMesh,
            Material chevronMaterial,
            Material underlayMaterial)
        {
            var prefabRoot = PrefabUtility.LoadPrefabContents(AperturePrefabPath);
            try
            {
                var feedback = FindDescendant(prefabRoot.transform, "ControlFeedbackRoot");
                var underlay = feedback == null ? null : FindDescendant(feedback, "ChevronUnderlay");
                var chevron = feedback == null ? null : FindDescendant(feedback, "DirectionalChevron");
                Require(feedback != null && underlay != null && chevron != null,
                    "Saved aperture is missing compact direction-chevron bindings.");

                underlay.GetComponent<MeshFilter>().sharedMesh = chevronMesh;
                underlay.GetComponent<MeshRenderer>().sharedMaterial = underlayMaterial;
                underlay.localPosition = new Vector3(0f, 0.069f, 1.25f);
                underlay.localScale = Vector3.one * 1.08f;
                chevron.GetComponent<MeshFilter>().sharedMesh = chevronMesh;
                chevron.GetComponent<MeshRenderer>().sharedMaterial = chevronMaterial;
                chevron.localPosition = new Vector3(0f, 0.072f, 1.25f);

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, AperturePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static void BakeSceneBindings()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                .Single();
            var session = bindings.session;
            var hud = bindings.hud;
            Require(session != null && hud != null && hud.MobileControls != null, "Scene session/HUD controls did not resolve.");

            var feedback = FindDescendant(bindings.aperture, "ControlFeedbackRoot");
            var underlay = FindDescendant(feedback, "ChevronUnderlay").GetComponent<Renderer>();
            var chevron = FindDescendant(feedback, "DirectionalChevron").GetComponent<Renderer>();
            var particles = FindDescendant(feedback, "BoostWindVFX").GetComponent<ParticleSystem>();
            Require(feedback != null && underlay != null && chevron != null && particles != null,
                "Saved aperture control feedback hierarchy did not resolve in the scene.");

            var sessionSerialized = new SerializedObject(session);
            SetReference(sessionSerialized, "controlFeedbackRoot", feedback);
            SetReference(sessionSerialized, "controlChevronUnderlayRenderer", underlay);
            SetReference(sessionSerialized, "controlChevronRenderer", chevron);
            SetReference(sessionSerialized, "windBoostParticles", particles);
            sessionSerialized.FindProperty("controlModeOverride").enumValueIndex = (int)ControlModeOverride.Automatic;
            sessionSerialized.ApplyModifiedPropertiesWithoutUndo();

            var bindingsSerialized = new SerializedObject(bindings);
            SetReference(bindingsSerialized, "mobileControls", hud.MobileControls);
            SetReference(bindingsSerialized, "controlFeedbackRoot", feedback);
            bindingsSerialized.ApplyModifiedPropertiesWithoutUndo();

            var missingScripts = scene.GetRootGameObjects()
                .Sum(root => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(root));
            Require(missingScripts == 0, $"Scene contains {missingScripts} missing scripts after controls bake.");
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene, ScenePath, false), "Failed to save RC scene controls bindings.");
        }

        private static void ConfigureWindParticles(ParticleSystem particles, Material material)
        {
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 20;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.34f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(-8f, -5.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.23f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
            main.startColor = new ParticleSystem.MinMaxGradient((Color)WarmWhite);
            main.stopAction = ParticleSystemStopAction.None;

            var emission = particles.emission;
            emission.enabled = true;
            emission.rateOverTime = 24f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 8) });

            var shape = particles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 10f;
            shape.radius = 0.30f;
            shape.radiusThickness = 1f;

            var colorOverLifetime = particles.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(WarmWhite, 0f),
                    new GradientColorKey(WindLightCyan, 0.58f),
                    new GradientColorKey(WindLightCyan, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.92f, 0.08f),
                    new GradientAlphaKey(0.72f, 0.62f),
                    new GradientAlphaKey(0f, 1f)
                });
            colorOverLifetime.color = gradient;

            var collision = particles.collision;
            collision.enabled = false;
            var trails = particles.trails;
            trails.enabled = false;
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 0.09f;
            renderer.velocityScale = 0.03f;
            renderer.cameraVelocityScale = 0f;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private static Mesh EnsureChevronMesh()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(ChevronMeshPath);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            // A compact open-chevron silhouette: approximately 0.59 x 0.59m including the arm width.
            AddArm(vertices, normals, uvs, triangles, new Vector3(-0.25f, 0f, -0.275f),
                new Vector3(0f, 0f, 0.275f), 0.10f);
            AddArm(vertices, normals, uvs, triangles, new Vector3(0.25f, 0f, -0.275f),
                new Vector3(0f, 0f, 0.275f), 0.10f);
            var mesh = existing != null ? existing : new Mesh { name = "PB_MESH_ControlChevron" };
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            if (existing == null) AssetDatabase.CreateAsset(mesh, ChevronMeshPath);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static void AddArm(
            ICollection<Vector3> vertices,
            ICollection<Vector3> normals,
            ICollection<Vector2> uvs,
            ICollection<int> triangles,
            Vector3 start,
            Vector3 end,
            float width)
        {
            var baseIndex = vertices.Count;
            var direction = (end - start).normalized;
            var perpendicular = new Vector3(direction.z, 0f, -direction.x) * (width * 0.5f);
            vertices.Add(start + perpendicular);
            vertices.Add(start - perpendicular);
            vertices.Add(end + perpendicular);
            vertices.Add(end - perpendicular);
            for (var i = 0; i < 4; i++) normals.Add(Vector3.up);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(0f, 1f));
            uvs.Add(new Vector2(1f, 1f));
            triangles.Add(baseIndex);
            triangles.Add(baseIndex + 1);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex + 2);
            triangles.Add(baseIndex + 1);
            triangles.Add(baseIndex + 3);
        }

        private static Material EnsureTransparentMaterial(string path, string shaderName, Color color)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find(shaderName);
                Require(shader != null, "Required controls shader is unavailable: " + shaderName);
                material = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }

            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetOverrideTag("RenderType", "Transparent");
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Sprite EnsureControlSprite(string texturePath, string spritePath, bool ring)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
            if (sprite != null) return sprite;

            const int size = 128;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (texture == null)
            {
                texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    name = Path.GetFileNameWithoutExtension(texturePath),
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                var pixels = new Color32[size * size];
                var center = (size - 1) * 0.5f;
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var radius = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                    var alpha = ring
                        ? SmoothBand(radius, 52f, 60f, 1.4f)
                        : Mathf.Clamp01((63f - radius) / 1.4f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                AssetDatabase.CreateAsset(texture, texturePath);
            }

            sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f,
                0, SpriteMeshType.FullRect);
            sprite.name = Path.GetFileNameWithoutExtension(spritePath);
            AssetDatabase.CreateAsset(sprite, spritePath);
            return sprite;
        }

        private static Sprite EnsureTurboBoltSprite()
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(TurboBoltSpritePath);
            if (sprite != null) return sprite;

            const int size = 96;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TurboBoltTexturePath);
            if (texture == null)
            {
                texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    name = Path.GetFileNameWithoutExtension(TurboBoltTexturePath),
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                var polygon = new[]
                {
                    new Vector2(0.62f, 0.98f),
                    new Vector2(0.22f, 0.49f),
                    new Vector2(0.45f, 0.49f),
                    new Vector2(0.32f, 0.02f),
                    new Vector2(0.81f, 0.61f),
                    new Vector2(0.57f, 0.61f)
                };
                var pixels = new Color32[size * size];
                const int samplesPerAxis = 3;
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var insideSamples = 0;
                    for (var sampleY = 0; sampleY < samplesPerAxis; sampleY++)
                    for (var sampleX = 0; sampleX < samplesPerAxis; sampleX++)
                    {
                        var point = new Vector2(
                            (x + (sampleX + 0.5f) / samplesPerAxis) / size,
                            (y + (sampleY + 0.5f) / samplesPerAxis) / size);
                        if (PointInPolygon(point, polygon)) insideSamples++;
                    }
                    var alpha = insideSamples / (float)(samplesPerAxis * samplesPerAxis);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                AssetDatabase.CreateAsset(texture, TurboBoltTexturePath);
            }

            sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f,
                0, SpriteMeshType.FullRect);
            sprite.name = Path.GetFileNameWithoutExtension(TurboBoltSpritePath);
            AssetDatabase.CreateAsset(sprite, TurboBoltSpritePath);
            return sprite;
        }

        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            var inside = false;
            for (int current = 0, previous = polygon.Count - 1; current < polygon.Count; previous = current++)
            {
                var a = polygon[current];
                var b = polygon[previous];
                if ((a.y > point.y) == (b.y > point.y)) continue;
                var edgeX = (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x;
                if (point.x < edgeX) inside = !inside;
            }
            return inside;
        }

        private static float SmoothBand(float radius, float inner, float outer, float feather)
        {
            var enter = Mathf.Clamp01((radius - inner) / feather);
            var exit = Mathf.Clamp01((outer - radius) / feather);
            return Mathf.Min(enter, exit);
        }

        private static MeshRenderer CreateMeshObject(string name, Transform parent, Mesh mesh, Material material)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.SetParent(parent, false);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            rect.localScale = Vector3.one;
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void Center(RectTransform rect, float size)
        {
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.one * size;
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            if (root == null) return null;
            return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(child => child.name == name);
        }

        private static void SetReference(SerializedObject serializedObject, string propertyName, UnityEngine.Object value)
        {
            var property = serializedObject.FindProperty(propertyName);
            Require(property != null, "Serialized property is missing: " + propertyName);
            property.objectReferenceValue = value;
        }

        private static void EnsureFolder(string folderPath)
        {
            var segments = folderPath.Split('/');
            var current = segments[0];
            for (var i = 1; i < segments.Length; i++)
            {
                var next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, segments[i]);
                current = next;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
