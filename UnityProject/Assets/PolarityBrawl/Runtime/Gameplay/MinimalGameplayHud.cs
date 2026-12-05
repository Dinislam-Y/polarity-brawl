using System.Globalization;
using PolarityBrawl.Core;
using TMPro;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DefaultExecutionOrder(2200)]
    public sealed class MinimalGameplayHud : MonoBehaviour
    {
        [SerializeField] private RectTransform viewRoot, sizeGroup;
        [SerializeField] private UnityEngine.UI.Image modePlate, clock, skull, scoreTrack, scoreFill, sizeTrack, sizeFill;
        [SerializeField] private TMP_Text mode, timer, kills, scoreTitle, score, objective, sizeLabel;
        [SerializeField] private Sprite pauseSprite;
        private GameplayHudPresenter hud;
        private FrontendFlowController frontend;
        private GhostBattleFlowController flow;
        private bool russian;

        public void Bind(GameplayHudPresenter presenter, FrontendFlowController route, GhostBattleFlowController battle)
        {
            hud = presenter; frontend = route; flow = battle;
            var capsuleImage = hud.ScoreCapsule.GetComponent<UnityEngine.UI.Image>();
            if (capsuleImage != null) capsuleImage.enabled = false;
            foreach (Transform child in hud.ScoreCapsule)
                if (child != hud.PauseButton.transform) child.gameObject.SetActive(false);
            var pause = hud.PauseButton.GetComponent<UnityEngine.UI.Image>();
            pause.sprite = pauseSprite; pause.type = UnityEngine.UI.Image.Type.Simple;
            pause.preserveAspect = true; pause.color = Color.white;
            foreach (Transform child in hud.PauseButton.transform) child.gameObject.SetActive(false);
            var feedback = hud.PauseButton.GetComponent<FriendlyPauseSelectableFeedback>();
            feedback?.Configure((RectTransform)hud.PauseButton.transform, null, pause);
            feedback?.SetBaseTint(Color.white);
            sizeGroup.gameObject.SetActive(false);
            Refresh();
        }

        private void LateUpdate() => Refresh();

        public void Refresh()
        {
            if (hud == null || frontend == null) return;
            var visible = !hud.SourceCampaignPresentation && frontend.CurrentRunId > 0 && hud.ScoreCapsule.gameObject.activeInHierarchy &&
                (frontend.Route == FrontendRoute.Match || frontend.Route == FrontendRoute.PausedMatch || frontend.Route == FrontendRoute.ExitConfirmation);
            // The controller stays enabled so a later match can reactivate the saved view.
            viewRoot.gameObject.SetActive(visible);
            if (!visible) return;
            var session = hud.BoundSession;
            if (session == null) return;
            russian = hud.UiLocalization?.ActiveLocale == "ru";
            var competitive = flow != null && flow.Mode == GhostBattleMode.GhostBattle;
            var timerVisible = flow != null && flow.MatchTimerVisible;
            var screen = EntryScreenLayout.Prepare(hud.Canvas, (RectTransform)transform);
            var safe = EntryScreenLayout.SafeArea(screen);
            EntryScreenLayout.Place(viewRoot, 0, 0, screen.x, screen.y);
            var phone = safe.width < 700;
            var desktop = safe.width >= 1100f && safe.width > safe.height && !session.UsingMobileControls;
            var font = phone ? 19f : 28f;
            var margin = phone ? 16f : 32f;
            var rowTop = safe.y + (phone ? 16 : 24);
            var button = phone ? 44f : 62f;
            var modeWidth = phone ? (competitive ? 90f : 135f) : 218f;
            var rowHeight = phone ? 36f : 52f;
            var right = safe.xMax - margin;
            Place(modePlate, safe.x + margin, rowTop, modeWidth, rowHeight);
            Place(mode, safe.x + margin + 8, rowTop, modeWidth - 16, rowHeight);
            Caption(mode, competitive ? "Ghost" : russian ? "Соло" : "Solo", phone ? 17 : 27, EntryScreenLayout.Ink);
            clock.gameObject.SetActive(timerVisible); timer.gameObject.SetActive(timerVisible);
            if (timerVisible)
            {
                var clockX = desktop ? safe.x + margin + 20 : safe.center.x - (phone ? 46 : 69);
                var clockTop = desktop ? rowTop + rowHeight + 3 : rowTop;
                Place(clock, clockX, clockTop, rowHeight, rowHeight);
                Place(timer, clockX + rowHeight + 3, clockTop, phone ? 63 : 92, rowHeight);
                var seconds = Mathf.Max(0, Mathf.CeilToInt(flow.RemainingSeconds));
                Caption(timer, (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00"), font + 2);
            }
            Place(skull, right - button - (phone ? 66 : 99), rowTop, rowHeight, rowHeight);
            Place(kills, right - button - (phone ? 29 : 43), rowTop, phone ? 25 : 37, rowHeight);
            Caption(kills, (flow == null ? 0 : flow.LocalDefeatCount).ToString(CultureInfo.InvariantCulture), font + 2);
            LayoutPause(right - button, rowTop - 3, button, safe);

            var raisedScore = desktop;
            var bandWidth = Mathf.Min(safe.width - margin * 2, phone ? 10000 : 1000);
            if (raisedScore)
                bandWidth = Mathf.Min(bandWidth, safe.width - 2 * (margin + modeWidth + 24));
            var bandX = safe.center.x - bandWidth / 2;
            var trackTop = rowTop + (raisedScore ? 47f : phone ? 63f : 88f);
            var trackHeight = phone ? 18f : 26f;
            Place(scoreTitle, bandX, trackTop - (phone ? 29 : 39), bandWidth, phone ? 27 : 36);
            Caption(scoreTitle, russian ? "СЧЁТ" : "SCORE", font + 2);
            Place(scoreTrack, bandX, trackTop, bandWidth, trackHeight);
            // The score band shows match completion (score / fixed target), not the growth
            // ladder; the ladder remains only as a fallback when no run is bound.
            var snapshot = flow == null ? default : flow.MatchSnapshot;
            float progress;
            string value;
            string objectiveText;
            if (snapshot.TargetHalfUnits > 0)
            {
                progress = snapshot.Progress01;
                value = HalfUnits(session.ScoreHalfUnits) + " / " + HalfUnits(snapshot.TargetHalfUnits);
                objectiveText = (russian ? "Цель: " : "Target: ") +
                    Mathf.FloorToInt(progress * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            }
            else
            {
                var actualLevel = GrowthCurve.LevelFor(session.ScoreHalfUnits, session.GrowthProfile);
                var thresholds = GrowthCurve.ThresholdHalfUnitsFor(session.GrowthProfile);
                var maximum = actualLevel >= thresholds.Count;
                progress = GrowthCurve.Progress01(session.ScoreHalfUnits, session.GrowthProfile);
                value = HalfUnits(session.ScoreHalfUnits);
                if (!maximum) value += " / " + HalfUnits(thresholds[actualLevel]);
                objectiveText = maximum ? (russian ? "Максимальный размер" : "Maximum size") :
                    (russian ? "До размера " : "Next size ") + (actualLevel + 1);
            }
            Fill(scoreFill, bandWidth, trackHeight, progress);
            Place(score, bandX + 8, trackTop - 3, bandWidth - 18, trackHeight + 6);
            Caption(score, value, font);
            score.alignment = TextAlignmentOptions.Right;
            Place(objective, bandX, trackTop + trackHeight + 3, bandWidth, phone ? 27 : 37);
            Caption(objective, objectiveText, phone ? 17 : 25);
            LayoutTurbo(session, screen, safe, phone, trackTop + trackHeight + 39,
                new Vector2(right - button, rowTop - 3));
        }

        private void LayoutPause(float x, float y, float width, Rect safe)
        {
            var scale = Mathf.Max(.0001f, hud.Canvas.scaleFactor / Mathf.Max(1f, GameplayHudPresenter.BrowserDevicePixelRatio()));
            var capsule = hud.ScoreCapsule;
            EntryScreenLayout.Place(capsule, (x - safe.x) / scale, (y - safe.y) / scale, width, width);
            capsule.localScale = Vector3.one / scale;
            EntryScreenLayout.Place((RectTransform)hud.PauseButton.transform, 0, 0, width, width);
            hud.PauseButton.interactable = frontend.Route == FrontendRoute.Match && hud.State == ArenaPresentationState.Playing;
        }

        private void LayoutTurbo(PolarityArenaSession session, Vector2 screen, Rect safe, bool phone, float topLimit, Vector2 capsuleOrigin)
        {
            // Keep the saved reserve images and SetTurboState charge/phase binding.
            // Only their placement changes; the removed growth group stays inactive.
            sizeGroup.gameObject.SetActive(false);
            var turbo = hud.TurboIndicatorRoot;
            if (frontend.Route != FrontendRoute.Match || hud.State != ArenaPresentationState.Playing)
            { turbo.gameObject.SetActive(false); return; }
            var camera = session.GameplayCamera;
            var aperture = session.ApertureVisualRoot;
            if (camera == null || aperture == null) { turbo.gameObject.SetActive(false); return; }
            var center = camera.WorldToScreenPoint(aperture.position);
            if (center.z <= 0) { turbo.gameObject.SetActive(false); return; }
            var bottom = center.y;
            for (var index = 0; index < 16; index++)
            {
                var angle = index * Mathf.PI / 8;
                var rim = camera.WorldToScreenPoint(aperture.TransformPoint(new Vector3(Mathf.Cos(angle) * ApertureVisualContract.RimOuterRadius, 0, Mathf.Sin(angle) * ApertureVisualContract.RimOuterRadius)));
                if (rim.z > 0) bottom = Mathf.Min(bottom, rim.y);
            }
            var ratio = Mathf.Max(1, GameplayHudPresenter.BrowserDevicePixelRatio());
            var width = phone ? 112f : 172f;
            var height = phone ? 15f : 21f;
            var x = Mathf.Clamp(center.x / ratio - width / 2, safe.x + 8, safe.xMax - width - 8);
            var y = Mathf.Clamp(screen.y - bottom / ratio + 7, topLimit, Mathf.Max(topLimit, safe.yMax - (phone ? 225 : 285)));
            EntryScreenLayout.Place(turbo, x - capsuleOrigin.x, y - capsuleOrigin.y, width, height);
            turbo.gameObject.SetActive(true);
            var boltWidth = phone ? 16f : 22f;
            Place(hud.TurboIcon, 0, -3, boltWidth, height + 6);
            Place(hud.TurboTrack, boltWidth + 3, 0, width - boltWidth - 3, height);
            var fill = hud.TurboFill.rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = fill.offsetMax = Vector2.zero;

        }

        private string HalfUnits(int value) => (value / 2).ToString(CultureInfo.InvariantCulture) +
            (value % 2 == 0 ? "" : russian ? ",5" : ".5");
        private static void Caption(TMP_Text label, string value, float size, Color? color = null)
            => EntryScreenLayout.Label(label, value, size, color ?? Color.white);
        private static void Place(Component item, float x, float y, float width, float height)
            => EntryScreenLayout.Place((RectTransform)item.transform, x, y, width, height);
        private static void Fill(UnityEngine.UI.Image fill, float width, float height, float progress)
        {
            fill.gameObject.SetActive(progress > 0);
            Place(fill, 2, 2, (width - 4) * Mathf.Clamp01(progress), height - 4);
        }
    }
}
