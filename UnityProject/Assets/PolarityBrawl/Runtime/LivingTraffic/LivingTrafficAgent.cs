using System;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RuntimeCollectibleBody), typeof(Rigidbody))]
    public sealed class LivingTrafficAgent : MonoBehaviour
    {
        private const int CollisionCooldownSlotCount = 32;
        private const int RearClearanceHitCapacity = LivingTrafficCoordinator.ProbeHitCapacity;
        private const float MinimumPlanarMagnitudeSquared = 0.000001f;

        [SerializeField, Min(0)] private int coordinatorOrder;
        [SerializeField] private LivingTrafficRole role;
        [SerializeField] private RuntimeCollectibleBody collectibleBody;
        [SerializeField] private Rigidbody body;
        [SerializeField] private Transform visualPivot;
        [SerializeField] private LivingTrafficMotionRig motionRig;
        [SerializeField] private bool useAuthoredBalance;

        private int observedGeneration = int.MinValue;
        private uint stableSeed;
        private uint roamOrdinal;
        private Vector3 steeringHeading;
        private Vector3 roamingHeading;
        private Vector3 rememberedFleeHeading;
        private Vector3 targetPlanarVelocity;
        private float nextRoamDecisionAt;
        private float fleeMemoryUntil;
        private bool initialized;
        private bool runtimeResetPending = true;
        private bool motorSimulationEnabled;
        private RigidbodyConstraints authoredBodyConstraints;
        private float authoredMaximumAngularVelocity;
        private bool groundedUprightConstraintsApplied;
        private Vector3 previousMotionPosition;
        private bool hasMotionSample;
        private float measuredPlanarSpeed;
        private float stuckDemandSeconds;
        private float recoveryEndsAt = float.NegativeInfinity;
        private float recoveryCooldownUntil = float.NegativeInfinity;
        private int recoverySteerSign = 1;
        private uint recoveryOrdinal;
        private bool vehicleManeuverControlled;
        private LivingTrafficCoordinator maneuverCoordinator;
        private bool plannedReverseActive;
        private float plannedReverseTravel, plannedReverseDistance;
        private float vehicleTractionCompensation;
        private float previousVehicleForce;
        private float previousVehicleSpeed;
        private bool hasVehicleTractionSample;
        private float vehicleYawDragCompensation;
        private float previousVehicleYawForce, previousVehicleYawSpeed, previousVehicleYawTarget;
        private bool hasVehicleYawSample;
        private float personTractionCompensation, previousPersonForce, previousPersonSpeed;
        private Vector3 previousPersonTractionHeading;
        private bool hasPersonTractionSample;
        private LivingTrafficPersonReaction personReaction;
        private Vector3 contactYieldDirection;
        private float contactYieldUntil = float.NegativeInfinity;
        private float contactYieldCooldownUntil = float.NegativeInfinity;
        public float LastNudgeImpulse { get; private set; }
        public int LastNudgePartner { get; private set; }
        public float LastNudgeAt { get; private set; } = float.NegativeInfinity;
        public float ContactYieldRemaining => Mathf.Max(0f, contactYieldUntil - Time.fixedTime);
        public LivingTrafficPersonReaction PersonReaction => personReaction;
        internal bool IsInPersonReaction => personReaction != null && personReaction.IsActive;
        private BoxCollider footprintCollider;
        private Collider[] rearClearanceHits;
        private RaycastHit[] rearClearanceCastHits;
        private ConvexArenaBoundary motorBoundaryContext;
        private float motorBoundaryContextAt = float.NegativeInfinity;
        private bool obstacleBlocked;
        private bool contactEscapeActive;
        private bool contactEscapeSpent;
        private float lastContactEscapeThreatAt = float.NegativeInfinity;
        private float lastContactEscapeSolidAt = float.NegativeInfinity;
        private bool personReorienting;
        private Vector3 personTurnTargetHeading;
        private int personTurnSide;
        private float personTurnBestErrorDegrees;
        private float personTurnNoProgressSeconds;

        private int[] collisionPartnerIds;
        private float[] collisionCooldownUntil;
        private int collisionCooldownReplacementIndex;

        public int CoordinatorOrder => coordinatorOrder;
        public LivingTrafficRole Role => role;
        public LivingTrafficProfile Profile => LivingTrafficProfile.ForRole(role);
        public RuntimeCollectibleBody CollectibleBody => collectibleBody;
        public Rigidbody Body => body;
        public Transform VisualPivot => visualPivot;
        public LivingTrafficMotionRig MotionRig => motionRig;
        public string StableInstanceId => collectibleBody != null ? collectibleBody.StableInstanceId : string.Empty;
        public bool UsesAuthoredBalance => useAuthoredBalance;
        private bool UsesWorkshopBalance => collectibleBody != null && collectibleBody.Collectible != null &&
            collectibleBody.Collectible.definition != null &&
            (collectibleBody.Collectible.definition.workshopUseDefinitionBalance ||
             collectibleBody.TryGetComponent<WorkshopObjectAuthoring>(out var profile) && profile.hasBalanceOverride);
        public float ExpectedMass => useAuthoredBalance || UsesWorkshopBalance
            ? WorkshopAuthoringValues.Mass(collectibleBody.Collectible)
            : Profile.ExpectedMass;
        public int RewardOverrideHalfUnits => useAuthoredBalance || UsesWorkshopBalance
            ? WorkshopAuthoringValues.Value(collectibleBody.Collectible)
            : Profile.RewardOverrideHalfUnits;

        private CollectibleDefinitionAsset AuthoredBalanceDefinition
        {
            get
            {
                var authoring = collectibleBody != null ? collectibleBody.Collectible : null;
                if (authoring == null || authoring.definition == null)
                    throw new InvalidOperationException("Authored living balance requires a collectible definition: " + name);
                return authoring.definition;
            }
        }

        public bool IsMotorEligible =>
            collectibleBody != null &&
            body != null &&
            CanIssueMotorForce(
                true,
                isActiveAndEnabled,
                collectibleBody.gameObject.activeInHierarchy,
                collectibleBody.State,
                collectibleBody.IsRevealInProgress,
                body.isKinematic);

        internal uint StableSeed => stableSeed;
        internal int Generation => collectibleBody != null ? collectibleBody.Generation : 0;
        internal Vector3 SteeringHeading => steeringHeading;
        internal Vector3 MotorForward => motionRig != null
            ? motionRig.WorldPlanarForward(body != null ? body.rotation : transform.rotation)
            : NormalizePlanar((body != null ? body.rotation : transform.rotation) * Vector3.forward,
                Vector3.forward);
        internal float CommandedSpeed => targetPlanarVelocity.magnitude;
        internal float MeasuredPlanarSpeed => measuredPlanarSpeed;
        internal bool IsObstacleBlocked => obstacleBlocked;
        internal bool IsInStuckRecovery => recoveryEndsAt > Time.fixedTime;
        internal BoxCollider FootprintCollider => footprintCollider;
        internal float PlacementClearanceRadius => collectibleBody.PlacementClearanceRadius;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDisable()
        {
            captureVisualSuspended = false;
            SuspendMotor();
        }

        public void Configure(
            int order,
            LivingTrafficRole trafficRole,
            RuntimeCollectibleBody runtimeCollectibleBody,
            Rigidbody rigidbody,
            Transform existingVisualPivot)
        {
            var configuredMotionRig = motionRig != null ? motionRig : GetComponent<LivingTrafficMotionRig>();
            Configure(
                order,
                trafficRole,
                runtimeCollectibleBody,
                rigidbody,
                existingVisualPivot,
                configuredMotionRig);
        }

        public void Configure(
            int order,
            LivingTrafficRole trafficRole,
            RuntimeCollectibleBody runtimeCollectibleBody,
            Rigidbody rigidbody,
            Transform existingVisualPivot,
            LivingTrafficMotionRig configuredMotionRig)
        {
            if (order < 0) throw new ArgumentOutOfRangeException(nameof(order));
            if (trafficRole != LivingTrafficRole.Vehicle && trafficRole != LivingTrafficRole.Person)
                throw new ArgumentOutOfRangeException(nameof(trafficRole));
            if (runtimeCollectibleBody == null) throw new ArgumentNullException(nameof(runtimeCollectibleBody));
            if (rigidbody == null) throw new ArgumentNullException(nameof(rigidbody));
            if (runtimeCollectibleBody.gameObject != gameObject || rigidbody.gameObject != gameObject)
                throw new ArgumentException("Living traffic references must belong to the wrapper root.");
            if (existingVisualPivot != null && !existingVisualPivot.IsChildOf(transform))
                throw new ArgumentException("The visual pivot must belong to the wrapper hierarchy.",
                    nameof(existingVisualPivot));
            if (trafficRole == LivingTrafficRole.Person &&
                (existingVisualPivot == null || existingVisualPivot == transform))
                throw new ArgumentException("A person requires its existing child visual pivot.",
                    nameof(existingVisualPivot));
            if (configuredMotionRig == null || configuredMotionRig.gameObject != gameObject)
                throw new ArgumentException("Living traffic requires a motion rig on its wrapper root.",
                    nameof(configuredMotionRig));

            ClearMotorBoundaryContext();
            RestoreAuthoredConstraints();
            coordinatorOrder = order;
            role = trafficRole;
            collectibleBody = runtimeCollectibleBody;
            body = rigidbody;
            visualPivot = existingVisualPivot;
            motionRig = configuredMotionRig;
            initialized = false;
            runtimeResetPending = true;
            // Editor bake must serialize the bindings without applying runtime physics policy to
            // the saved Rigidbody. Awake performs the full initialization when the scene plays.
            if (Application.isPlaying) InitializeIfNeeded();
        }

        /// <summary>Use the final saved City reward and mass without changing the role's movement profile.</summary>
        public void ConfigureAuthoredBalance(bool enabled = true)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("Living balance must be authored before play.");
            useAuthoredBalance = enabled;
        }

        public bool CanBeginCapture(bool turboActive)
        {
            return collectibleBody != null &&
                   collectibleBody.State == CaptureLifecycleState.Grounded &&
                   !collectibleBody.IsRevealInProgress;
        }

        public int ResolveCaptureValueHalfUnits(int authoredValueHalfUnits)
        {
            if (authoredValueHalfUnits <= 0) throw new ArgumentOutOfRangeException(nameof(authoredValueHalfUnits));
            return RewardOverrideHalfUnits;
        }

        /// <summary>
        /// Single pure authority for whether the motor may issue force. The Editor validator
        /// exercises the complete lifecycle truth table against this same production predicate.
        /// </summary>
        public static bool CanIssueMotorForce(
            bool simulationEnabled,
            bool componentActive,
            bool bodyActive,
            CaptureLifecycleState state,
            bool revealInProgress,
            bool isKinematic)
        {
            return simulationEnabled &&
                   componentActive &&
                   bodyActive &&
                   state == CaptureLifecycleState.Grounded &&
                   !revealInProgress &&
                   !isKinematic;
        }

        private bool captureVisualSuspended;
        private void OnLocomotionOwnershipRevoked(CaptureLifecycleState next)
        {
            captureVisualSuspended = role == LivingTrafficRole.Person &&
                (next == CaptureLifecycleState.RimContact || next == CaptureLifecycleState.Falling ||
                 next == CaptureLifecycleState.CaptureCommitted);
            ResetRuntimeStateCore();
        }
        public void ResetRuntimeState()
        {
            captureVisualSuspended = false;
            ResetRuntimeStateCore();
        }
        private void ResetRuntimeStateCore()
        {
            ClearMotorBoundaryContext();
            InitializeIfNeeded();
            RestoreAuthoredConstraints();
            runtimeResetPending = true;
            observedGeneration = int.MinValue;
            motorSimulationEnabled = false;
            targetPlanarVelocity = Vector3.zero;
            fleeMemoryUntil = float.NegativeInfinity;
            nextRoamDecisionAt = float.NegativeInfinity;
            roamOrdinal = 0;
            ClearCollisionCooldowns();
            ResetMotionState();
        }

        public void ValidateOrThrow()
        {
            if (coordinatorOrder < 0)
                throw new InvalidOperationException($"Living traffic has a negative coordinator order: {name}");
            if (role != LivingTrafficRole.Vehicle && role != LivingTrafficRole.Person)
                throw new InvalidOperationException($"Living traffic has an unknown role: {name}");
            if (collectibleBody == null || collectibleBody.gameObject != gameObject)
                throw new InvalidOperationException($"Living traffic requires its wrapper RuntimeCollectibleBody: {name}");
            if (body == null || body.gameObject != gameObject || body != collectibleBody.Body)
                throw new InvalidOperationException($"Living traffic requires the collectible root Rigidbody: {name}");
            if (string.IsNullOrWhiteSpace(collectibleBody.StableInstanceId))
                throw new InvalidOperationException($"Living traffic requires a stable instance id: {name}");
            if (visualPivot != null && !visualPivot.IsChildOf(transform))
                throw new InvalidOperationException($"Living traffic visual pivot is outside its wrapper: {name}");
            if (role == LivingTrafficRole.Person && (visualPivot == null || visualPivot == transform))
                throw new InvalidOperationException($"Living person requires an existing child visual pivot: {name}");
            if (motionRig == null || motionRig.gameObject != gameObject)
                throw new InvalidOperationException($"Living traffic requires its wrapper motion rig: {name}");
            motionRig.ValidateOrThrow(role);

            var profile = Profile;
            if (!float.IsFinite(profile.CruiseSpeed) || profile.CruiseSpeed <= 0f ||
                !float.IsFinite(profile.FleeSpeed) || profile.FleeSpeed < profile.CruiseSpeed ||
                !float.IsFinite(profile.ThreatEdgeDistance) || profile.ThreatEdgeDistance <= 0f ||
                !float.IsFinite(profile.ThreatMemorySeconds) || profile.ThreatMemorySeconds < 0f ||
                !float.IsFinite(profile.ObstacleLookahead) || profile.ObstacleLookahead <= 0f ||
                !float.IsFinite(profile.MaximumAcceleration) || profile.MaximumAcceleration <= 0f ||
                !float.IsFinite(profile.MaximumHeadingTurnDegreesPerSecond) ||
                profile.MaximumHeadingTurnDegreesPerSecond <= 0f ||
                profile.RewardOverrideHalfUnits <= 0)
                throw new InvalidOperationException($"Living traffic profile is invalid: {name}");
            var expectedMass = ExpectedMass;
            if (!float.IsFinite(expectedMass) || expectedMass <= 0f || RewardOverrideHalfUnits <= 0)
                throw new InvalidOperationException("Living traffic balance is invalid: " + name);
            if (!Mathf.Approximately(body.mass, expectedMass))
                throw new InvalidOperationException(
                    $"Living traffic mass differs from its selected balance: {collectibleBody.StableInstanceId} " +
                    $"expected={expectedMass:F3} actual={body.mass:F3}");
        }

        internal void InitializeIfNeeded()
        {
            if (initialized) return;
            if (collectibleBody == null) collectibleBody = GetComponent<RuntimeCollectibleBody>();
            if (body == null) body = GetComponent<Rigidbody>();
            if (motionRig == null) motionRig = GetComponent<LivingTrafficMotionRig>();
            if (collectibleBody == null || body == null || motionRig == null)
                ValidateOrThrow();
            collectibleBody.InitializeIfNeeded();
            collectibleBody.LocomotionOwnershipRevoked -= OnLocomotionOwnershipRevoked;
            collectibleBody.LocomotionOwnershipRevoked += OnLocomotionOwnershipRevoked;
            ValidateOrThrow();
            stableSeed = HashStableId(collectibleBody.StableInstanceId);
            if (stableSeed == 0u) stableSeed = 0x9e3779b9u;
            authoredBodyConstraints = body.constraints;
            authoredMaximumAngularVelocity = body.maxAngularVelocity;
            motionRig.InitializeIfNeeded();
            footprintCollider = GetComponent<BoxCollider>();
            if (footprintCollider == null)
                throw new InvalidOperationException($"Living traffic requires its wrapper BoxCollider: {name}");
            if (role == LivingTrafficRole.Person)
                personReaction = new LivingTrafficPersonReaction(this, body, collectibleBody, motionRig, footprintCollider);
            if (role == LivingTrafficRole.Vehicle)
            {
                collisionPartnerIds = new int[CollisionCooldownSlotCount];
                collisionCooldownUntil = new float[CollisionCooldownSlotCount];
                footprintCollider = GetComponent<BoxCollider>();
                if (footprintCollider == null)
                    throw new InvalidOperationException($"Living vehicle requires its wrapper BoxCollider: {name}");
                rearClearanceHits = new Collider[RearClearanceHitCapacity];
                rearClearanceCastHits = new RaycastHit[RearClearanceHitCapacity];
            }
            previousMotionPosition = body.position;
            hasMotionSample = false;
            initialized = true;
            runtimeResetPending = true;
        }

        internal bool PrepareForDecision(float now)
        {
            InitializeIfNeeded();
            if (!IsMotorEligible)
            {
                SuspendMotor();
                return false;
            }

            if (runtimeResetPending || observedGeneration != collectibleBody.Generation)
                ResetDeterministicGeneration(now);
            return true;
        }

        internal Vector3 SelectRoamingHeading(float now)
        {
            if (now + 0.000001f < nextRoamDecisionAt) return roamingHeading;

            roamOrdinal++;
            var headingHash = MixHash(stableSeed, unchecked((uint)observedGeneration), roamOrdinal, 0x7f4a7c15u);
            var turnHash = MixHash(stableSeed, roamOrdinal, unchecked((uint)observedGeneration), 0x94d049bbu);
            var signedTurn = HashToUnitFloat(turnHash) * 150f - 75f;
            var candidate = Quaternion.AngleAxis(signedTurn, Vector3.up) * roamingHeading;
            if (candidate.sqrMagnitude <= MinimumPlanarMagnitudeSquared)
                candidate = DirectionFromHash(headingHash);
            roamingHeading = NormalizePlanar(candidate, DirectionFromHash(headingHash));

            var minimumSeconds = role == LivingTrafficRole.Vehicle ? 1.6f : 1f;
            var rangeSeconds = role == LivingTrafficRole.Vehicle ? 1.8f : 1.2f;
            nextRoamDecisionAt = now + minimumSeconds + HashToUnitFloat(headingHash) * rangeSeconds;
            return roamingHeading;
        }

        internal void RememberFleeHeading(Vector3 heading, float memoryUntil)
        {
            rememberedFleeHeading = NormalizePlanar(heading, steeringHeading);
            fleeMemoryUntil = memoryUntil;
        }

        internal bool TryRecallFleeHeading(float now, out Vector3 heading)
        {
            if (now <= fleeMemoryUntil && rememberedFleeHeading.sqrMagnitude > MinimumPlanarMagnitudeSquared)
            {
                heading = rememberedFleeHeading;
                return true;
            }
            heading = Vector3.zero;
            return false;
        }

        internal Vector3 DeterministicDirection(uint salt)
        {
            return DirectionFromHash(MixHash(stableSeed, unchecked((uint)observedGeneration), salt, 0x85ebca6bu));
        }

        private bool personCourseRequiresPivot, personPreciseTurn, personMayTurnWhileStopped;
        private bool personRetreating;

        internal void SetPersonRetreatDecision(Vector3 heading, float speed)
        {
            ReleaseBlockedPersonTurn();
            personRetreating = true;
            steeringHeading = MotorForward;
            targetPlanarVelocity = NormalizePlanar(heading, -MotorForward) * Mathf.Clamp(speed, 0f, 1f);
        }
        private float personYawDragCompensation, previousPersonYawForce, previousPersonYawSpeed, previousPersonYawTarget;
        private bool hasPersonYawSample;

        internal void SetPersonCourseTurnContext(bool requiresPivot, bool mayTurnWhileStopped)
        {
            personCourseRequiresPivot = requiresPivot;
            personMayTurnWhileStopped = mayTurnWhileStopped;
        }

        internal void SetMotorDecision(Vector3 desiredHeading, float desiredSpeed, float decisionSeconds)
        {
            personRetreating = false;
            var fallback = steeringHeading.sqrMagnitude > MinimumPlanarMagnitudeSquared
                ? steeringHeading
                : DeterministicDirection(0x27d4eb2fu);
            desiredHeading = NormalizePlanar(desiredHeading, fallback);
            if (role == LivingTrafficRole.Person)
            {
                // The motor owns the physical turn. A second target-heading integrator hid
                // sharp reversals until sideways translation was already under way.
                steeringHeading = desiredHeading;
                targetPlanarVelocity = desiredHeading * Mathf.Max(0f, desiredSpeed);
                return;
            }
            // The swept route is certified for this world heading from the actual
            // body pose. Delaying the command makes the motor travel a straighter,
            // untested arc. Physical steering, yaw rate and acceleration remain
            // bounded in ApplyVehicleMotor, just as for a retained maneuver.
            steeringHeading = desiredHeading;
            targetPlanarVelocity = desiredHeading * Mathf.Max(0f, desiredSpeed);
        }

        internal bool AllowVehicleContactEscape(bool fleeing)
        {
            // One contact approach per threat episode. Keeping the hole at a wall
            // must not re-arm the throttle after every short collision cooldown.
            if (fleeing) lastContactEscapeThreatAt = Time.fixedTime;
            else if (Time.fixedTime - lastContactEscapeThreatAt >= 1f &&
                     Time.fixedTime - lastContactEscapeSolidAt >= 1f) contactEscapeSpent = false;
            if (VehicleRecoveryRequested || IsInStuckRecovery) contactEscapeSpent = true;
            contactEscapeActive = role == LivingTrafficRole.Vehicle && fleeing &&
                                  !contactEscapeSpent && IsMotorEligible;
            return contactEscapeActive;
        }

        private void ObserveVehicleEscapeContact(Collision collision, Vector3 normal, float closingSpeed)
        {
            if (role != LivingTrafficRole.Vehicle || !contactEscapeActive && !contactEscapeSpent) return;
            var other = collision.rigidbody;
            if (other == body) return;
            // Floor normals have already been excluded. Light loose props keep
            // their existing nudge behavior; solid geometry and vehicles end flight.
            var solid = other == null || other.isKinematic || other.mass > body.mass * .3f ||
                        other.TryGetComponent<LivingTrafficAgent>(out _);
            if (!solid) return;
            lastContactEscapeSolidAt = Time.fixedTime;
            if (!contactEscapeActive || !float.IsFinite(closingSpeed) || closingSpeed <= .1f) return;
            contactEscapeSpent = true;
            contactEscapeActive = false;
            ReceiveContactYield(normal, closingSpeed);
        }

        internal bool TryGetActivePersonTurn(out Vector3 heading)
        {
            heading = personTurnTargetHeading;
            return role == LivingTrafficRole.Person && personReorienting;
        }

        internal bool TryGetPlannedPersonTurn(out Vector3 heading, out bool active)
        {
            active = personReorienting;
            heading = active ? personTurnTargetHeading : steeringHeading;
            if (role != LivingTrafficRole.Person || !IsMotorEligible || IsInPersonReaction || personRetreating) return false;
            active |= new Vector2(body.linearVelocity.x, body.linearVelocity.z).sqrMagnitude <=
                LivingTrafficProfile.PersonTurnInPlaceSpeed * LivingTrafficProfile.PersonTurnInPlaceSpeed &&
                Mathf.Abs(body.angularVelocity.y) > 0.5f * Mathf.Deg2Rad;
            if (active) return true;
            var entry = personMayTurnWhileStopped ? 0.5f :
                personCourseRequiresPivot ? 5f : LivingTrafficProfile.PersonBrakeTurnEntryDegrees;
            return (CommandedSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold || personMayTurnWhileStopped) &&
                Vector3.Angle(MotorForward, heading) >= entry;
        }

        internal float PersonProbeYaw(Vector3 forward, Vector3 heading)
        {
            var yaw = Vector3.SignedAngle(forward, heading, Vector3.up);
            var side = yaw < 0f ? -1 : 1;
            // Match the motor's retained side only for its actual cached target.
            if (personReorienting && heading == personTurnTargetHeading && Mathf.Abs(yaw) > 175f)
                side = personTurnSide;
            else if (Mathf.Abs(yaw) > 179f)
                side = (stableSeed & 1u) == 0u ? -1 : 1;
            // Choosing the opposite side near 180 degrees traverses the complement
            // (e.g. +181 for a signed -179 target), not a different endpoint.
            return side * yaw < 0f ? side * (360f - Mathf.Abs(yaw)) : yaw;
        }

        internal void ReleaseBlockedPersonTurn()
        {
            if (role != LivingTrafficRole.Person) return;
            personReorienting = false;
            personTurnTargetHeading = Vector3.zero;
            personTurnSide = 0;
            personTurnBestErrorDegrees = personTurnNoProgressSeconds = 0f;
        }

        internal void SetBlockedByObstacle(bool blocked)
        {
            obstacleBlocked = blocked;
        }

        internal void ApplyMotor(float fixedDeltaTime, bool simulationEnabled)
        {
            InitializeIfNeeded();
            if (!float.IsFinite(fixedDeltaTime) || fixedDeltaTime <= 0f)
            {
                SuspendMotor();
                return;
            }
            motorSimulationEnabled = CanIssueMotorForce(
                simulationEnabled,
                isActiveAndEnabled,
                collectibleBody.gameObject.activeInHierarchy,
                collectibleBody.State,
                collectibleBody.IsRevealInProgress,
                body.isKinematic);
            if (!motorSimulationEnabled)
            {
                SuspendMotor();
                return;
            }

            if (runtimeResetPending || observedGeneration != collectibleBody.Generation)
                ResetDeterministicGeneration(Time.fixedTime);

            var displacement = SampleMeasuredDisplacement(fixedDeltaTime);
            if (personReaction != null && personReaction.Tick(Time.fixedTime, fixedDeltaTime))
            {
                groundedUprightConstraintsApplied = false;
                personReorienting = false;
                hasPersonTractionSample = false;
                personTractionCompensation = 0f;
                return;
            }
            ApplyGroundedUprightConstraints();
            var velocity = body.linearVelocity;
            var planarVelocity = new Vector3(velocity.x, 0f, velocity.z);
            if (role == LivingTrafficRole.Vehicle)
            {
                UpdateVehicleRecovery(Time.fixedTime, fixedDeltaTime, displacement);
                ApplyVehicleMotor(fixedDeltaTime, planarVelocity, displacement);
            }
            else
            {
                ApplyPersonMotor(fixedDeltaTime, planarVelocity, displacement);
            }
        }

        internal void RefreshPersonReactionVisuals()
        {
            if (!motorSimulationEnabled || runtimeResetPending ||
                observedGeneration != collectibleBody.Generation || !IsMotorEligible) return;
            personReaction?.RefreshVisualPose();
        }

        internal void PauseMotor()
        {
            ClearMotorBoundaryContext();
            personReaction?.RevokeDownClearance();
            // The session freezes physics time. Keep the exact pose/phase and steering
            // state so entering a menu cannot snap a runner back to its source A-pose.
            motorSimulationEnabled = false;
            targetPlanarVelocity = Vector3.zero;
            hasMotionSample = false;
        }

        internal void SuspendMotor()
        {
            ClearMotorBoundaryContext();
            motorSimulationEnabled = false;
            targetPlanarVelocity = Vector3.zero;
            RestoreAuthoredConstraints();
            ResetMotionState();
            if (!IsMotorEligible)
            {
                runtimeResetPending = true;
                fleeMemoryUntil = float.NegativeInfinity;
                rememberedFleeHeading = Vector3.zero;
                steeringHeading = Vector3.zero;
                roamingHeading = Vector3.zero;
                nextRoamDecisionAt = float.NegativeInfinity;
            }
        }

        private void ResetDeterministicGeneration(float now)
        {
            captureVisualSuspended = false;
            observedGeneration = collectibleBody.Generation;
            roamOrdinal = 0;
            steeringHeading = MotorForward;
            roamingHeading = steeringHeading;
            rememberedFleeHeading = Vector3.zero;
            targetPlanarVelocity = Vector3.zero;
            fleeMemoryUntil = float.NegativeInfinity;
            var durationHash = MixHash(stableSeed, unchecked((uint)observedGeneration), 0u, 0xd3a2646cu);
            var minimumSeconds = role == LivingTrafficRole.Vehicle ? 1.6f : 1f;
            var rangeSeconds = role == LivingTrafficRole.Vehicle ? 1.8f : 1.2f;
            nextRoamDecisionAt = now + minimumSeconds + HashToUnitFloat(durationHash) * rangeSeconds;
            runtimeResetPending = false;
            ClearCollisionCooldowns();
            ResetMotionState();
        }

        private void ApplyVehicleMotor(float fixedDeltaTime, Vector3 planarVelocity, Vector3 displacement)
        {
            var forward = MotorForward;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            var forwardSpeed = Vector3.Dot(planarVelocity, forward);
            // Estimate the actual support drag from the previous physical step. This
            // preserves the authored net acceleration despite contact friction; it
            // neither replaces Rigidbody velocity nor changes capture materials.
            if (hasVehicleTractionSample && ContactYieldRemaining <= 0f && !IsObstacleBlocked && !IsInStuckRecovery &&
                previousVehicleSpeed > 0.1f && forwardSpeed > 0.1f)
            {
                var observedAcceleration = (forwardSpeed - previousVehicleSpeed) / fixedDeltaTime;
                var supportDrag = previousVehicleForce - observedAcceleration -
                    forwardSpeed * body.linearDamping;
                vehicleTractionCompensation = Mathf.Lerp(vehicleTractionCompensation,
                    Mathf.Clamp(supportDrag, 0f, Profile.MaximumAcceleration),
                    1f - Mathf.Exp(-fixedDeltaTime / 0.08f));
            }
            var lateralSpeed = Vector3.Dot(planarVelocity, right);
            var targetSpeed = targetPlanarVelocity.magnitude;
            var targetHeading = targetSpeed > 0.0001f ? targetPlanarVelocity / targetSpeed : forward;
            var headingErrorDegrees = Vector3.SignedAngle(forward, targetHeading, Vector3.up);
            var requestedSteeringDegrees = Mathf.Clamp(
                headingErrorDegrees,
                -LivingTrafficProfile.VehicleMaximumFrontSteerDegrees,
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees);

            float targetForwardSpeed;
            if (IsInStuckRecovery)
            {
                targetForwardSpeed = -LivingTrafficProfile.VehicleRecoveryReverseSpeed;
                headingErrorDegrees = recoverySteerSign * LivingTrafficProfile.VehicleRecoverySteerDegrees;
                requestedSteeringDegrees = headingErrorDegrees;
            }
            else
            {
                var absoluteHeadingError = Mathf.Abs(headingErrorDegrees);
                // A steering-limited car needs forward travel to negotiate a turn. The
                // previous cos² rule reduced a 90-degree request to a crawl, which also
                // removed nearly all yaw authority and trapped whole groups in slow loops.
                // Clearance is decided by the coordinator; a confirmed blockage still
                // commands zero, while a clear arc keeps useful, bounded turning speed.
                var headingSpeedScale = Mathf.Lerp(1f, 0.55f,
                    Mathf.Clamp01(absoluteHeadingError / 90f));
                targetForwardSpeed = targetSpeed * headingSpeedScale;
            }

            var longitudinalError = targetForwardSpeed - forwardSpeed;
            var longitudinalAcceleration = longitudinalError / fixedDeltaTime +
                                           targetForwardSpeed * body.linearDamping;
            longitudinalAcceleration = longitudinalAcceleration >= 0f
                ? Mathf.Min(longitudinalAcceleration, Profile.MaximumAcceleration)
                : Mathf.Max(longitudinalAcceleration, -LivingTrafficProfile.VehicleBrakeAcceleration);
            if (targetForwardSpeed > 0.1f && !IsObstacleBlocked)
                longitudinalAcceleration += vehicleTractionCompensation;
            previousVehicleForce = longitudinalAcceleration;
            previousVehicleSpeed = forwardSpeed;
            hasVehicleTractionSample = targetForwardSpeed > 0.1f && !IsObstacleBlocked && ContactYieldRemaining <= 0f;
            if (float.IsFinite(longitudinalAcceleration))
                body.AddForce(FilterContactAcceleration(forward * longitudinalAcceleration), ForceMode.Acceleration);

            var lateralAcceleration = Mathf.Clamp(
                -lateralSpeed / fixedDeltaTime,
                -LivingTrafficProfile.VehicleLateralGripAcceleration,
                LivingTrafficProfile.VehicleLateralGripAcceleration);
            if (float.IsFinite(lateralAcceleration))
                body.AddForce(FilterContactAcceleration(right * lateralAcceleration), ForceMode.Acceleration);

            // Preserve signed measured travel so reverse yaw agrees with the planned
            // rear arc. A blocked target speed must not create a turn in place.
            var desiredYawRateDegrees = Mathf.Clamp(
                forwardSpeed * VehicleSteeringCurvature(requestedSteeringDegrees, motionRig.WheelbaseMetres) *
                Mathf.Rad2Deg,
                -Profile.MaximumHeadingTurnDegreesPerSecond,
                Profile.MaximumHeadingTurnDegreesPerSecond);
            var targetYawRadians = desiredYawRateDegrees * Mathf.Deg2Rad;
            var yawAcceleration = (targetYawRadians - body.angularVelocity.y) /
                                  fixedDeltaTime + targetYawRadians * body.angularDamping;
            var yawAccelerationCap = LivingTrafficProfile.VehicleYawAccelerationDegreesPerSecondSquared *
                                     Mathf.Deg2Rad;
            // Slow reverse arcs still encounter the floor's yaw friction. Estimate
            // that support resistance from the previous real angular response, just
            // as longitudinal traction does; never create yaw without measured travel.
            var canSteer = Mathf.Abs(forwardSpeed) > 0.12f && Mathf.Abs(targetYawRadians) > 0.015f;
            if (canSteer && hasVehicleYawSample && targetYawRadians * previousVehicleYawTarget > 0f)
            {
                var observedAcceleration = (body.angularVelocity.y - previousVehicleYawSpeed) / fixedDeltaTime;
                var drag = previousVehicleYawForce - observedAcceleration - body.angularVelocity.y * body.angularDamping;
                var resisted = Mathf.Max(0f, drag * Mathf.Sign(previousVehicleYawTarget));
                vehicleYawDragCompensation = Mathf.Lerp(vehicleYawDragCompensation,
                    Mathf.Min(resisted, yawAccelerationCap), 1f - Mathf.Exp(-fixedDeltaTime / 0.08f));
            }
            else vehicleYawDragCompensation = 0f;
            if (canSteer) yawAcceleration += Mathf.Sign(targetYawRadians) * vehicleYawDragCompensation;
            yawAcceleration = Mathf.Clamp(yawAcceleration, -yawAccelerationCap, yawAccelerationCap);
            previousVehicleYawForce = yawAcceleration;
            previousVehicleYawSpeed = body.angularVelocity.y;
            previousVehicleYawTarget = targetYawRadians;
            hasVehicleYawSample = canSteer;
            if (float.IsFinite(yawAcceleration))
                body.AddTorque(Vector3.up * yawAcceleration, ForceMode.Acceleration);

            var signedLongitudinalDistance = Vector3.Dot(displacement, forward);
            motionRig.ApplyVehicleVisuals(
                signedLongitudinalDistance,
                requestedSteeringDegrees,
                measuredPlanarSpeed,
                fixedDeltaTime);
        }

        private void ApplyPersonMotor(float fixedDeltaTime, Vector3 planarVelocity, Vector3 displacement)
        {
            if (personRetreating)
            {
                // Only the coordinator's short, continuously rechecked rear recovery
                // uses this path. Keep the real body facing and all collisions active.
                var desired = targetPlanarVelocity;
                var next = Vector3.MoveTowards(planarVelocity, desired, Profile.MaximumAcceleration * fixedDeltaTime);
                var damping = Mathf.Max(0.05f, 1f - body.linearDamping * fixedDeltaTime);
                body.AddForce(FilterContactAcceleration((next / damping - planarVelocity) / fixedDeltaTime),
                    ForceMode.Acceleration);
                var yawBrake = Mathf.Clamp(-body.angularVelocity.y / fixedDeltaTime,
                    -LivingTrafficProfile.PersonYawAccelerationDegreesPerSecondSquared * Mathf.Deg2Rad,
                    LivingTrafficProfile.PersonYawAccelerationDegreesPerSecondSquared * Mathf.Deg2Rad);
                body.AddTorque(Vector3.up * yawBrake, ForceMode.Acceleration);
                hasPersonTractionSample = hasPersonYawSample = false;
                // Existing idle pose, never play a forward run during backward steps.
                var forwardTravel = Vector3.Dot(displacement, MotorForward);
                var recoveryForwardSpeed = Vector3.Dot(planarVelocity, MotorForward);
                motionRig.ApplyPersonVisuals(Mathf.Max(0f, forwardTravel), Mathf.Max(0f, recoveryForwardSpeed), Profile.FleeSpeed, fixedDeltaTime);
                return;
            }
            var forward = MotorForward;
            var targetSpeed = targetPlanarVelocity.magnitude;
            var targetHeading = targetPlanarVelocity.sqrMagnitude > MinimumPlanarMagnitudeSquared
                ? targetPlanarVelocity / targetSpeed
                : personMayTurnWhileStopped ? steeringHeading : forward;
            var headingErrorDegrees = Vector3.SignedAngle(forward, targetHeading, Vector3.up);
            var turnEntryDegrees = personMayTurnWhileStopped ? 0.5f :
                personCourseRequiresPivot ? 5f : LivingTrafficProfile.PersonBrakeTurnEntryDegrees;
            if (!personReorienting && (targetSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold || personMayTurnWhileStopped) &&
                Mathf.Abs(headingErrorDegrees) >= turnEntryDegrees)
            {
                // Obstacle courses are certified as pivot then translation. Do not
                // spend that clearance by walking an uncertified arc while turning.
                personPreciseTurn = personCourseRequiresPivot;
                personReorienting = true;
                personTurnTargetHeading = targetHeading;
                personTurnBestErrorDegrees = Mathf.Abs(headingErrorDegrees);
                personTurnNoProgressSeconds = 0f;
                personTurnSide = Mathf.Abs(headingErrorDegrees) > 179f
                    ? ((stableSeed & 1u) == 0u ? -1 : 1)
                    : (headingErrorDegrees < 0f ? -1 : 1);
            }

            var planarSpeed = planarVelocity.magnitude;
            var turnAllowed = true;
            if (personReorienting)
            {
                personPreciseTurn |= personCourseRequiresPivot;
                var turnExitDegrees = personPreciseTurn ? 0.5f : LivingTrafficProfile.PersonBrakeTurnExitDegrees;
                // Finish one bounded shortest turn instead of chasing a new side every
                // 10 Hz avoidance decision. Brake before the face can pass the velocity.
                targetHeading = personTurnTargetHeading;
                headingErrorDegrees = Vector3.SignedAngle(forward, targetHeading, Vector3.up);
                if (Mathf.Abs(headingErrorDegrees) > 175f)
                    headingErrorDegrees = Mathf.Abs(headingErrorDegrees) * personTurnSide;
                turnAllowed = planarSpeed <= LivingTrafficProfile.PersonTurnInPlaceSpeed;
                var remainingTurn = Mathf.Abs(headingErrorDegrees);
                if (remainingTurn <= personTurnBestErrorDegrees - 2f)
                {
                    personTurnBestErrorDegrees = remainingTurn;
                    personTurnNoProgressSeconds = 0f;
                }
                else if (turnAllowed) personTurnNoProgressSeconds += fixedDeltaTime;
                else personTurnNoProgressSeconds = 0f;

                // A contact can physically prevent a previously chosen turn. Revoke
                // only a stalled target during the coordinator's real safety brake;
                // ordinary progressing turns keep their stable heading and side.
                if (obstacleBlocked && targetSpeed <= LivingTrafficProfile.PersonMovingSpeedThreshold &&
                    personTurnNoProgressSeconds >= 2f &&
                    remainingTurn > turnExitDegrees)
                {
                    personReorienting = false;
                    personTurnTargetHeading = Vector3.zero;
                    personTurnSide = 0;
                    personTurnBestErrorDegrees = personTurnNoProgressSeconds = 0f;
                    targetHeading = forward;
                    headingErrorDegrees = 0f;
                }
                if (turnAllowed && Mathf.Abs(headingErrorDegrees) <=
                    turnExitDegrees &&
                    Mathf.Abs(body.angularVelocity.y) * Mathf.Rad2Deg <=
                    LivingTrafficProfile.PersonTurnSettleDegreesPerSecond)
                    personReorienting = false;
            }

            var alignment = Mathf.Max(0f, Vector3.Dot(forward, targetHeading));
            var desiredForwardSpeed = personReorienting ? 0f : targetSpeed * alignment * alignment;
            var desiredVelocity = forward * desiredForwardSpeed;
            var nextVelocity = Vector3.MoveTowards(
                planarVelocity, desiredVelocity, Profile.MaximumAcceleration * fixedDeltaTime);
            // Unity applies linear damping after acceleration. Compensate the existing
            // damping so the authored cruise/flee speeds remain reachable, including at
            // coarse fixed steps; do not increase either balance speed.
            var dampingScale = Mathf.Max(0.05f, 1f - body.linearDamping * fixedDeltaTime);
            var acceleration = (nextVelocity / dampingScale - planarVelocity) / fixedDeltaTime;
            var forwardSpeed = Vector3.Dot(planarVelocity, forward);
            var driving = !personReorienting && !IsObstacleBlocked && ContactYieldRemaining <= 0f &&
                          desiredForwardSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold;
            // A safe crawl command can be smaller than floor friction. Compensate
            // measured support resistance, as the vehicle motor does, so a turn
            // can finish with real forward travel instead of another failed pivot.
            if (driving && hasPersonTractionSample &&
                Vector3.Dot(forward, previousPersonTractionHeading) > 0.99f)
            {
                var observedAcceleration = (forwardSpeed - previousPersonSpeed) / fixedDeltaTime;
                var supportDrag = previousPersonForce - observedAcceleration - forwardSpeed * body.linearDamping;
                personTractionCompensation = Mathf.Lerp(personTractionCompensation,
                    Mathf.Clamp(supportDrag, 0f, Profile.MaximumAcceleration),
                    1f - Mathf.Exp(-fixedDeltaTime / 0.08f));
            }
            else personTractionCompensation = 0f;
            if (driving) acceleration += forward * personTractionCompensation;
            previousPersonForce = Vector3.Dot(acceleration, forward);
            previousPersonSpeed = forwardSpeed;
            previousPersonTractionHeading = forward;
            hasPersonTractionSample = driving;
            if (IsFinite(acceleration)) body.AddForce(FilterContactAcceleration(acceleration), ForceMode.Acceleration);

            var maximumYawRate = personReorienting
                ? LivingTrafficProfile.PersonTurnInPlaceDegreesPerSecond
                : LivingTrafficProfile.PersonMovingTurnDegreesPerSecond;
            var desiredYawRateDegrees = Mathf.Clamp(
                turnAllowed ? headingErrorDegrees * 12f : 0f,
                -maximumYawRate,
                maximumYawRate);
            if (targetSpeed <= LivingTrafficProfile.PersonMovingSpeedThreshold && !personReorienting)
                desiredYawRateDegrees = 0f;
            var yawAcceleration = (desiredYawRateDegrees * Mathf.Deg2Rad - body.angularVelocity.y) /
                                  fixedDeltaTime;
            var yawAccelerationCap = LivingTrafficProfile.PersonYawAccelerationDegreesPerSecondSquared *
                                     Mathf.Deg2Rad;
            // The full body rests on the floor while pivoting. Compensate measured
            // support resistance using the existing vehicle motor's response model;
            // otherwise static friction leaves a permanent ~5-degree facing error.
            // Retain the authored acceleration and angular-speed limits.
            var targetYawRadians = desiredYawRateDegrees * Mathf.Deg2Rad;
            var precisePivot = personReorienting && personPreciseTurn && turnAllowed &&
                Mathf.Abs(targetYawRadians) > 0.001f;
            if (precisePivot && hasPersonYawSample && targetYawRadians * previousPersonYawTarget > 0f)
            {
                var observedAcceleration = (body.angularVelocity.y - previousPersonYawSpeed) / fixedDeltaTime;
                var drag = previousPersonYawForce - observedAcceleration - body.angularVelocity.y * body.angularDamping;
                var resisted = Mathf.Max(0f, drag * Mathf.Sign(previousPersonYawTarget));
                personYawDragCompensation = Mathf.Lerp(personYawDragCompensation,
                    Mathf.Min(resisted, yawAccelerationCap), 1f - Mathf.Exp(-fixedDeltaTime / 0.08f));
            }
            else personYawDragCompensation = 0f;
            if (precisePivot) yawAcceleration += Mathf.Sign(targetYawRadians) * personYawDragCompensation;
            yawAcceleration = Mathf.Clamp(yawAcceleration, -yawAccelerationCap, yawAccelerationCap);
            if (precisePivot)
                yawAcceleration = Mathf.Clamp(yawAcceleration,
                    (-maximumYawRate * Mathf.Deg2Rad - body.angularVelocity.y) / fixedDeltaTime,
                    (maximumYawRate * Mathf.Deg2Rad - body.angularVelocity.y) / fixedDeltaTime);
            yawAcceleration = Mathf.Clamp(yawAcceleration, -yawAccelerationCap, yawAccelerationCap);
            previousPersonYawForce = yawAcceleration;
            previousPersonYawSpeed = body.angularVelocity.y;
            previousPersonYawTarget = targetYawRadians;
            hasPersonYawSample = precisePivot;
            if (float.IsFinite(yawAcceleration))
                body.AddTorque(Vector3.up * yawAcceleration, ForceMode.Acceleration);

            // Collision pushes and reverse/sideways drift must never play a forward run.
            // In-place reorientation uses a quiet pose instead of running while spinning.
            var measuredDistance = personReorienting ? 0f : Mathf.Max(0f, Vector3.Dot(displacement, forward));
            motionRig.ApplyPersonVisuals(
                measuredDistance,
                measuredDistance / fixedDeltaTime,
                Profile.FleeSpeed,
                fixedDeltaTime);
        }

        private Vector3 SampleMeasuredDisplacement(float fixedDeltaTime)
        {
            var currentPosition = body.position;
            var displacement = Vector3.zero;
            if (hasMotionSample)
            {
                displacement = currentPosition - previousMotionPosition;
                displacement.y = 0f;
                var maximumPlausibleDistance = Mathf.Max(Profile.FleeSpeed * fixedDeltaTime * 3f, 0.35f);
                if (!IsFinite(displacement) || displacement.sqrMagnitude >
                    maximumPlausibleDistance * maximumPlausibleDistance)
                    displacement = Vector3.zero;
            }
            previousMotionPosition = currentPosition;
            hasMotionSample = true;
            measuredPlanarSpeed = new Vector2(displacement.x, displacement.z).magnitude / fixedDeltaTime;
            return displacement;
        }

        internal static float VehicleSteeringCurvature(float steeringDegrees, float wheelbaseMetres)
        {
            var boundedSteering = Mathf.Clamp(steeringDegrees,
                -LivingTrafficProfile.VehicleMaximumFrontSteerDegrees,
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees);
            return Mathf.Tan(boundedSteering * Mathf.Deg2Rad) / Mathf.Max(0.3f, wheelbaseMetres);
        }

        internal void BindManeuverOwner(LivingTrafficCoordinator coordinator)
        {
            maneuverCoordinator = coordinator;
        }

        internal bool VehicleRecoveryRequested => role == LivingTrafficRole.Vehicle &&
            IsMotorEligible && maneuverCoordinator != null && !vehicleManeuverControlled &&
            stuckDemandSeconds + 0.000001f >= LivingTrafficProfile.VehicleStuckTriggerSeconds;
        internal float PlannedReverseTravel => plannedReverseTravel;
        internal float VehicleRecoveryCooldownUntil =>
            recoveryEndsAt > float.NegativeInfinity && Time.fixedTime >= recoveryEndsAt
                ? Mathf.Max(recoveryCooldownUntil, Time.fixedTime + LivingTrafficProfile.VehicleRecoveryCooldownSeconds)
                : recoveryCooldownUntil;

        internal void SetVehicleManeuverControl(bool active)
        {
            vehicleManeuverControlled = active;
            if (active) stuckDemandSeconds = 0f;
        }

        internal void SetVehicleManeuverDecision(Vector3 heading, float speed)
        {
            // The full swept route uses this same target. Wheel steering and physical
            // yaw remain limited in ApplyVehicleMotor; do not add a second target lag.
            steeringHeading = NormalizePlanar(heading, MotorForward);
            targetPlanarVelocity = steeringHeading * Mathf.Clamp(speed, 0f, Profile.FleeSpeed);
        }

        internal bool TryBeginPlannedVehicleReverse(float now, int steerSign, float distance)
        {
            FinishExpiredVehicleRecovery(now);
            if (role != LivingTrafficRole.Vehicle || !IsMotorEligible || !vehicleManeuverControlled ||
                IsInStuckRecovery || now < recoveryCooldownUntil || distance < 0.12f) return false;
            distance = Mathf.Min(distance, LivingTrafficProfile.VehicleRearClearanceDistance);
            if (MeasureRearPath(distance, steerSign, out _, out _, out _) < distance - 0.001f) return false;
            recoverySteerSign = Math.Sign(steerSign);
            plannedReverseTravel = 0f;
            plannedReverseDistance = distance;
            plannedReverseActive = true;
            // Short legs end on actual travel, not distance / nominal speed. Starting
            // from rest previously made the timer expire before the planned pose existed.
            recoveryEndsAt = now + LivingTrafficProfile.VehicleRecoveryMaximumSeconds;
            return true;
        }

        internal void CancelPlannedVehicleReverse(float now)
        {
            if (!plannedReverseActive) return;
            plannedReverseActive = false;
            recoveryEndsAt = float.NegativeInfinity;
            recoveryCooldownUntil = Mathf.Max(recoveryCooldownUntil,
                now + LivingTrafficProfile.VehicleRecoveryCooldownSeconds);
            stuckDemandSeconds = 0f;
        }

        private void FinishExpiredVehicleRecovery(float now)
        {
            // Decide runs before ApplyMotor. An expired burst must establish its
            // cooldown before any caller can replace recoveryEndsAt with a new burst.
            if (recoveryEndsAt <= float.NegativeInfinity || now < recoveryEndsAt) return;
            recoveryEndsAt = float.NegativeInfinity;
            plannedReverseActive = false;
            recoveryCooldownUntil = Mathf.Max(recoveryCooldownUntil,
                now + LivingTrafficProfile.VehicleRecoveryCooldownSeconds);
            stuckDemandSeconds = 0f;
        }

        private void UpdateVehicleRecovery(float now, float fixedDeltaTime, Vector3 displacement)
        {
            if (plannedReverseActive)
                plannedReverseTravel += Mathf.Max(0f, -Vector3.Dot(displacement, MotorForward));
            FinishExpiredVehicleRecovery(now);
            if (IsInStuckRecovery)
            {
                if (plannedReverseActive)
                {
                    if (plannedReverseTravel >= plannedReverseDistance)
                    {
                        CancelPlannedVehicleReverse(now);
                        return;
                    }
                }
                // A moving peer can enter the rear corridor after recovery started.
                if (!HasClearRearFootprint(0.12f))
                {
                    if (plannedReverseActive) CancelPlannedVehicleReverse(now);
                    else recoveryEndsAt = now;
                }
                return;
            }
            // A complete maneuver owns its reverse attempts and waiting phases. The
            // old autonomous fallback cannot insert another, unrelated direction.
            if (vehicleManeuverControlled) return;

            if (!VehicleRecoveryRequested && !IsObstacleBlocked &&
                CommandedSpeed < LivingTrafficProfile.VehicleStuckCommandSpeedThreshold)
            {
                stuckDemandSeconds = 0f;
                return;
            }
            if (now < recoveryCooldownUntil) return;

            var forwardProgressSpeed = Vector3.Dot(displacement, MotorForward) / fixedDeltaTime;
            if (forwardProgressSpeed >= LivingTrafficProfile.VehicleStuckProgressSpeed)
            {
                stuckDemandSeconds = 0f;
                return;
            }

            stuckDemandSeconds += fixedDeltaTime;
            if (stuckDemandSeconds + 0.000001f < LivingTrafficProfile.VehicleStuckTriggerSeconds) return;
            // Production recovery belongs to the coordinator's complete exit plan.
            // Keep the request through a safety brake; a rear-only burst cannot
            // establish a route out of the pocket or remember a failed exit.
            if (maneuverCoordinator != null && !maneuverCoordinator.UsesPhysicalVehicleTraffic) return;
            stuckDemandSeconds = 0f;
            // Reverse yaw has the opposite sign to forward steering. Back up toward
            // the already chosen escape turn, rather than hashing a new side on every
            // attempt and rocking forever in a small bumper gap.
            var turnError = Vector3.SignedAngle(MotorForward, steeringHeading, Vector3.up);
            if (Mathf.Abs(turnError) > 5f) recoverySteerSign = turnError > 0f ? -1 : 1;
            else if (recoveryOrdinal == 0u) recoverySteerSign = (stableSeed & 1u) == 0u ? -1 : 1;
            recoveryOrdinal++;
            var rearDistance = LivingTrafficProfile.VehicleRearClearanceDistance;
            var preferredSign = recoverySteerSign == 0 ? (turnError > 0f ? -1 : 1) : recoverySteerSign;
            var selectedSign = preferredSign;
            var hasRearPath = false;
            // Uncoordinated cars retain their curved-first fallback. Downtown's
            // retained escape can keep backing up until a useful turn is possible.
            var physicalTraffic = maneuverCoordinator != null && maneuverCoordinator.UsesPhysicalVehicleTraffic;
            for (var family = 0; family < (physicalTraffic ? 1 : 2) && !hasRearPath; family++)
            {
                rearDistance = LivingTrafficProfile.VehicleRearClearanceDistance;
                while (rearDistance >= 0.12f && !hasRearPath)
                {
                    // In a narrow Downtown pocket a tiny curved burst can make only
                    // centimetres of progress while the full straight rear is free.
                    // Compare all three directions at this distance before shortening.
                    var optionCount = physicalTraffic ? 3 : family == 0 ? 2 : 1;
                    for (var option = 0; option < optionCount; option++)
                    {
                        var sign = family == 1 || option == 2 ? 0 : option == 0 ? preferredSign : -preferredSign;
                        if (MeasureRearPath(rearDistance, sign, out _, out _, out _) < rearDistance - 0.001f) continue;
                        selectedSign = sign;
                        hasRearPath = true;
                        break;
                    }
                    if (!hasRearPath)
                    {
                        // The last halving skips 0.12 m (0.14375 -> 0.071875).
                        // Check the already permitted minimum once before giving up.
                        if (rearDistance <= 0.120001f) break;
                        rearDistance = Mathf.Max(0.12f, rearDistance * 0.5f);
                    }
                }
            }
            if (!hasRearPath)
            {
                recoveryCooldownUntil = now + 0.4f;
                return;
            }
            recoverySteerSign = selectedSign;
            recoveryEndsAt = now + Mathf.Min(LivingTrafficProfile.VehicleRecoveryMaximumSeconds,
                rearDistance / LivingTrafficProfile.VehicleRecoveryReverseSpeed);
        }

        internal bool HasClearPhysicalVehicleRearRecovery()
        {
            // Match the minimum admitted recovery leg and all three steering choices.
            for (var sign = -1; sign <= 1; sign++)
                if (MeasureRearPath(.12f, sign, out _, out _, out _) >= .119f) return true;
            return false;
        }

        private bool HasClearRearFootprint(float distance)
        {
            return HasClearRearFootprintDetailed(distance, out _);
        }

        private bool HasClearRearFootprintDetailed(float distance, out Collider blocker)
        {
            return MeasureRearPath(distance, recoverySteerSign, out blocker, out _, out _) >= distance - 0.001f;
        }

        private void ClearMotorBoundaryContext()
        {
            motorBoundaryContext = null;
            motorBoundaryContextAt = float.NegativeInfinity;
        }

        internal void SetMotorBoundaryContext(ConvexArenaBoundary boundary, float now)
        {
            motorBoundaryContext = boundary;
            motorBoundaryContextAt = now;
        }

        internal bool IsReactionFootprintWithinBoundary(Vector3 centre, Vector3 half, Quaternion rotation)
        {
            if (motorBoundaryContext == null || Time.fixedTime - motorBoundaryContextAt >
                LivingTrafficCoordinator.DecisionIntervalSeconds * 2.5f) return false;
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var corner = centre + rotation * Vector3.Scale(half, new Vector3(x, y, z));
                if (motorBoundaryContext.SignedDistance(new Float2(corner.x, corner.z)) < .02f) return false;
            }
            return true;
        }

        private float MeasureRearPath(float distance, int steerSign,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason)
        {
            blocker = null;
            blockerPoint = body.position;
            blockerReason = 4;
            if (footprintCollider == null || rearClearanceHits == null || rearClearanceCastHits == null) return 0f;
            // Normal Coordinator/queue ticks refresh this context. Standalone direct
            // motor fixtures must not inherit the production boundary after relocation.
            var boundary = Time.fixedTime - motorBoundaryContextAt <=
                LivingTrafficCoordinator.DecisionIntervalSeconds * 2.5f ? motorBoundaryContext : null;
            return LivingTrafficCoordinator.ProbeVehicleReverseClearance(this,
                LivingTrafficCoordinator.ReadColliderFootprint(footprintCollider), MotorForward,
                distance, steerSign * LivingTrafficProfile.VehicleRecoverySteerDegrees, boundary,
                rearClearanceHits, rearClearanceCastHits, out _, out blocker, out blockerPoint, out blockerReason);
        }

        internal void BrakeVehicleYawForBoundary()
        {
            if (role != LivingTrafficRole.Vehicle || !IsMotorEligible) return;
            // ApplyGroundedUprightConstraints restores the ordinary yaw freedom next tick.
            body.constraints |= RigidbodyConstraints.FreezeRotationY;
            var angular = body.angularVelocity;
            angular.y = 0f;
            body.angularVelocity = angular;
            vehicleYawDragCompensation = previousVehicleYawForce = previousVehicleYawSpeed = previousVehicleYawTarget = 0f;
            hasVehicleYawSample = false;
        }

        private void ApplyGroundedUprightConstraints()
        {
            var groundedConstraints = authoredBodyConstraints |
                                      RigidbodyConstraints.FreezeRotationX |
                                      RigidbodyConstraints.FreezeRotationZ;
            var maximumAngularVelocity = Profile.MaximumHeadingTurnDegreesPerSecond * Mathf.Deg2Rad;
            if (groundedUprightConstraintsApplied && body.constraints == groundedConstraints &&
                Mathf.Approximately(body.maxAngularVelocity, maximumAngularVelocity)) return;
            // Capture owns free pitch/roll. When the motor receives Grounded ownership
            // again, remove that residual tilt while preserving the body's planar yaw.
            // Ordinary motor ticks do not set rotation or change the steering heading.
            if (Vector3.Dot(body.rotation * Vector3.up, Vector3.up) < 0.99999f)
            {
                var localForward = motionRig.WorldPlanarForward(Quaternion.identity);
                var forward = body.rotation * localForward;
                forward.y = 0f;
                if (forward.sqrMagnitude <= MinimumPlanarMagnitudeSquared)
                {
                    var right = body.rotation * Vector3.Cross(Vector3.up, localForward);
                    right.y = 0f;
                    forward = Vector3.Cross(right, Vector3.up);
                }
                body.rotation = Quaternion.AngleAxis(
                    Vector3.SignedAngle(localForward, forward.normalized, Vector3.up), Vector3.up);
            }
            collectibleBody.SetGroundedMotorUpright(true);
            body.maxAngularVelocity = maximumAngularVelocity;
            var angularVelocity = body.angularVelocity;
            angularVelocity.x = 0f;
            angularVelocity.z = 0f;
            body.angularVelocity = angularVelocity;
            groundedUprightConstraintsApplied = true;
        }

        private void RestoreAuthoredConstraints()
        {
            // Editor Configure has no runtime-authored snapshot yet.
            if (body == null || !initialized) return;
            personReaction?.Cancel(captureVisualSuspended);
            collectibleBody?.RestoreLocomotionColliderShape();
            if (collectibleBody != null)
                collectibleBody.SetGroundedMotorUpright(false);
            else
                body.constraints = authoredBodyConstraints;
            body.maxAngularVelocity = authoredMaximumAngularVelocity;
            groundedUprightConstraintsApplied = false;
        }

        private void ResetMotionState()
        {
            contactEscapeActive = contactEscapeSpent = false;
            lastContactEscapeThreatAt = lastContactEscapeSolidAt = float.NegativeInfinity;
            personRetreating = false;
            measuredPlanarSpeed = 0f;
            previousMotionPosition = body != null ? body.position : transform.position;
            hasMotionSample = false;
            stuckDemandSeconds = 0f;
            recoveryEndsAt = float.NegativeInfinity;
            recoveryCooldownUntil = float.NegativeInfinity;
            recoverySteerSign = 1;
            recoveryOrdinal = 0u;
            vehicleManeuverControlled = false;
            plannedReverseActive = false;
            plannedReverseTravel = plannedReverseDistance = 0f;
            vehicleTractionCompensation = 0f;
            previousVehicleForce = previousVehicleSpeed = 0f;
            hasVehicleTractionSample = false;
            personTractionCompensation = previousPersonForce = previousPersonSpeed = 0f;
            previousPersonTractionHeading = Vector3.zero;
            hasPersonTractionSample = false;
            vehicleYawDragCompensation = previousVehicleYawForce = previousVehicleYawSpeed = previousVehicleYawTarget = 0f;
            hasVehicleYawSample = false;
            contactYieldUntil = contactYieldCooldownUntil = float.NegativeInfinity;
            contactYieldDirection = Vector3.zero;
            LastNudgeImpulse = 0f; LastNudgePartner = 0; LastNudgeAt = float.NegativeInfinity;
            personReaction?.Reset(captureVisualSuspended);
            obstacleBlocked = false;
            personReorienting = false;
            personCourseRequiresPivot = personPreciseTurn = personMayTurnWhileStopped = false;
            personYawDragCompensation = previousPersonYawForce = previousPersonYawSpeed = previousPersonYawTarget = 0f;
            hasPersonYawSample = false;
            personTurnTargetHeading = Vector3.zero;
            personTurnSide = 0;
            personTurnBestErrorDegrees = personTurnNoProgressSeconds = 0f;
            if (captureVisualSuspended) motionRig?.HoldVisualPose();
            else motionRig?.ResetVisualPose();
            // Capture/reset/disable relinquishes both the physical motor and the
            // stored route synchronously, before another coordinator decision.
            if (maneuverCoordinator != null) maneuverCoordinator.OnAgentMotorStateReset(this);
        }

        // A confirmed collision grants a short response window, never a force at
        // a distance. Repeated contacts cannot continuously extend the same window.
        private void ReceiveContactYield(Vector3 direction, float closingSpeed)
        {
            if (!IsMotorEligible || closingSpeed <= 0.1f || Time.fixedTime < contactYieldCooldownUntil) return;
            contactYieldDirection = NormalizePlanar(direction, MotorForward);
            contactYieldUntil = Time.fixedTime + 0.20f;
            contactYieldCooldownUntil = Time.fixedTime + 0.45f;
            hasVehicleTractionSample = false;
        }

        private Vector3 FilterContactAcceleration(Vector3 acceleration)
        {
            if (ContactYieldRemaining <= 0f) return acceleration;
            var opposing = Vector3.Dot(acceleration, contactYieldDirection);
            return opposing < 0f ? acceleration - contactYieldDirection * opposing : acceleration;
        }

        private void OnCollisionEnter(Collision collision)
        {
#if UNITY_EDITOR
            using var motionQaMeasurement = MotionRepairCallbackProbe.Measure(
                MotionRepairCallbackProbe.Portion.AgentCollisionEnter, coordinatorOrder);
#endif
            if (!motorSimulationEnabled || !IsMotorEligible || collision == null) return;
            InitializeIfNeeded();
            personReaction?.ObserveSupportCollision(collision);
            // Pick an actual side contact. Floor normals must never trigger a fall.
            var normal = Vector3.zero;
            for (var index = 0; index < collision.contactCount; index++)
            {
                var candidate = collision.GetContact(index).normal;
                if (Mathf.Abs(candidate.y) < 0.5f) { normal = candidate; break; }
            }
            normal.y = 0f;
            if (normal.sqrMagnitude < MinimumPlanarMagnitudeSquared) return;
            normal.Normalize(); // From the contacted body toward this body.
            var relativeVelocity = collision.relativeVelocity;
            relativeVelocity.y = 0f;
            // Unity reports the other body velocity minus this body velocity.
            var closingSpeed = Vector3.Dot(relativeVelocity, normal);
            ObserveVehicleEscapeContact(collision, normal, closingSpeed);
            if (!float.IsFinite(closingSpeed) || closingSpeed <= 0f) return;
            var otherRigidbody = collision.rigidbody;
            var otherAgent = otherRigidbody != null ? otherRigidbody.GetComponent<LivingTrafficAgent>() : null;
            if (role == LivingTrafficRole.Person)
            {
                if (otherAgent != null && otherAgent.Role == LivingTrafficRole.Vehicle && otherAgent.IsMotorEligible)
                {
                    ReceiveContactYield(normal, closingSpeed);
                    personReaction.RequestImpact(normal, closingSpeed, otherRigidbody.GetInstanceID(), false);
                }
                else if (collision.collider != null && otherAgent == null &&
                         collision.collider.bounds.max.y <= footprintCollider.bounds.min.y + 0.45f &&
                         collision.collider.bounds.size.y <= 0.5f)
                {
                    // A foot actually meeting a low obstacle pitches the runner in
                    // its existing direction of travel. A flat support never qualifies.
                    personReaction.RequestImpact(-normal, closingSpeed, collision.collider.GetInstanceID(), true);
                }
                return;
            }
            if (otherRigidbody == null || otherRigidbody == body || otherRigidbody.isKinematic) return;
            var otherCollectible = otherRigidbody.GetComponent<RuntimeCollectibleBody>();
            if (otherCollectible == null || otherCollectible.State != CaptureLifecycleState.Grounded ||
                otherCollectible.IsRevealInProgress || otherCollectible.IsAnchoredWhileGrounded) return;
            var constraints = otherRigidbody.constraints;
            if ((constraints & RigidbodyConstraints.FreezePositionX) != 0 &&
                (constraints & RigidbodyConstraints.FreezePositionZ) != 0) return;
            if (!TryReserveCollisionCooldown(otherRigidbody.GetInstanceID(), Time.fixedTime)) return;
            var direction = -normal;
            otherAgent?.ReceiveContactYield(direction, closingSpeed);
            var vehicleMass = body.mass;
            var otherMass = otherRigidbody.mass;
            if (vehicleMass <= 0f || otherMass <= 0f || !float.IsFinite(vehicleMass) || !float.IsFinite(otherMass)) return;
            var effectiveMass = 1f / (1f / vehicleMass + 1f / otherMass);
            var impulse = Mathf.Min(LivingTrafficProfile.VehicleMaximumNudgeImpulse,
                LivingTrafficProfile.VehicleNudgeCoefficient * closingSpeed * effectiveMass);
            if (impulse > 0f && float.IsFinite(impulse))
            {
                LastNudgeImpulse = impulse; LastNudgePartner = otherRigidbody.GetInstanceID(); LastNudgeAt = Time.fixedTime;
                otherRigidbody.AddForce(direction * impulse, ForceMode.Impulse);
            }
        }

        private void OnCollisionStay(Collision collision)
        {
#if UNITY_EDITOR
            using var motionQaMeasurement = MotionRepairCallbackProbe.Measure(
                MotionRepairCallbackProbe.Portion.AgentCollisionStay, coordinatorOrder);
#endif
            if (isActiveAndEnabled && IsMotorEligible)
            {
                personReaction?.ObserveSupportCollision(collision);
                if (contactEscapeActive || contactEscapeSpent)
                    for (var i = 0; i < collision.contactCount; i++)
                    {
                        var normal = collision.GetContact(i).normal;
                        if (Mathf.Abs(normal.y) >= .5f) continue;
                        // A sustained solid contact also prevents re-arming while
                        // the pursuer briefly crosses the threat-range threshold.
                        ObserveVehicleEscapeContact(collision, normal,
                            Vector3.Dot(Vector3.ProjectOnPlane(collision.relativeVelocity, Vector3.up), normal));
                        break;
                    }
            }
        }

        private void OnCollisionExit(Collision collision)
        {
#if UNITY_EDITOR
            using var motionQaMeasurement = MotionRepairCallbackProbe.Measure(
                MotionRepairCallbackProbe.Portion.AgentCollisionExit, coordinatorOrder);
#endif
            if (collision != null) personReaction?.ObserveSupportExit(collision.collider);
        }

        private bool TryReserveCollisionCooldown(int partnerInstanceId, float now)
        {
            for (var index = 0; index < collisionPartnerIds.Length; index++)
            {
                if (collisionPartnerIds[index] != partnerInstanceId) continue;
                if (now + 0.000001f < collisionCooldownUntil[index]) return false;
                collisionCooldownUntil[index] = now + LivingTrafficProfile.VehicleCollisionCooldownSeconds;
                return true;
            }

            for (var index = 0; index < collisionPartnerIds.Length; index++)
            {
                if (collisionPartnerIds[index] != 0 && now < collisionCooldownUntil[index]) continue;
                collisionPartnerIds[index] = partnerInstanceId;
                collisionCooldownUntil[index] = now + LivingTrafficProfile.VehicleCollisionCooldownSeconds;
                return true;
            }

            var replacement = collisionCooldownReplacementIndex++ % collisionPartnerIds.Length;
            collisionPartnerIds[replacement] = partnerInstanceId;
            collisionCooldownUntil[replacement] = now + LivingTrafficProfile.VehicleCollisionCooldownSeconds;
            return true;
        }

        private void ClearCollisionCooldowns()
        {
            if (collisionPartnerIds == null) return;
            Array.Clear(collisionPartnerIds, 0, collisionPartnerIds.Length);
            Array.Clear(collisionCooldownUntil, 0, collisionCooldownUntil.Length);
            collisionCooldownReplacementIndex = 0;
        }

        private static Vector3 NormalizePlanar(Vector3 value, Vector3 fallback)
        {
            value.y = 0f;
            if (value.sqrMagnitude > MinimumPlanarMagnitudeSquared) return value.normalized;
            fallback.y = 0f;
            return fallback.sqrMagnitude > MinimumPlanarMagnitudeSquared ? fallback.normalized : Vector3.forward;
        }

        private static Vector3 DirectionFromHash(uint hash)
        {
            var radians = HashToUnitFloat(hash) * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians));
        }

        internal static float HashToUnitFloat(uint hash)
        {
            return (hash & 0x00ffffffu) / 16777216f;
        }

        private static uint HashStableId(string value)
        {
            unchecked
            {
                var hash = 2166136261u;
                for (var index = 0; index < value.Length; index++)
                {
                    hash ^= value[index];
                    hash *= 16777619u;
                }
                return Avalanche(hash);
            }
        }

        internal static uint MixHash(uint first, uint second, uint third, uint fourth)
        {
            unchecked
            {
                var hash = 2166136261u;
                hash = (hash ^ first) * 16777619u;
                hash = (hash ^ second) * 16777619u;
                hash = (hash ^ third) * 16777619u;
                hash = (hash ^ fourth) * 16777619u;
                return Avalanche(hash);
            }
        }

        private static uint Avalanche(uint value)
        {
            unchecked
            {
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                value ^= value >> 16;
                return value;
            }
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
