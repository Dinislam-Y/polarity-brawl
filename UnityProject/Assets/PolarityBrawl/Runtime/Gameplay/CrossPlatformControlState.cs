using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum ControlModeOverride
    {
        Automatic = 0,
        ForceDesktop = 1,
        ForceMobile = 2
    }

    public enum MobilePointerRegion
    {
        None = 0,
        Joystick = 1,
        FreeZone = 2
    }

    public static class ControlPlatformProfile
    {
        public static bool ShouldUseMobile(
            RuntimePlatform platform,
            bool applicationIsMobilePlatform,
            bool webGlGenuineMobileOrCoarseDevice,
            ControlModeOverride modeOverride)
        {
            if (modeOverride == ControlModeOverride.ForceMobile) return true;
            if (modeOverride == ControlModeOverride.ForceDesktop) return false;
            if (platform == RuntimePlatform.WebGLPlayer) return webGlGenuineMobileOrCoarseDevice;
            return applicationIsMobilePlatform ||
                   platform == RuntimePlatform.Android || platform == RuntimePlatform.IPhonePlayer;
        }
    }

    public enum TurboReservePhase
    {
        Ready = 0,
        Boosting = 1,
        RechargeDelay = 2,
        Recharging = 3,
        Exhausted = 4,
        AwaitingRelease = 5
    }

    /// <summary>
    /// Pure, allocation-free turbo resource shared by desktop and mobile input. Releasing a partly used
    /// reserve permits a quick proportional refill; reaching zero adds an overheat pause and a 25% restart floor.
    /// </summary>
    public sealed class TurboReserve
    {
        public const float CapacitySeconds = 4f;
        public const float SpeedMultiplier = 1.65f;
        public const float PartialRechargeDelaySeconds = 0.75f;
        public const float PartialFullRechargeSeconds = 4f;
        public const float ExhaustedEmptyHoldSeconds = 1f;
        public const float ExhaustedRecoverySeconds = 5f;
        public const float ExhaustedRestartChargeSeconds = 1f;
        public const float ExhaustedRestartCharge01 = ExhaustedRestartChargeSeconds / CapacitySeconds;
        public const float ExhaustedRestartReadySeconds = ExhaustedEmptyHoldSeconds +
                                                          ExhaustedRestartChargeSeconds *
                                                          (ExhaustedRecoverySeconds - ExhaustedEmptyHoldSeconds) /
                                                          CapacitySeconds;

        private const float Epsilon = 0.00001f;
        private const float PartialRechargeRate = CapacitySeconds / PartialFullRechargeSeconds;
        private const float ExhaustedRefillSeconds = ExhaustedRecoverySeconds - ExhaustedEmptyHoldSeconds;

        private float remainingSeconds = CapacitySeconds;
        private float partialIdleSeconds;
        private float exhaustedElapsedSeconds;
        private bool requiresReleaseToRearm;

        public TurboReservePhase Phase { get; private set; } = TurboReservePhase.Ready;
        public bool IsActive => Phase == TurboReservePhase.Boosting;
        public bool IsExhausted => Phase == TurboReservePhase.Exhausted;
        public bool IsRecharging => Phase == TurboReservePhase.Recharging ||
                                    Phase == TurboReservePhase.Exhausted &&
                                    exhaustedElapsedSeconds > ExhaustedEmptyHoldSeconds;
        public bool CanBoost => !IsExhausted && !requiresReleaseToRearm && remainingSeconds > Epsilon;
        public bool RequiresReleaseToRearm => requiresReleaseToRearm;
        public float RemainingSeconds => remainingSeconds;
        public float Normalized => Mathf.Clamp01(remainingSeconds / CapacitySeconds);
        public float ExhaustedRecoveryRemainingSeconds => IsExhausted
            ? Mathf.Max(0f, (requiresReleaseToRearm
                ? ExhaustedRecoverySeconds
                : ExhaustedRestartReadySeconds) - exhaustedElapsedSeconds)
            : 0f;

        public void Tick(float unscaledDeltaTime, bool boostPhysicallyHeld, bool boostEligible, bool gameplayActive)
        {
            if (!gameplayActive)
            {
                SuspendRequest();
                return;
            }

            var timeRemaining = Mathf.Max(0f, unscaledDeltaTime);
            if (!boostPhysicallyHeld)
            {
                requiresReleaseToRearm = false;
                if (IsExhausted && remainingSeconds + Epsilon >= ExhaustedRestartChargeSeconds)
                    UnlockExhaustedReserve();
                if (Phase == TurboReservePhase.AwaitingRelease) Phase = TurboReservePhase.Ready;
            }
            if (timeRemaining <= Epsilon)
            {
                ApplyInstantaneousRequest(boostPhysicallyHeld, boostEligible);
                return;
            }

            // A large validation step may cross depletion, recovery, and a second boost. The bounded loop keeps
            // those transitions deterministic while ordinary frame steps normally complete in one pass.
            for (var transition = 0; transition < 16; transition++)
            {
                if (IsExhausted)
                {
                    // A released input may restart at 25% charge (one useful second of turbo). Keeping the
                    // original input held still requires a physical release, but the bar continues filling.
                    var recoveryTarget = requiresReleaseToRearm
                        ? ExhaustedRecoverySeconds
                        : ExhaustedRestartReadySeconds;
                    var recoveryLeft = Mathf.Max(0f, recoveryTarget - exhaustedElapsedSeconds);
                    var recoveryStep = Mathf.Min(timeRemaining, recoveryLeft);
                    exhaustedElapsedSeconds += recoveryStep;
                    timeRemaining -= recoveryStep;
                    ApplyExhaustedFill();
                    if (exhaustedElapsedSeconds + Epsilon < recoveryTarget) return;

                    if (!requiresReleaseToRearm &&
                        remainingSeconds + Epsilon >= ExhaustedRestartChargeSeconds)
                    {
                        UnlockExhaustedReserve();
                        if (timeRemaining <= Epsilon)
                        {
                            ApplyInstantaneousRequest(boostPhysicallyHeld, boostEligible);
                            return;
                        }
                        continue;
                    }

                    remainingSeconds = CapacitySeconds;
                    exhaustedElapsedSeconds = 0f;
                    partialIdleSeconds = 0f;
                    Phase = requiresReleaseToRearm
                        ? TurboReservePhase.AwaitingRelease
                        : TurboReservePhase.Ready;
                    if (Phase == TurboReservePhase.AwaitingRelease) return;
                    if (timeRemaining <= Epsilon)
                    {
                        ApplyInstantaneousRequest(boostPhysicallyHeld, boostEligible);
                        return;
                    }
                    continue;
                }

                if (Phase == TurboReservePhase.AwaitingRelease)
                {
                    if (boostPhysicallyHeld) return;
                    requiresReleaseToRearm = false;
                    Phase = TurboReservePhase.Ready;
                    continue;
                }

                if (boostPhysicallyHeld && boostEligible)
                {
                    if (requiresReleaseToRearm)
                    {
                        Phase = TurboReservePhase.AwaitingRelease;
                        return;
                    }
                    if (remainingSeconds <= Epsilon)
                    {
                        BeginExhaustion();
                        continue;
                    }

                    Phase = TurboReservePhase.Boosting;
                    partialIdleSeconds = 0f;
                    if (timeRemaining + Epsilon < remainingSeconds)
                    {
                        remainingSeconds -= timeRemaining;
                        return;
                    }

                    timeRemaining = Mathf.Max(0f, timeRemaining - remainingSeconds);
                    remainingSeconds = 0f;
                    BeginExhaustion();
                    if (timeRemaining <= Epsilon) return;
                    continue;
                }

                // Holding without a usable direction is neither turbo use nor a physical release. Freeze the
                // current reserve/recovery progress so centering a pointer cannot bypass the release-to-rearm rule.
                if (boostPhysicallyHeld)
                {
                    if (IsActive)
                    {
                        partialIdleSeconds = 0f;
                        Phase = TurboReservePhase.RechargeDelay;
                    }
                    return;
                }

                if (remainingSeconds >= CapacitySeconds - Epsilon)
                {
                    remainingSeconds = CapacitySeconds;
                    partialIdleSeconds = 0f;
                    Phase = TurboReservePhase.Ready;
                    return;
                }

                var delayLeft = Mathf.Max(0f, PartialRechargeDelaySeconds - partialIdleSeconds);
                if (timeRemaining <= delayLeft + Epsilon)
                {
                    partialIdleSeconds = Mathf.Min(PartialRechargeDelaySeconds,
                        partialIdleSeconds + timeRemaining);
                    Phase = TurboReservePhase.RechargeDelay;
                    return;
                }

                partialIdleSeconds = PartialRechargeDelaySeconds;
                timeRemaining -= delayLeft;
                Phase = TurboReservePhase.Recharging;
                var timeToFull = (CapacitySeconds - remainingSeconds) / PartialRechargeRate;
                if (timeRemaining + Epsilon < timeToFull)
                {
                    remainingSeconds += timeRemaining * PartialRechargeRate;
                    return;
                }

                remainingSeconds = CapacitySeconds;
                partialIdleSeconds = 0f;
                Phase = TurboReservePhase.Ready;
                return;
            }

            throw new System.InvalidOperationException("Turbo reserve exceeded its transition safety bound.");
        }

        public void SuspendRequest()
        {
            if (IsExhausted || Phase == TurboReservePhase.AwaitingRelease) return;
            if (IsActive)
            {
                partialIdleSeconds = 0f;
                Phase = TurboReservePhase.RechargeDelay;
            }
        }

        public void ResetFull()
        {
            remainingSeconds = CapacitySeconds;
            partialIdleSeconds = 0f;
            exhaustedElapsedSeconds = 0f;
            requiresReleaseToRearm = false;
            Phase = TurboReservePhase.Ready;
        }

        private void ApplyInstantaneousRequest(bool boostPhysicallyHeld, bool boostEligible)
        {
            if (IsExhausted) return;
            if (!boostPhysicallyHeld)
            {
                requiresReleaseToRearm = false;
                if (Phase == TurboReservePhase.AwaitingRelease) Phase = TurboReservePhase.Ready;
                if (IsActive)
                {
                    partialIdleSeconds = 0f;
                    Phase = TurboReservePhase.RechargeDelay;
                }
                return;
            }

            if (requiresReleaseToRearm)
            {
                Phase = TurboReservePhase.AwaitingRelease;
                return;
            }

            if (boostEligible && remainingSeconds > Epsilon)
            {
                partialIdleSeconds = 0f;
                Phase = TurboReservePhase.Boosting;
                return;
            }

            if (!boostEligible && IsActive)
            {
                partialIdleSeconds = 0f;
                Phase = TurboReservePhase.RechargeDelay;
            }
        }

        private void BeginExhaustion()
        {
            remainingSeconds = 0f;
            partialIdleSeconds = 0f;
            exhaustedElapsedSeconds = 0f;
            requiresReleaseToRearm = true;
            Phase = TurboReservePhase.Exhausted;
        }

        private void UnlockExhaustedReserve()
        {
            partialIdleSeconds = PartialRechargeDelaySeconds;
            exhaustedElapsedSeconds = 0f;
            Phase = remainingSeconds >= CapacitySeconds - Epsilon
                ? TurboReservePhase.Ready
                : TurboReservePhase.Recharging;
        }

        private void ApplyExhaustedFill()
        {
            if (exhaustedElapsedSeconds <= ExhaustedEmptyHoldSeconds)
            {
                remainingSeconds = 0f;
                return;
            }

            var refillElapsed = exhaustedElapsedSeconds - ExhaustedEmptyHoldSeconds;
            remainingSeconds = CapacitySeconds * Mathf.Clamp01(refillElapsed / ExhaustedRefillSeconds);
        }
    }

    public static class JoystickMath
    {
        public const float DeadZone = 0.14f;
        public const float TravelPixels = 30f;

        public static Vector2 Evaluate(Vector2 pointerPosition, Vector2 centerPosition)
        {
            return Evaluate(pointerPosition, centerPosition, TravelPixels);
        }

        public static Vector2 Evaluate(Vector2 pointerPosition, Vector2 centerPosition, float travelPixels)
        {
            var raw = Vector2.ClampMagnitude((pointerPosition - centerPosition) /
                                             Mathf.Max(0.0001f, travelPixels), 1f);
            var magnitude = raw.magnitude;
            if (magnitude <= DeadZone) return Vector2.zero;

            var remappedMagnitude = Mathf.InverseLerp(DeadZone, 1f, magnitude);
            return raw.normalized * remappedMagnitude;
        }

        public static Vector2 HandleOffset(Vector2 pointerPosition, Vector2 centerPosition)
        {
            return HandleOffset(pointerPosition, centerPosition, TravelPixels);
        }

        public static Vector2 HandleOffset(Vector2 pointerPosition, Vector2 centerPosition, float travelPixels)
        {
            return Vector2.ClampMagnitude(pointerPosition - centerPosition,
                Mathf.Max(0f, travelPixels));
        }

        public static Vector2 MapScreenIntentToGround(
            Vector2 screenIntent,
            Vector3 cameraRight,
            Vector3 cameraUp)
        {
            var magnitude = Mathf.Clamp01(screenIntent.magnitude);
            if (magnitude <= 0.0001f) return Vector2.zero;

            var groundRight = new Vector2(cameraRight.x, cameraRight.z);
            var groundUp = new Vector2(cameraUp.x, cameraUp.z);
            if (groundRight.sqrMagnitude <= 0.000001f || groundUp.sqrMagnitude <= 0.000001f)
                return screenIntent.normalized * magnitude;

            groundRight.Normalize();
            groundUp -= groundRight * Vector2.Dot(groundUp, groundRight);
            if (groundUp.sqrMagnitude <= 0.000001f)
                groundUp = new Vector2(-groundRight.y, groundRight.x);
            else
                groundUp.Normalize();

            var mapped = groundRight * screenIntent.x + groundUp * screenIntent.y;
            return mapped.sqrMagnitude <= 0.000001f ? Vector2.zero : mapped.normalized * magnitude;
        }
    }

    public sealed class MobilePointerOwnership
    {
        public int PointerId { get; private set; } = -1;
        public MobilePointerRegion Region { get; private set; }
        public bool HasOwner => PointerId >= 0;

        public bool TryClaim(int pointerId, MobilePointerRegion region)
        {
            if (pointerId < 0 || region == MobilePointerRegion.None || HasOwner) return false;
            PointerId = pointerId;
            Region = region;
            return true;
        }

        public bool Release(int pointerId)
        {
            if (pointerId != PointerId) return false;
            Reset();
            return true;
        }

        public void Reset()
        {
            PointerId = -1;
            Region = MobilePointerRegion.None;
        }
    }

    public sealed class ContactBoostGesture
    {
        public const float HoldSeconds = 0.50f;
        public const float MinimumIntent = 0.20f;
        public const float PressureRatioThreshold = 0.65f;
        public const float PressureHoldSeconds = 0.05f;

        private float qualifiedHoldSeconds;
        private float qualifiedPressureSeconds;

        public bool ContactActive { get; private set; }
        public bool FiredForContact { get; private set; }
        public float HoldProgress01 => ContactActive && !FiredForContact
            ? Mathf.Clamp01(qualifiedHoldSeconds / HoldSeconds)
            : 0f;
        public float PressureProgress01 => ContactActive && !FiredForContact
            ? Mathf.Clamp01(qualifiedPressureSeconds / PressureHoldSeconds)
            : 0f;
        public float Progress01 => Mathf.Max(HoldProgress01, PressureProgress01);

        public void Begin()
        {
            ContactActive = true;
            FiredForContact = false;
            qualifiedHoldSeconds = 0f;
            qualifiedPressureSeconds = 0f;
        }

        public bool Tick(float unscaledDeltaTime, float intentMagnitude, float pressure, float maximumPossiblePressure)
        {
            if (!ContactActive || FiredForContact || unscaledDeltaTime <= 0f) return false;

            if (intentMagnitude >= MinimumIntent)
                qualifiedHoldSeconds += unscaledDeltaTime;
            else
                qualifiedHoldSeconds = 0f;

            // Unsupported devices commonly report pressure=max=1. That is not a meaningful range and must
            // never turn an ordinary touch into an instant boost.
            var hasMeaningfulPressureRange = maximumPossiblePressure > 1.01f;
            var pressureRatio = hasMeaningfulPressureRange
                ? Mathf.Clamp01(pressure / maximumPossiblePressure)
                : 0f;
            if (intentMagnitude >= MinimumIntent && pressureRatio >= PressureRatioThreshold)
                qualifiedPressureSeconds += unscaledDeltaTime;
            else
                qualifiedPressureSeconds = 0f;

            if (qualifiedHoldSeconds < HoldSeconds && qualifiedPressureSeconds < PressureHoldSeconds) return false;
            FiredForContact = true;
            return true;
        }

        public void Reset()
        {
            ContactActive = false;
            FiredForContact = false;
            qualifiedHoldSeconds = 0f;
            qualifiedPressureSeconds = 0f;
        }
    }
}
