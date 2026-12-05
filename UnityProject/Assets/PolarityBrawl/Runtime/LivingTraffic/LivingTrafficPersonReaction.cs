using System;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    public enum LivingTrafficPersonReactionState { None, Impact, Down, GettingUp }

    // One centrally ticked owner of temporary locomotion. Capture owns lifecycle.
    // RequestImpact is called only for a confirmed non-floor collision by Agent.
    public sealed class LivingTrafficPersonReaction
    {
        private const int ClearanceCapacity = 32;
        private const float ImpactSeconds = 0.40f;
        private const float DownSeconds = 0.20f;
        private const float RiseSeconds = 0.95f;
        private const float MaximumAngularSpeed = 300f * Mathf.Deg2Rad;
        private const float MaximumAngularAcceleration = 70f;
        private readonly LivingTrafficAgent agent;
        private readonly Rigidbody body;
        private readonly RuntimeCollectibleBody collectible;
        private readonly LivingTrafficMotionRig rig;
        private readonly BoxCollider box;
        private readonly Collider[] overlaps = new Collider[ClearanceCapacity];
        private readonly RaycastHit[] floorHits = new RaycastHit[ClearanceCapacity];
        private bool pending;
        private int observedGeneration;
        private Vector3 pendingDirection;
        private Quaternion uprightRotation, downRotation;
        private float phaseSeconds, activeSeconds, cooldownUntil;
        private float savedMaximumAngularVelocity;
        private float nextClearanceAt, supportY;
        private int settledTicks;
        private Collider support;
        private bool ownsPhysics;
        private Vector3 originalBoxSize, originalBoxCenter, compactBoxSize;
        private bool ownsCompactShape;
        private float lastGroundContactAt = float.NegativeInfinity;
        private float groundContactY;
        private float groundContactSeparation;
        private float groundContactNormalY;
        private Collider groundContactCollider;
        private int stableDownSupportTicks;
        private Collider confirmedLowSupport;
        private Bounds confirmedLowSupportBounds;
        private float reactionBaseSupportY, standingBlockedSeconds;
        private bool returningToDown;
        private LivingTrafficAgent groundContactVehicle;
        private int groundContactVehicleGeneration;
        private Vector3 groundContactPoint, groundContactVehicleOffset;
        private bool usedVehicleSupport;
        private const float MaximumSupportVehicleSpeed = 0.5f;
        private const float MaximumSupportVehicleAngularSpeed = 0.35f;
        private const float DownClearanceSpeed = .45f;
        private const float DownClearanceAcceleration = 12f;
        private readonly RaycastHit[] downClearanceHits = new RaycastHit[ClearanceCapacity];
        private bool downClearanceActive, downClearanceBraking, downClearanceStopPending;
        private Vector3 downClearanceTarget, downClearancePreviousCentre;
        private float downClearanceSeconds, downClearanceRetrySeconds, downClearanceTravelled;

        public bool IsActive => State != LivingTrafficPersonReactionState.None;
        public LivingTrafficPersonReactionState State { get; private set; }
        public float Phase => State == LivingTrafficPersonReactionState.Impact ? Mathf.Clamp01(phaseSeconds / ImpactSeconds) :
            State == LivingTrafficPersonReactionState.Down ? Mathf.Clamp01(phaseSeconds / DownSeconds) :
            State == LivingTrafficPersonReactionState.GettingUp ? Mathf.Clamp01(phaseSeconds / RiseSeconds) : 0f;
        public float StateElapsedSeconds => phaseSeconds;
        public float ActiveSeconds => activeSeconds;
        public int PartnerId { get; private set; }
        public float ClosingSpeed { get; private set; }
        public Vector3 ImpactDirection { get; private set; }
        public bool IsLowObstacle { get; private set; }
        public bool StandingBlocked { get; private set; }
        public bool ReturningToDown => returningToDown;
        public bool HasConfirmedLowSupport => IsConfirmedLowSupport(confirmedLowSupport);
        public bool CaptureConstraintBlocked { get; private set; }
        public bool PhysicalSettlingExceededTarget { get; private set; }
        public float SupportY => supportY;
        public Vector3 OriginalColliderSize => originalBoxSize;
        public Vector3 OriginalColliderCenter => originalBoxCenter;
        public Vector3 CompactColliderSize => compactBoxSize;
        public float CrouchMetres => Mathf.Max(0f, originalBoxSize.y - box.size.y) * Mathf.Abs(box.transform.lossyScale.y);
        public bool OriginalShapeRestored => !ownsCompactShape ||
            (box.size - originalBoxSize).sqrMagnitude < 0.00000001f && (box.center - originalBoxCenter).sqrMagnitude < 0.00000001f;
        public float GroundSupportAgeSeconds => Time.fixedTime - lastGroundContactAt;
        public float GroundSupportGapMetres => box.bounds.min.y - groundContactY;
        public int StableDownSupportTicks => stableDownSupportTicks;
        public float GroundContactSeparation => groundContactSeparation;
        public float GroundContactNormalY => groundContactNormalY;
        public bool HasGroundSupport => groundContactCollider != null && groundContactCollider.enabled &&
            groundContactCollider.gameObject.activeInHierarchy &&
            GroundSupportAgeSeconds <= Mathf.Max(0.025f, Time.fixedDeltaTime * 2.1f) &&
            groundContactSeparation <= 0.025f && groundContactNormalY >= 0.90f &&
            (groundContactCollider.attachedRigidbody == null || VehicleSupportIsCurrent);
        public bool HasVehicleSupport => HasGroundSupport && groundContactVehicle != null;
        public Collider VehicleSupportCollider => HasVehicleSupport ? groundContactCollider : null;
        private bool VehicleSupportIsCurrent => groundContactVehicle != null &&
            groundContactVehicle.CollectibleBody != null &&
            groundContactVehicle.CollectibleBody.Generation == groundContactVehicleGeneration &&
            IsStableSupportVehicle(groundContactVehicle, groundContactCollider);
        private Vector3 CurrentContactPoint => groundContactVehicle != null && groundContactVehicle.Body != null
            ? groundContactVehicle.Body.position + groundContactVehicle.Body.rotation * groundContactVehicleOffset
            : groundContactPoint;
        private Vector3 RelativeSupportPointVelocity => body.GetPointVelocity(CurrentContactPoint) -
            (groundContactVehicle != null ? groundContactVehicle.Body.GetPointVelocity(CurrentContactPoint) : Vector3.zero);
        private bool HasStableDownSupport => HasGroundSupport && ActualTiltDegrees >= 78f &&
            (groundContactVehicle == null
                ? Mathf.Abs(body.linearVelocity.y) <= 0.35f && body.angularVelocity.magnitude <= 1.0f
                : Mathf.Abs(RelativeSupportPointVelocity.y) <= 0.35f &&
                  RelativeSupportPointVelocity.sqrMagnitude <= 0.36f &&
                  (body.angularVelocity - groundContactVehicle.Body.angularVelocity).magnitude <= 1.0f);
        public int CompletedReactionCount { get; private set; }
        public float LastCompletedDurationSeconds { get; private set; }
        public bool ImpactDidNotReachDownPose { get; private set; }
        public float ActualTiltDegrees => Vector3.Angle(body.rotation * Vector3.up, Vector3.up);

        public LivingTrafficPersonReaction(LivingTrafficAgent agent, Rigidbody body,
            RuntimeCollectibleBody collectible, LivingTrafficMotionRig rig, BoxCollider collider)
        {
            this.agent = agent ?? throw new ArgumentNullException(nameof(agent));
            this.body = body ?? throw new ArgumentNullException(nameof(body));
            this.collectible = collectible ?? throw new ArgumentNullException(nameof(collectible));
            this.rig = rig ?? throw new ArgumentNullException(nameof(rig));
            box = collider ?? throw new ArgumentNullException(nameof(collider));
            observedGeneration = collectible.Generation;
            originalBoxSize = box.size; originalBoxCenter = box.center;
            cooldownUntil = float.NegativeInfinity;
        }

        // Agent forwards both Enter and Stay before discarding floor contacts from
        // its causal side-impact filter. A ray below an airborne body is not support.
        public void ObserveSupportCollision(Collision collision)
        {
            if (collision == null || collision.collider == null || Own(collision.collider) ||
                collision.collider.isTrigger) return;
            var vehicle = collision.rigidbody != null
                ? collision.rigidbody.GetComponent<LivingTrafficAgent>() : null;
            if (collision.rigidbody != null && !IsStableSupportVehicle(vehicle, collision.collider)) return;
            for (var index = 0; index < collision.contactCount; index++)
            {
                var contact = collision.GetContact(index);
                if (contact.normal.y < 0.90f || contact.separation > 0.025f) continue;
                // A witnessed top contact grants this one vehicle permission;
                // merely raycasting a moving object below the person never does.
                if (vehicle != null && contact.point.y < collision.collider.bounds.max.y - 0.035f) continue;
                if (vehicle == null) RememberLowSupport(collision.collider, contact);
                // A real upward contact can support an overhanging box on a low
                // ledge. Its global AABB minimum need not coincide with that point.
                // For simultaneous contacts retain the highest actual support;
                // callback order must not silently replace a ledge with floor below.
                if (Mathf.Abs(lastGroundContactAt - Time.fixedTime) < 0.0001f &&
                    contact.point.y < groundContactY - 0.001f) continue;
                lastGroundContactAt = Time.fixedTime;
                groundContactY = vehicle != null ? collision.collider.bounds.max.y : contact.point.y;
                groundContactPoint = contact.point;
                groundContactVehicle = vehicle;
                groundContactVehicleGeneration = vehicle != null ? vehicle.CollectibleBody.Generation : 0;
                groundContactVehicleOffset = vehicle != null
                    ? Quaternion.Inverse(vehicle.Body.rotation) * (contact.point - vehicle.Body.position) : Vector3.zero;
                usedVehicleSupport |= vehicle != null && IsActive;
                groundContactSeparation = contact.separation;
                groundContactNormalY = contact.normal.y;
                groundContactCollider = collision.collider;
                supportY = groundContactY;
                support = groundContactCollider;
            }
        }

        public void ObserveSupportExit(Collider other)
        {
            if (other == groundContactCollider) ClearContactSupport();
        }

        private static bool IsStableSupportVehicle(LivingTrafficAgent vehicle, Collider candidate)
        {
            if (vehicle == null || vehicle.Role != LivingTrafficRole.Vehicle || !vehicle.IsMotorEligible ||
                vehicle.CollectibleBody == null || vehicle.CollectibleBody.IsAnchoredWhileGrounded ||
                !(candidate is BoxCollider) || !candidate.enabled || !candidate.gameObject.activeInHierarchy ||
                candidate.isTrigger || candidate.transform != vehicle.transform ||
                candidate.attachedRigidbody != vehicle.Body) return false;
            var supportBody = vehicle.Body;
            return supportBody.linearVelocity.sqrMagnitude <= MaximumSupportVehicleSpeed * MaximumSupportVehicleSpeed &&
                supportBody.angularVelocity.sqrMagnitude <= MaximumSupportVehicleAngularSpeed * MaximumSupportVehicleAngularSpeed &&
                Vector3.Dot(supportBody.rotation * Vector3.up, Vector3.up) >= 0.98f;
        }

        private void ClearContactSupport()
        {
            groundContactCollider = null;
            groundContactVehicle = null;
            groundContactVehicleGeneration = 0;
            groundContactPoint = groundContactVehicleOffset = Vector3.zero;
            lastGroundContactAt = float.NegativeInfinity;
            groundContactSeparation = groundContactNormalY = 0f;
            support = null;
        }

        public bool RequestImpact(Vector3 direction, float closingSpeed, int partnerId, bool lowObstacle)
        {
            if (IsActive || pending || Time.fixedTime < cooldownUntil || !Eligible() ||
                !float.IsFinite(closingSpeed) || closingSpeed < (lowObstacle ? 1.2f : 2f)) return false;
            direction.y = 0f;
            if (!Finite(direction) || direction.sqrMagnitude < 0.0001f) return false;
            pendingDirection = direction.normalized;
            PartnerId = partnerId;
            ClosingSpeed = closingSpeed;
            IsLowObstacle = lowObstacle;
            pending = true;
            return true;
        }

        // Return true whenever this tick consumes ordinary motor/visual ownership.
        // Root calls this after lifecycle/generation checks and before upright motor.
        // A pause does not call Tick at all; time accumulates only from supplied dt.
        public bool Tick(float now, float dt)
        {
            if (observedGeneration != collectible.Generation)
            {
                Reset();
                observedGeneration = collectible.Generation;
                return false;
            }
            if (!Eligible()) { Cancel(); return false; }
            if (!float.IsFinite(dt) || dt <= 0f) return IsActive;
            if (pending && !IsActive) Begin(now);
            if (!IsActive) return false;

            collectible.SetGroundedMotorUpright(false);
            var pitchRollLocks = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            CaptureConstraintBlocked = (body.constraints & pitchRollLocks) != 0;
            // The rim policy and authored constraints remain authoritative. Never
            // bypass them, restart capture, or apply get-up forces through their lock.
            if (CaptureConstraintBlocked) return true;

            if (groundContactVehicle != null && !HasGroundSupport) ClearContactSupport();
            if (usedVehicleSupport && !HasGroundSupport && State != LivingTrafficPersonReactionState.Impact)
            {
                // A leaving/captured carrier cannot leave an airborne get-up
                // growing toward a raycast floor. Wait for a real landing again.
                ChangeState(LivingTrafficPersonReactionState.Impact);
                StandingBlocked = returningToDown = false;
                standingBlockedSeconds = 0f;
                stableDownSupportTicks = 0;
            }
            activeSeconds += dt;
            PhysicalSettlingExceededTarget |= activeSeconds > 2.5f && !StandingBlocked;
            if (State == LivingTrafficPersonReactionState.Impact)
            {
                phaseSeconds += dt;
                ApplyAngularTarget(downRotation, dt);
                stableDownSupportTicks = HasStableDownSupport ? stableDownSupportTicks + 1 : 0;
                ImpactDidNotReachDownPose = phaseSeconds > 0.75f && ActualTiltDegrees < 65f;
                // Landing must actually finish: no timeout promotes an airborne or
                // still-toppling body into Down and starts its get-up countdown.
                if (phaseSeconds >= ImpactSeconds && stableDownSupportTicks >= 2)
                    ChangeState(LivingTrafficPersonReactionState.Down);
            }
            else if (State == LivingTrafficPersonReactionState.Down)
            {
                // A fresh shove/lost contact resets the supported-down hold, but
                // never retriggers the impact animation or fabricates a new fall.
                phaseSeconds = HasStableDownSupport ? phaseSeconds + dt : 0f;
                ApplyAngularTarget(downRotation, dt);
                if (downClearanceStopPending)
                {
                    var velocity = new Vector3(body.linearVelocity.x, 0f, body.linearVelocity.z);
                    if (HasGroundSupport) body.AddForce(Vector3.ClampMagnitude(-velocity / dt, DownClearanceAcceleration), ForceMode.Acceleration);
                    downClearanceStopPending = velocity.sqrMagnitude > .025f * .025f;
                    return true;
                }
                downClearanceRetrySeconds = Mathf.Max(0f, downClearanceRetrySeconds - dt);
                if (downClearanceActive) AdvanceDownClearance(now, dt);
                if (!downClearanceActive && phaseSeconds >= DownSeconds && HasGroundSupport && now >= nextClearanceAt)
                {
                    nextClearanceAt = now + 0.10f;
                    StandingBlocked = !TryStandingClearance();
                    if (!StandingBlocked) ChangeState(LivingTrafficPersonReactionState.GettingUp);
                }
                if (State == LivingTrafficPersonReactionState.Down && StandingBlocked &&
                    !downClearanceActive && phaseSeconds >= .75f && downClearanceRetrySeconds <= 0f)
                    TryBeginDownClearance();
            }
            else
            {
                StandingBlocked = returningToDown || !TryStandingClearance();
                if (StandingBlocked)
                {
                    standingBlockedSeconds += dt;
                    // A real obstacle must not leave a person frozen halfway up.
                    // First absorb a brief interruption, then physically lower the
                    // same body. Do not declare Down until actual support settles.
                    if (standingBlockedSeconds >= 0.30f && HasGroundSupport)
                        returningToDown = true;
                    if (returningToDown)
                    {
                        ApplyAngularTarget(downRotation, dt);
                        stableDownSupportTicks = HasStableDownSupport ? stableDownSupportTicks + 1 : 0;
                        if (stableDownSupportTicks >= 2)
                        {
                            returningToDown = false;
                            standingBlockedSeconds = 0f;
                            nextClearanceAt = now + DownSeconds;
                            ChangeState(LivingTrafficPersonReactionState.Down);
                        }
                    }
                    else DampAngularMotion(dt);
                }
                else
                {
                    standingBlockedSeconds = 0f;
                    phaseSeconds += dt;
                    UpdateGettingUpShape(dt);
                    var progress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(phaseSeconds / RiseSeconds));
                    ApplyAngularTarget(Quaternion.Slerp(downRotation, uprightRotation, progress), dt);
                    var supported = HasGroundSupport;
                    settledTicks = progress >= 1f && OriginalShapeRestored && ActualTiltDegrees < 0.15f &&
                        body.angularVelocity.magnitude < 0.08f && supported ? settledTicks + 1 : 0;
                    if (settledTicks >= 3)
                    {
                        Finish(now);
                        return true;
                    }
                }
            }
            return true;
        }

        // The coordinator calls once after physics/interpolation, before rendering.
        // This only poses limbs against the body's current rendered transform. It
        // advances no state/time/phase and writes no force, collider or body pose.
        public void RefreshVisualPose()
        {
            if (!IsActive || !Eligible() || observedGeneration != collectible.Generation ||
                CaptureConstraintBlocked) return;
            rig.ApplyPersonReactionVisuals(State, Phase, uprightRotation, supportY, CrouchMetres,
                VehicleSupportCollider);
        }

        public void Cancel(bool preserveVisualPose = false)
        {
            if (ownsCompactShape)
            {
                collectible.RestoreLocomotionColliderShape();
                ownsCompactShape = false;
            }
            pending = false;
            State = LivingTrafficPersonReactionState.None;
            phaseSeconds = activeSeconds = 0f;
            StandingBlocked = CaptureConstraintBlocked = returningToDown = false;
            standingBlockedSeconds = 0f;
            downClearanceActive = downClearanceBraking = downClearanceStopPending = false;
            downClearanceTarget = downClearancePreviousCentre = Vector3.zero;
            downClearanceSeconds = downClearanceRetrySeconds = downClearanceTravelled = 0f;
            confirmedLowSupport = null;
            usedVehicleSupport = false;
            if (groundContactVehicle != null) ClearContactSupport();
            settledTicks = 0;
            if (ownsPhysics)
            {
                collectible.SetGroundedMotorUpright(false);
                body.maxAngularVelocity = savedMaximumAngularVelocity;
                ownsPhysics = false;
                if (!preserveVisualPose) rig.ResetVisualPose();
            }
            // No body.position/rotation/velocity writes and no lifecycle changes.
        }

        public void Reset(bool preserveVisualPose = false)
        {
            Cancel(preserveVisualPose);
            cooldownUntil = float.NegativeInfinity;
            PartnerId = 0; ClosingSpeed = 0f; ImpactDirection = Vector3.zero;
            IsLowObstacle = PhysicalSettlingExceededTarget = ImpactDidNotReachDownPose = false;
            CompletedReactionCount = 0; LastCompletedDurationSeconds = 0f;
            observedGeneration = collectible.Generation;
            lastGroundContactAt = float.NegativeInfinity;
            groundContactY = groundContactSeparation = groundContactNormalY = 0f;
            ClearContactSupport();
            stableDownSupportTicks = 0;
        }

        private bool Eligible() => agent.isActiveAndEnabled && collectible.gameObject.activeInHierarchy &&
            collectible.State == CaptureLifecycleState.Grounded && !collectible.IsRevealInProgress &&
            !body.isKinematic && !collectible.IsAnchoredWhileGrounded;

        private void Begin(float now)
        {
            pending = false;
            usedVehicleSupport = HasVehicleSupport;
            collectible.SetGroundedMotorUpright(false);
            var pitchRollLocks = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            if ((body.constraints & pitchRollLocks) != 0)
            {
                CaptureConstraintBlocked = true;
                return;
            }
            originalBoxSize = box.size; originalBoxCenter = box.center;
            compactBoxSize = rig.PersonReactionCompactColliderSize(originalBoxSize);
            collectible.BeginLocomotionColliderShape(box);
            ownsCompactShape = true;
            // This first change only shrinks width/depth. Height and local bottom
            // remain authored; gravity/contact provide all body displacement.
            box.size = compactBoxSize;
            ImpactDirection = pendingDirection;
            var localForward = rig.WorldPlanarForward(Quaternion.identity);
            var worldForward = rig.WorldPlanarForward(body.rotation);
            uprightRotation = Quaternion.AngleAxis(Vector3.SignedAngle(localForward, worldForward, Vector3.up), Vector3.up);
            var fallAxis = Vector3.Cross(Vector3.up, ImpactDirection).normalized;
            downRotation = Quaternion.AngleAxis(84f, fallAxis) * uprightRotation;
            savedMaximumAngularVelocity = body.maxAngularVelocity;
            body.maxAngularVelocity = MaximumAngularSpeed;
            ownsPhysics = true;
            activeSeconds = phaseSeconds = 0f;
            stableDownSupportTicks = 0;
            PhysicalSettlingExceededTarget = StandingBlocked = ImpactDidNotReachDownPose = false;
            nextClearanceAt = now;
            confirmedLowSupport = null;
            standingBlockedSeconds = 0f;
            returningToDown = false;
            TryFindSupport();
            reactionBaseSupportY = supportY;
            ChangeState(LivingTrafficPersonReactionState.Impact);
            // The collision already supplies linear impulse. The reaction adds only
            // bounded rotation; root owns the separately capped contact nudge.
        }

        private void UpdateGettingUpShape(float dt)
        {
            // Caller has just checked the ORIGINAL standing volume and its sweep.
            // Retain72% of original height at most crouched, not28%. Lowering the
            // pelvis by the same actual height change keeps the pose and body shape
            // coupled while torque turns the real body back upright.
            var phase = Mathf.Clamp01(phaseSeconds / RiseSeconds);
            // Geometry follows the physical return, not an animation timer that
            // can outrun the body after a blocked interval or another collision.
            var physicalProgress = ActualTiltDegrees < 1f ? 1f : 1f - Mathf.Clamp01(ActualTiltDegrees / 84f);
            var crouch = Mathf.Sin(physicalProgress * Mathf.PI);
            var target = compactBoxSize;
            target.y = originalBoxSize.y * (1f - 0.28f * crouch);
            if (phase >= 0.9f && ActualTiltDegrees < 8f)
            {
                target.x = originalBoxSize.x;
                target.z = originalBoxSize.z;
            }
            var scale = box.transform.lossyScale;
            var size = box.size;
            size.x = Mathf.MoveTowards(size.x, target.x, 2f * dt / Mathf.Max(0.001f, Mathf.Abs(scale.x)));
            size.y = Mathf.MoveTowards(size.y, target.y, 1.6f * dt / Mathf.Max(0.001f, Mathf.Abs(scale.y)));
            size.z = Mathf.MoveTowards(size.z, target.z, 2f * dt / Mathf.Max(0.001f, Mathf.Abs(scale.z)));
            box.size = size;
            var centre = originalBoxCenter;
            centre.y -= (originalBoxSize.y - size.y) * 0.5f;
            box.center = centre;
        }

        private void ChangeState(LivingTrafficPersonReactionState next)
        {
            State = next; phaseSeconds = 0f; settledTicks = 0;
        }

        private void Finish(float now)
        {
            LastCompletedDurationSeconds = activeSeconds;
            CompletedReactionCount++;
            Cancel();
            rig.ApplyPersonReactionVisuals(LivingTrafficPersonReactionState.None, 0f, uprightRotation, supportY);
            cooldownUntil = now + 1f;
        }

        private void ApplyAngularTarget(Quaternion target, float dt)
        {
            var delta = target * Quaternion.Inverse(body.rotation);
            delta.ToAngleAxis(out var degrees, out var axis);
            if (degrees > 180f) degrees -= 360f;
            if (!Finite(axis) || axis.sqrMagnitude < 0.01f) return;
            var desired = axis.normalized * Mathf.Clamp(degrees * Mathf.Deg2Rad * 8f,
                -MaximumAngularSpeed, MaximumAngularSpeed);
            var acceleration = Vector3.ClampMagnitude((desired - body.angularVelocity) / dt, MaximumAngularAcceleration);
            body.AddTorque(acceleration, ForceMode.Acceleration);
        }

        private void DampAngularMotion(float dt) => body.AddTorque(
            Vector3.ClampMagnitude(-body.angularVelocity / dt, MaximumAngularAcceleration), ForceMode.Acceleration);

        private bool TryFindSupport()
        {
            if (HasGroundSupport)
            {
                support = groundContactCollider;
                supportY = HasVehicleSupport ? support.bounds.max.y : groundContactY;
                return true;
            }
            var origin = body.worldCenterOfMass + Vector3.up * 1.5f;
            var count = Physics.RaycastNonAlloc(origin, Vector3.down, floorHits, 5f, ~0, QueryTriggerInteraction.Ignore);
            if (count == floorHits.Length) return false;
            var nearest = float.PositiveInfinity;
            support = null;
            for (var index = 0; index < count; index++)
            {
                var hit = floorHits[index];
                if (hit.collider == null || Own(hit.collider) || hit.normal.y < 0.90f ||
                    hit.collider.attachedRigidbody != null || hit.distance >= nearest) continue;
                nearest = hit.distance; supportY = hit.point.y; support = hit.collider;
            }
            return support != null;
        }

        internal void RevokeDownClearance()
        {
            if (!downClearanceActive) return;
            downClearanceActive = downClearanceBraking = false;
            downClearanceTarget = Vector3.zero;
            downClearanceStopPending = true;
            downClearanceRetrySeconds = 1f;
        }

        private bool TryStandingClearance() => TryStandingClearance(Vector3.zero);

        private bool TryStandingClearance(Vector3 offset)
        {
            if (!TryFindSupport()) return false;
            var scale = box.transform.lossyScale;
            var half = Vector3.Scale(originalBoxSize * 0.5f, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            // A new endpoint needs room for contact settling during the real rise,
            // not merely a volume that barely clears at this precise Down pose.
            if (offset.sqrMagnitude > .000001f) half += Vector3.one * .10f;
            // Check the complete upright volume and the conservative intermediate
            // rotation volumes, not a point/ray above the current lying root.
            for (var step = 0; step <= 4; step++)
            {
                var rotation = Quaternion.Slerp(body.rotation, uprightRotation, step * 0.25f);
                var verticalExtent = Mathf.Abs((rotation * Vector3.right).y) * half.x +
                    Mathf.Abs((rotation * Vector3.up).y) * half.y + Mathf.Abs((rotation * Vector3.forward).y) * half.z;
                var centre = new Vector3(body.worldCenterOfMass.x + offset.x, supportY + verticalExtent + 0.012f, body.worldCenterOfMass.z + offset.z);
                var clearanceHalf = half;
                var clearanceRotation = rotation;
                if (offset.sqrMagnitude > .000001f)
                {
                    // A real rise rolls on ground contacts and changes the existing
                    // collider centre. Reserve planar room around its full sweep;
                    // a COM-centred fit alone can roll back into the same obstacle.
                    // Use its world envelope so this extra reserve cannot grow Y
                    // when the lying body's local axes are almost horizontal.
                    var planarReserve = .25f;
                    var right = rotation * Vector3.right;
                    var up = rotation * Vector3.up;
                    var forward = rotation * Vector3.forward;
                    clearanceHalf = new Vector3(
                        Mathf.Abs(right.x) * half.x + Mathf.Abs(up.x) * half.y + Mathf.Abs(forward.x) * half.z + planarReserve,
                        verticalExtent,
                        Mathf.Abs(right.z) * half.x + Mathf.Abs(up.z) * half.y + Mathf.Abs(forward.z) * half.z + planarReserve);
                    clearanceRotation = Quaternion.identity;
                    if (!agent.IsReactionFootprintWithinBoundary(centre, clearanceHalf, clearanceRotation)) return false;
                }
                var count = Physics.OverlapBoxNonAlloc(centre, Vector3.Max(Vector3.one * 0.01f, clearanceHalf - Vector3.one * 0.006f),
                    overlaps, clearanceRotation, ~0, QueryTriggerInteraction.Ignore);
                if (count == overlaps.Length) return false;
                for (var index = 0; index < count; index++)
                {
                    var hit = overlaps[index];
                    if (hit == null || Own(hit) || IsConfirmedLowSupport(hit)) continue;
                    if (hit == support && hit.attachedRigidbody == null) continue;
                    // Do not blanket-ignore a car because it supplied a contact.
                    // Only a complete original volume above its entire top can
                    // be disjoint support; its sides and every other car still block.
                    if (hit == support && HasVehicleSupport &&
                        centre.y - verticalExtent >= hit.bounds.max.y + 0.003f) continue;
                    return false;
                }
            }
            return true;
        }

        private void TryBeginDownClearance()
        {
            downClearanceRetrySeconds = 1f;
            if (!HasStableDownSupport || HasVehicleSupport || support == null || support.attachedRigidbody != null) return;
            // Find nearby room for the complete original get-up sweep. Moving the
            // existing Down body makes that room; collider size and pose stay owned
            // by the normal reaction, and the ordinary motor remains suspended.
            const int directionCount = 32;
            for (var radius = .25f; radius <= 1.5f - downClearanceTravelled; radius += .25f)
            for (var direction = 0; direction < directionCount; direction++)
            {
                var angle = direction * (2f * Mathf.PI / directionCount);
                var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                if (!TryStandingClearance(offset) || !DownTranslationIsClear(offset)) continue;
                downClearanceTarget = body.worldCenterOfMass + offset;
                downClearancePreviousCentre = body.worldCenterOfMass;
                downClearanceActive = true;
                downClearanceBraking = false;
                downClearanceSeconds = 0f;
                return;
            }
        }

        private void AdvanceDownClearance(float now, float dt)
        {
            if (!HasStableDownSupport || HasVehicleSupport)
            {
                downClearanceActive = false;
                downClearanceRetrySeconds = 1f;
                return;
            }
            downClearanceSeconds += dt;
            var travelled = body.worldCenterOfMass - downClearancePreviousCentre;
            travelled.y = 0f;
            downClearanceTravelled += travelled.magnitude;
            downClearancePreviousCentre = body.worldCenterOfMass;
            var delta = downClearanceTarget - body.worldCenterOfMass;
            delta.y = 0f;
            var velocity = new Vector3(body.linearVelocity.x, 0f, body.linearVelocity.z);
            if (downClearanceSeconds >= 5f || downClearanceTravelled >= 1.46f || delta.magnitude <= .03f ||
                !TryStandingClearance(delta) || !DownTranslationIsClear(delta)) downClearanceBraking = true;
            var speed = downClearanceBraking ? 0f : Mathf.Min(DownClearanceSpeed,
                Mathf.Sqrt(2f * DownClearanceAcceleration * Mathf.Max(0f, delta.magnitude - .02f)));
            var desired = delta.normalized * speed;
            body.AddForce(Vector3.ClampMagnitude((desired - velocity) / dt, DownClearanceAcceleration), ForceMode.Acceleration);
            if (downClearanceBraking && velocity.sqrMagnitude <= .025f * .025f)
            {
                downClearanceActive = false;
                downClearanceRetrySeconds = 1f;
                nextClearanceAt = now;
            }
        }

        private bool DownTranslationIsClear(Vector3 motion)
        {
            var distance = motion.magnitude;
            if (distance <= .0001f || distance > 1.51f) return false;
            var scale = box.transform.lossyScale;
            var half = Vector3.Scale(box.size * .5f, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            var correction = body.rotation * Quaternion.Inverse(body.transform.rotation);
            var rotation = correction * box.transform.rotation;
            var pose = body.position + correction * (box.transform.position - body.transform.position);
            var centre = body.position + correction * (box.transform.TransformPoint(box.center) - body.transform.position);
            if (!agent.IsReactionFootprintWithinBoundary(centre + motion, half, rotation) ||
                !DownTranslationKeepsSupport(centre, half, rotation, motion)) return false;
            var count = Physics.OverlapBoxNonAlloc(centre, half, overlaps, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (count == overlaps.Length) return false;
            for (var index = 0; index < count; index++)
            {
                var obstacle = overlaps[index];
                if (obstacle == null || Own(obstacle) || obstacle == support) continue;
                if (!DownTranslationSeparates(obstacle, pose, rotation, motion)) return false;
            }
            count = Physics.BoxCastNonAlloc(centre, half, motion / distance, downClearanceHits, rotation,
                distance, ~0, QueryTriggerInteraction.Ignore);
            if (count == downClearanceHits.Length) return false;
            for (var index = 0; index < count; index++)
            {
                var hit = downClearanceHits[index];
                if (hit.collider == null || Own(hit.collider) || hit.collider == support) continue;
                if (hit.distance > .001f || !DownTranslationSeparates(hit.collider, pose, rotation, motion)) return false;
            }
            return true;
        }

        private bool DownTranslationSeparates(Collider obstacle, Vector3 pose, Quaternion rotation, Vector3 motion)
        {
            Physics.ComputePenetration(box, pose, rotation, obstacle, obstacle.transform.position,
                obstacle.transform.rotation, out _, out var initial);
            var previous = initial;
            var steps = Mathf.Max(1, Mathf.CeilToInt(motion.magnitude / .025f));
            for (var step = 1; step <= steps; step++)
            {
                Physics.ComputePenetration(box, pose + motion * (step / (float)steps), rotation,
                    obstacle, obstacle.transform.position, obstacle.transform.rotation, out _, out var depth);
                if (depth > previous + .0001f || depth > initial + .0001f) return false;
                previous = depth;
            }
            return previous <= Mathf.Max(.0001f, Mathf.Min(initial, .005f));
        }

        private bool DownTranslationKeepsSupport(Vector3 centre, Vector3 half, Quaternion rotation, Vector3 motion)
        {
            var x = rotation * Vector3.right * half.x;
            var y = rotation * Vector3.up * half.y;
            var z = rotation * Vector3.forward * half.z;
            var extent = new Vector2(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            var steps = Mathf.Max(1, Mathf.CeilToInt(motion.magnitude / .25f));
            for (var step = 0; step <= steps; step++)
            for (var corner = 0; corner < 5; corner++)
            {
                var point = centre + motion * (step / (float)steps);
                if (corner < 4) { point.x += (corner % 2 == 0 ? -1f : 1f) * extent.x; point.z += (corner < 2 ? -1f : 1f) * extent.y; }
                point.y = supportY + .15f;
                var count = Physics.RaycastNonAlloc(point, Vector3.down, floorHits, .2f, ~0, QueryTriggerInteraction.Ignore);
                if (count == floorHits.Length) return false;
                var supported = false;
                for (var hit = 0; hit < count; hit++)
                    if (floorHits[hit].collider != null && !Own(floorHits[hit].collider) &&
                        floorHits[hit].collider.attachedRigidbody == null && floorHits[hit].normal.y >= .9f &&
                        Mathf.Abs(floorHits[hit].point.y - supportY) <= .03f) { supported = true; break; }
                if (!supported) return false;
            }
            return true;
        }

        private void RememberLowSupport(Collider candidate, ContactPoint contact)
        {
            if (!IsActive) return;
            var bounds = candidate.bounds;
            var heightAboveBase = bounds.max.y - reactionBaseSupportY;
            if (bounds.size.y > 0.50f || heightAboveBase <= 0.025f || heightAboveBase > 0.50f ||
                contact.point.y < bounds.max.y - 0.035f) return;
            // Only a witnessed upward contact on a low static top gets this
            // clearance exception. Physics contacts remain fully enabled. Keep it
            // through the floor/ledge contact alternation during the same reaction.
            confirmedLowSupport = candidate;
            confirmedLowSupportBounds = bounds;
        }

        private bool IsConfirmedLowSupport(Collider candidate)
        {
            if (candidate == null || candidate != confirmedLowSupport || !candidate.enabled ||
                !candidate.gameObject.activeInHierarchy || candidate.isTrigger ||
                candidate.attachedRigidbody != null) return false;
            var bounds = candidate.bounds;
            return bounds.size.y <= 0.50f && bounds.max.y - reactionBaseSupportY <= 0.50f &&
                (bounds.center - confirmedLowSupportBounds.center).sqrMagnitude <= 0.000025f &&
                (bounds.size - confirmedLowSupportBounds.size).sqrMagnitude <= 0.000025f;
        }

        private bool Own(Collider collider) => collider.attachedRigidbody == body || collider.transform.IsChildOf(agent.transform);
        private static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
