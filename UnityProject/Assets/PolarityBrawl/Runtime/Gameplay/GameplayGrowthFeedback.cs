using System.Globalization;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>Local capture receipts and development-only size controls.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(2100)]
    public sealed class GameplayGrowthFeedback : MonoBehaviour
    {
        private const float Lifetime = .9f;
        private readonly Gain[] gains = new Gain[4];
        private GameplayHudPresenter hud;
        private PolarityArenaSession session;
        private RectTransform root;
        private long serial;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private RectTransform debugControls;
        private UnityEngine.UI.Button minus, plus;
        private UnityEngine.UI.Text debugLabel;
#endif

        public void Bind(GameplayHudPresenter presenter, PolarityArenaSession target)
        {
            Unsubscribe();
            hud = presenter;
            session = target;
            if (root == null)
            {
                root = Node("GrowthFeedback", hud.SafeAreaFitter.transform);
                for (var i = 0; i < gains.Length; i++)
                {
                    var text = Label("CaptureGain" + i, root, 27);
                    var outline = text.gameObject.AddComponent<UnityEngine.UI.Outline>();
                    outline.effectColor = new Color(0, 0, 0, .8f);
                    outline.effectDistance = new Vector2(1.5f, -1.5f);
                    text.rectTransform.sizeDelta = new Vector2(190, 38);
                    gains[i] = new Gain { Text = text };
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                debugControls = Node("DebugSizeControls", root);
                minus = SizeButton("Minus", "−", 0, -1);
                debugLabel = Label("DebugSize", debugControls, 14);
                debugLabel.rectTransform.anchoredPosition = new Vector2(48, 0);
                debugLabel.rectTransform.sizeDelta = new Vector2(96, 48);
                plus = SizeButton("Plus", "+", 144, 1);
#endif
            }
            Clear();
            if (session == null) return;
            session.ScoreCommitted += OnScore;
            session.SessionRestarted += Clear;
        }

        private bool Playing => isActiveAndEnabled && session != null && session.GameplaySimulationActive &&
            hud != null && hud.ScoreCapsule.gameObject.activeInHierarchy &&
            (FrontendFlowController.Active == null || FrontendFlowController.Active.Route == FrontendRoute.Match);

        private void OnScore(RuntimeCollectibleBody body, int halfUnits)
        {
            if (!Playing || halfUnits <= 0) return;
            Gain slot = null;
            foreach (var gain in gains)
                if (gain.Active && gain.Age < .12f && (slot == null || gain.Serial > slot.Serial)) slot = gain;
            if (slot == null)
                foreach (var gain in gains)
                    if (!gain.Active) { slot = gain; break; }
            // Dense bursts aggregate into the newest receipt instead of dropping rewards.
            if (slot == null)
                foreach (var gain in gains)
                    if (slot == null || gain.Serial > slot.Serial) slot = gain;
            if (!slot.Active) { slot.HalfUnits = 0; slot.Serial = ++serial; }
            slot.HalfUnits += halfUnits;
            slot.Age = 0;
            slot.Active = true;
            slot.Text.gameObject.SetActive(true);
            var separator = hud.UiLocalization != null && hud.UiLocalization.ActiveLocale == "ru" ? "," : ".";
            slot.Text.text = "+" + (slot.HalfUnits / 2).ToString(CultureInfo.InvariantCulture) +
                (slot.HalfUnits % 2 == 0 ? "" : separator + "5");
        }

        private void LateUpdate()
        {
            if (root == null) return;
            var playing = Playing;
            root.gameObject.SetActive(playing);
            if (!playing) { Clear(); return; }
            var ratio = GameplayHudPresenter.BrowserDevicePixelRatio();
            var scale = Mathf.Max(.0001f, hud.Canvas.scaleFactor / ratio);
            var area = hud.SafeAreaFitter.AppliedSafeArea;
            var size = (area.width > 0 ? area.size : new Vector2(Screen.width, Screen.height)) / ratio;
            root.localScale = Vector3.one / scale;
            root.sizeDelta = size;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var debugLeft = session.UsingMobileControls && size.x < 700 ? 8 : (size.x - 192) / 2;
            debugControls.anchoredPosition = new Vector2(debugLeft, -size.y + 68);
            var level = session.DebugSizeLevel;
            debugLabel.text = "DEBUG L" + level.ToString(CultureInfo.InvariantCulture);
            minus.interactable = level > 1;
            plus.interactable = level < GrowthCurve.ThresholdHalfUnitsFor(session.GrowthProfile).Count;
#endif
            var camera = session.GameplayCamera;
            if (camera == null) { Clear(); return; }
            var far = Vector3.ProjectOnPlane(camera.transform.up, Vector3.up).normalized;
            var screen = camera.WorldToScreenPoint(session.AperturePosition + far * session.VisibleOpeningDiameter * .5f);
            var uiCamera = hud.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : hud.Canvas.worldCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, uiCamera, out var position);
            for (var i = 0; i < gains.Length; i++)
            {
                var gain = gains[i];
                if (!gain.Active) continue;
                gain.Age += Time.deltaTime;
                if (gain.Age >= Lifetime) { Hide(gain); continue; }
                gain.Text.gameObject.SetActive(screen.z > 0);
                var lane = 0;
                foreach (var other in gains)
                    if (other.Active && other.Serial > gain.Serial) lane++;
                var offset = 12 + 32 * gain.Age / Lifetime + lane * 32;
                gain.Text.rectTransform.anchoredPosition = new Vector2(
                    Mathf.Clamp(position.x - 95, 0, Mathf.Max(0, size.x - 190)),
                    Mathf.Clamp(position.y + offset + 38, -size.y + 38, 0));
                gain.Text.color = new Color(1, 1, 1, 1 - Mathf.InverseLerp(.35f, Lifetime, gain.Age));
            }
        }

        private void Clear()
        {
            foreach (var gain in gains) if (gain != null) Hide(gain);
        }

        private static void Hide(Gain gain)
        {
            gain.Active = false;
            if (gain.Text != null) gain.Text.gameObject.SetActive(false);
        }

        private void Unsubscribe()
        {
            if (session == null) return;
            session.ScoreCommitted -= OnScore;
            session.SessionRestarted -= Clear;
        }

        private void OnDisable() { Clear(); if (root != null) root.gameObject.SetActive(false); }
        private void OnDestroy() { Unsubscribe(); if (root != null) Destroy(root.gameObject); }

        private static RectTransform Node(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            return rect;
        }

        private UnityEngine.UI.Text Label(string name, Transform parent, int fontSize)
        {
            var text = Node(name, parent).gameObject.AddComponent<UnityEngine.UI.Text>();
            text.font = hud.ScoreValue.font;
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private UnityEngine.UI.Button SizeButton(string name, string caption, float x, int direction)
        {
            var rect = Node(name, debugControls);
            rect.anchoredPosition = new Vector2(x, 0);
            rect.sizeDelta = new Vector2(48, 48);
            var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.sprite = hud.TurboTrack.sprite;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.color = new Color32(20, 40, 54, 235);
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() => { if (Playing) session.AdjustDebugSize(direction); });
            var text = Label("Label", rect, 30);
            text.text = caption;
            text.rectTransform.sizeDelta = rect.sizeDelta;
            return button;
        }
#endif

        private sealed class Gain
        {
            public UnityEngine.UI.Text Text;
            public long HalfUnits, Serial;
            public float Age;
            public bool Active;
        }
    }
}
