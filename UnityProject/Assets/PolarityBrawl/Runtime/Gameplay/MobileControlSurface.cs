using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class MobileControlSurface : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IPointerUpHandler, ICancelHandler
    {
        // Saved prefab geometry uses the landscape profile. Runtime converts the selected CSS-pixel
        // profile to Canvas logical units so a tablet does not inflate the control with CanvasScaler.
        public const float TouchTargetSize = 160f;
        public const float BaseSize = 112f;
        public const float HandleSize = 48f;
        public const float HoldRingSize = 124f;
        public const float LandscapeTravelSize = 30f;
        public const float PhonePortraitTouchTargetSize = 160f;
        public const float PhonePortraitBaseSize = 120f;
        public const float PhonePortraitHandleSize = 50f;
        public const float PhonePortraitRingSize = 132f;
        public const float PhonePortraitTravelSize = 32f;
        public const float TabletPortraitTouchTargetSize = 240f;
        public const float TabletPortraitBaseSize = 176f;
        public const float TabletPortraitHandleSize = 72f;
        public const float TabletPortraitRingSize = 196f;
        public const float TabletPortraitTravelSize = 48f;
        public const float CompletionPulseSeconds = 0.12f;
        public static readonly Vector2 PortraitCenter = new Vector2(80f, 88f);
        public static readonly Vector2 TabletPortraitCenter = new Vector2(128f, 128f);
        public static readonly Vector2 LandscapeCenter = new Vector2(88f, 88f);
        private static readonly Color32 Cyan = new Color32(32, 185, 221, 255);
        private static readonly Color32 WarmYellow = new Color32(246, 201, 90, 255);

        [SerializeField] private GameObject mobileRoot;
        [SerializeField] private Canvas canvas;
        [SerializeField] private RectTransform joystickTouchTarget;
        [SerializeField] private RectTransform joystickBase;
        [SerializeField] private RectTransform joystickHandle;
        [SerializeField] private Image joystickHandleImage;
        [SerializeField] private Image holdProgressRing;
        [SerializeField] private Image contactProgressRing;

        private readonly MobilePointerOwnership ownership = new MobilePointerOwnership();
        private readonly ContactBoostGesture boostGesture = new ContactBoostGesture();
        private bool mobileMode;
        private bool gameplayActive;
        private Vector2 intent;
        private Vector2 pointerScreenPosition;
        private float pressure;
        private float maximumPossiblePressure;
        private float completionPulseRemaining;
        private bool boostActive;
        private bool hasAppliedLayout;
        private Vector2Int appliedScreenSize;
        private Rect appliedSafeArea;
        private float appliedDevicePixelRatio;
        private float appliedTravelLogical = LandscapeTravelSize;
        private float appliedTouchTargetCss = TouchTargetSize;
        private float appliedBaseCss = BaseSize;
        private float appliedHandleCss = HandleSize;
        private float appliedRingCss = HoldRingSize;
        private float appliedTravelCss = LandscapeTravelSize;
        private Vector2 appliedCenterCss = LandscapeCenter;
        private int layoutApplyCount;
        private Vector2 contactOriginScreen;
        private JoystickOutline outline;

        public int PointerId => ownership.PointerId;
        public MobilePointerRegion PointerRegion => ownership.Region;
        public bool HasPointerOwner => ownership.HasOwner;
        public Vector2 Intent => intent;
        public Vector2 PointerScreenPosition => pointerScreenPosition;
        public float HoldProgress01 => boostGesture.HoldProgress01;
        public float PressureProgress01 => boostGesture.PressureProgress01;
        public float DisplayedProgress01 => completionPulseRemaining > 0f ? 1f : boostGesture.Progress01;
        public bool BoostRequested => ownership.HasOwner && boostGesture.FiredForContact;
        public bool BoostVisualActive => boostActive;
        public RectTransform JoystickTouchTarget => joystickTouchTarget;
        public RectTransform JoystickBase => joystickBase;
        public RectTransform JoystickHandle => joystickHandle;
        public Image JoystickHandleImage => joystickHandleImage;
        public Image HoldProgressRing => holdProgressRing;
        public Image ContactProgressRing => contactProgressRing;
        public int LayoutApplyCount => layoutApplyCount;
        public float AppliedTouchTargetCss => appliedTouchTargetCss;
        public float AppliedBaseCss => appliedBaseCss;
        public float AppliedHandleCss => appliedHandleCss;
        public float AppliedRingCss => appliedRingCss;
        public float AppliedTravelCss => appliedTravelCss;
        public Vector2 AppliedCenterCss => appliedCenterCss;

        private bool AcceptsInput => mobileMode && gameplayActive && mobileRoot != null && mobileRoot.activeInHierarchy;

        private void OnDisable()
        {
            ResetInput();
        }

        public void Configure(
            GameObject root,
            Canvas targetCanvas,
            RectTransform touchTarget,
            RectTransform baseRect,
            RectTransform handleRect,
            Image progressRing,
            Image freeZoneProgressRing)
        {
            mobileRoot = root;
            canvas = targetCanvas;
            joystickTouchTarget = touchTarget;
            joystickBase = baseRect;
            joystickHandle = handleRect;
            joystickHandleImage = handleRect == null ? null : handleRect.GetComponent<Image>();
            holdProgressRing = progressRing;
            contactProgressRing = freeZoneProgressRing;
            hasAppliedLayout = false;
            ResetInput();
        }

        public void SetMobileMode(bool active)
        {
            if (mobileMode == active)
            {
                UpdateRootVisibility();
                return;
            }

            mobileMode = active;
            ResetInput();
            UpdateRootVisibility();
        }

        public void SetGameplayActive(bool active)
        {
            if (gameplayActive == active)
            {
                UpdateRootVisibility();
                return;
            }

            gameplayActive = active;
            if (!active) ResetInput();
            UpdateRootVisibility();
        }

        public void ApplyLayout(int width, int height)
        {
            var safeArea = Screen.safeArea;
            if (safeArea.width <= 0f || safeArea.height <= 0f ||
                width != Screen.width || height != Screen.height)
                safeArea = new Rect(0f, 0f, width, height);
            ApplyLayout(width, height, safeArea);
        }

        public void ApplyLayout(int width, int height, Rect safeAreaPixels)
        {
            if (joystickTouchTarget == null) return;
            if (width <= 0 || height <= 0) return;
            if (safeAreaPixels.width <= 0f || safeAreaPixels.height <= 0f)
                safeAreaPixels = new Rect(0f, 0f, width, height);
            var devicePixelRatio = GameplayHudPresenter.BrowserDevicePixelRatio();
            var screenSize = new Vector2Int(width, height);
            if (hasAppliedLayout && screenSize == appliedScreenSize && safeAreaPixels == appliedSafeArea &&
                Mathf.Approximately(devicePixelRatio, appliedDevicePixelRatio)) return;
            if (hasAppliedLayout)
            {
                // Orientation changes invalidate screen-space ownership. A fresh contact is required; this
                // deterministic reset also covers safe-area and browser pixel-ratio changes.
                ResetInput();
            }
            hasAppliedLayout = true;
            appliedScreenSize = screenSize;
            appliedSafeArea = safeAreaPixels;
            appliedDevicePixelRatio = devicePixelRatio;
            layoutApplyCount++;

            var safeWidthCss = safeAreaPixels.width / devicePixelRatio;
            var safeHeightCss = safeAreaPixels.height / devicePixelRatio;
            // The portrait canvas, not the host/physical display, owns control geometry.
            var baseCss = Mathf.Min(safeWidthCss, safeHeightCss) * .36f;
            var handleCss = baseCss * .42f;
            var ringCss = baseCss;
            var touchTargetCss = Mathf.Max(44f, baseCss);
            var travelCss = (baseCss - handleCss) * .5f;
            var centerCss = Vector2.one * (baseCss * .5f + 16f);

            var fallbackScale = Mathf.Min(1f,
                Mathf.Min(safeWidthCss / Mathf.Max(1f, touchTargetCss),
                    safeHeightCss / Mathf.Max(1f, touchTargetCss)));
            touchTargetCss *= fallbackScale;
            baseCss *= fallbackScale;
            handleCss *= fallbackScale;
            ringCss *= fallbackScale;
            travelCss *= fallbackScale;
            centerCss *= fallbackScale;
            var targetRadiusCss = touchTargetCss * 0.5f;
            centerCss.x = Mathf.Clamp(centerCss.x, targetRadiusCss,
                Mathf.Max(targetRadiusCss, safeWidthCss - targetRadiusCss));
            centerCss.y = Mathf.Clamp(centerCss.y, targetRadiusCss,
                Mathf.Max(targetRadiusCss, safeHeightCss - targetRadiusCss));
            centerCss.x = safeWidthCss - centerCss.x;

            var canvasScale = GameplayHudPresenter.ExpectedCanvasScale(width, height);
            var cssCanvasScale = canvasScale / devicePixelRatio;
            var logicalPerCss = 1f / Mathf.Max(0.0001f, cssCanvasScale);
            appliedTravelLogical = travelCss * logicalPerCss;
            appliedTouchTargetCss = touchTargetCss;
            appliedBaseCss = baseCss;
            appliedHandleCss = handleCss;
            appliedRingCss = ringCss;
            appliedTravelCss = travelCss;
            appliedCenterCss = centerCss;

            joystickTouchTarget.anchorMin = Vector2.zero;
            joystickTouchTarget.anchorMax = Vector2.zero;
            joystickTouchTarget.pivot = new Vector2(0.5f, 0.5f);
            joystickTouchTarget.anchoredPosition = centerCss * logicalPerCss;
            joystickTouchTarget.sizeDelta = Vector2.one * (touchTargetCss * logicalPerCss);
            if (joystickBase != null) joystickBase.sizeDelta = Vector2.one * (baseCss * logicalPerCss);
            if (joystickHandle != null) joystickHandle.sizeDelta = Vector2.one * (handleCss * logicalPerCss);
            if (holdProgressRing != null)
            {
                holdProgressRing.rectTransform.sizeDelta = Vector2.one * (ringCss * logicalPerCss);
                holdProgressRing.type = Image.Type.Filled;
                holdProgressRing.fillMethod = Image.FillMethod.Radial360;
                holdProgressRing.fillOrigin = (int)Image.Origin360.Top;
                holdProgressRing.fillClockwise = true;
                holdProgressRing.raycastTarget = false;
            }
            if (contactProgressRing != null)
            {
                contactProgressRing.rectTransform.sizeDelta = Vector2.one * (ringCss * logicalPerCss);
                contactProgressRing.type = Image.Type.Filled;
                contactProgressRing.fillMethod = Image.FillMethod.Radial360;
                contactProgressRing.fillOrigin = (int)Image.Origin360.Top;
                contactProgressRing.fillClockwise = true;
                contactProgressRing.raycastTarget = false;
            }
            ApplyReferenceAppearance();
        }

        private void ApplyReferenceAppearance()
        {
            if (joystickBase != null)
            {
                var oldBase = joystickBase.GetComponent<UnityEngine.UI.Image>();
                if (oldBase != null) oldBase.enabled = false;
                outline = joystickBase.GetComponentInChildren<JoystickOutline>(true);
                if (outline == null)
                {
                    // uGUI permits only one Graphic per object; preserve the serialized Image.
                    var child = new GameObject("ReferenceOutline", typeof(RectTransform));
                    var rect = (RectTransform)child.transform;
                    rect.SetParent(joystickBase, false);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    outline = child.AddComponent<JoystickOutline>();
                }
                outline.raycastTarget = false;
                outline.color = new Color(1f, 1f, 1f, .35f);
            }
            if (joystickHandleImage != null) joystickHandleImage.color = Color.white;
            var highlight = joystickHandle == null ? null : joystickHandle.Find("HandleHighlight");
            if (highlight != null) highlight.gameObject.SetActive(false);
            // Keep the existing gesture state, but draw its feedback on the thin white outline.
            if (holdProgressRing != null) holdProgressRing.enabled = false;
            if (contactProgressRing != null) contactProgressRing.enabled = false;
        }

        public bool TryBeginFreeZone(int pointerId, Vector2 screenPosition, float touchPressure, float maxPressure)
        {
            return TryBeginJoystick(pointerId, screenPosition, touchPressure, maxPressure);
        }

        public bool CanBeginJoystick(Vector2 screenPosition)
        {
            var width = hasAppliedLayout ? appliedScreenSize.x : Screen.width;
            var height = hasAppliedLayout ? appliedScreenSize.y : Screen.height;
            var safe = hasAppliedLayout ? appliedSafeArea : Screen.safeArea;
            if (safe.width <= 0f || safe.height <= 0f) safe = new Rect(0f, 0f, width, height);
            return screenPosition.y < height * 0.5f && safe.Contains(screenPosition);
        }

        public bool TryBeginJoystick(int pointerId, Vector2 screenPosition, float touchPressure, float maxPressure)
        {
            if (!AcceptsInput || pointerId < 0 || !CanBeginJoystick(screenPosition) ||
                !ownership.TryClaim(pointerId, MobilePointerRegion.Joystick)) return false;
            contactOriginScreen = screenPosition;
            PlaceFloatingJoystick(screenPosition);
            boostGesture.Begin();
            ApplyPointerSample(screenPosition, touchPressure, maxPressure);
            intent = Vector2.zero;
            return true;
        }

        private void PlaceFloatingJoystick(Vector2 screenPosition)
        {
            if (joystickTouchTarget == null || joystickTouchTarget.parent is not RectTransform parent) return;
            var eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var halfSize = appliedRingCss * appliedDevicePixelRatio * 0.5f;
            var safe = appliedSafeArea;
            var top = Mathf.Min(safe.yMax, appliedScreenSize.y * 0.5f);
            var displayPosition = new Vector2(
                Mathf.Clamp(screenPosition.x, safe.xMin + halfSize, Mathf.Max(safe.xMin + halfSize, safe.xMax - halfSize)),
                Mathf.Clamp(screenPosition.y, safe.yMin + halfSize, Mathf.Max(safe.yMin + halfSize, top - halfSize)));
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, displayPosition, eventCamera, out var local))
                joystickTouchTarget.localPosition = new Vector3(local.x, local.y, 0f);
        }

        public void SetFreeZoneIntent(int pointerId, Vector2 requestedIntent)
        {
            if (pointerId != ownership.PointerId || ownership.Region != MobilePointerRegion.FreeZone) return;
            intent = Vector2.ClampMagnitude(requestedIntent, 1f);
        }

        public void ApplyPointerSample(int pointerId, Vector2 screenPosition, float touchPressure, float maxPressure)
        {
            if (pointerId != ownership.PointerId) return;
            ApplyPointerSample(screenPosition, touchPressure, maxPressure);
            if (ownership.Region == MobilePointerRegion.Joystick) UpdateJoystickIntent(screenPosition);
        }

        public bool AdvanceBoostGesture(float unscaledDeltaTime)
        {
            if (!ownership.HasOwner) return false;
            var triggered = boostGesture.Tick(unscaledDeltaTime, intent.magnitude, pressure, maximumPossiblePressure);
            if (triggered)
                completionPulseRemaining = CompletionPulseSeconds;
            else if (completionPulseRemaining > 0f)
                completionPulseRemaining = Mathf.Max(0f, completionPulseRemaining - Mathf.Max(0f, unscaledDeltaTime));
            UpdateGestureFeedback();
            return triggered;
        }

        public void SetBoostActive(bool active)
        {
            boostActive = active;
            if (joystickHandleImage != null) joystickHandleImage.color = Color.white;
            if (joystickHandle != null)
                joystickHandle.localScale = Vector3.one;
        }

        public bool ReleaseOwnedPointer(int pointerId)
        {
            if (!ownership.Release(pointerId)) return false;
            ClearContactState();
            return true;
        }

        public void ResetInput()
        {
            ownership.Reset();
            ClearContactState();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            // Negative ids are EventSystem mouse pointers. Rejecting them suppresses the synthetic mouse stream
            // produced after touch on mobile WebGL without relying on an aspect-ratio heuristic.
            if (eventData == null || !TryBeginJoystick(eventData.pointerId, eventData.position,
                    eventData.pressure, 0f)) return;
            eventData.Use();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.pointerId != ownership.PointerId ||
                ownership.Region != MobilePointerRegion.Joystick) return;
            ApplyPointerSample(eventData.position, eventData.pressure, 0f);
            UpdateJoystickIntent(eventData.position);
            eventData.Use();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData == null || !ReleaseOwnedPointer(eventData.pointerId)) return;
            eventData.Use();
        }

        public void OnCancel(BaseEventData eventData)
        {
            ResetInput();
            eventData?.Use();
        }

        public void ValidateOrThrow()
        {
            ValidateResponsiveContractOrThrow();
            if (mobileRoot == null || canvas == null || joystickTouchTarget == null || joystickBase == null ||
                joystickHandle == null || joystickHandleImage == null || holdProgressRing == null || contactProgressRing == null)
                throw new System.InvalidOperationException("Saved mobile joystick references are incomplete.");
            if (joystickTouchTarget.gameObject != gameObject)
                throw new System.InvalidOperationException("MobileControlSurface must be saved on its joystick touch target.");
            if (!hasAppliedLayout)
            {
                if (Mathf.Abs(joystickTouchTarget.sizeDelta.x - TouchTargetSize) > 0.01f ||
                    Mathf.Abs(joystickBase.sizeDelta.x - BaseSize) > 0.01f ||
                    Mathf.Abs(joystickHandle.sizeDelta.x - HandleSize) > 0.01f ||
                    Mathf.Abs(holdProgressRing.rectTransform.sizeDelta.x - HoldRingSize) > 0.01f ||
                    Mathf.Abs(contactProgressRing.rectTransform.sizeDelta.x - HoldRingSize) > 0.01f)
                    throw new System.InvalidOperationException("Saved mobile joystick logical sizing drifted.");
                if (Vector2.Distance(joystickTouchTarget.anchoredPosition, LandscapeCenter) > 0.01f)
                    throw new System.InvalidOperationException("Saved mobile joystick authoring center drifted.");
            }
            else
            {
                var canvasScale = GameplayHudPresenter.ExpectedCanvasScale(
                    appliedScreenSize.x, appliedScreenSize.y);
                var logicalPerCss = appliedDevicePixelRatio /
                                    Mathf.Max(0.0001f, canvasScale);
                if (Mathf.Abs(joystickTouchTarget.sizeDelta.x -
                              appliedTouchTargetCss * logicalPerCss) > 0.01f ||
                    Mathf.Abs(joystickBase.sizeDelta.x - appliedBaseCss * logicalPerCss) > 0.01f ||
                    Mathf.Abs(joystickHandle.sizeDelta.x - appliedHandleCss * logicalPerCss) > 0.01f ||
                    Mathf.Abs(holdProgressRing.rectTransform.sizeDelta.x -
                              appliedRingCss * logicalPerCss) > 0.01f ||
                    Mathf.Abs(contactProgressRing.rectTransform.sizeDelta.x -
                              appliedRingCss * logicalPerCss) > 0.01f)
                    throw new System.InvalidOperationException("Runtime mobile joystick sizing drifted.");
                if (!ownership.HasOwner && Vector2.Distance(joystickTouchTarget.anchoredPosition,
                        appliedCenterCss * logicalPerCss) > 0.01f)
                    throw new System.InvalidOperationException("Runtime mobile joystick center drifted.");
            }
            if (holdProgressRing.type != Image.Type.Filled || holdProgressRing.fillMethod != Image.FillMethod.Radial360 ||
                holdProgressRing.raycastTarget || contactProgressRing.type != Image.Type.Filled ||
                contactProgressRing.fillMethod != Image.FillMethod.Radial360 || contactProgressRing.raycastTarget)
                throw new System.InvalidOperationException("Mobile hold feedback must be a non-raycast radial progress ring.");
            if (contactProgressRing.transform.parent != mobileRoot.transform)
                throw new System.InvalidOperationException("Free-zone hold feedback must be saved directly under MobileControlsRoot.");
        }

        public static void ValidateResponsiveContractOrThrow()
        {
            if (!Mathf.Approximately(PhonePortraitTouchTargetSize, 160f) ||
                !Mathf.Approximately(PhonePortraitBaseSize, 120f) ||
                !Mathf.Approximately(PhonePortraitHandleSize, 50f) ||
                !Mathf.Approximately(PhonePortraitRingSize, 132f) ||
                !Mathf.Approximately(PhonePortraitTravelSize, 32f) ||
                PortraitCenter != new Vector2(80f, 88f))
                throw new System.InvalidOperationException("Phone portrait joystick profile drifted.");
            if (!Mathf.Approximately(TabletPortraitTouchTargetSize, 240f) ||
                !Mathf.Approximately(TabletPortraitBaseSize, 176f) ||
                !Mathf.Approximately(TabletPortraitHandleSize, 72f) ||
                !Mathf.Approximately(TabletPortraitRingSize, 196f) ||
                !Mathf.Approximately(TabletPortraitTravelSize, 48f) ||
                TabletPortraitCenter != new Vector2(128f, 128f))
                throw new System.InvalidOperationException("Tablet portrait joystick profile drifted.");
            if (!Mathf.Approximately(TouchTargetSize, 160f) ||
                !Mathf.Approximately(BaseSize, 112f) ||
                !Mathf.Approximately(HandleSize, 48f) ||
                !Mathf.Approximately(HoldRingSize, 124f) ||
                !Mathf.Approximately(LandscapeTravelSize, 30f) ||
                LandscapeCenter != new Vector2(88f, 88f) ||
                !Mathf.Approximately(JoystickMath.DeadZone, 0.14f))
                throw new System.InvalidOperationException("Touch landscape joystick profile drifted.");
        }

        private void ApplyPointerSample(Vector2 screenPosition, float touchPressure, float maxPressure)
        {
            pointerScreenPosition = screenPosition;
            pressure = Mathf.Max(0f, touchPressure);
            maximumPossiblePressure = Mathf.Max(0f, maxPressure);
            UpdateContactRingPosition();
        }

        private void UpdateJoystickIntent(Vector2 screenPosition)
        {
            if (joystickTouchTarget == null) return;
            var eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    joystickTouchTarget, screenPosition, eventCamera, out var localPoint)) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    joystickTouchTarget, contactOriginScreen, eventCamera, out var origin)) return;
            var delta = localPoint - origin;
            intent = JoystickMath.Evaluate(delta, Vector2.zero, appliedTravelLogical);
            if (joystickHandle != null)
                joystickHandle.anchoredPosition = JoystickMath.HandleOffset(
                    delta, Vector2.zero, appliedTravelLogical);
        }

        private void ClearContactState()
        {
            boostGesture.Reset();
            intent = Vector2.zero;
            pointerScreenPosition = Vector2.zero;
            pressure = 0f;
            maximumPossiblePressure = 0f;
            completionPulseRemaining = 0f;
            if (joystickTouchTarget != null && hasAppliedLayout)
                joystickTouchTarget.anchoredPosition = appliedCenterCss * appliedDevicePixelRatio /
                    Mathf.Max(0.0001f, GameplayHudPresenter.ExpectedCanvasScale(appliedScreenSize.x, appliedScreenSize.y));
            if (joystickHandle != null) joystickHandle.anchoredPosition = Vector2.zero;
            if (holdProgressRing != null) holdProgressRing.fillAmount = 0f;
            if (outline != null) outline.color = new Color(1f, 1f, 1f, .35f);
            if (contactProgressRing != null)
            {
                contactProgressRing.fillAmount = 0f;
                contactProgressRing.gameObject.SetActive(false);
            }
        }

        private void UpdateGestureFeedback()
        {
            var progress = DisplayedProgress01;
            var joystickOwned = ownership.Region == MobilePointerRegion.Joystick;
            var freeZoneOwned = ownership.Region == MobilePointerRegion.FreeZone;
            if (outline != null) outline.color = new Color(1f, 1f, 1f, Mathf.Lerp(.35f, 1f, progress));
            if (holdProgressRing != null)
                holdProgressRing.fillAmount = joystickOwned ? progress : 0f;
            if (contactProgressRing != null)
            {
                contactProgressRing.fillAmount = freeZoneOwned ? progress : 0f;
                contactProgressRing.gameObject.SetActive(freeZoneOwned && progress > 0f);
                if (freeZoneOwned) UpdateContactRingPosition();
            }
        }

        private void UpdateContactRingPosition()
        {
            if (contactProgressRing == null || ownership.Region != MobilePointerRegion.FreeZone) return;
            var parent = contactProgressRing.rectTransform.parent as RectTransform;
            if (parent == null) return;
            var eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    parent, pointerScreenPosition, eventCamera, out var localPoint))
                contactProgressRing.rectTransform.localPosition = new Vector3(localPoint.x, localPoint.y, 0f);
        }

        private void UpdateRootVisibility()
        {
            if (mobileRoot != null) mobileRoot.SetActive(mobileMode && gameplayActive);
        }
    }
}
