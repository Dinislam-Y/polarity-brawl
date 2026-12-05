using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class FriendlyPauseSelectableFeedback : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler,
        IPointerDownHandler, IPointerUpHandler
    {
        [SerializeField] private RectTransform visualRoot;
        [SerializeField] private Graphic glow;
        [SerializeField] private Graphic structuralOutline;
        [SerializeField] private Graphic shadow;
        [SerializeField] private Graphic tintTarget;
        [SerializeField] private float selectedScale = 1.025f;
        [SerializeField] private float highlightedTintMultiplier = 1.14f;
        [SerializeField] private float pressedTintMultiplier = 0.9f;
        [SerializeField] private float hoverLiftPixels = 2f;
        [SerializeField] private float pressedTravelPixels = 3f;
        [SerializeField] private float transitionSeconds = 0.075f;
        [SerializeField] private float disabledSaturation = 0.35f;
        [SerializeField] private float disabledAlpha = 0.55f;
        [SerializeField] private bool preserveSpriteOpacity;

        private bool pointerInside;
        private bool selected;
        private bool pressed;
        private bool reducedMotion;
        private Selectable selectable;
        private Slider slider;
        private UiInteractionAudioPlayer audioPlayer;
        private CanvasGroup canvasGroup;
        private Color baseTint;
        private bool hasBaseTint;
        private Color baseStructuralOutlineColor;
        private bool hasBaseStructuralOutlineColor;
        private Color baseShadowColor;
        private bool hasBaseShadowColor;
        private float baseCanvasAlpha = 1f;
        private bool hasBaseCanvasAlpha;
        private bool lastInteractable = true;
        private bool canTranslateVisual;
        private float interactionCanvasScale = 1f;
        private Vector2 baseVisualPosition;
        private Vector2 targetVisualPosition;
        private Vector2 baseShadowPosition;
        private Vector2 targetShadowPosition;

        public bool ReducedMotion => reducedMotion;
        public bool HasSelectionFeedback => visualRoot != null &&
                                            (selectedScale > 1f || glow != null || tintTarget != null ||
                                             structuralOutline != null || shadow != null);
        public bool HasLayeredButtonFeedback => structuralOutline != null && shadow != null;

        private void Awake()
        {
            selectable = GetComponent<Selectable>();
            slider = selectable as Slider;
            if (slider != null) audioPlayer = GetComponentInParent<UiInteractionAudioPlayer>();
            EnsureCanvasGroup();
            CaptureBaseTint();
            CaptureLayerPresentation();
            CaptureVisualPosition();
            CaptureShadowPosition();
            lastInteractable = IsInteractable();
        }

        public void Configure(RectTransform targetRoot, Graphic glowGraphic,
            Graphic targetTint = null, float targetHighlightMultiplier = 1.14f,
            Graphic targetStructuralOutline = null,
            Graphic targetShadow = null, float targetPressedTintMultiplier = 0.9f)
        {
            visualRoot = targetRoot;
            glow = glowGraphic;
            tintTarget = targetTint;
            structuralOutline = targetStructuralOutline;
            shadow = targetShadow;
            highlightedTintMultiplier = Mathf.Clamp(targetHighlightMultiplier, 1f, 1.35f);
            pressedTintMultiplier = Mathf.Clamp(targetPressedTintMultiplier, 0.85f, 1f);
            selectable = GetComponent<Selectable>();
            slider = selectable as Slider;
            EnsureCanvasGroup();
            CaptureVisualPosition();
            CaptureShadowPosition();
            hasBaseTint = false;
            hasBaseStructuralOutlineColor = false;
            hasBaseShadowColor = false;
            CaptureBaseTint();
            CaptureLayerPresentation();
            if (Application.isPlaying) ApplyState();
            else ResetPresentation();
        }

        public void SetReducedMotion(bool value)
        {
            reducedMotion = value;
            if (Application.isPlaying) ApplyState();
            else ResetPresentation();
        }

        public void SetInteractionCanvasScale(float canvasScale)
        {
            interactionCanvasScale = Mathf.Max(0.0001f, canvasScale);
            CaptureVisualPosition();
            CaptureShadowPosition();
            if (Application.isPlaying) ApplyState();
        }

        public void SetBaseTint(Color color)
        {
            if (tintTarget == null) return;
            baseTint = color;
            hasBaseTint = true;
            tintTarget.color = color;
            if (Application.isPlaying) ApplyState();
        }

        public void ValidateOrThrow()
        {
            EnsureCanvasGroup();
            if (GetComponent<Selectable>() == null)
                throw new System.InvalidOperationException(name + " focus feedback requires a Selectable.");
            if (!HasSelectionFeedback)
                throw new System.InvalidOperationException(name + " has no ring-free selection feedback.");
            if (selectedScale < 1f || selectedScale > 1.1f)
                throw new System.InvalidOperationException(name + " focus scale is outside the safe presentation range.");
            if (highlightedTintMultiplier < 1f || highlightedTintMultiplier > 1.35f ||
                pressedTintMultiplier < 0.85f || pressedTintMultiplier > 1f ||
                hoverLiftPixels < 0f || hoverLiftPixels > 4f ||
                pressedTravelPixels < 0f || pressedTravelPixels > 5f ||
                transitionSeconds < 0.06f || transitionSeconds > 0.09f ||
                disabledSaturation < 0f || disabledSaturation > 1f ||
                disabledAlpha <= 0f || disabledAlpha >= 1f || canvasGroup == null)
                throw new System.InvalidOperationException(name + " interaction-state presentation is incomplete.");
        }

        private void OnEnable()
        {
            pointerInside = false;
            selected = false;
            pressed = false;
            CaptureVisualPosition();
            lastInteractable = IsInteractable();
            ApplyState();
        }

        private void LateUpdate()
        {
            if (canTranslateVisual && visualRoot != null)
            {
                var duration = Mathf.Max(0.001f, transitionSeconds);
                var blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f / duration);
                visualRoot.anchoredPosition = Vector2.Lerp(
                    visualRoot.anchoredPosition, targetVisualPosition, blend);
            }
            if (shadow != null)
            {
                var duration = Mathf.Max(0.001f, transitionSeconds);
                var blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f / duration);
                var shadowRect = shadow.transform as RectTransform;
                if (shadowRect != null)
                    shadowRect.anchoredPosition = Vector2.Lerp(
                        shadowRect.anchoredPosition, targetShadowPosition, blend);
            }
            var interactable = IsInteractable();
            if (interactable == lastInteractable) return;
            lastInteractable = interactable;
            ApplyState();
        }

        private void OnDisable()
        {
            ResetPresentation();
        }

        private void ResetPresentation()
        {
            if (visualRoot != null) visualRoot.localScale = Vector3.one;
            if (canTranslateVisual && visualRoot != null)
                visualRoot.anchoredPosition = baseVisualPosition;
            if (tintTarget != null && hasBaseTint) tintTarget.color = baseTint;
            if (structuralOutline != null && hasBaseStructuralOutlineColor)
                structuralOutline.color = baseStructuralOutlineColor;
            if (shadow != null)
            {
                if (hasBaseShadowColor) shadow.color = baseShadowColor;
                var shadowRect = shadow.transform as RectTransform;
                if (shadowRect != null) shadowRect.anchoredPosition = baseShadowPosition;
            }
            if (canvasGroup != null && hasBaseCanvasAlpha) canvasGroup.alpha = baseCanvasAlpha;
            if (glow != null) glow.color = WithAlpha(glow.color, 0f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            pointerInside = true;
            ApplyState();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            pointerInside = false;
            pressed = false;
            ApplyState();
        }

        public void OnSelect(BaseEventData eventData)
        {
            selected = true;
            ApplyState();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            selected = false;
            ApplyState();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            pressed = true;
            if (eventData.button == PointerEventData.InputButton.Left &&
                slider != null && slider.IsInteractable() &&
                GetComponentInParent<FriendlyPauseMenuController>(true) == null &&
                GetComponentInParent<HomeSurfaceView>(true) == null)
                audioPlayer?.PlayClick();
            ApplyState();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            pressed = false;
            ApplyState();
        }

        private void ApplyState()
        {
            EnsureCanvasGroup();
            var interactable = IsInteractable();
            lastInteractable = interactable;
            var highlighted = interactable && (pointerInside || selected);
            if (visualRoot != null)
                visualRoot.localScale = Vector3.one * (reducedMotion
                    ? 1f
                    : interactable && pressed ? 0.985f : highlighted ? selectedScale : 1f);
            targetVisualPosition = !canTranslateVisual || reducedMotion
                ? baseVisualPosition
                : interactable && pressed
                    ? baseVisualPosition + Vector2.down * (pressedTravelPixels / interactionCanvasScale)
                    : highlighted
                        ? baseVisualPosition + Vector2.up * (hoverLiftPixels / interactionCanvasScale)
                        : baseVisualPosition;
            if (glow != null)
                glow.color = WithAlpha(glow.color, highlighted ? 0.18f : 0f);
            if (structuralOutline != null)
            {
                CaptureLayerPresentation();
                structuralOutline.color = !interactable
                    ? WithAlpha(baseStructuralOutlineColor, baseStructuralOutlineColor.a * 0.62f)
                    : pressed
                        ? MultiplyRgb(baseStructuralOutlineColor, 0.68f)
                        : highlighted
                            ? MultiplyRgb(baseStructuralOutlineColor, 0.8f)
                            : baseStructuralOutlineColor;
            }
            if (shadow != null)
            {
                CaptureLayerPresentation();
                shadow.color = !interactable
                    ? WithAlpha(baseShadowColor, baseShadowColor.a * 0.2f)
                    : pressed
                        ? WithAlpha(baseShadowColor, baseShadowColor.a * 0.56f)
                        : baseShadowColor;
                targetShadowPosition = reducedMotion || !interactable || !pressed
                    ? baseShadowPosition
                    : new Vector2(baseShadowPosition.x,
                        Mathf.Sign(Mathf.Approximately(baseShadowPosition.y, 0f)
                            ? -1f
                            : baseShadowPosition.y) * (2f / interactionCanvasScale));
            }
            if (tintTarget != null)
            {
                CaptureBaseTint();
                tintTarget.color = !interactable
                    ? preserveSpriteOpacity ? MultiplyRgb(baseTint, 0.72f) : WithSaturation(baseTint, disabledSaturation)
                    : pressed
                    ? MultiplyRgb(baseTint, pressedTintMultiplier)
                    : highlighted ? MultiplyRgb(baseTint, highlightedTintMultiplier) : baseTint;
            }
            if (canvasGroup != null)
                canvasGroup.alpha = interactable || preserveSpriteOpacity ? baseCanvasAlpha : baseCanvasAlpha * disabledAlpha;
        }

        private bool IsInteractable()
        {
            if (selectable == null) selectable = GetComponent<Selectable>();
            return selectable == null || selectable.IsInteractable();
        }

        private void EnsureCanvasGroup()
        {
            if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();
            if (hasBaseCanvasAlpha) return;
            baseCanvasAlpha = 1f;
            hasBaseCanvasAlpha = true;
        }

        private void CaptureBaseTint()
        {
            if (tintTarget == null || hasBaseTint) return;
            baseTint = tintTarget.color;
            hasBaseTint = true;
        }

        private void CaptureVisualPosition()
        {
            canTranslateVisual = visualRoot != null &&
                                 (visualRoot != transform || GetComponent<Button>() != null);
            if (!canTranslateVisual) return;
            baseVisualPosition = visualRoot.anchoredPosition;
            targetVisualPosition = baseVisualPosition;
        }

        private void CaptureShadowPosition()
        {
            if (shadow == null) return;
            var shadowRect = shadow.transform as RectTransform;
            if (shadowRect == null) return;
            baseShadowPosition = shadowRect.anchoredPosition;
            targetShadowPosition = baseShadowPosition;
        }

        private void CaptureLayerPresentation()
        {
            if (structuralOutline != null && !hasBaseStructuralOutlineColor)
            {
                baseStructuralOutlineColor = structuralOutline.color;
                hasBaseStructuralOutlineColor = true;
            }
            if (shadow != null && !hasBaseShadowColor)
            {
                baseShadowColor = shadow.color;
                hasBaseShadowColor = true;
            }
        }

        private static Color MultiplyRgb(Color color, float multiplier)
        {
            return new Color(
                Mathf.Clamp01(color.r * multiplier),
                Mathf.Clamp01(color.g * multiplier),
                Mathf.Clamp01(color.b * multiplier),
                color.a);
        }

        private static Color WithSaturation(Color color, float saturation)
        {
            var luminance = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
            return new Color(
                Mathf.Lerp(luminance, color.r, saturation),
                Mathf.Lerp(luminance, color.g, saturation),
                Mathf.Lerp(luminance, color.b, saturation),
                color.a);
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
