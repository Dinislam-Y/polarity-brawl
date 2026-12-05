using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    /// <summary>Momentary Home action; cancellation cannot become a delayed click.</summary>
    public sealed class CornerHomeButton : Button, ICancelHandler
    {
        private Sprite normal, pressed, disabled;
        private int? pointer;
        private bool clickArmed;
        private bool submitting;
        public RectTransform Glyph { get; private set; }
        public void Configure(Sprite up, Sprite down, Sprite unavailable, RectTransform glyph)
        {
            normal = up; pressed = down; disabled = unavailable; Glyph = glyph;
            transition = Transition.None;
            DoStateTransition(currentSelectionState, true);
        }
        public override void OnPointerDown(PointerEventData e)
        {
            if (!IsActive() || !IsInteractable() || e.button != PointerEventData.InputButton.Left || pointer.HasValue) return;
            pointer = e.pointerId; clickArmed = false;
            base.OnPointerDown(e);
        }
        public override void OnPointerUp(PointerEventData e)
        {
            if (pointer != e.pointerId) return;
            clickArmed = IsActive() && IsInteractable() &&
                RectTransformUtility.RectangleContainsScreenPoint(transform as RectTransform, e.position, e.pressEventCamera);
            pointer = null;
            base.OnPointerUp(e);
        }
        public override void OnPointerClick(PointerEventData e)
        {
            var activate = clickArmed; clickArmed = false;
            if (activate) base.OnPointerClick(e);
        }
        public override void OnSubmit(BaseEventData e)
        {
            submitting = true;
            base.OnSubmit(e);
            submitting = false;
        }
        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (image == null || normal == null) return;
            if (!IsInteractable()) { pointer = null; clickArmed = false; }
            var down = IsInteractable() && state == SelectionState.Pressed && (pointer.HasValue || submitting);
            image.sprite = !IsInteractable() ? disabled : down ? pressed : normal;
            if (Glyph != null) Glyph.anchoredPosition = new Vector2(0,
                down ? -(transform as RectTransform).rect.height * 4f / 416f : 0);
        }
        public void OnCancel(BaseEventData e) { CancelPress(); }
        private void CancelPress()
        {
            pointer = null; clickArmed = false;
            // Clear Selectable's pointer-down state as well as our click gate.
            base.OnPointerUp(new PointerEventData(EventSystem.current));
            DoStateTransition(IsInteractable() ? SelectionState.Normal : SelectionState.Disabled, true);
        }
        private void OnApplicationFocus(bool focused) { if (!focused) CancelPress(); }
        private void OnApplicationPause(bool paused) { if (paused) CancelPress(); }
        protected override void OnDisable() { CancelPress(); base.OnDisable(); }
    }
}
