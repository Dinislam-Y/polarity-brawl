using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public sealed class HomeModeSelector : MonoBehaviour
    {
        public const string PreferenceKey = "PolarityBrawl.Home.MatchMode.v1";
        public UnityEngine.UI.Button SoloButton, OpponentsButton;
        public TMP_Text SoloLabel, OpponentsLabel, Description;
        private FrontendFlowController flow;
        private UiLocalizationController locale;

        public static FrontendMatchMode RememberedMode => PlayerProfileService.RememberedMode;

        public void Bind(FrontendFlowController owner, UiLocalizationController localization)
        {
            if (flow != null) return;
            flow = owner;
            locale = localization;
            SoloButton.onClick.AddListener(() => Select(FrontendMatchMode.Solo));
            OpponentsButton.onClick.AddListener(() => Select(FrontendMatchMode.GhostBattle));
            Refresh();
        }

        private void Select(FrontendMatchMode mode)
        {
            if (flow.Route != FrontendRoute.Home || flow.HomeSettingsOpen) return;
            flow.SetSelectedMode(mode);
            PlayerProfileService.SetMode(mode);
            Refresh();
        }

        private void LateUpdate() => Refresh();

        internal static string SoloDescription(bool russian) =>
            russian ? "Соло с таймером — поглощай и расти" : "Timed solo run — absorb and grow";

        private void Refresh()
        {
            if (flow == null) return;
            var ru = locale?.ActiveLocale == "ru";
            var solo = flow.SelectedMode == FrontendMatchMode.Solo;
            SoloLabel.text = ru ? "Соло" : "Solo";
            OpponentsLabel.text = ru ? "Соперники" : "Opponents";
            Description.text = solo
                ? SoloDescription(ru)
                : ru ? "Матч с таймером и соперниками" : "Timed match against opponents";
            SoloButton.targetGraphic.color = solo ? new Color32(76, 219, 247, 255) : Color.white;
            OpponentsButton.targetGraphic.color = solo ? Color.white : new Color32(76, 219, 247, 255);
            SoloButton.interactable = OpponentsButton.interactable =
                flow.Route == FrontendRoute.Home && !flow.HomeSettingsOpen;
        }

        public void ApplyLayout(float width, float height, float unit)
        {
            var variant = ApprovedUiLayout.Select(width, height, locale?.ActiveLocale);
            var start = variant.Element("home-start").rect;
            var portrait = height >= width;
            var boxWidth = portrait ? variant.Element("home-name").rect[2] : start[2];
            var x = (variant.width - boxWidth) / 2;
            ApprovedUiLayout.Place((RectTransform)transform,
                new[] { x, start[1] - 84f, boxWidth, 76f }, variant, width, height, unit);
            var scale = Mathf.Min(width / variant.width, height / variant.height) * unit;
            var half = (boxWidth - 8f) / 2;
            Place(SoloButton.transform, 0, 0, half, 48, scale);
            Place(OpponentsButton.transform, half + 8, 0, half, 48, scale);
            Place(Description.transform.parent, boxWidth * .04f, 52, boxWidth * .92f, 30, scale);
            Description.rectTransform.offsetMin = new Vector2(8 * scale, 3 * scale);
            Description.rectTransform.offsetMax = new Vector2(-8 * scale, -3 * scale);
            var phone = variant.width < 700;
            foreach (var label in new[] { SoloLabel, OpponentsLabel, Description })
            {
                label.font = ApprovedUiLayout.Font;
                label.fontSize = (label == Description ? phone ? 14 : 17 : phone ? 17 : 23) * scale;
                label.enableAutoSizing = true;
                label.fontSizeMax = label.fontSize;
                label.fontSizeMin = label.fontSize * .85f;
                label.color = label == Description ? Color.white : EntryScreenLayout.Ink;
                label.alignment = TextAlignmentOptions.Center;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.raycastTarget = false;
            }
            Description.outlineColor = new Color32(0, 0, 0, 200);
            Description.outlineWidth = .15f;
            transform.SetAsLastSibling();
            Refresh();
        }

        private static void Place(Transform target, float x, float y, float w, float h, float scale)
            => EntryScreenLayout.Place((RectTransform)target, x * scale, y * scale, w * scale, h * scale);
    }
}
