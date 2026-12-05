using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    internal sealed class ApprovedGenericResultPresentation : MonoBehaviour
    {
        private GameplayHudPresenter owner;
        private RectTransform root, card;
        private RawImage backdrop;
        private Texture2D backdropTexture;
        private Text title, scoreLabel, scoreValue, levelValue;
        private Button primary, secondary;
        private bool initialized;

        internal void Initialize(GameplayHudPresenter presenter)
        {
            if (initialized) return;
            owner = presenter;
            root = owner.ResultPanel == null ? null : owner.ResultPanel.transform as RectTransform;
            if (root == null) throw new InvalidOperationException("Generic result root is missing.");

            var shield = root.GetComponent<Image>();
            if (shield != null)
            {
                shield.sprite = null;
                shield.color = Color.clear;
                shield.raycastTarget = true;
                foreach (var shadow in shield.GetComponents<Shadow>()) shadow.enabled = false;
            }

            backdrop = EnsureBackdrop(root, "ApprovedResultBackdrop");
            card = EnsureCard(root, "ApprovedResultCard");
            title = FindText(root, "ResultTitle");
            scoreLabel = FindText(root, "ResultScoreLabel");
            scoreValue = owner.ResultScoreValue;
            levelValue = owner.ResultLevelValue;
            primary = owner.ResultRestartButton;
            secondary = owner.ResultResumeButton;
            if (title == null || scoreLabel == null || scoreValue == null || levelValue == null ||
                primary == null || secondary == null)
                throw new InvalidOperationException("Generic result content is incomplete.");

            Reparent(title.transform, card);
            Reparent(scoreLabel.transform, card);
            Reparent(scoreValue.transform, card);
            Reparent(levelValue.transform, card);
            Reparent(primary.transform, card);
            Reparent(secondary.transform, card);
            DisableDirectLegacyDecoration(root, card, backdrop.rectTransform);

            ApprovedWindowChrome.SkinButton(primary, ApprovedActionKind.Primary);
            ApprovedWindowChrome.SkinButton(secondary, ApprovedActionKind.Secondary);
            initialized = true;
        }

        internal void CaptureBackdrop()
        {
            if (!initialized) Initialize(GetComponentInParent<GameplayHudPresenter>());
            ReplaceBackdropTexture(CaptureLiveBackdrop());
        }

        internal void Apply(float cssWidth, float cssHeight, float logicalPerCss)
        {
            if (!initialized) Initialize(GetComponentInParent<GameplayHudPresenter>());
            var landscape = cssWidth > cssHeight;
            var shortLandscape = landscape && cssHeight < 500f;
            var phone = !landscape && cssWidth < 700f;
            var tablet = !landscape && !phone;
            var margin = phone || shortLandscape ? 12f : 24f;
            var widthTarget = shortLandscape ? 700f : tablet ? 620f : landscape ? 540f : cssWidth;
            var cardWidthCss = Mathf.Min(phone ? cssWidth - margin * 2f : widthTarget,
                cssWidth - margin * 2f);
            var maxHeight = Mathf.Max(300f, cssHeight - margin * 2f);
            var cardHeightCss = shortLandscape
                ? maxHeight
                : Mathf.Min(phone ? 474f : tablet ? 520f : landscape ? 430f : 480f, maxHeight);
            ApprovedWindowChrome.SetCentered(card,
                cardWidthCss * logicalPerCss, cardHeightCss * logicalPerCss);

            var inner = (phone ? 18f : 28f) * logicalPerCss;
            var contentWidth = Mathf.Max(1f, card.rect.width - inner * 2f);
            var titleTop = shortLandscape ? 16f : phone ? 22f : 26f;
            var titleHeight = shortLandscape ? 44f : phone ? 52f : 58f;
            var scoreTop = shortLandscape ? 70f : phone ? 92f : 102f;
            var scoreHeight = shortLandscape ? 24f : 30f;
            var valueTop = shortLandscape ? 94f : phone ? 124f : 134f;
            var valueHeight = shortLandscape ? 50f : 66f;
            var levelTop = shortLandscape ? 146f : phone ? 198f : 208f;
            var levelHeight = shortLandscape ? 38f : 46f;
            ApprovedWindowChrome.SetTop((RectTransform)title.transform,
                titleTop * logicalPerCss, contentWidth, titleHeight * logicalPerCss);
            ApprovedWindowChrome.SetTop((RectTransform)scoreLabel.transform,
                scoreTop * logicalPerCss, contentWidth, scoreHeight * logicalPerCss);
            ApprovedWindowChrome.SetTop((RectTransform)scoreValue.transform,
                valueTop * logicalPerCss, contentWidth, valueHeight * logicalPerCss);
            ApprovedWindowChrome.SetTop((RectTransform)levelValue.transform,
                levelTop * logicalPerCss, contentWidth, levelHeight * logicalPerCss);

            var buttonHeightCss = shortLandscape ? 54f : phone ? 58f : 62f;
            var buttonHeight = buttonHeightCss * logicalPerCss;
            ApprovedWindowChrome.SetBottom((RectTransform)secondary.transform,
                (shortLandscape ? 18f : 24f) * logicalPerCss, contentWidth, buttonHeight);
            ApprovedWindowChrome.SetBottom((RectTransform)primary.transform,
                (shortLandscape ? 84f : 24f + (phone ? 70f : 76f)) * logicalPerCss,
                contentWidth, buttonHeight);

            ApprovedWindowChrome.StyleText(title, ApprovedWindowChrome.Navy,
                shortLandscape ? 28f : phone ? 30f : 36f, 22f, logicalPerCss, TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StyleText(scoreLabel, ApprovedWindowChrome.MutedNavy,
                shortLandscape ? 14f : phone ? 15f : 17f, 12f, logicalPerCss, TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StyleText(scoreValue, ApprovedWindowChrome.Navy,
                shortLandscape ? 34f : phone ? 40f : 46f, 28f, logicalPerCss, TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StyleText(levelValue, new Color32(32, 151, 196, 255),
                shortLandscape ? 20f : phone ? 22f : 25f, 17f, logicalPerCss, TextAnchor.MiddleCenter);
            StyleButtonLabel(primary, shortLandscape ? 17f : phone ? 18f : 20f,
                logicalPerCss, Color.white);
            StyleButtonLabel(secondary, shortLandscape ? 16f : phone ? 17f : 19f,
                logicalPerCss, ApprovedWindowChrome.Navy);
        }
        private void OnDestroy()
        {
            if (backdropTexture != null) Destroy(backdropTexture);
        }

        private void ReplaceBackdropTexture(Texture2D value)
        {
            if (value == null) return;
            if (backdropTexture != null) Destroy(backdropTexture);
            backdropTexture = value;
            backdrop.texture = value;
            backdrop.color = Color.white;
        }

        private static Texture2D CaptureLiveBackdrop()
        {
            var camera = ResolveGameplayCamera();
            if (camera == null) return null;
            var capture = ApprovedModalBackdrop.Capture(camera);
            if (capture != null) ApprovedModalBackdrop.BlurAndDim(capture, 6);
            return capture;
        }

        internal static Camera ResolveGameplayCamera()
        {
            var main = Camera.main;
            if (ValidGameCamera(main)) return main;
            return UnityEngine.Object.FindObjectsByType<Camera>(
                    FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(ValidGameCamera)
                .OrderByDescending(camera => camera.depth)
                .FirstOrDefault();
        }

        private static bool ValidGameCamera(Camera camera) =>
            camera != null && camera.isActiveAndEnabled && camera.cameraType == CameraType.Game &&
            camera.targetTexture == null;

        private static RawImage EnsureBackdrop(RectTransform parent, string name)
        {
            var existing = parent.Find(name) as RectTransform;
            if (existing == null)
            {
                existing = ApprovedUiLayout.Root(name, parent);
                ApprovedUiLayout.Stretch(existing);
            }
            var image = existing.GetComponent<RawImage>() ?? existing.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.color = new Color32(49, 69, 89, 255);
            existing.SetAsFirstSibling();
            return image;
        }

        private static RectTransform EnsureCard(RectTransform parent, string name)
        {
            var existing = parent.Find(name) as RectTransform;
            if (existing == null) existing = ApprovedUiLayout.Root(name, parent);
            var image = existing.GetComponent<Image>() ?? existing.gameObject.AddComponent<Image>();
            ApprovedWindowChrome.SkinPanel(image);
            existing.SetAsLastSibling();
            return existing;
        }

        private static void DisableDirectLegacyDecoration(RectTransform root,
            params RectTransform[] keep)
        {
            foreach (Transform child in root)
            {
                if (keep.Any(item => item == child)) continue;
                if (child.name == "WarmCardHighlight" || child.name == "WarmCardOutline")
                    child.gameObject.SetActive(false);
            }
        }

        private static Text FindText(Transform root, string name) =>
            root.GetComponentsInChildren<Text>(true)
                .FirstOrDefault(value => value.name == name);

        private static void Reparent(Transform child, Transform parent)
        {
            if (child != null && child.parent != parent) child.SetParent(parent, false);
        }

        private static void StyleButtonLabel(Button button, float cssSize,
            float logicalPerCss, Color color)
        {
            var label = button.GetComponentInChildren<Text>(true);
            ApprovedWindowChrome.StyleText(label, color, cssSize, 12f, logicalPerCss,
                TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StretchLabel(label.rectTransform, 14f * logicalPerCss);
        }
    }
    [DisallowMultipleComponent]
    internal sealed class ApprovedGhostResultPresentation : MonoBehaviour
    {
        private RectTransform root, card;
        private RawImage backdrop;
        private Texture2D backdropTexture;
        private Text title, summary, best;
        private Button primary, secondary;
        private bool initialized;

        internal void Initialize(RectTransform resultRoot, RectTransform resultCard,
            Text resultTitle, Text resultSummary, Text personalBest,
            Button playAgain, Button home)
        {
            if (initialized) return;
            root = resultRoot;
            card = resultCard;
            title = resultTitle;
            summary = resultSummary;
            best = personalBest;
            primary = playAgain;
            secondary = home;
            if (root == null || card == null || title == null || summary == null || best == null ||
                primary == null || secondary == null)
                throw new InvalidOperationException("Ghost result presentation is incomplete.");

            var shield = root.GetComponent<Image>();
            if (shield != null)
            {
                shield.sprite = null;
                shield.color = Color.clear;
                shield.raycastTarget = true;
                foreach (var shadow in shield.GetComponents<Shadow>()) shadow.enabled = false;
            }
            backdrop = EnsureBackdrop(root);
            ApprovedWindowChrome.SkinPanel(card.GetComponent<Image>());
            foreach (var childName in new[] { "WarmCardHighlight", "WarmCardOutline" })
            {
                var child = card.Find(childName);
                if (child != null) child.gameObject.SetActive(false);
            }

            ApprovedWindowChrome.SkinButton(primary, ApprovedActionKind.Primary);
            ApprovedWindowChrome.SkinButton(secondary, ApprovedActionKind.Secondary);
            initialized = true;
        }

        internal void CaptureBackdrop()
        {
            var camera = ApprovedGenericResultPresentation.ResolveGameplayCamera();
            if (camera == null) return;
            var capture = ApprovedModalBackdrop.Capture(camera);
            if (capture == null) return;
            ApprovedModalBackdrop.BlurAndDim(capture, 6);
            if (backdropTexture != null) Destroy(backdropTexture);
            backdropTexture = capture;
            backdrop.texture = capture;
            backdrop.color = Color.white;
        }

        internal void Apply(float cssWidth, float cssHeight, float logicalPerCss)
        {
            if (!initialized) return;
            var landscape = cssWidth > cssHeight;
            var shortLandscape = landscape && cssHeight < 500f;
            var phone = !landscape && cssWidth < 700f;
            var tablet = !landscape && !phone;
            var margin = phone || shortLandscape ? 12f : 24f;
            var widthTarget = shortLandscape ? 700f : tablet ? 620f : landscape ? 550f : cssWidth;
            var widthCss = Mathf.Min(phone ? cssWidth - margin * 2f : widthTarget,
                cssWidth - margin * 2f);
            var heightCss = shortLandscape
                ? cssHeight - margin * 2f
                : Mathf.Min(phone ? 520f : tablet ? 560f : landscape ? 500f : 540f,
                    cssHeight - margin * 2f);
            var cardWidth = widthCss * logicalPerCss;
            var cardHeight = Mathf.Max(160f * logicalPerCss, heightCss * logicalPerCss);
            ApprovedWindowChrome.SetCentered(card, cardWidth, cardHeight);

            // Sliced sprite borders are measured in scaled pixels while these insets are
            // CSS-scaled. Normalize the slice multiplier to CSS so the panel silhouette and
            // action borders keep the intended proportions at every canvas scale factor.
            var sliceMultiplier = 1f / Mathf.Max(.0001f, logicalPerCss);
            var cardImage = card.GetComponent<Image>();
            if (cardImage != null) cardImage.pixelsPerUnitMultiplier = sliceMultiplier;
            foreach (var action in new[] { primary, secondary })
            {
                var face = action == null ? null : action.targetGraphic as Image;
                if (face == null && action != null)
                    face = action.transform.Find("ApprovedWindowFace")?.GetComponent<Image>();
                if (face != null) face.pixelsPerUnitMultiplier = sliceMultiplier;
            }

            // Lay out against the card box just computed above rather than card.rect, which
            // can still hold the previous viewport's size during a late-frame resize.
            var inset = (phone ? 28f : 40f) * logicalPerCss;
            var contentWidth = Mathf.Max(1f, cardWidth - inset * 2f);
            var padTop = (shortLandscape ? 28f : phone ? 30f : 34f) * logicalPerCss;
            var padBottom = (shortLandscape ? 28f : 30f) * logicalPerCss;
            var stackGap = (shortLandscape ? 12f : 16f) * logicalPerCss;
            var titleHeight = (shortLandscape ? 40f : phone ? 50f : 56f) * logicalPerCss;
            var bestHeight = (shortLandscape ? 30f : 40f) * logicalPerCss;
            var buttonHeight = (shortLandscape ? 48f : phone ? 56f : 60f) * logicalPerCss;
            var buttonGap = 12f * logicalPerCss;

            var actionsTop = cardHeight - padBottom - buttonHeight * 2f - buttonGap;
            var bestTop = actionsTop - stackGap - bestHeight;
            var summaryTop = padTop + titleHeight + stackGap;
            var summaryHeight = Mathf.Max(24f * logicalPerCss,
                bestTop - stackGap - summaryTop);
            ApprovedWindowChrome.SetTop((RectTransform)title.transform,
                padTop, contentWidth, titleHeight);
            ApprovedWindowChrome.SetTop((RectTransform)summary.transform,
                summaryTop, contentWidth, summaryHeight);
            ApprovedWindowChrome.SetTop((RectTransform)best.transform,
                bestTop, contentWidth, bestHeight);

            ApprovedWindowChrome.SetBottom((RectTransform)secondary.transform,
                padBottom, contentWidth, buttonHeight);
            ApprovedWindowChrome.SetBottom((RectTransform)primary.transform,
                padBottom + buttonHeight + buttonGap, contentWidth, buttonHeight);

            ApprovedWindowChrome.StyleText(title, ApprovedWindowChrome.Navy,
                shortLandscape ? 28f : phone ? 30f : 36f, 22f, logicalPerCss, TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StyleText(summary, ApprovedWindowChrome.Navy,
                shortLandscape ? 14f : phone ? 16f : 18f, 12f, logicalPerCss, TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StyleText(best, new Color32(32, 151, 196, 255),
                shortLandscape ? 16f : phone ? 17f : 19f, 13f, logicalPerCss, TextAnchor.MiddleCenter);
            StyleButton(primary, shortLandscape ? 17f : phone ? 18f : 20f,
                logicalPerCss, Color.white);
            StyleButton(secondary, shortLandscape ? 16f : phone ? 17f : 19f,
                logicalPerCss, ApprovedWindowChrome.Navy);

            // The responsive layout above owns the authored button positions. Selection
            // feedback caches those positions as its movement base, so refresh that cache
            // only after the new viewport geometry is final. Otherwise the first focus
            // transition after resize can interpolate back toward the previous viewport.
            var interactionCanvasScale = 1f / Mathf.Max(.0001f, logicalPerCss);
            foreach (var button in new[] { primary, secondary })
                button?.GetComponent<FriendlyPauseSelectableFeedback>()
                    ?.SetInteractionCanvasScale(interactionCanvasScale);
        }

        private static RawImage EnsureBackdrop(RectTransform root)
        {
            var rect = root.Find("ApprovedGhostResultBackdrop") as RectTransform;
            if (rect == null)
            {
                rect = ApprovedUiLayout.Root("ApprovedGhostResultBackdrop", root);
                ApprovedUiLayout.Stretch(rect);
            }
            var image = rect.GetComponent<RawImage>() ?? rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.color = new Color32(49, 69, 89, 255);
            rect.SetAsFirstSibling();
            return image;
        }
        private static void StyleButton(Button button, float cssSize,
            float logicalPerCss, Color color)
        {
            var label = button.GetComponentInChildren<Text>(true);
            ApprovedWindowChrome.StyleText(label, color, cssSize, 12f, logicalPerCss,
                TextAnchor.MiddleCenter);
            ApprovedWindowChrome.StretchLabel(label.rectTransform, 14f * logicalPerCss);
        }

        private void OnDestroy()
        {
            if (backdropTexture != null) Destroy(backdropTexture);
        }
    }
}
