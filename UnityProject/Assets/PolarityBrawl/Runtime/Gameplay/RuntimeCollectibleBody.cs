using System;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum GroundedMobility
    {
        Movable = 0,
        AnchoredWhileGrounded = 1
    }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(CollectibleAuthoring), typeof(Rigidbody))]
    public sealed partial class RuntimeCollectibleBody : MonoBehaviour
    {
        [SerializeField] private CargoTruck cargoCarrier;
        public CargoTruck CargoCarrier => cargoCarrier;
        public bool IsTransportCarried => cargoCarrier != null && cargoCarrier.IsCarrying(this);

        public void ConfigureCargoCarrier(CargoTruck carrier)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Cargo ownership must be saved before play.");
            cargoCarrier = carrier;
        }
        public const float CaptureFitClearanceRatio = 0.95f;

        [SerializeField] private string stableInstanceId;
        [SerializeField] private CapturePolicy capturePolicy = CapturePolicy.PhysicalAperture;
        [SerializeField] private Rigidbody body;
        [SerializeField] private CollectibleAuthoring collectible;
        [SerializeField, Min(0f)] private float requiredCaptureDiameterOverride;
        [SerializeField] private GroundedMobility groundedMobility = GroundedMobility.Movable;
        [SerializeField, Min(0f)] private float authoredWorldCullingExtent;

        private Collider[] colliders;
        private Renderer[] renderers;
        private bool[] authoredColliderEnabled;
        private Vector3 spawnPosition;
        private Quaternion spawnRotation;
        private Vector3 authoredLocalScale;
        private bool authoredIsKinematic;
        private bool authoredUseGravity;
        private bool authoredDetectCollisions;
        private RigidbodyConstraints authoredConstraints;
        private CollisionDetectionMode authoredCollisionDetectionMode;
        private RigidbodyInterpolation authoredInterpolation;
        private bool uprightRimLockApplied;
        private bool groundedMotorUprightApplied;
        private bool renderCulled;
        private bool initialized;
        private CollectibleCaptureGeometry captureGeometry;
        private bool scoreCommitted;
        [SerializeField] private CaptureGeometryLibrary mapCaptureGeometry;
        private bool capturedWithCarrier;
        private bool revealInProgress;
        private bool revealSuspended;
        private bool revealSuspensionComplete;
        private bool revealRetryTransitionInProgress;
        private int generation;
        private float revealStartedAt;
        private float revealGrowthStartedAt;
        private float revealDuration;
        private float suspendTransitionStartedAt;
        private float retryTransitionStartedAt;
        private Vector3 suspendTransitionStartScale;
        private float stateEnteredAt;

        public const float RevealInitialScaleRatio = 0.12f;
        public const float RevealSuspendTransitionSeconds = 0.10f;
        public const float RevealRetryTransitionSeconds = 0.10f;

        public string StableInstanceId => stableInstanceId;
        public CapturePolicy CapturePolicy => capturePolicy;
        public CaptureLifecycleState State { get; private set; } = CaptureLifecycleState.Grounded;
        public Rigidbody Body => body;
        public CollectibleAuthoring Collectible => collectible;
        public float StateEnteredAt => stateEnteredAt;
        public bool ScoreCommitted => scoreCommitted;
        public bool CapturedWithCarrier => capturedWithCarrier;
        public CaptureGeometryLibrary MapCaptureGeometry => mapCaptureGeometry;

        public void ConfigureCaptureGeometry(CaptureGeometryLibrary library)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Capture geometry must be saved before play.");
            mapCaptureGeometry = library;
            captureGeometry?.Dispose();
            captureGeometry = null;
        }
        public bool IsRevealInProgress => revealInProgress;
        public bool IsRevealSuspended => revealSuspended;
        public bool IsRevealSuspendTransitionInProgress => revealSuspended && !revealSuspensionComplete;
        public bool IsRevealFullySuspended => revealSuspended && revealSuspensionComplete;
        public bool IsRevealRetryTransitionInProgress => revealRetryTransitionInProgress;
        public bool IsRenderCulled => renderCulled;
        public int Generation => generation;
        public float RevealStartedAt => revealStartedAt;
        public float RevealDuration => revealDuration;
        public float RevealSuspendStartScaleRatio
        {
            get
            {
                InitializeIfNeeded();
                return MaximumComponentScaleRatio(suspendTransitionStartScale, authoredLocalScale);
            }
        }
        public float RequiredCaptureDiameterOverride => requiredCaptureDiameterOverride;
        private CollectibleCaptureGeometry CaptureGeometry => captureGeometry ??= new CollectibleCaptureGeometry(this);
        public Bounds VisibleWorldBounds => CaptureGeometry.HasGeometry ? CaptureGeometry.WorldBounds : WorldBounds;

        private void OnDestroy() => captureGeometry?.Dispose();
        // Explicit authoring identity shared by contact and visibility policies.
        public bool IsIndependentStadiumSection => collectible != null && collectible.definition != null &&
            collectible.definition.semanticClass == "stadium-section";
        public GroundedMobility Mobility => groundedMobility;
        public float AuthoredWorldCullingExtent => authoredWorldCullingExtent;
        public bool IsAnchoredWhileGrounded => groundedMobility == GroundedMobility.AnchoredWhileGrounded;
        public float CurrentRevealScaleRatio
        {
            get
            {
                InitializeIfNeeded();
                return MaximumComponentScaleRatio(transform.localScale, authoredLocalScale);
            }
        }
        public Vector3 SpawnPosition
        {
            get
            {
                InitializeIfNeeded();
                return spawnPosition;
            }
        }
        public Quaternion SpawnRotation
        {
            get
            {
                InitializeIfNeeded();
                return spawnRotation;
            }
        }
        public Vector3 AuthoredLocalScale
        {
            get
            {
                InitializeIfNeeded();
                return authoredLocalScale;
            }
        }
        public bool AuthoredIsKinematic
        {
            get
            {
                InitializeIfNeeded();
                return authoredIsKinematic;
            }
        }
        public bool AuthoredUseGravity
        {
            get
            {
                InitializeIfNeeded();
                return authoredUseGravity;
            }
        }

        public int ValueHalfUnits
        {
            get
            {
                InitializeIfNeeded();
                return WorkshopAuthoringValues.Value(collectible);
            }
        }

        public float RequiredCaptureDiameter
        {
            get
            {
                InitializeIfNeeded();
                if (requiredCaptureDiameterOverride > 0f) return requiredCaptureDiameterOverride;
                if (WorkshopAuthoringValues.CaptureDiameter(collectible) > 0f)
                    return WorkshopAuthoringValues.CaptureDiameter(collectible);
                var dimensions = WorkshopAuthoringValues.Dimensions(collectible);
                return Mathf.Max(dimensions.x, dimensions.z);
            }
        }

        public float PlacementClearanceRadius
        {
            get
            {
                InitializeIfNeeded();
                if (WorkshopAuthoringValues.Clearance(collectible) > 0f)
                    return WorkshopAuthoringValues.Clearance(collectible);
                var dimensions = WorkshopAuthoringValues.Dimensions(collectible);
                return 0.5f * Mathf.Sqrt(dimensions.x * dimensions.x + dimensions.z * dimensions.z);
            }
        }

        public bool PreserveTopFaceDuringCapture
        {
            get
            {
                InitializeIfNeeded();
                var dimensions = WorkshopAuthoringValues.Dimensions(collectible);
                var horizontalMinimum = Mathf.Min(dimensions.x, dimensions.z);
                return horizontalMinimum > 0.0001f &&
                       dimensions.y <= horizontalMinimum * 0.25f;
            }
        }

        private BoxCollider locomotionShapeCollider;
        private Vector3 locomotionOriginalSize, locomotionOriginalCenter;
        public event Action<CaptureLifecycleState> LocomotionOwnershipRevoked;
        public bool HasTemporaryLocomotionShape => locomotionShapeCollider != null;
        public float CaptureBroadphaseRadius
        {
            get
            {
                if (locomotionShapeCollider == null) return PlacementClearanceRadius;
                var envelope = CaptureColliderBounds(locomotionShapeCollider);
                var offset = envelope.center - body.position;
                return Mathf.Max(PlacementClearanceRadius,
                    new Vector2(offset.x,offset.z).magnitude + new Vector2(envelope.extents.x,envelope.extents.z).magnitude);
            }
        }

        // A temporary posture can use a compact physical volume; capture
        // uses the rendered pose rather than the temporary collision proxy.
        internal void BeginLocomotionColliderShape(BoxCollider collider)
        {
            if (locomotionShapeCollider == collider && collider != null) return;
            if (locomotionShapeCollider != null || collider == null || collider.attachedRigidbody != body ||
                State != CaptureLifecycleState.Grounded || revealInProgress || body.isKinematic)
                throw new InvalidOperationException("Temporary locomotion shape requires this Grounded dynamic body.");
            locomotionShapeCollider = collider;
            locomotionOriginalSize = collider.size;
            locomotionOriginalCenter = collider.center;
        }

        internal void RestoreLocomotionColliderShape()
        {
            if (locomotionShapeCollider != null)
            {
                locomotionShapeCollider.size = locomotionOriginalSize;
                locomotionShapeCollider.center = locomotionOriginalCenter;
            }
            locomotionShapeCollider = null;
        }

        private void RevokeLocomotionOwnership(CaptureLifecycleState next)
        {
            RestoreLocomotionColliderShape();
            LocomotionOwnershipRevoked?.Invoke(next);
        }

        private Bounds CaptureColliderBounds(Collider collider)
        {
            if (collider != locomotionShapeCollider || locomotionShapeCollider == null) return collider.bounds;
            var t = collider.transform;
            var size = Vector3.Scale(locomotionOriginalSize, t.lossyScale);
            var half = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)) * 0.5f;
            var right = t.right; var up = t.up; var forward = t.forward;
            var extent = new Vector3(
                Mathf.Abs(right.x)*half.x+Mathf.Abs(up.x)*half.y+Mathf.Abs(forward.x)*half.z,
                Mathf.Abs(right.y)*half.x+Mathf.Abs(up.y)*half.y+Mathf.Abs(forward.y)*half.z,
                Mathf.Abs(right.z)*half.x+Mathf.Abs(up.z)*half.y+Mathf.Abs(forward.z)*half.z);
            return new Bounds(t.TransformPoint(locomotionOriginalCenter), extent * 2f);
        }

        public Bounds WorldBounds
        {
            get
            {
                EnsureColliderCache();
                var foundEnabledCollider = false;
                var result = new Bounds(transform.position, Vector3.zero);
                for (var i = 0; i < colliders.Length; i++)
                {
                    if (!colliders[i].enabled || !colliders[i].gameObject.activeInHierarchy) continue;
                    if (!foundEnabledCollider)
                    {
                        result = CaptureColliderBounds(colliders[i]);
                        foundEnabledCollider = true;
                    }
                    else
                    {
                        result.Encapsulate(CaptureColliderBounds(colliders[i]));
                    }
                }
                return result;
            }
        }

        private void Awake()
        {
            InitializeIfNeeded();
        }

        public void Configure(
            string instanceId,
            CapturePolicy policy,
            Rigidbody rigidbody,
            CollectibleAuthoring authoring,
            float captureDiameterOverride = 0f)
        {
            if (captureDiameterOverride < 0f || float.IsNaN(captureDiameterOverride) || float.IsInfinity(captureDiameterOverride))
                throw new ArgumentOutOfRangeException(nameof(captureDiameterOverride));
            stableInstanceId = instanceId;
            capturePolicy = policy;
            body = rigidbody;
            collectible = authoring;
            requiredCaptureDiameterOverride = captureDiameterOverride;
            colliders = null;
            authoredColliderEnabled = null;
            if (initialized)
            {
                EnsureColliderCache();
                spawnPosition = transform.position;
                spawnRotation = transform.rotation;
                authoredLocalScale = transform.localScale;
                authoredIsKinematic = body.isKinematic;
                authoredUseGravity = body.useGravity;
                authoredDetectCollisions = body.detectCollisions;
                authoredConstraints = body.constraints;
                authoredColliderEnabled = new bool[colliders.Length];
                for (var i = 0; i < colliders.Length; i++)
                    authoredColliderEnabled[i] = colliders[i].enabled;
            }
        }

        /// <summary>Saved world-size bound for City definitions, whose dimensions already include root scale.</summary>
        public void ConfigureAuthoredWorldCullingExtent(float extent)
        {
            if (!float.IsFinite(extent) || extent <= 0f)
                throw new ArgumentOutOfRangeException(nameof(extent));
            if (Application.isPlaying)
                throw new InvalidOperationException("World culling extent must be authored before play.");
            authoredWorldCullingExtent = extent;
        }

        public void ConfigureGroundedMobility(GroundedMobility mobility)
        {
            if (!Enum.IsDefined(typeof(GroundedMobility), mobility))
                throw new ArgumentOutOfRangeException(nameof(mobility));
            groundedMobility = mobility;
            if (!initialized || body == null) return;
            if (State == CaptureLifecycleState.Grounded)
                ApplyGroundedPhysicsPolicy();
            else
                ApplyActiveCapturePhysicsPolicy();
        }

        public void InitializeIfNeeded()
        {
            if (initialized) return;
            if (body == null) body = GetComponent<Rigidbody>();
            if (collectible == null) collectible = GetComponent<CollectibleAuthoring>();
            ValidateOrThrow();
            if (collectible.definition.workshopUseDefinitionBalance ||
                TryGetComponent<WorkshopObjectAuthoring>(out var workshopOverride) && workshopOverride.hasBalanceOverride)
                body.mass = WorkshopAuthoringValues.Mass(collectible);
            EnsureColliderCache();
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            authoredLocalScale = transform.localScale;
            authoredIsKinematic = body.isKinematic;
            authoredUseGravity = body.useGravity;
            authoredDetectCollisions = body.detectCollisions;
            authoredConstraints = body.constraints;
            authoredCollisionDetectionMode = body.collisionDetectionMode;
            authoredInterpolation = body.interpolation;
            authoredColliderEnabled = new bool[colliders.Length];
            for (var i = 0; i < colliders.Length; i++) authoredColliderEnabled[i] = colliders[i].enabled;
            renderers = GetComponentsInChildren<Renderer>(true);
            initialized = true;
            State = CaptureLifecycleState.Grounded;
            ApplyGroundedPhysicsPolicy();
            if (Application.isPlaying && !body.isKinematic) body.Sleep();
        }

        public bool IsCaptureEligible(float captureDiameter)
        {
            if (IsTransportCarried) return false;
            if (captureDiameter <= 0f || float.IsNaN(captureDiameter) || float.IsInfinity(captureDiameter))
                return false;
            return capturePolicy == CapturePolicy.PhysicalAperture &&
                   CaptureGeometry.IsDiameterWithin(captureDiameter);
        }

        public bool IsFullyInsideAperture(Vector3 apertureCenter, float apertureRadius)
        {
            if (apertureRadius <= 0f || float.IsNaN(apertureRadius) || float.IsInfinity(apertureRadius))
                return false;
            return CaptureGeometry.FitsInside(apertureCenter, apertureRadius);
        }

        public bool IsSurfaceSectionInsideAperture(Vector3 apertureCenter, float apertureRadius, float surfaceY) =>
            CaptureGeometry.SurfaceSectionFits(apertureCenter, apertureRadius, surfaceY);

        public CaptureSurfaceContact[] CaptureSurfaceSupportPoints(Vector3 center, float radius, float surfaceY, out bool centreSupported) =>
            CaptureGeometry.SurfaceSupportPoints(center, radius, surfaceY, out centreSupported);

#if UNITY_EDITOR
        // Diagnostic counter for capture-lifecycle cost tests; player builds
        // strip it out entirely.
        internal static int SurfaceSupportQueryCount;
#endif
        internal CaptureSurfaceContacts CaptureSurfaceSupport(Vector3 center, float radius, float surfaceY, out bool centreSupported)
        {
#if UNITY_EDITOR
            SurfaceSupportQueryCount++;
#endif
            return CaptureGeometry.SurfaceSupport(center, radius, surfaceY, out centreSupported);
        }

        public bool ShouldApplyCaptureTilt(float visibleOpeningDiameter)
        {
            InitializeIfNeeded();
            return !PreserveTopFaceDuringCapture &&
                   WorkshopAuthoringValues.Dimensions(collectible).y <= visibleOpeningDiameter;
        }

        public bool RequiresUprightRimLock(float visibleOpeningDiameter)
        {
            InitializeIfNeeded();
            return WorkshopAuthoringValues.Dimensions(collectible).y > visibleOpeningDiameter &&
                   !IsCaptureEligible(visibleOpeningDiameter);
        }

        public void SetUprightRimLock(bool enabled)
        {
            InitializeIfNeeded();
            if (uprightRimLockApplied == enabled) return;
            uprightRimLockApplied = enabled;
            ApplyStateConstraints();
            if (!enabled || body.isKinematic) return;
            var angularVelocity = body.angularVelocity;
            angularVelocity.x = 0f;
            angularVelocity.z = 0f;
            body.angularVelocity = angularVelocity;
        }

        public void TransitionTo(CaptureLifecycleState next, float now)
        {
            if (State == next) return;
            if (!IsLegalTransition(State, next))
                throw new InvalidOperationException($"Illegal collectible transition {State} -> {next}: {stableInstanceId}");
            State = next;
            if (next != CaptureLifecycleState.Grounded) RevokeLocomotionOwnership(next);
            stateEnteredAt = now;
            if (next == CaptureLifecycleState.Grounded)
                ApplyGroundedPhysicsPolicy();
            else if (next == CaptureLifecycleState.RimContact ||
                     next == CaptureLifecycleState.Falling ||
                     next == CaptureLifecycleState.CaptureCommitted)
            {
                ApplyActiveCapturePhysicsPolicy();
                SetRenderCulled(false);
            }
            if (next == CaptureLifecycleState.CaptureCommitted)
            {
                scoreCommitted = true;
                capturedWithCarrier = false;
                // The entire body has cleared the surface. Keep rendering its final
                // descent, but do not let another falling body eject a scored prop.
                body.detectCollisions = false;
            }
        }

        public void Pool(float now)
        {
            if (State != CaptureLifecycleState.CaptureCommitted)
                throw new InvalidOperationException($"Only committed bodies may be pooled: {stableInstanceId}");
            TransitionTo(CaptureLifecycleState.Pooled, now);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            gameObject.SetActive(false);
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            transform.localScale = authoredLocalScale;
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            revealInProgress = false;
            revealSuspended = false;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = false;
        }

        internal void ReturnToCargoReserve(CargoTruck owner, float now)
        {
            InitializeIfNeeded();
            if (owner == null || owner != cargoCarrier || owner.IsCarrying(this) || revealInProgress ||
                State != CaptureLifecycleState.Grounded && State != CaptureLifecycleState.Pooled)
                throw new InvalidOperationException("Only unheld, non-capturing cargo may return to its saved reserve.");
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            for (var i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
            State = CaptureLifecycleState.Pooled;
            stateEnteredAt = now;
            gameObject.SetActive(false);
        }

        internal void CommitWithCapturedCarrier(CargoTruck owner, float now)
        {
            if (owner == null || owner != cargoCarrier || !owner.IsRemainingBedCargo(this) ||
                owner.Carrier.CollectibleBody.State != CaptureLifecycleState.CaptureCommitted ||
                State == CaptureLifecycleState.Pooled || scoreCommitted || revealInProgress)
                throw new InvalidOperationException("Loaded food can commit only with its physically captured carrier.");
            // Explicit owner rule: a fully swallowed vehicle includes the food still in its bed.
            State = CaptureLifecycleState.CaptureCommitted;
            stateEnteredAt = now;
            scoreCommitted = true;
            capturedWithCarrier = true;
            body.detectCollisions = false;
            body.isKinematic = false;
            RevokeLocomotionOwnership(State);
        }

        public void ResetToSpawn(float now)
        {
            if(TryGetComponent<Workshop.WorkshopPoseAnimation>(out var pose))pose.ResetPlayback();
            InitializeIfNeeded();
            RevokeLocomotionOwnership(CaptureLifecycleState.Grounded);
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            transform.localScale = authoredLocalScale;
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            body.isKinematic = authoredIsKinematic;
            body.useGravity = authoredUseGravity;
            uprightRimLockApplied = false;
            groundedMotorUprightApplied = false;
            body.constraints = authoredConstraints;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            RestoreAuthoredColliderFlags();
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            scoreCommitted = false;
            capturedWithCarrier = false;
            revealInProgress = false;
            revealSuspended = false;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = false;
            revealStartedAt = 0f;
            revealGrowthStartedAt = 0f;
            revealDuration = 0f;
            suspendTransitionStartedAt = 0f;
            retryTransitionStartedAt = 0f;
            suspendTransitionStartScale = Vector3.zero;
            generation = 0;
            State = CaptureLifecycleState.Grounded;
            stateEnteredAt = now;
            ApplyGroundedPhysicsPolicy();
            SetRenderCulled(false);
            body.Sleep();
        }

        public void BeginReveal(int nextGeneration, float now, float duration)
        {
            InitializeIfNeeded();
            if (State != CaptureLifecycleState.Pooled || revealInProgress)
                throw new InvalidOperationException($"Only a non-revealing pooled body may begin reveal: {stableInstanceId}");
            if (nextGeneration != generation + 1)
                throw new InvalidOperationException($"Reveal generation must advance exactly once for {stableInstanceId}: {generation} -> {nextGeneration}");
            if (duration <= 0f || float.IsNaN(duration) || float.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));

            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.interpolation = RigidbodyInterpolation.None;
            for (var i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            transform.localScale = authoredLocalScale * RevealInitialScaleRatio;
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            generation = nextGeneration;
            scoreCommitted = false;
            capturedWithCarrier = false;
            revealInProgress = true;
            revealSuspended = false;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = false;
            revealStartedAt = now;
            revealGrowthStartedAt = now;
            revealDuration = duration;
            suspendTransitionStartedAt = 0f;
            retryTransitionStartedAt = 0f;
            suspendTransitionStartScale = Vector3.zero;
            stateEnteredAt = now;
            SetRenderCulled(false);
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }

        public void UpdateRevealVisual(float now)
        {
            if (!revealInProgress) return;
            if (revealSuspended)
            {
                if (revealSuspensionComplete) transform.localScale = Vector3.zero;
                else ApplySuspendTransitionScale(now);
                return;
            }
            if (revealRetryTransitionInProgress)
            {
                ApplyRetryTransitionScale(now);
                return;
            }
            var normalized = Mathf.Clamp01((now - revealGrowthStartedAt) / revealDuration);
            var ratio = RevealInitialScaleRatio + (1f - RevealInitialScaleRatio) * Mathf.SmoothStep(0f, 1f, normalized);
            transform.localScale = authoredLocalScale * ratio;
        }

        public bool RevealHasElapsed(float now)
        {
            return revealInProgress && !revealSuspended && !revealRetryTransitionInProgress &&
                   now - revealGrowthStartedAt + 0.000001f >= revealDuration;
        }

        public void AdvanceRevealTransitionFixed(float now)
        {
            if (!revealInProgress) return;
            if (revealSuspended)
            {
                if (revealSuspensionComplete) return;
                ApplySuspendTransitionScale(now);
                if (now - suspendTransitionStartedAt + 0.000001f < RevealSuspendTransitionSeconds) return;
                transform.localScale = Vector3.zero;
                revealSuspensionComplete = true;
                if (gameObject.activeSelf) gameObject.SetActive(false);
                return;
            }
            if (!revealRetryTransitionInProgress) return;

            ApplyRetryTransitionScale(now);
            if (now - retryTransitionStartedAt + 0.000001f < RevealRetryTransitionSeconds) return;
            transform.localScale = authoredLocalScale * RevealInitialScaleRatio;
            revealRetryTransitionInProgress = false;
            revealGrowthStartedAt = now;
        }

        public void SuspendReveal(float now)
        {
            if (!revealInProgress || revealSuspended)
                throw new InvalidOperationException($"Only a visible reveal may be suspended: {stableInstanceId}");

            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            for (var i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            suspendTransitionStartScale = transform.localScale;
            revealSuspended = true;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = false;
            suspendTransitionStartedAt = now - Mathf.Min(RevealSuspendTransitionSeconds, Mathf.Max(0f, Time.fixedDeltaTime));
            stateEnteredAt = now;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            if (suspendTransitionStartScale.sqrMagnitude <= 0.000000000001f)
            {
                transform.localScale = Vector3.zero;
                revealSuspensionComplete = true;
                gameObject.SetActive(false);
            }
            else
            {
                ApplySuspendTransitionScale(now);
            }
        }

        public void RestartSuspendedReveal(float now)
        {
            if (!revealInProgress || !IsRevealFullySuspended)
                throw new InvalidOperationException($"Only a fully suspended reveal may restart: {stableInstanceId}");

            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            for (var i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            transform.localScale = Vector3.zero;
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            revealStartedAt = now;
            revealSuspended = false;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = true;
            retryTransitionStartedAt = now;
            stateEnteredAt = now;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }

        public void CompleteReveal(float now)
        {
            if (!revealInProgress || revealSuspended || revealRetryTransitionInProgress)
                throw new InvalidOperationException($"Only an active reveal may complete: {stableInstanceId}");
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
            transform.localScale = authoredLocalScale;
            body.position = spawnPosition;
            body.rotation = spawnRotation;
            body.isKinematic = authoredIsKinematic;
            body.useGravity = authoredUseGravity;
            uprightRimLockApplied = false;
            body.constraints = authoredConstraints;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            RestoreAuthoredColliderFlags();
            scoreCommitted = false;
            revealInProgress = false;
            revealSuspended = false;
            revealSuspensionComplete = false;
            revealRetryTransitionInProgress = false;
            revealStartedAt = 0f;
            revealGrowthStartedAt = 0f;
            revealDuration = 0f;
            suspendTransitionStartedAt = 0f;
            retryTransitionStartedAt = 0f;
            suspendTransitionStartScale = Vector3.zero;
            State = CaptureLifecycleState.Grounded;
            stateEnteredAt = now;
            ApplyGroundedPhysicsPolicy();
            SetRenderCulled(false);
            body.Sleep();
        }

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(stableInstanceId))
                throw new InvalidOperationException($"Runtime body has no stable instance id: {name}");
            if (body == null || body.gameObject != gameObject)
                throw new InvalidOperationException($"Runtime body requires one Rigidbody on its semantic root: {stableInstanceId}");
            if (collectible == null || collectible.definition == null)
                throw new InvalidOperationException($"Runtime body has no collectible definition: {stableInstanceId}");
            if (WorkshopAuthoringValues.Value(collectible) <= 0 || WorkshopAuthoringValues.Mass(collectible) <= 0f)
                throw new InvalidOperationException($"Runtime body definition has invalid value or mass: {stableInstanceId}");
            if (WorkshopAuthoringValues.CaptureDiameter(collectible) < 0f ||
                WorkshopAuthoringValues.Clearance(collectible) < 0f ||
                float.IsNaN(WorkshopAuthoringValues.CaptureDiameter(collectible)) ||
                float.IsInfinity(WorkshopAuthoringValues.CaptureDiameter(collectible)) ||
                float.IsNaN(WorkshopAuthoringValues.Clearance(collectible)) ||
                float.IsInfinity(WorkshopAuthoringValues.Clearance(collectible)))
                throw new InvalidOperationException($"Runtime body definition has invalid production clearance data: {stableInstanceId}");
            if (requiredCaptureDiameterOverride < 0f || float.IsNaN(requiredCaptureDiameterOverride) ||
                float.IsInfinity(requiredCaptureDiameterOverride))
                throw new InvalidOperationException($"Runtime body has an invalid capture-diameter override: {stableInstanceId}");
            if (!Enum.IsDefined(typeof(GroundedMobility), groundedMobility))
                throw new InvalidOperationException($"Runtime body has an invalid grounded mobility: {stableInstanceId}");
            if (!float.IsFinite(authoredWorldCullingExtent) || authoredWorldCullingExtent < 0f)
                throw new InvalidOperationException($"Runtime body has an invalid world culling extent: {stableInstanceId}");
            var allBodies = GetComponentsInChildren<Rigidbody>(true);
            if (allBodies.Length != 1 || allBodies[0] != body)
                throw new InvalidOperationException($"Runtime body must contain exactly one root Rigidbody: {stableInstanceId}");
            EnsureColliderCache();
            if (colliders.Length == 0)
                throw new InvalidOperationException($"Runtime body has no collider: {stableInstanceId}");
            foreach (var collider in colliders)
            {
                if (collider.enabled && collider is MeshCollider meshCollider && !meshCollider.convex)
                    throw new InvalidOperationException($"Dynamic non-convex MeshCollider is forbidden: {stableInstanceId}");
            }
        }

        private void EnsureColliderCache()
        {
#if UNITY_EDITOR
            // Edit-time hierarchy and hot-reload reconstruction are authoritative, not a serialized runtime cache.
            if (!Application.isPlaying) colliders = null;
#endif
            if (colliders != null) return;
            colliders = GetComponentsInChildren<Collider>(true);
            if (initialized && (authoredColliderEnabled == null || authoredColliderEnabled.Length != colliders.Length))
            {
                authoredColliderEnabled = new bool[colliders.Length];
                for (var i = 0; i < colliders.Length; i++) authoredColliderEnabled[i] = colliders[i].enabled;
            }
        }

        internal int CachedColliderCount
        {
            get
            {
                EnsureColliderCache();
                return colliders.Length;
            }
        }

        internal Collider CachedColliderAt(int index)
        {
            EnsureColliderCache();
            return colliders[index];
        }

        internal bool WasColliderAuthoredEnabled(int index)
        {
            InitializeIfNeeded();
            return authoredColliderEnabled[index];
        }

        internal bool OwnsCollider(Collider candidate)
        {
            return candidate != null && candidate.transform.IsChildOf(transform);
        }

        internal IReadOnlyList<Renderer> CachedRenderers
        {
            get
            {
                InitializeIfNeeded();
                return renderers;
            }
        }

        internal void RefreshRenderCulling(
            Camera gameplayCamera,
            Vector3 cameraPosition,
            Vector3 cameraForward,
            bool cameraOrthographic,
            float cameraOrthographicSize,
            float cameraFieldOfView,
            Vector3 aperturePosition,
            float apertureRadius,
            int viewportPixelHeight)
        {
            InitializeIfNeeded();
            if (gameplayCamera == null || !gameObject.activeSelf || revealInProgress ||
                State != CaptureLifecycleState.Grounded)
            {
                SetRenderCulled(false);
                return;
            }

            var position = body.position;
            var dx = position.x - aperturePosition.x;
            var dz = position.z - aperturePosition.z;
            var importanceRadius = apertureRadius + Mathf.Max(5f, PlacementClearanceRadius * 2f);
            if (dx * dx + dz * dz <= importanceRadius * importanceRadius)
            {
                SetRenderCulled(false);
                return;
            }

            var worldExtent = authoredWorldCullingExtent;
            if (worldExtent <= 0f)
            {
                var dimensions = WorkshopAuthoringValues.Dimensions(collectible);
                var scale = transform.lossyScale;
                worldExtent = Mathf.Max(
                    dimensions.x * Mathf.Abs(scale.x),
                    Mathf.Max(dimensions.y * Mathf.Abs(scale.y), dimensions.z * Mathf.Abs(scale.z)));
            }
            float projectedPixels;
            if (cameraOrthographic)
            {
                projectedPixels = worldExtent * Mathf.Max(1, viewportPixelHeight) /
                                  Mathf.Max(0.001f, cameraOrthographicSize * 2f);
            }
            else
            {
                var viewDepth = Vector3.Dot(position - cameraPosition, cameraForward);
                var verticalSpan = 2f * Mathf.Max(0.001f, viewDepth) *
                                   Mathf.Tan(cameraFieldOfView * 0.5f * Mathf.Deg2Rad);
                projectedPixels = worldExtent * Mathf.Max(1, viewportPixelHeight) /
                                  Mathf.Max(0.001f, verticalSpan);
            }

            // Below roughly two physical pixels the renderer cannot contribute a readable gameplay silhouette.
            // Nearby and capture-active bodies are always forced visible by the importance/state gates above.
            SetRenderCulled(projectedPixels < 2.25f);
        }

        private void RestoreAuthoredColliderFlags()
        {
            body.detectCollisions = authoredDetectCollisions;
            for (var i = 0; i < colliders.Length; i++) colliders[i].enabled = authoredColliderEnabled[i];
        }

        private void ApplyGroundedPhysicsPolicy()
        {
            // Editor queries initialize caches but must not serialize runtime locks.
            if (!Application.isPlaying || body == null) return;
            body.collisionDetectionMode = CollisionDetectionMode.Discrete;
            body.interpolation = RigidbodyInterpolation.None;
            ApplyStateConstraints();
        }

        private void ApplyActiveCapturePhysicsPolicy()
        {
            if (body == null) return;
            body.collisionDetectionMode = authoredCollisionDetectionMode;
            body.interpolation = authoredInterpolation;
            ApplyStateConstraints();
        }

        // Motor and rim policy share one constraint composer: changing the rim lock
        // after the motor tick must not remove the Grounded actor's upright policy.
        internal void SetGroundedMotorUpright(bool enabled)
        {
            groundedMotorUprightApplied = enabled;
            ApplyStateConstraints();
        }

        private void ApplyStateConstraints()
        {
            if (!Application.isPlaying || body == null) return;
            var constraints = authoredConstraints;
            if (State == CaptureLifecycleState.Grounded && IsAnchoredWhileGrounded)
                constraints |= RigidbodyConstraints.FreezePosition | RigidbodyConstraints.FreezeRotation;
            if (uprightRimLockApplied ||
                (groundedMotorUprightApplied && State == CaptureLifecycleState.Grounded && !revealInProgress))
                constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            body.constraints = constraints;
        }

        private void SetRenderCulled(bool culled)
        {
            if (renderCulled == culled || renderers == null) return;
            renderCulled = culled;
            for (var i = 0; i < renderers.Length; i++)
                if (renderers[i] != null) renderers[i].forceRenderingOff = culled;
        }

        private void ApplySuspendTransitionScale(float now)
        {
            var normalized = Mathf.Clamp01((now - suspendTransitionStartedAt) / RevealSuspendTransitionSeconds);
            transform.localScale = Vector3.LerpUnclamped(
                suspendTransitionStartScale,
                Vector3.zero,
                Mathf.SmoothStep(0f, 1f, normalized));
        }

        private void ApplyRetryTransitionScale(float now)
        {
            var normalized = Mathf.Clamp01((now - retryTransitionStartedAt) / RevealRetryTransitionSeconds);
            transform.localScale = authoredLocalScale *
                                   (RevealInitialScaleRatio * Mathf.SmoothStep(0f, 1f, normalized));
        }

        private static float MaximumComponentScaleRatio(Vector3 scale, Vector3 authoredScale)
        {
            var x = Mathf.Abs(authoredScale.x) > 0.000001f ? Mathf.Abs(scale.x / authoredScale.x) : 0f;
            var y = Mathf.Abs(authoredScale.y) > 0.000001f ? Mathf.Abs(scale.y / authoredScale.y) : 0f;
            var z = Mathf.Abs(authoredScale.z) > 0.000001f ? Mathf.Abs(scale.z / authoredScale.z) : 0f;
            return Mathf.Max(x, Mathf.Max(y, z));
        }

        private static bool IsLegalTransition(CaptureLifecycleState from, CaptureLifecycleState to)
        {
            return from switch
            {
                CaptureLifecycleState.Grounded => to == CaptureLifecycleState.RimContact,
                CaptureLifecycleState.RimContact => to == CaptureLifecycleState.Grounded || to == CaptureLifecycleState.Falling,
                CaptureLifecycleState.Falling => to == CaptureLifecycleState.Grounded ||
                                                 to == CaptureLifecycleState.RimContact ||
                                                 to == CaptureLifecycleState.CaptureCommitted,
                CaptureLifecycleState.CaptureCommitted => to == CaptureLifecycleState.Pooled,
                CaptureLifecycleState.Pooled => false,
                _ => false
            };
        }
    }
}
