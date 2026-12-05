using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime
{
    /// <summary>Snapshots the current caller when a modal opens; never loads a reference frame.</summary>
    public sealed class ApprovedModalBackdrop : MonoBehaviour
    {
        private FrontendFlowController frontend;
        private GameplayHudPresenter hud;
        private UnityEngine.UI.RawImage image;
        private Texture2D texture;
        private string lastState;
        private Color previousDim;
        private bool showing;
        private HomeSurfaceView homeView;
        private ArenaFollowCamera followCamera;
        private PolarityArenaSession cameraSession;
        private CameraFrame capturedCameraFrame, observedCameraFrame;
        private float lastCameraMotionTime, lastCaptureTime;
        private const float CameraSettleSeconds = .15f;
        private const float MovingCameraCaptureInterval = 1f;

        private struct CameraFrame
        {
            internal int id, scene, cullingMask;
            internal Vector3 position;
            internal Quaternion rotation;
            internal Matrix4x4 projection;
            internal Rect viewport;
            internal Color background;
            internal CameraClearFlags clearFlags;
            internal float positionTolerance;

            internal static CameraFrame Read(Camera camera) => new CameraFrame
            {
                id = camera.GetInstanceID(), scene = camera.gameObject.scene.handle,
                position = camera.transform.position, rotation = camera.transform.rotation,
                projection = camera.projectionMatrix, viewport = camera.rect,
                cullingMask = camera.cullingMask, background = camera.backgroundColor,
                clearFlags = camera.clearFlags,
                // Ignore less than a quarter pixel of orthographic follow-camera settling.
                positionTolerance = camera.orthographic
                    ? Mathf.Max(.0001f, camera.orthographicSize * .5f / Mathf.Max(1, Screen.height))
                    : .001f
            };

            internal bool Matches(CameraFrame other)
            {
                if (id != other.id || scene != other.scene || cullingMask != other.cullingMask ||
                    viewport != other.viewport || background != other.background || clearFlags != other.clearFlags ||
                    (position - other.position).sqrMagnitude > positionTolerance * positionTolerance ||
                    Quaternion.Angle(rotation, other.rotation) > .005f) return false;
                for (var index = 0; index < 16; index++)
                    if (Mathf.Abs(projection[index] - other.projection[index]) > .00001f) return false;
                return true;
            }
        }

        internal void Bind(FrontendFlowController flow, GameplayHudPresenter presenter)
        {
            if (frontend != flow || hud != presenter)
            {
                if (showing) Release();
                homeView = null;
                followCamera = null;
                cameraSession = null;
            }
            frontend = flow;
            hud = presenter;
        }

        private void LateUpdate()
        {
            if (frontend == null || hud == null || !hud.PausedPanel.activeInHierarchy)
            {
                if (showing) Release();
                return;
            }
            var home = frontend.HomeSettingsOpen;
            var locale = hud.GetComponent<UiLocalizationController>().ActiveLocale;
            var state = Screen.width + "x" + Screen.height + ":" + home + ":" +
                        (home ? locale + ":" + HomeState() : "match");
            var camera = home ? null : ResolveGameCamera();
            if (!home && camera == null)
            {
                if (showing) Release();
                return;
            }
            var cameraFrame = home ? default : CameraFrame.Read(camera);
            if (!home) state += ":" + cameraFrame.scene + ":" + cameraFrame.id + ":" + frontend.CurrentRunId;
            if (showing && state == lastState)
            {
                if (home || cameraFrame.Matches(capturedCameraFrame)) return;
                // FollowCamera smooths with unscaled time while paused. Wait for its pose to
                // settle; continuous deliberate movement gets at most one CPU blur per second.
                if (!cameraFrame.Matches(observedCameraFrame))
                {
                    observedCameraFrame = cameraFrame;
                    lastCameraMotionTime = Time.realtimeSinceStartup;
                }
                if (Time.realtimeSinceStartup - lastCameraMotionTime < CameraSettleSeconds &&
                    Time.realtimeSinceStartup - lastCaptureTime < MovingCameraCaptureInterval) return;
            }
            if (image == null)
            {
                var root = ApprovedUiLayout.Root("ApprovedLiveModalBackdrop", hud.PausedPanel.transform);
                ApprovedUiLayout.Stretch(root);
                root.SetAsFirstSibling();
                image = root.gameObject.AddComponent<UnityEngine.UI.RawImage>();
                image.raycastTarget = false;
            }
            var panel = hud.PausedPanel.GetComponent<UnityEngine.UI.Image>();
            if (!showing) previousDim = panel.color;
            if (home) RefreshHomePresentation(locale);
            var capture = home ? frontend.CaptureApprovedHomeForModal() : Capture(camera);
            if (capture == null) return;
            var dpr = Mathf.Max(.0001f, GameplayHudPresenter.BrowserDevicePixelRatio());
            var sigma = Screen.width / dpr < 700 && Screen.height > Screen.width ? 3 : 7;
            BlurAndDim(capture, Mathf.Max(1, Mathf.RoundToInt(sigma * dpr)));
            if (texture != null) Destroy(texture);
            texture = capture;
            image.texture = texture;
            image.gameObject.SetActive(true);
            panel.color = Color.clear;
            lastState = state;
            capturedCameraFrame = observedCameraFrame = cameraFrame;
            lastCaptureTime = lastCameraMotionTime = Time.realtimeSinceStartup;
            showing = true;
        }

        private string HomeState()
        {
            if (homeView == null) homeView = frontend.GetComponentInChildren<HomeSurfaceView>(true);
            if (homeView == null) return "missing";
            var draft = homeView.NameInput == null ? string.Empty : homeView.NameInput.text;
            var confirmed = homeView.ConfirmedName ?? string.Empty;
            var notice = homeView.Notice == null ? string.Empty : homeView.Notice.text;
            return homeView.GetInstanceID() + ":" + draft.Length + ":" + draft + ":" +
                   confirmed.Length + ":" + confirmed + ":" + notice.Length + ":" + notice + ":" +
                   homeView.SessionScore.ToString("R", CultureInfo.InvariantCulture) + ":" +
                   homeView.SessionKills.ToString(CultureInfo.InvariantCulture);
        }

        private void RefreshHomePresentation(string locale)
        {
            if (homeView == null) return;
            // The hidden Home cannot run LateUpdate. Refresh its real mutable labels before
            // rendering it into the modal backdrop, without committing or replacing the draft.
            var safeArea = hud.SafeAreaFitter == null
                ? new Rect(0, 0, Screen.width, Screen.height) : hud.SafeAreaFitter.AppliedSafeArea;
            if (safeArea.width <= 0 || safeArea.height <= 0)
                safeArea = new Rect(0, 0, Screen.width, Screen.height);
            var ratio = GameplayHudPresenter.BrowserDevicePixelRatio();
            var canvasScale = GameplayHudPresenter.ExpectedCanvasScale(Screen.width, Screen.height);
            ApprovedHomePresentation.TryApply(homeView, locale, safeArea.width / ratio,
                safeArea.height / ratio, ratio / Mathf.Max(.0001f, canvasScale));
        }

        private Camera ResolveGameCamera()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return null;
            var session = hud.BoundSession;
            if (session != null && session.gameObject.scene != scene) return null;
            if (cameraSession == session && ValidFollowCamera(followCamera, scene))
                return followCamera.GameplayCamera;

            followCamera = null;
            cameraSession = session;
            var roots = scene.GetRootGameObjects();
            foreach (var root in roots)
                foreach (var bindings in root.GetComponentsInChildren<ArenaSceneBindings>(true))
                    if ((bindings.hud == hud || session != null && bindings.session == session) &&
                        ValidFollowCamera(bindings.followCamera, scene))
                    {
                        followCamera = bindings.followCamera;
                        return followCamera.GameplayCamera;
                    }
            // Some scenes may expose the follow component without ArenaSceneBindings. Only
            // accept an unambiguous active follow camera in this scene, never a preview camera.
            ArenaFollowCamera unique = null;
            foreach (var root in roots)
                foreach (var candidate in root.GetComponentsInChildren<ArenaFollowCamera>(true))
                {
                    if (!ValidFollowCamera(candidate, scene)) continue;
                    if (unique != null) return null;
                    unique = candidate;
                }
            followCamera = unique;
            return followCamera == null ? null : followCamera.GameplayCamera;
        }

        private static bool ValidFollowCamera(ArenaFollowCamera follow, Scene scene)
        {
            if (follow == null || !follow.isActiveAndEnabled || follow.gameObject.scene != scene) return false;
            var camera = follow.GameplayCamera;
            return camera != null && camera.isActiveAndEnabled && camera.gameObject.scene == scene &&
                   camera.cameraType == CameraType.Game && camera.targetTexture == null;
        }

        internal static Texture2D Capture(Camera camera)
        {
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Screen.width, Screen.height, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var result = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                result.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                result.Apply();
                return result;
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        internal static void BlurAndDim(Texture2D source, int sigma)
        {
            var pixels = source.GetPixels32();
            var scratch = new Color32[pixels.Length];
            // Three boxes approximate the approved Gaussian without changing UI geometry.
            var ideal = Math.Sqrt(4 * sigma * sigma + 1);
            var lower = (int)Math.Floor(ideal);
            if (lower % 2 == 0) lower--;
            var upper = lower + 2;
            var lowPasses = (int)Math.Round((12.0 * sigma * sigma - 3 * lower * lower - 12 * lower - 9) / (-4 * lower - 4));
            for (var pass = 0; pass < 3; pass++)
            {
                var radius = ((pass < lowPasses ? lower : upper) - 1) / 2;
                Box(pixels, scratch, source.width, source.height, radius, true);
                Box(scratch, pixels, source.width, source.height, radius, false);
            }
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32((byte)((pixels[i].r * 170 + 30 * 85 + 127) / 255),
                    (byte)((pixels[i].g * 170 + 35 * 85 + 127) / 255),
                    (byte)((pixels[i].b * 170 + 55 * 85 + 127) / 255), 255);
            source.SetPixels32(pixels);
            source.Apply();
        }

        private static void Box(Color32[] input, Color32[] output, int width, int height, int radius, bool horizontal)
        {
            var lines = horizontal ? height : width;
            var length = horizontal ? width : height;
            var stride = horizontal ? 1 : width;
            var divisor = radius * 2 + 1;
            for (var line = 0; line < lines; line++)
            {
                var start = horizontal ? line * width : line;
                var red = 0; var green = 0; var blue = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    var p = input[start + Mathf.Clamp(k, 0, length - 1) * stride];
                    red += p.r; green += p.g; blue += p.b;
                }
                for (var k = 0; k < length; k++)
                {
                    output[start + k * stride] = new Color32((byte)((red + divisor / 2) / divisor),
                        (byte)((green + divisor / 2) / divisor), (byte)((blue + divisor / 2) / divisor), 255);
                    var remove = input[start + Mathf.Clamp(k - radius, 0, length - 1) * stride];
                    var add = input[start + Mathf.Clamp(k + radius + 1, 0, length - 1) * stride];
                    red += add.r - remove.r; green += add.g - remove.g; blue += add.b - remove.b;
                }
            }
        }

        private void Release()
        {
            if (image != null) image.gameObject.SetActive(false);
            if (texture != null) Destroy(texture);
            texture = null;
            if (hud != null) hud.PausedPanel.GetComponent<UnityEngine.UI.Image>().color = previousDim;
            showing = false;
            lastState = null;
        }

        private void OnDestroy() => Release();
    }
}
