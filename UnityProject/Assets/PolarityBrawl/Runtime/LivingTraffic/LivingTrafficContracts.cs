using System;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    public enum LivingTrafficRole
    {
        Vehicle = 0,
        Person = 1
    }

    /// <summary>
    /// Immutable movement and reward constants from the owner-frozen living-traffic slice.
    /// Instances are produced by <see cref="ForRole"/> rather than authored independently.
    /// </summary>
    public readonly struct LivingTrafficProfile : IEquatable<LivingTrafficProfile>
    {
        public const float PlayerBaseSpeed = 6.5f;
        public const float PlayerTurboSpeed = 10.725f;
        public const float ThreatPredictionSeconds = 0.35f;
        public const float BoundarySteeringDistance = 3f;
        public const float BoundaryInsetPadding = 0.15f;
        public const float VehiclePersonAvoidanceBypassSeconds = 0f;
        public const float VehicleCollisionCooldownSeconds = 0.25f;
        public const float VehicleNudgeCoefficient = 0.12f;
        public const float VehicleMaximumNudgeImpulse = 1.25f;
        public const float VehiclePersonAvoidanceBypassChance = 0f;
        public const float PersonGaitBobMetres = 0.035f;
        public const float PersonGaitLeanDegrees = 8f;
        public const float PersonGaitCycleMetres = 1.6f;
        public const float PersonGaitBlendSeconds = 0.2f;
        public const float PersonThighSwingDegrees = 32f;
        public const float PersonKneeFlexDegrees = 48f;
        public const float PersonArmSwingDegrees = 28f;
        public const float PersonFootFlexDegrees = 18f;
        public const float PersonToeFlexDegrees = 12f;
        public const float PersonMovingSpeedThreshold = 0.08f;
        public const float PersonBrakeTurnEntryDegrees = 65f;
        public const float PersonBrakeTurnExitDegrees = 8f;
        public const float PersonTurnInPlaceSpeed = 0.15f;
        public const float PersonTurnInPlaceDegreesPerSecond = 180f;
        public const float PersonMovingTurnDegreesPerSecond = 120f;
        public const float PersonTurnSettleDegreesPerSecond = 24f;
        public const float PersonYawAccelerationDegreesPerSecondSquared = 3600f;
        public const float PersonSwingFootLiftMetres = 0.18f;
        public const float VehicleMaximumFrontSteerDegrees = 30f;
        public const float VehicleSteeringSettleDegreesPerSecond = 180f;
        public const float VehicleBrakeAcceleration = 18f;
        public const float VehicleLateralGripAcceleration = 24f;
        public const float VehicleYawAccelerationDegreesPerSecondSquared = 3600f;
        public const float VehicleLowSpeedYawAuthority = 0.22f;
        public const float VehicleLowSpeedYawRateCapDegreesPerSecond = 15f;
        public const float VehicleLowSpeedYawRateThreshold = 0.2f;
        public const float VehicleMinimumDrivenSpeed = 0.45f;
        public const float VehicleStuckCommandSpeedThreshold = 0.35f;
        public const float VehicleStuckProgressSpeed = 0.15f;
        public const float VehicleStuckTriggerSeconds = 1.25f;
        public const float VehicleRecoveryReverseSpeed = 1.2f;
        public const float VehicleRecoveryMaximumSeconds = 0.8f;
        public const float VehicleRecoveryCooldownSeconds = 2f;
        public const float VehicleRecoverySteerDegrees = 28f;
        public const float VehicleRearClearancePadding = 0.08f;
        public const float VehicleRearClearanceDistance = 1.15f;

        public static readonly LivingTrafficProfile Vehicle = new LivingTrafficProfile(
            3.6f,
            5.2f,
            18f,
            1f,
            3.5f,
            12f,
            120f,
            16,
            3.5f);

        public static readonly LivingTrafficProfile Person = new LivingTrafficProfile(
            1.8f,
            2.6f,
            8f,
            0.7f,
            2f,
            16f,
            300f,
            8,
            2f);

        private LivingTrafficProfile(
            float cruiseSpeed,
            float fleeSpeed,
            float threatEdgeDistance,
            float threatMemorySeconds,
            float obstacleLookahead,
            float maximumAcceleration,
            float maximumHeadingTurnDegreesPerSecond,
            int rewardOverrideHalfUnits,
            float expectedMass)
        {
            CruiseSpeed = cruiseSpeed;
            FleeSpeed = fleeSpeed;
            ThreatEdgeDistance = threatEdgeDistance;
            ThreatMemorySeconds = threatMemorySeconds;
            ObstacleLookahead = obstacleLookahead;
            MaximumAcceleration = maximumAcceleration;
            MaximumHeadingTurnDegreesPerSecond = maximumHeadingTurnDegreesPerSecond;
            RewardOverrideHalfUnits = rewardOverrideHalfUnits;
            ExpectedMass = expectedMass;
        }

        public float CruiseSpeed { get; }
        public float FleeSpeed { get; }
        public float ThreatEdgeDistance { get; }
        public float ThreatMemorySeconds { get; }
        public float ObstacleLookahead { get; }
        public float MaximumAcceleration { get; }
        public float MaximumHeadingTurnDegreesPerSecond { get; }
        public int RewardOverrideHalfUnits { get; }
        public float ExpectedMass { get; }

        public static LivingTrafficProfile ForRole(LivingTrafficRole role)
        {
            return role switch
            {
                LivingTrafficRole.Vehicle => Vehicle,
                LivingTrafficRole.Person => Person,
                _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown living-traffic role.")
            };
        }

        public bool Equals(LivingTrafficProfile other)
        {
            return CruiseSpeed.Equals(other.CruiseSpeed) &&
                   FleeSpeed.Equals(other.FleeSpeed) &&
                   ThreatEdgeDistance.Equals(other.ThreatEdgeDistance) &&
                   ThreatMemorySeconds.Equals(other.ThreatMemorySeconds) &&
                   ObstacleLookahead.Equals(other.ObstacleLookahead) &&
                   MaximumAcceleration.Equals(other.MaximumAcceleration) &&
                   MaximumHeadingTurnDegreesPerSecond.Equals(other.MaximumHeadingTurnDegreesPerSecond) &&
                   RewardOverrideHalfUnits == other.RewardOverrideHalfUnits &&
                   ExpectedMass.Equals(other.ExpectedMass);
        }

        public override bool Equals(object obj)
        {
            return obj is LivingTrafficProfile other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = CruiseSpeed.GetHashCode();
                hash = hash * 397 ^ FleeSpeed.GetHashCode();
                hash = hash * 397 ^ ThreatEdgeDistance.GetHashCode();
                hash = hash * 397 ^ ThreatMemorySeconds.GetHashCode();
                hash = hash * 397 ^ ObstacleLookahead.GetHashCode();
                hash = hash * 397 ^ MaximumAcceleration.GetHashCode();
                hash = hash * 397 ^ MaximumHeadingTurnDegreesPerSecond.GetHashCode();
                hash = hash * 397 ^ RewardOverrideHalfUnits;
                hash = hash * 397 ^ ExpectedMass.GetHashCode();
                return hash;
            }
        }
    }

    /// <summary>
    /// Read-only caller-owned threat data. Callers pass only active player/ghost apertures.
    /// </summary>
    public readonly struct LivingTrafficThreatSnapshot
    {
        public LivingTrafficThreatSnapshot(Vector3 position, Vector3 velocity, float radius)
        {
            Position = position;
            Velocity = velocity;
            Radius = radius;
        }

        public Vector3 Position { get; }
        public Vector3 Velocity { get; }
        public float Radius { get; }

        public bool IsValid => IsFinite(Position) && IsFinite(Velocity) &&
                               Radius >= 0f && float.IsFinite(Radius);

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
