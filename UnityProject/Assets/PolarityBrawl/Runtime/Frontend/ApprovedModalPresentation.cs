using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>Approved source decoration on the existing pause/settings controls.</summary>
    [DisallowMultipleComponent]
    public sealed class ApprovedModalPresentation : MonoBehaviour
    {
        internal const float MinimumHitCss = 44f;
        internal const string HitAreaName = "ApprovedHitArea";
        private FriendlyPauseMenuController owner;
        private RectTransform pauseLayer, settingsLayer, fillArea, handleArea, sliderHit;
        private readonly Dictionary<string, UnityEngine.UI.Image> images = new Dictionary<string, UnityEngine.UI.Image>();
        private readonly Dictionary<string, TextMeshProUGUI> labels = new Dictionary<string, TextMeshProUGUI>();
        private readonly Dictionary<string, UnityEngine.UI.Button> buttons = new Dictionary<string, UnityEngine.UI.Button>();
        private readonly Dictionary<UnityEngine.UI.Button, RectTransform> buttonHits = new Dictionary<UnityEngine.UI.Button, RectTransform>();
        private ApprovedUiLayout.Variant variant;
        private float width, height, unit;
        public UnityEngine.UI.Button CloseButton { get; private set; }
        public UnityEngine.UI.Button RussianButton { get; private set; }
        public UnityEngine.UI.Button EnglishButton { get; private set; }

        internal static bool TryApply(FriendlyPauseMenuController target, RectTransform content,
            string locale, float width, float height, float unit, Action close)
        {
            var selected = ApprovedUiLayout.Select(width, height, locale);
            if (selected == null) return false;
            var view = target.GetComponent<ApprovedModalPresentation>();
            if (view == null) view = target.gameObject.AddComponent<ApprovedModalPresentation>();
            if (view.owner == null) view.Initialize(target, close);
            ApprovedUiLayout.Stretch(content);
            ApprovedUiLayout.Stretch((RectTransform)target.PauseView.transform);
            ApprovedUiLayout.Stretch((RectTransform)target.SettingsView.transform);
            view.Apply(selected, width, height, unit);
            return true;
        }

        private void Initialize(FriendlyPauseMenuController target, Action close)
        {
            owner = target;
            pauseLayer = ApprovedUiLayout.Root("ApprovedPause", owner.PauseView.transform);
            settingsLayer = ApprovedUiLayout.Root("ApprovedSettings", owner.SettingsView.transform);
            ApprovedUiLayout.Stretch(pauseLayer);
            ApprovedUiLayout.Stretch(settingsLayer);
            AddButton("pause-resume", owner.ResumeButton, pauseLayer);
            AddButton("pause-settings", owner.SettingsButton, pauseLayer);
            AddButton("pause-home", owner.ExitToMenuButton, pauseLayer);
            AddButton("settings-done", owner.SettingsBackButton, settingsLayer);
            AddButton("settings-sound-track", owner.MuteButton, settingsLayer);
            CloseButton = NewButton("settings-close", "Close", close);
            RussianButton = NewButton("settings-language-ru", "Russian", () => owner.Localization.SetLocale("ru"));
            EnglishButton = NewButton("settings-language-en", "English", () => owner.Localization.SetLocale("en"));

            var slider = owner.MasterVolumeSlider;
            slider.transform.SetParent(settingsLayer, false);
            HideGraphics(slider.transform);
            slider.transition = UnityEngine.UI.Selectable.Transition.None;
            slider.minValue = 0; slider.maxValue = 1; slider.wholeNumbers = false;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            images.Add("settings-rail", ApprovedUiLayout.Image("ApprovedRail", slider.transform));
            images["settings-rail"].raycastTarget = true;
            fillArea = ApprovedUiLayout.Root("ApprovedFillArea", slider.transform);
            var fill = ApprovedUiLayout.Image("ApprovedFill", fillArea);
            images.Add("settings-fill", fill);
            handleArea = ApprovedUiLayout.Root("ApprovedHandleArea", slider.transform);
            var handle = ApprovedUiLayout.Image("ApprovedHandle", handleArea);
            handle.raycastTarget = true;
            images.Add("settings-thumb", handle);
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            var sliderHitImage = ApprovedUiLayout.Image(HitAreaName, slider.transform);
            sliderHitImage.color = new Color(0f, 0f, 0f, 0f);
            sliderHitImage.raycastTarget = true;
            sliderHitImage.transform.SetAsFirstSibling();
            sliderHit = sliderHitImage.rectTransform;
            foreach (Transform child in owner.PauseView.transform)
                if (child != pauseLayer) child.gameObject.SetActive(false);
            foreach (Transform child in owner.SettingsView.transform)
                if (child != settingsLayer) child.gameObject.SetActive(false);
            owner.Localization.LocaleChanged += RefreshLocale;
            ConfigureNavigation();
        }

        private UnityEngine.UI.Button NewButton(string id, string name, Action action)
        {
            var button = ApprovedUiLayout.Root(name, settingsLayer).gameObject.AddComponent<UnityEngine.UI.Button>();
            button.onClick.AddListener(() => action());
            AddButton(id, button, settingsLayer);
            return button;
        }

        private void AddButton(string id, UnityEngine.UI.Button button, RectTransform layer)
        {
            button.transform.SetParent(layer, false);
            button.gameObject.SetActive(true);
            HideGraphics(button.transform);
            button.transition = UnityEngine.UI.Selectable.Transition.None;
            var face = ApprovedUiLayout.Image("ApprovedFace", button.transform);
            ApprovedUiLayout.Stretch(face.rectTransform);
            face.raycastTarget = true;
            button.targetGraphic = face;
            images.Add(id, face);
            buttons.Add(id, button);
            var hit = ApprovedUiLayout.Image(HitAreaName, button.transform);
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            hit.transform.SetAsFirstSibling();
            buttonHits.Add(button, hit.rectTransform);
        }

        private static void HideGraphics(Transform root)
        {
            foreach (var graphic in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) graphic.enabled = false;
            foreach (var feedback in root.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true)) feedback.enabled = false;
        }

        private void Apply(ApprovedUiLayout.Variant selected, float targetWidth, float targetHeight, float targetUnit)
        {
            variant = selected; width = targetWidth; height = targetHeight; unit = targetUnit;
            foreach (var element in variant.elements)
            {
                if (!element.id.StartsWith("pause-") && !element.id.StartsWith("settings-")) continue;
                var layer = element.id.StartsWith("pause-") ? pauseLayer : settingsLayer;
                if (!images.TryGetValue(element.id, out var image))
                {
                    image = ApprovedUiLayout.Image(element.id, layer);
                    images.Add(element.id, image);
                }
                image.sprite = ApprovedUiLayout.Load(element.sprite);
                image.type = UnityEngine.UI.Image.Type.Simple;
                image.color = Color.white;
                image.enabled = true;
                if (buttons.TryGetValue(element.id, out var button))
                {
                    ApprovedUiLayout.Place((RectTransform)button.transform, element.rect, variant, width, height, unit);
                    var variantScale = Mathf.Min(width / variant.width, height / variant.height);
                    var scale = variantScale * unit;
                    var hitFloor = MinimumHitCss / Mathf.Max(.0001f, variantScale);
                    var hit = buttonHits[button];
                    hit.anchorMin = hit.anchorMax = hit.pivot = new Vector2(.5f, .5f);
                    hit.anchoredPosition = Vector2.zero;
                    hit.sizeDelta = new Vector2(Mathf.Max(element.rect[2], hitFloor),
                        Mathf.Max(element.rect[3], hitFloor)) * scale;
                    hit.localScale = Vector3.one;
                }
                else if (element.id != "settings-rail" && element.id != "settings-fill" && element.id != "settings-thumb")
                    ApprovedUiLayout.Place(image.rectTransform, element.rect, variant, width, height, unit);
                if (element.id.EndsWith("-panel")) image.transform.SetAsFirstSibling();
            }
            foreach (var copy in variant.texts)
            {
                if (!copy.id.StartsWith("pause-") && !copy.id.StartsWith("settings-")) continue;
                if (!labels.TryGetValue(copy.id, out var label))
                {
                    label = ApprovedUiLayout.Label(copy.id, copy.id.StartsWith("pause-") ? pauseLayer : settingsLayer);
                    labels.Add(copy.id, label);
                }
                ApprovedUiLayout.Apply(label, copy, variant, width, height, unit);
                label.transform.SetAsLastSibling();
            }
            LayoutSlider();
            RefreshValues();
        }

        private void LayoutSlider()
        {
            var rail = variant.Element("settings-rail").rect;
            var fill = variant.Element("settings-fill").rect;
            var thumb = variant.Element("settings-thumb").rect;
            var slider = owner.MasterVolumeSlider;
            var box = new[] { rail[0], thumb[1], rail[2], thumb[3] };
            ApprovedUiLayout.Place((RectTransform)slider.transform, box, variant, width, height, unit);
            var variantScale = Mathf.Min(width / variant.width, height / variant.height);
            var scale = variantScale * unit;
            if (sliderHit != null)
            {
                var hitFloor = MinimumHitCss / Mathf.Max(.0001f, variantScale);
                sliderHit.anchorMin = new Vector2(0f, .5f);
                sliderHit.anchorMax = new Vector2(1f, .5f);
                sliderHit.pivot = new Vector2(.5f, .5f);
                sliderHit.anchoredPosition = Vector2.zero;
                sliderHit.sizeDelta = new Vector2(0f, Mathf.Max(box[3], hitFloor) * scale);
                sliderHit.localScale = Vector3.one;
            }
            LocalBox(images["settings-rail"].rectTransform, 0, rail[1] - box[1], rail[2], rail[3], scale);
            LocalBox(fillArea, fill[0] - box[0], fill[1] - box[1], fill[2] / .7f, fill[3], scale);
            var fillRect = images["settings-fill"].rectTransform;
            fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = new Vector2(slider.value, 1);
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            // The handle travels between the round rail caps, not beyond them. Retain the
            // measured 70% centre to avoid accumulating source raster rounding at this state.
            var travel = Mathf.Max(0, rail[2] - rail[3]);
            var start = thumb[0] + thumb[2] * .5f - travel * .7f;
            LocalBox(handleArea, start - box[0], 0, travel, thumb[3], scale);
            var handle = images["settings-thumb"].rectTransform;
            // Slider.UpdateVisuals stretches the non-sliding axis. Its parent already owns
            // the measured thumb height, so a second height in sizeDelta would double it.
            handle.anchorMin = new Vector2(slider.value, 0);
            handle.anchorMax = new Vector2(slider.value, 1);
            handle.pivot = new Vector2(.5f, .5f);
            handle.anchoredPosition = Vector2.zero;
            handle.sizeDelta = new Vector2(thumb[2] * scale, 0);
        }

        private static void LocalBox(RectTransform rect, float x, float y, float w, float h, float scale)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y) * scale;
            rect.sizeDelta = new Vector2(w, h) * scale;
            rect.localScale = Vector3.one;
        }

        internal void RefreshValues()
        {
            if (owner == null || variant == null) return;
            var settings = owner.LocalSettings.Current;
            owner.MasterVolumeSlider.SetValueWithoutNotify(settings.MasterVolume);
            if (labels.TryGetValue("settings-volume-value", out var label))
                label.text = Mathf.RoundToInt(settings.MasterVolume * 100f) + "%";
            var source = variant.Element("settings-sound-thumb").rect;
            var track = variant.Element("settings-sound-track").rect;
            var box = (float[])source.Clone();
            if (settings.Muted) box[0] = track[0] + track[2] - (source[0] - track[0]) - source[2];
            ApprovedUiLayout.Place(images["settings-sound-thumb"].rectTransform, box, variant, width, height, unit);
            var trackElement = variant.Element("settings-sound-track");
            images["settings-sound-track"].sprite = ApprovedUiLayout.Load(
                settings.Muted && !string.IsNullOrEmpty(trackElement.offSprite)
                    ? trackElement.offSprite : trackElement.sprite);
            images["settings-sound-track"].color = Color.white;
        }

        private void RefreshLocale()
        {
            if (variant != null) Apply(ApprovedUiLayout.Select(width, height, owner.Localization.ActiveLocale), width, height, unit);
        }

        internal void ConfigureNavigation()
        {
            Link(owner.ResumeButton, owner.ExitToMenuButton, owner.SettingsButton);
            Link(owner.SettingsButton, owner.ResumeButton, owner.ExitToMenuButton);
            Link(owner.ExitToMenuButton, owner.SettingsButton, owner.ResumeButton);
            Link(owner.MasterVolumeSlider, CloseButton, owner.MuteButton);
            Link(owner.MuteButton, owner.MasterVolumeSlider, RussianButton);
            Link(RussianButton, owner.MuteButton, owner.SettingsBackButton, EnglishButton, EnglishButton);
            Link(EnglishButton, owner.MuteButton, owner.SettingsBackButton, RussianButton, RussianButton);
            Link(owner.SettingsBackButton, RussianButton, CloseButton);
            Link(CloseButton, owner.SettingsBackButton, owner.MasterVolumeSlider);
        }

        private static void Link(UnityEngine.UI.Selectable control, UnityEngine.UI.Selectable up,
            UnityEngine.UI.Selectable down, UnityEngine.UI.Selectable left = null, UnityEngine.UI.Selectable right = null)
        {
            control.navigation = new UnityEngine.UI.Navigation
            {
                mode = UnityEngine.UI.Navigation.Mode.Explicit,
                selectOnUp = up, selectOnDown = down, selectOnLeft = left, selectOnRight = right
            };
        }

        internal void ValidateOrThrow()
        {
            if (owner == null || CloseButton == null || RussianButton == null || EnglishButton == null ||
                owner.MasterVolumeSlider.fillRect == null || owner.MasterVolumeSlider.handleRect == null)
                throw new InvalidOperationException("Approved modal live controls are incomplete.");
            foreach (var image in images.Values)
                if (image.sprite == null) throw new InvalidOperationException(image.name + " approved source decoration is missing.");
        }

        private void OnDestroy()
        {
            if (owner != null && owner.Localization != null) owner.Localization.LocaleChanged -= RefreshLocale;
        }
    }
}
