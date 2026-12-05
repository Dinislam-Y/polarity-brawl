using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class UiAccessibilityController : MonoBehaviour
    {
        [SerializeField] private bool reducedMotion;
        [SerializeField] private FriendlyPauseSelectableFeedback[] focusFeedback =
            Array.Empty<FriendlyPauseSelectableFeedback>();

        public bool ReducedMotion => reducedMotion;
        public int FocusFeedbackCount => focusFeedback?.Length ?? 0;
        public IReadOnlyList<FriendlyPauseSelectableFeedback> FocusFeedback =>
            focusFeedback ?? Array.Empty<FriendlyPauseSelectableFeedback>();

        private void Awake()
        {
            ApplyPresentationPreferences();
        }

        public void Configure(FriendlyPauseSelectableFeedback[] feedback, bool useReducedMotion = false)
        {
            focusFeedback = feedback ?? Array.Empty<FriendlyPauseSelectableFeedback>();
            reducedMotion = useReducedMotion;
            ApplyPresentationPreferences();
        }

        public void SetReducedMotion(bool value)
        {
            if (reducedMotion == value) return;
            reducedMotion = value;
            ApplyPresentationPreferences();
        }

        public void ValidateOrThrow()
        {
            if (focusFeedback == null || focusFeedback.Length == 0)
                throw new InvalidOperationException("UI accessibility has no saved focus-feedback bindings.");
            var unique = new HashSet<FriendlyPauseSelectableFeedback>();
            foreach (var feedback in focusFeedback)
            {
                if (feedback == null || !feedback.transform.IsChildOf(transform))
                    throw new InvalidOperationException("UI accessibility has a missing or external focus binding.");
                if (!unique.Add(feedback))
                    throw new InvalidOperationException($"UI focus binding {feedback.name} is duplicated.");
                feedback.ValidateOrThrow();
            }
        }

        private void ApplyPresentationPreferences()
        {
            if (focusFeedback == null) return;
            foreach (var feedback in focusFeedback)
                feedback?.SetReducedMotion(reducedMotion);
        }
    }
}
