using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class ApprovedHomePresentation : MonoBehaviour
    {
        private HomeSurfaceView home;
        private readonly Dictionary<string, UnityEngine.UI.Image> images = new Dictionary<string, UnityEngine.UI.Image>();
        private readonly Dictionary<string, TextMeshProUGUI> labels = new Dictionary<string, TextMeshProUGUI>();
        private readonly Dictionary<string, UnityEngine.UI.Button> buttons = new Dictionary<string, UnityEngine.UI.Button>();
        private RectTransform layer;
        private string variantId;
        private string rewardOfferText;
        private string rewardArmedText = "";
        private bool rewardArmed;
        private float lastWidth, lastHeight, lastUnit;
        public Sprite BackgroundSprite { get; private set; }
        public bool RewardProviderAvailable =>
            PublicationServices.Instance != null &&
            PublicationServices.Instance.Current.status.ad == "available";
        public UnityEngine.UI.Button RewardButton { get; private set; }

        /// <summary>Swaps the baked offer label for the armed state; layout reapplies stay armed.</summary>
        public void SetRewardArmed(bool armed, string armedLabel)
        {
            rewardArmed = armed;
            rewardArmedText = armedLabel ?? "";
            ApplyRewardText();
        }

        private void ApplyRewardText()
        {
            if (!labels.TryGetValue("home-ad-label", out var label) || label == null) return;
            if (rewardArmed && !string.IsNullOrEmpty(rewardArmedText)) label.text = rewardArmedText;
            else if (rewardOfferText != null) label.text = rewardOfferText;
        }

        internal static bool TryApply(HomeSurfaceView owner, string locale, float width, float height, float unit)
        {
            var variant = ApprovedUiLayout.Select(width, height, locale);
            if (variant == null) return false;
            var view = owner.GetComponent<ApprovedHomePresentation>();
            if (view == null) view = owner.gameObject.AddComponent<ApprovedHomePresentation>();
            if (view.home == null) view.Initialize(owner);
            view.Apply(variant, width, height, unit);
            return true;
        }

        private void Initialize(HomeSurfaceView owner)
        {
            home = owner;
            layer = ApprovedUiLayout.Root("ApprovedHome", home.Content);
            ApprovedUiLayout.Stretch(layer);
            // Layout assets decorate the live controls without replacing their listeners.
            home.NameInput.transform.SetParent(layer, false);
            home.Notice.transform.SetParent(layer, false);
            buttons.Add("home-start", home.StartButton);
            buttons.Add("home-appearance", home.AppearanceButton);
            buttons.Add("home-arena", home.ArenaButton);
            buttons.Add("home-settings", home.SettingsButton);
            RewardButton = ApprovedUiLayout.Root("RewardedAd", layer).gameObject.AddComponent<UnityEngine.UI.Button>();
            RewardButton.interactable = false;
            buttons.Add("home-ad", RewardButton);
            foreach (var pair in buttons)
            {
                pair.Value.transform.SetParent(layer, false);
                pair.Value.transition = UnityEngine.UI.Selectable.Transition.None;
                var face = pair.Value.targetGraphic as UnityEngine.UI.Image;
                if (face == null) face = ApprovedUiLayout.Image("ApprovedFace", pair.Value.transform);
                ApprovedUiLayout.Stretch(face.rectTransform);
                face.raycastTarget = true;
                pair.Value.targetGraphic = face;
                images.Add(pair.Key, face);
            }
            var inputFace = home.NameInput.targetGraphic as UnityEngine.UI.Image;
            if (inputFace == null) inputFace = ApprovedUiLayout.Image("ApprovedFace", home.NameInput.transform);
            if (inputFace.transform != home.NameInput.transform) inputFace.transform.SetAsFirstSibling();
            ApprovedUiLayout.Stretch(inputFace.rectTransform);
            inputFace.raycastTarget = true;
            home.NameInput.targetGraphic = inputFace;
            home.NameInput.transition = UnityEngine.UI.Selectable.Transition.None;
            images.Add("home-name", inputFace);
            home.NameInput.textComponent.font = ApprovedUiLayout.Font;
            home.NameInput.textComponent.fontSharedMaterial = ApprovedUiLayout.Font.material;
            home.NameInput.textComponent.enabled = true;
            home.NameInput.textComponent.fontStyle = FontStyles.Normal;
            home.NameInput.textComponent.enableVertexGradient = false;
            home.NameInput.textComponent.colorGradient = new VertexGradient(Color.white);
            home.NameInput.textComponent.characterSpacing = 0;
            home.NameInput.textComponent.enableAutoSizing = false;
            home.NameInput.textComponent.overflowMode = TextOverflowModes.Masking;
            home.NameInput.textComponent.margin = Vector4.zero;
            RefreshVisibility();
        }

        private void RefreshVisibility()
        {
            home.Notice.gameObject.SetActive(!string.IsNullOrWhiteSpace(home.Notice.text));
            home.Content.gameObject.SetActive(true);
            ApprovedUiLayout.Stretch(home.Content);
        }

        private void Apply(ApprovedUiLayout.Variant variant, float width, float height, float unit)
        {
            RefreshVisibility();
            var changed = variantId != variant.id || lastWidth != width || lastHeight != height || lastUnit != unit;
            if (!changed) { RefreshValues(); return; }
            variantId = variant.id; lastWidth = width; lastHeight = height; lastUnit = unit;
            foreach (var decoration in images.Values)
                decoration.enabled = false;
            foreach (var element in variant.elements)
            {
                if (!element.id.StartsWith("home-")) continue;
                if (element.id == "home-background")
                {
                    BackgroundSprite = ApprovedUiLayout.Load(element.sprite);
                    continue;
                }
                if (!images.TryGetValue(element.id, out var image))
                {
                    image = ApprovedUiLayout.Image(element.id, layer);
                    images.Add(element.id, image);
                }
                image.sprite = ApprovedUiLayout.Load(element.sprite);
                image.type = UnityEngine.UI.Image.Type.Simple;
                image.preserveAspect = element.id == "home-logo";
                image.enabled = true;
                if (buttons.TryGetValue(element.id, out var button))
                    ApprovedUiLayout.Place((RectTransform)button.transform, element.rect, variant, width, height, unit);
                else if (element.id == "home-name")
                    ApprovedUiLayout.Place((RectTransform)home.NameInput.transform, element.rect, variant, width, height, unit);
                else ApprovedUiLayout.Place(image.rectTransform, element.rect, variant, width, height, unit);
            }
            foreach (var copy in variant.texts)
            {
                if (!copy.id.StartsWith("home-")) continue;
                if (copy.id == "home-name-label" || copy.id == "home-name-value") continue;
                if (!labels.TryGetValue(copy.id, out var label))
                {
                    label = ApprovedUiLayout.Label(copy.id, layer);
                    labels.Add(copy.id, label);
                }
                ApprovedUiLayout.Apply(label, copy, variant, width, height, unit);
                label.transform.SetAsLastSibling();
            }
            var rewardCopy = variant.Text("home-ad-label");
            if (rewardCopy != null) rewardOfferText = rewardCopy.text;
            ApplyRewardText();
            var name = variant.Element("home-name");
            var nameCopy = variant.Text("home-name-label") ?? variant.Text("home-name-value");
            var scale = Mathf.Min(width / variant.width, height / variant.height) * unit;
            var ad = variant.Element("home-ad").rect;
            var nextControlY = Mathf.Min(name.rect[1], variant.Element("home-start").rect[1],
                variant.Element("home-appearance").rect[1], variant.Element("home-arena").rect[1]);
            var adBottom = ad[1] + ad[3];
            var noticeHeight = Mathf.Min(28, nextControlY - adBottom - 4);
            ApprovedUiLayout.Place(home.Notice.rectTransform,
                new[] { 16f, adBottom + (nextControlY - adBottom - noticeHeight) * .5f,
                    variant.width - 32f, noticeHeight }, variant, width, height, unit);
            home.Notice.fontSize = Mathf.Min(17, noticeHeight * .75f) * scale;
            home.Notice.enableAutoSizing = false;
            home.Notice.textWrappingMode = TextWrappingModes.NoWrap;
            home.Notice.alignment = TextAlignmentOptions.Midline;
            home.Notice.raycastTarget = false;
            home.Notice.transform.SetAsLastSibling();
            var viewport = home.NameInput.textViewport;
            ApprovedUiLayout.Stretch(viewport);
            ApprovedUiLayout.Stretch(home.NameInput.textComponent.rectTransform);
            home.NameInput.textComponent.fontSize = (nameCopy?.fontSize ?? name.rect[3] * .43f) * scale;
            home.NameInput.textComponent.color = nameCopy?.color != null
                ? new Color(nameCopy.color[0], nameCopy.color[1], nameCopy.color[2], 1)
                : new Color32(121, 130, 155, 255);
            home.NameInput.textComponent.alignment = TextAlignmentOptions.Midline;
            home.NameInput.textComponent.rectTransform.localScale = Vector3.one;
            if (home.NameInput.placeholder != null) home.NameInput.placeholder.enabled = false;
            home.NameInput.textComponent.font = ApprovedUiLayout.Font;
            home.NameInput.textComponent.fontSharedMaterial = ApprovedUiLayout.Font.material;
            // Reserve the selector above Start without colliding with portrait name/ad controls.
            if (height >= width)
            {
                var nameBox = (float[])variant.Element("home-name").rect.Clone();
                nameBox[1] -= 90;
                ApprovedUiLayout.Place((RectTransform)home.NameInput.transform, nameBox, variant, width, height, unit);
                var adBox = (float[])variant.Element("home-ad").rect.Clone();
                adBox[1] -= 90;
                ApprovedUiLayout.Place((RectTransform)RewardButton.transform, adBox, variant, width, height, unit);
                if (labels.TryGetValue("home-ad-label", out var adLabel))
                {
                    var labelBox = (float[])variant.Text("home-ad-label").rect.Clone();
                    labelBox[1] -= 90;
                    ApprovedUiLayout.Place(adLabel.rectTransform, labelBox, variant, width, height, unit);
                }
            }
            RefreshValues();
        }

        private void LateUpdate()
        {
            if (home == null) return;
            RefreshVisibility();
            RefreshValues();
        }

        private void SetCounter(TextMeshProUGUI label, string value)
        {
            // TMP centers the live value within its fixed card bounds.
            label.text = value;
        }

        internal void RefreshValues()
        {
            if (labels.TryGetValue("home-score-value", out var score))
                SetCounter(score, home.SessionScore.ToString("0.#", UiTextCatalog.NumberCulture(variantId.EndsWith("-ru") ? "ru" : "en")));
            if (labels.TryGetValue("home-kills-value", out var kills))
                SetCounter(kills, home.SessionKills.ToString(CultureInfo.InvariantCulture));
        }
    }
}
