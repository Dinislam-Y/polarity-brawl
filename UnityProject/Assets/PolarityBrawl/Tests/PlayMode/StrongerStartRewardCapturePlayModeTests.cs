using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// R4 visual evidence: the real Home surface photographed at the required web viewports in
    /// both shipped locales, once with the default (provider-unavailable) offer CTA and once with
    /// a confirmed pending grant rendering the armed state. Batchmode never presents frames, so
    /// the HUD canvas is rebound to an explicit orthographic camera whose RenderTexture is exactly
    /// the CSS viewport — web viewport checks, not simulators.
    /// </summary>
    public sealed class StrongerStartRewardCapturePlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        private static string OutputDirectory => Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "..", "_agent",
                "pb-release-readiness-2026-09-23", "evidence", "stronger-start"));

        private PlayerProfile profileBefore;

        [UnitySetUp]
        public IEnumerator LoadSupportScene()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var prepared = PlayerProfileModel.Copy(profileBefore);
            prepared.tutorialCompleted = true;
            prepared.grants = new PublicationGrant[0];
            PlayerProfileService.ReplaceForTests(prepared);
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
            // The loading curtain retires on WaitForEndOfFrame, which batchmode never reaches.
            foreach (var loading in Resources.FindObjectsOfTypeAll<LoadingScreenPresentation>())
                if (loading != null) Object.Destroy(loading.gameObject);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreProfile()
        {
            var flow = FrontendFlowController.Active;
            var hud = flow == null ? null : flow.GetComponent<GameplayHudPresenter>();
            if (hud != null && hud.SafeAreaFitter != null) hud.SafeAreaFitter.ClearSimulatedSafeArea();
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            yield break;
        }

        [UnityTest]
        public IEnumerator HomeCta_RendersOfferAndArmedStatesAtWebViewports()
        {
            var flow = FrontendFlowController.Active;
            Assert.That(flow, Is.Not.Null);
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home));
            var controller = flow.GetComponent<StrongerStartRewardController>();
            Assert.That(controller, Is.Not.Null);
            var hud = flow.GetComponent<GameplayHudPresenter>();
            Assert.That(hud.SafeAreaFitter, Is.Not.Null);

            var viewports = new[] { new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844) };
            foreach (var viewport in viewports)
            foreach (var locale in new[] { "en", "ru" })
            {
                hud.UiLocalization.SetLocale(locale);
                yield return null;
                Assert.That(controller.State,
                    Is.EqualTo(StrongerStartRewardController.CtaState.Unavailable),
                    "The Editor has no rewarded provider; the CTA keeps the honest offer copy.");
                CaptureHome(flow, viewport.x, viewport.y,
                    $"home-cta-offer-{viewport.x}x{viewport.y}-{locale}.png");
                yield return null;
            }

            // A confirmed provider-side receipt (injected as the merged profile) arms the CTA.
            var armed = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            armed.grants = new[]
            {
                new PublicationGrant
                { id = "tx-capture-1", placement = "stronger-start", itemId = "diameter-x2" }
            };
            PlayerProfileService.ReplaceForTests(armed);
            yield return null;
            yield return null;
            Assert.That(controller.State, Is.EqualTo(StrongerStartRewardController.CtaState.Armed));

            foreach (var viewport in viewports)
            foreach (var locale in new[] { "en", "ru" })
            {
                hud.UiLocalization.SetLocale(locale);
                yield return null;
                CaptureHome(flow, viewport.x, viewport.y,
                    $"home-cta-armed-{viewport.x}x{viewport.y}-{locale}.png");
                yield return null;
            }
        }

        /// <summary>
        /// Forces the real Home layout at (cssW, cssH) CSS pixels — exactly what the production
        /// responsive path computes for a browser viewport of that size at dpr=1 — then renders
        /// the HUD canvas through an orthographic camera into a cssW×cssH target, so one CSS
        /// pixel is one output pixel. Canvas scaler is frozen for the duration so the capture is
        /// deterministic.
        /// </summary>
        private static void CaptureHome(FrontendFlowController flow, int cssW, int cssH, string file)
        {
            var hud = flow.GetComponent<GameplayHudPresenter>();
            var home = flow.GetComponentInChildren<HomeSurfaceView>(true);
            var canvas = hud.GetComponentInParent<Canvas>();
            if (canvas == null) canvas = hud.GetComponent<Canvas>();
            Assert.That(canvas, Is.Not.Null, "The HUD canvas is required for Home capture.");
            var scaler = canvas.GetComponent<CanvasScaler>();

            hud.SafeAreaFitter.SetSimulatedSafeArea(new Rect(0, 0, cssW, cssH), cssW, cssH);
            hud.ApplyResponsiveMetrics(cssW, cssH);
            var cssScale = Mathf.Max(0.0001f, GameplayHudPresenter.ExpectedCanvasScale(cssW, cssH));
            home.ApplyLayout(cssW, cssH, 1f / cssScale);

            var cameraObject = new GameObject("PB_R4HomeCapture", typeof(Camera));
            cameraObject.hideFlags = HideFlags.DontSave;
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = cssH * .5f / cssScale;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(10, 14, 30, 255);
            camera.cullingMask = 1 << 31;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 10f;

            var transforms = canvas.GetComponentsInChildren<Transform>(true);
            var layers = transforms.Select(item => item.gameObject.layer).ToArray();
            var oldMode = canvas.renderMode;
            var oldCamera = canvas.worldCamera;
            var oldDistance = canvas.planeDistance;
            var oldScale = canvas.scaleFactor;
            var scalerWasEnabled = scaler != null && scaler.enabled;
            var renderTexture = new RenderTexture(cssW, cssH, 24, RenderTextureFormat.ARGB32);
            var readback = new Texture2D(cssW, cssH, TextureFormat.RGB24, false);
            var oldActive = RenderTexture.active;
            try
            {
                foreach (var item in transforms) item.gameObject.layer = 31;
                if (scaler != null) scaler.enabled = false;
                canvas.scaleFactor = cssScale;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                renderTexture.Create();
                camera.targetTexture = renderTexture;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0, 0, cssW, cssH), 0, 0);
                readback.Apply(false, false);
                var png = readback.EncodeToPNG();
                Assert.That(png.Length, Is.GreaterThan(1000), file + " captured an empty frame.");
                Directory.CreateDirectory(OutputDirectory);
                File.WriteAllBytes(Path.Combine(OutputDirectory, file), png);
            }
            finally
            {
                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCamera;
                canvas.planeDistance = oldDistance;
                canvas.scaleFactor = oldScale;
                if (scaler != null) scaler.enabled = scalerWasEnabled;
                for (var i = 0; i < transforms.Length; i++)
                    if (transforms[i] != null) transforms[i].gameObject.layer = layers[i];
                camera.targetTexture = null;
                RenderTexture.active = oldActive;
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(renderTexture);
                Object.DestroyImmediate(cameraObject);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
