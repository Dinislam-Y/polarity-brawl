using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum ClusterReplenishmentState
    {
        Live = 0,
        EmptyCooldown = 1,
        AwaitingClearance = 2,
        Restoring = 3
    }

    /// <summary>
    /// Saved authoring receipt for one semantic gameplay vignette. It contains no
    /// runtime construction logic; the scene owns every referenced body and patch.
    /// Membership is an atomic replenishment contract: no member can return until
    /// every member is pooled, then the same instances reveal in saved list order.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ArenaMicroScene : MonoBehaviour
    {
        public const float ProductionEmptyCooldownSeconds = 0.75f;
        public const float ProductionContinuousClearanceSeconds = 0.15f;
        public const float ProductionRevealCadenceSeconds = 0.15f;
        public const float ProductionApertureClearanceMargin = 0.15f;
        public const float ProductionCollisionSafetyMargin = 0.05f;
        public const float ProductionMaximumPermittedPenetration = 0.02f;

        [SerializeField] private string clusterId;
        [SerializeField, TextArea] private string story;
        [SerializeField] private Transform surfacePatch;
        [SerializeField] private List<RuntimeCollectibleBody> bodies = new List<RuntimeCollectibleBody>();

        [Header("Saved replenishment contract")]
        [SerializeField] private bool replenishmentEnabled;
        [SerializeField, Min(0f)] private float emptyCooldownSeconds = ProductionEmptyCooldownSeconds;
        [SerializeField, Min(0f)] private float continuousClearanceSeconds = ProductionContinuousClearanceSeconds;
        [SerializeField, Min(0f)] private float revealCadenceSeconds = ProductionRevealCadenceSeconds;
        [SerializeField, Min(0f)] private float apertureClearanceMargin = ProductionApertureClearanceMargin;
        [SerializeField, Min(0f)] private float collisionSafetyMargin = ProductionCollisionSafetyMargin;
        [SerializeField, Min(0f)] private float maximumPermittedPenetration = ProductionMaximumPermittedPenetration;

        public const int ProductionOverlapBufferCapacity = 1024;
        private const int OverlapBufferCapacity = ProductionOverlapBufferCapacity;
        private const float TimingEpsilon = 0.000001f;

        private Collider supportCollider;
        private Collider[] overlapBuffer;
        private Dictionary<Collider, RuntimeCollectibleBody> colliderOwners;
        private Dictionary<ColliderPair, float> authoredPairPenetrations;
        private float[] completionClearSince;
        private bool runtimeInitialized;
        private float stateEnteredAt;
        private float lastRevealStartedAt;
        private float clearSince;
        private bool currentSlotWasBlocked;
        private int nextRevealIndex;
        private int generation;
        private int completedCycleCount;

        public string ClusterId => clusterId;
        public string Story => story;
        public Transform SurfacePatch => surfacePatch;
        public IReadOnlyList<RuntimeCollectibleBody> Bodies => bodies;
        public bool ReplenishmentEnabled => replenishmentEnabled;
        public float EmptyCooldownSeconds => emptyCooldownSeconds;
        public float ContinuousClearanceSeconds => continuousClearanceSeconds;
        public float RevealCadenceSeconds => revealCadenceSeconds;
        public float ApertureClearanceMargin => apertureClearanceMargin;
        public float CollisionSafetyMargin => collisionSafetyMargin;
        public float MaximumPermittedPenetration => maximumPermittedPenetration;
        public ClusterReplenishmentState ReplenishmentState { get; private set; } = ClusterReplenishmentState.Live;
        public float ReplenishmentStateEnteredAt => stateEnteredAt;
        public int Generation => generation;
        public int CompletedCycleCount => completedCycleCount;
        public int NextRevealIndex => nextRevealIndex;
        public float MaximumAuthoredPairPenetration { get; private set; }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public float MaximumBoxPenetrationForValidation(
            RuntimeCollectibleBody candidate,
            RuntimeCollectibleBody otherBody)
        {
            var maximum = 0f;
            for (var candidateIndex = 0; candidateIndex < candidate.CachedColliderCount; candidateIndex++)
            {
                if (!(candidate.CachedColliderAt(candidateIndex) is BoxCollider candidateBox)) continue;
                for (var otherIndex = 0; otherIndex < otherBody.CachedColliderCount; otherIndex++)
                {
                    if (!(otherBody.CachedColliderAt(otherIndex) is BoxCollider otherBox) ||
                        !TryComputeBoxPenetration(candidateBox, otherBox, out var depth)) continue;
                    maximum = Mathf.Max(maximum, depth);
                }
            }
            return maximum;
        }
#endif

        [SerializeField] private bool independentSlotReceipt;

        [SerializeField] private bool workshopVariableReceipt;
        public void ConfigureWorkshopReceipt()
        {
            if (Application.isPlaying) throw new InvalidOperationException("Workshop receipt must be authored before play.");
            workshopVariableReceipt = true;
        }
        public void ConfigureIndependentSlotReceipt()
        {
            if (Application.isPlaying) throw new InvalidOperationException("Independent receipts must be authored before play.");
            independentSlotReceipt = true;
            replenishmentEnabled = false;
        }

        public void Configure(string id, string authoredStory, Transform patch, IEnumerable<RuntimeCollectibleBody> semanticBodies)
        {
            clusterId = id;
            story = authoredStory;
            surfacePatch = patch;
            bodies = semanticBodies == null ? new List<RuntimeCollectibleBody>() : semanticBodies.ToList();
        }

        public void ReplaceBodyWithElements(
            RuntimeCollectibleBody compositeBody,
            IReadOnlyList<RuntimeCollectibleBody> elements)
        {
            if (runtimeInitialized)
                throw new InvalidOperationException(clusterId + " cannot expand a composite body after initialization.");
            if (compositeBody == null || elements == null || elements.Count < 2 || elements.Any(item => item == null))
                throw new ArgumentException(clusterId + " received an invalid composite-body expansion.");
            var index = bodies.IndexOf(compositeBody);
            if (index < 0) return;
            bodies.RemoveAt(index);
            bodies.InsertRange(index, elements);
        }

        public void AddRuntimeElements(IReadOnlyList<RuntimeCollectibleBody> elements)
        {
            if (runtimeInitialized)
                throw new InvalidOperationException(clusterId + " cannot add runtime elements after initialization.");
            if (elements == null || elements.Count == 0 || elements.Any(item => item == null))
                throw new ArgumentException(clusterId + " received invalid runtime elements.");
            bodies.AddRange(elements);
        }

        public void ConfigureReplenishment(
            bool enabled,
            float cooldownSeconds = ProductionEmptyCooldownSeconds,
            float clearanceSeconds = ProductionContinuousClearanceSeconds,
            float cadenceSeconds = ProductionRevealCadenceSeconds,
            float apertureMargin = ProductionApertureClearanceMargin,
            float colliderMargin = ProductionCollisionSafetyMargin,
            float permittedPenetration = ProductionMaximumPermittedPenetration)
        {
            replenishmentEnabled = enabled;
            emptyCooldownSeconds = cooldownSeconds;
            continuousClearanceSeconds = clearanceSeconds;
            revealCadenceSeconds = cadenceSeconds;
            apertureClearanceMargin = apertureMargin;
            collisionSafetyMargin = colliderMargin;
            maximumPermittedPenetration = permittedPenetration;
        }

        public void InitializeReplenishment(
            Collider arenaSupport,
            IReadOnlyList<RuntimeCollectibleBody> allCollectibleBodies)
        {
            if (runtimeInitialized) return;
            ValidateOrThrow();
            if (allCollectibleBodies == null)
                throw new ArgumentNullException(nameof(allCollectibleBodies));
            supportCollider = arenaSupport;
            overlapBuffer = new Collider[OverlapBufferCapacity];
            colliderOwners = new Dictionary<Collider, RuntimeCollectibleBody>();
            authoredPairPenetrations = new Dictionary<ColliderPair, float>();
            completionClearSince = new float[bodies.Count];
            for (var i = 0; i < bodies.Count; i++) bodies[i].InitializeIfNeeded();
            CacheAuthoredPairPenetrations(allCollectibleBodies);
            runtimeInitialized = true;
            ResetReplenishment(Time.fixedTime);
        }

        public void TickReplenishmentFixed(float now, Vector3 aperturePosition, float apertureRadius)
        {
            if (!replenishmentEnabled) return;
            if (!runtimeInitialized)
                throw new InvalidOperationException(clusterId + " replenishment was ticked before initialization.");

            CompleteElapsedReveals(now, aperturePosition, apertureRadius);

            switch (ReplenishmentState)
            {
                case ClusterReplenishmentState.Live:
                    if (AllBodiesPooled())
                    {
                        ReplenishmentState = ClusterReplenishmentState.EmptyCooldown;
                        stateEnteredAt = now;
                    }
                    break;

                case ClusterReplenishmentState.EmptyCooldown:
                    if (now - stateEnteredAt + TimingEpsilon < emptyCooldownSeconds) break;
                    ReplenishmentState = ClusterReplenishmentState.AwaitingClearance;
                    stateEnteredAt = now;
                    nextRevealIndex = 0;
                    currentSlotWasBlocked = true;
                    clearSince = -1f;
                    EvaluateFirstRevealClearance(now, aperturePosition, apertureRadius);
                    break;

                case ClusterReplenishmentState.AwaitingClearance:
                    EvaluateFirstRevealClearance(now, aperturePosition, apertureRadius);
                    break;

                case ClusterReplenishmentState.Restoring:
                    TickRemainingRevealStarts(now, aperturePosition, apertureRadius);
                    if (nextRevealIndex == bodies.Count && !AnyRevealInProgress())
                    {
                        ReplenishmentState = ClusterReplenishmentState.Live;
                        stateEnteredAt = now;
                        completedCycleCount++;
                    }
                    break;
            }
        }

        public void TickReplenishmentVisual(float now)
        {
            if (!runtimeInitialized || ReplenishmentState != ClusterReplenishmentState.Restoring) return;
            for (var i = 0; i < bodies.Count; i++) bodies[i].UpdateRevealVisual(now);
        }

        public void ResetReplenishment(float now)
        {
            ReplenishmentState = ClusterReplenishmentState.Live;
            stateEnteredAt = now;
            lastRevealStartedAt = float.NegativeInfinity;
            clearSince = -1f;
            currentSlotWasBlocked = false;
            nextRevealIndex = 0;
            generation = 0;
            completedCycleCount = 0;
            if (completionClearSince != null)
            {
                for (var i = 0; i < completionClearSince.Length; i++) completionClearSince[i] = -1f;
            }
        }

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(clusterId))
                throw new InvalidOperationException(name + " has no micro-scene id.");
            if (string.IsNullOrWhiteSpace(story))
                throw new InvalidOperationException(clusterId + " has no authored story.");
            if (surfacePatch == null || surfacePatch.GetComponentsInChildren<Collider>(true).Length != 0)
                throw new InvalidOperationException(clusterId + " requires a visual-only saved surface patch.");
            if (bodies == null || bodies.Count < (independentSlotReceipt || workshopVariableReceipt ? 1 : 5) || bodies.Any(body => body == null))
                throw new InvalidOperationException(clusterId + " has an incomplete semantic body receipt.");
            if (independentSlotReceipt && replenishmentEnabled)
                throw new InvalidOperationException(clusterId + " cannot combine independent and atomic group recovery.");
            if (bodies.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count() != bodies.Count)
                throw new InvalidOperationException(clusterId + " repeats a body id.");
            if (emptyCooldownSeconds < 0f || continuousClearanceSeconds < 0f || revealCadenceSeconds < 0f ||
                apertureClearanceMargin < 0f || collisionSafetyMargin < 0f || maximumPermittedPenetration < 0f ||
                !IsFinite(emptyCooldownSeconds) || !IsFinite(continuousClearanceSeconds) || !IsFinite(revealCadenceSeconds) ||
                !IsFinite(apertureClearanceMargin) || !IsFinite(collisionSafetyMargin) || !IsFinite(maximumPermittedPenetration))
                throw new InvalidOperationException(clusterId + " has invalid replenishment settings.");
            if (replenishmentEnabled &&
                (!Mathf.Approximately(emptyCooldownSeconds, ProductionEmptyCooldownSeconds) ||
                 !Mathf.Approximately(continuousClearanceSeconds, ProductionContinuousClearanceSeconds) ||
                 !Mathf.Approximately(revealCadenceSeconds, ProductionRevealCadenceSeconds) ||
                 !Mathf.Approximately(apertureClearanceMargin, ProductionApertureClearanceMargin) ||
                 !Mathf.Approximately(collisionSafetyMargin, ProductionCollisionSafetyMargin) ||
                 !Mathf.Approximately(maximumPermittedPenetration, ProductionMaximumPermittedPenetration)))
                throw new InvalidOperationException(clusterId + " does not use the approved replenishment contract.");
        }

        private void EvaluateFirstRevealClearance(float now, Vector3 aperturePosition, float apertureRadius)
        {
            var first = NextReplenishingIndex(0);
            if (first == bodies.Count) return;
            if (!IsSlotClear(bodies[first], aperturePosition, apertureRadius))
            {
                clearSince = -1f;
                return;
            }
            if (clearSince < 0f) clearSince = now;
            if (now - clearSince + TimingEpsilon < continuousClearanceSeconds) return;

            generation++;
            StartReveal(first, now);
            nextRevealIndex = NextReplenishingIndex(first + 1);
            ReplenishmentState = ClusterReplenishmentState.Restoring;
            stateEnteredAt = now;
            currentSlotWasBlocked = false;
            clearSince = -1f;
        }

        private void TickRemainingRevealStarts(float now, Vector3 aperturePosition, float apertureRadius)
        {
            if (AnyRevealSuspended()) return;
            if (nextRevealIndex >= bodies.Count) return;
            var slotClear = IsSlotClear(bodies[nextRevealIndex], aperturePosition, apertureRadius);
            if (!slotClear)
            {
                currentSlotWasBlocked = true;
                clearSince = -1f;
                return;
            }

            if (currentSlotWasBlocked)
            {
                if (clearSince < 0f) clearSince = now;
                if (now - clearSince + TimingEpsilon < continuousClearanceSeconds) return;
            }
            if (now - lastRevealStartedAt + TimingEpsilon < revealCadenceSeconds) return;

            StartReveal(nextRevealIndex, now);
            nextRevealIndex = NextReplenishingIndex(nextRevealIndex + 1);
            currentSlotWasBlocked = false;
            clearSince = -1f;
        }

        private void StartReveal(int index, float now)
        {
            var body = bodies[index];
            completionClearSince[index] = -1f;
            body.BeginReveal(generation, now, RevealDurationForTier(body.Collectible.definition.tier));
            lastRevealStartedAt = now;
        }

        // Truck cargo remains in the saved ownership roster, but is a one-load-per-run
        // reward. It must neither respawn loose nor block ordinary city replenishment.
        private int NextReplenishingIndex(int index)
        {
            while (index < bodies.Count && bodies[index].CargoCarrier != null) index++;
            return index;
        }

        private void CompleteElapsedReveals(float now, Vector3 aperturePosition, float apertureRadius)
        {
            if (ReplenishmentState != ClusterReplenishmentState.Restoring) return;
            for (var i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                if (!body.IsRevealInProgress) continue;

                if (body.IsRevealSuspended)
                {
                    body.AdvanceRevealTransitionFixed(now);
                    if (!body.IsRevealFullySuspended)
                    {
                        completionClearSince[i] = -1f;
                        continue;
                    }
                    if (!IsSlotClear(body, aperturePosition, apertureRadius))
                    {
                        completionClearSince[i] = -1f;
                        continue;
                    }
                    if (completionClearSince[i] < 0f) completionClearSince[i] = now;
                    if (now - completionClearSince[i] + TimingEpsilon < continuousClearanceSeconds) continue;
                    if (now - lastRevealStartedAt + TimingEpsilon < revealCadenceSeconds) continue;

                    body.RestartSuspendedReveal(now);
                    completionClearSince[i] = -1f;
                    lastRevealStartedAt = now;
                    continue;
                }

                if (body.IsRevealRetryTransitionInProgress)
                {
                    if (!IsSlotClear(body, aperturePosition, apertureRadius))
                    {
                        completionClearSince[i] = -1f;
                        body.SuspendReveal(now);
                        continue;
                    }

                    body.AdvanceRevealTransitionFixed(now);
                    continue;
                }

                if (!IsSlotClear(body, aperturePosition, apertureRadius))
                {
                    completionClearSince[i] = -1f;
                    body.SuspendReveal(now);
                    continue;
                }

                // FixedUpdate owns both the visibility and physics boundaries.
                // Clearance is checked against the full authored collider volume
                // before the visible SmoothStep advances on this physics step.
                body.UpdateRevealVisual(now);
                if (!body.RevealHasElapsed(now)) continue;

                body.CompleteReveal(now);
                completionClearSince[i] = -1f;
            }
        }

        private bool AllBodiesPooled()
        {
            for (var i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].CargoCarrier != null) continue;
                if (bodies[i].State != PolarityBrawl.Core.CaptureLifecycleState.Pooled || bodies[i].IsRevealInProgress)
                    return false;
            }
            return true;
        }

        private bool AnyRevealInProgress()
        {
            for (var i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].IsRevealInProgress) return true;
            }
            return false;
        }

        private bool AnyRevealSuspended()
        {
            for (var i = 0; i < bodies.Count; i++)
            {
                if (bodies[i].IsRevealSuspended || bodies[i].IsRevealRetryTransitionInProgress) return true;
            }
            return false;
        }

        public bool IsIndependentSlotClear(RuntimeCollectibleBody candidate, Vector3 aperturePosition, float apertureRadius)
        {
            if (!runtimeInitialized || replenishmentEnabled || candidate == null || !bodies.Contains(candidate) ||
                candidate.State != PolarityBrawl.Core.CaptureLifecycleState.Pooled || !candidate.ScoreCommitted)
                return false;
            return IsSlotClear(candidate, aperturePosition, apertureRadius);
        }

        internal bool IsIndependentSlotPhysicallyClear(RuntimeCollectibleBody candidate)
        {
            if (!runtimeInitialized || replenishmentEnabled || candidate == null || !bodies.Contains(candidate) ||
                candidate.State != PolarityBrawl.Core.CaptureLifecycleState.Pooled || !candidate.ScoreCommitted)
                return false;
            return IsSlotClear(candidate, Vector3.zero, 0f, false);
        }

        private bool IsSlotClear(RuntimeCollectibleBody candidate, Vector3 aperturePosition, float apertureRadius,
            bool checkLocalAperture = true)
        {
            var visibleScale = candidate.transform.localScale;
            candidate.transform.localScale = candidate.AuthoredLocalScale;
            try
            {
                return IsSlotClearAtAuthoredScale(candidate, aperturePosition, apertureRadius, checkLocalAperture);
            }
            finally
            {
                candidate.transform.localScale = visibleScale;
            }
        }

        private static readonly ProfilerMarker ClearanceMarker = new("PB.Replenishment.Clearance");

        private bool IsSlotClearAtAuthoredScale(
            RuntimeCollectibleBody candidate,
            Vector3 aperturePosition,
            float apertureRadius,
            bool checkLocalAperture)
        {
            using var sample = ClearanceMarker.Auto();
            var spawn = candidate.SpawnPosition;
            var dx = spawn.x - aperturePosition.x;
            var dz = spawn.z - aperturePosition.z;
            var requiredApertureDistance = apertureRadius + candidate.PlacementClearanceRadius + apertureClearanceMargin;
            if (checkLocalAperture && dx * dx + dz * dz <= requiredApertureDistance * requiredApertureDistance) return false;

            for (var i = 0; i < candidate.CachedColliderCount; i++)
            {
                if (!candidate.WasColliderAuthoredEnabled(i)) continue;
                var collider = candidate.CachedColliderAt(i);
                var overlapCount = QueryExpandedCollider(collider);
                if (overlapCount >= overlapBuffer.Length) return false;
                for (var overlapIndex = 0; overlapIndex < overlapCount; overlapIndex++)
                {
                    var other = overlapBuffer[overlapIndex];
                    overlapBuffer[overlapIndex] = null;
                    if (other == null || other == supportCollider || candidate.OwnsCollider(other)) continue;
                    if (!other.enabled || !other.gameObject.activeInHierarchy) continue;
                    if (ExceedsPermittedPenetration(candidate, collider, other)) return false;
                }
            }
            return true;
        }

        private bool ExceedsPermittedPenetration(
            RuntimeCollectibleBody candidateBody,
            Collider candidate,
            Collider other)
        {
            // Saved box colliders can be inactive or disabled during reveal, so use
            // an allocation-free OBB SAT test for that pair. ComputePenetration gives
            // a definitive negative result when either collider is a supported
            // primitive or convex mesh. Only unsupported collider pairs remain
            // conservatively occupied after their expanded broad phase overlaps.
            float penetrationDepth;
            bool intersects;
            if (candidate is BoxCollider candidateBox && other is BoxCollider otherBox)
            {
                intersects = TryComputeBoxPenetration(candidateBox, otherBox, out penetrationDepth);
            }
            else
            {
                intersects = Physics.ComputePenetration(
                    candidate,
                    candidate.transform.position,
                    candidate.transform.rotation,
                    other,
                    other.transform.position,
                    other.transform.rotation,
                    out _,
                    out penetrationDepth);
                if (!intersects)
                    return !SupportsComputePenetration(candidate) && !SupportsComputePenetration(other);
            }
            if (!intersects) return false;

            var permittedDepth = maximumPermittedPenetration;
            if (colliderOwners.TryGetValue(other, out var otherBody) &&
                IsAtAuthoredPose(candidateBody) && IsAtAuthoredPose(otherBody) &&
                authoredPairPenetrations.TryGetValue(new ColliderPair(candidate, other), out var authoredDepth))
            {
                permittedDepth = Mathf.Max(permittedDepth, authoredDepth);
            }
            return penetrationDepth > permittedDepth + TimingEpsilon;
        }

        private static bool SupportsComputePenetration(Collider collider)
        {
            return collider is BoxCollider ||
                   collider is SphereCollider ||
                   collider is CapsuleCollider ||
                   collider is MeshCollider { convex: true };
        }

        private void CacheAuthoredPairPenetrations(IReadOnlyList<RuntimeCollectibleBody> allCollectibleBodies)
        {
            MaximumAuthoredPairPenetration = 0f;
            for (var bodyIndex = 0; bodyIndex < allCollectibleBodies.Count; bodyIndex++)
            {
                var owner = allCollectibleBodies[bodyIndex];
                owner.InitializeIfNeeded();
                for (var colliderIndex = 0; colliderIndex < owner.CachedColliderCount; colliderIndex++)
                    colliderOwners[owner.CachedColliderAt(colliderIndex)] = owner;
            }

            for (var candidateBodyIndex = 0; candidateBodyIndex < bodies.Count; candidateBodyIndex++)
            {
                var candidateBody = bodies[candidateBodyIndex];
                for (var candidateColliderIndex = 0; candidateColliderIndex < candidateBody.CachedColliderCount; candidateColliderIndex++)
                {
                    if (!candidateBody.WasColliderAuthoredEnabled(candidateColliderIndex)) continue;
                    var candidate = candidateBody.CachedColliderAt(candidateColliderIndex);
                    for (var otherBodyIndex = 0; otherBodyIndex < allCollectibleBodies.Count; otherBodyIndex++)
                    {
                        var otherBody = allCollectibleBodies[otherBodyIndex];
                        if (otherBody == candidateBody) continue;
                        // Loaded fruit intentionally overlaps the carrier's broad envelope.
                        // Do not turn that into an authored penetration exception for later respawns.
                        if (candidateBody.CargoCarrier != null || otherBody.CargoCarrier != null) continue;
                        for (var otherColliderIndex = 0; otherColliderIndex < otherBody.CachedColliderCount; otherColliderIndex++)
                        {
                            if (!otherBody.WasColliderAuthoredEnabled(otherColliderIndex)) continue;
                            var other = otherBody.CachedColliderAt(otherColliderIndex);
                            if (!Physics.ComputePenetration(
                                    candidate,
                                    candidate.transform.position,
                                    candidate.transform.rotation,
                                    other,
                                    other.transform.position,
                                    other.transform.rotation,
                                    out _,
                                    out var depth) || depth <= maximumPermittedPenetration + TimingEpsilon) continue;
                            authoredPairPenetrations[new ColliderPair(candidate, other)] = depth;
                            MaximumAuthoredPairPenetration = Mathf.Max(MaximumAuthoredPairPenetration, depth);
                        }
                    }
                }
            }
        }

        private static bool IsAtAuthoredPose(RuntimeCollectibleBody body)
        {
            return (body.transform.position - body.SpawnPosition).sqrMagnitude <= 0.000001f &&
                   Quaternion.Angle(body.transform.rotation, body.SpawnRotation) <= 0.1f &&
                   (body.transform.localScale - body.AuthoredLocalScale).sqrMagnitude <= 0.000001f;
        }

        private static bool TryComputeBoxPenetration(BoxCollider left, BoxCollider right, out float depth)
        {
            var leftGeometry = new BoxGeometry(left);
            var rightGeometry = new BoxGeometry(right);
            var centerDelta = rightGeometry.Center - leftGeometry.Center;
            depth = float.PositiveInfinity;

            if (!OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, leftGeometry.AxisX, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, leftGeometry.AxisY, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, leftGeometry.AxisZ, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, rightGeometry.AxisX, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, rightGeometry.AxisY, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, rightGeometry.AxisZ, ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisX, rightGeometry.AxisX), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisX, rightGeometry.AxisY), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisX, rightGeometry.AxisZ), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisY, rightGeometry.AxisX), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisY, rightGeometry.AxisY), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisY, rightGeometry.AxisZ), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisZ, rightGeometry.AxisX), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisZ, rightGeometry.AxisY), ref depth) ||
                !OverlapsOnAxis(leftGeometry, rightGeometry, centerDelta, Vector3.Cross(leftGeometry.AxisZ, rightGeometry.AxisZ), ref depth))
            {
                depth = 0f;
                return false;
            }
            return true;
        }

        private static bool OverlapsOnAxis(
            BoxGeometry left,
            BoxGeometry right,
            Vector3 centerDelta,
            Vector3 axis,
            ref float minimumDepth)
        {
            var axisLengthSquared = axis.sqrMagnitude;
            if (axisLengthSquared <= 0.00000001f) return true;
            axis /= Mathf.Sqrt(axisLengthSquared);
            var leftRadius = left.ProjectionRadius(axis);
            var rightRadius = right.ProjectionRadius(axis);
            var overlap = leftRadius + rightRadius - Mathf.Abs(Vector3.Dot(centerDelta, axis));
            if (overlap <= 0f) return false;
            minimumDepth = Mathf.Min(minimumDepth, overlap);
            return true;
        }

        private int QueryExpandedCollider(Collider collider)
        {
            if (collider is BoxCollider box) return QueryBox(box);
            if (collider is SphereCollider sphere) return QuerySphere(sphere);
            if (collider is CapsuleCollider capsule) return QueryCapsule(capsule);
            if (collider is MeshCollider mesh && mesh.sharedMesh != null) return QueryMeshBounds(mesh);

            var bounds = collider.bounds;
            return gameObject.scene.GetPhysicsScene().OverlapBox(
                bounds.center,
                bounds.extents + Vector3.one * collisionSafetyMargin,
                overlapBuffer,
                Quaternion.identity,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide);
        }

        private int QueryBox(BoxCollider box)
        {
            var scale = Abs(box.transform.lossyScale);
            var halfExtents = Vector3.Scale(box.size * 0.5f, scale) + Vector3.one * collisionSafetyMargin;
            return gameObject.scene.GetPhysicsScene().OverlapBox(
                box.transform.TransformPoint(box.center),
                halfExtents,
                overlapBuffer,
                box.transform.rotation,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide);
        }

        private int QuerySphere(SphereCollider sphere)
        {
            var scale = Abs(sphere.transform.lossyScale);
            var radius = sphere.radius * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z)) + collisionSafetyMargin;
            return gameObject.scene.GetPhysicsScene().OverlapSphere(
                sphere.transform.TransformPoint(sphere.center),
                radius,
                overlapBuffer,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide);
        }

        private int QueryCapsule(CapsuleCollider capsule)
        {
            var scale = Abs(capsule.transform.lossyScale);
            var axisScale = capsule.direction == 0 ? scale.x : capsule.direction == 1 ? scale.y : scale.z;
            var radiusScale = capsule.direction == 0
                ? Mathf.Max(scale.y, scale.z)
                : capsule.direction == 1
                    ? Mathf.Max(scale.x, scale.z)
                    : Mathf.Max(scale.x, scale.y);
            var axis = capsule.direction == 0 ? Vector3.right : capsule.direction == 1 ? Vector3.up : Vector3.forward;
            axis = capsule.transform.TransformDirection(axis).normalized;
            var radius = capsule.radius * radiusScale;
            var halfSegment = Mathf.Max(0f, capsule.height * axisScale * 0.5f - radius);
            var center = capsule.transform.TransformPoint(capsule.center);
            return gameObject.scene.GetPhysicsScene().OverlapCapsule(
                center - axis * halfSegment,
                center + axis * halfSegment,
                radius + collisionSafetyMargin,
                overlapBuffer,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide);
        }

        private int QueryMeshBounds(MeshCollider mesh)
        {
            var localBounds = mesh.sharedMesh.bounds;
            var center = mesh.transform.TransformPoint(localBounds.center);
            var scaledExtents = Vector3.Scale(localBounds.extents, Abs(mesh.transform.lossyScale));
            var rotation = mesh.transform.rotation;
            var right = rotation * Vector3.right;
            var up = rotation * Vector3.up;
            var forward = rotation * Vector3.forward;
            var worldExtents = new Vector3(
                Mathf.Abs(right.x) * scaledExtents.x + Mathf.Abs(up.x) * scaledExtents.y + Mathf.Abs(forward.x) * scaledExtents.z,
                Mathf.Abs(right.y) * scaledExtents.x + Mathf.Abs(up.y) * scaledExtents.y + Mathf.Abs(forward.y) * scaledExtents.z,
                Mathf.Abs(right.z) * scaledExtents.x + Mathf.Abs(up.z) * scaledExtents.y + Mathf.Abs(forward.z) * scaledExtents.z);
            return gameObject.scene.GetPhysicsScene().OverlapBox(
                center,
                worldExtents + Vector3.one * collisionSafetyMargin,
                overlapBuffer,
                Quaternion.identity,
                Physics.AllLayers,
                QueryTriggerInteraction.Collide);
        }

        private static float RevealDurationForTier(int tier)
        {
            if (tier <= 2) return 0.30f;
            if (tier == 3) return 0.36f;
            return 0.42f;
        }

        private static Vector3 Abs(Vector3 value)
        {
            return new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
        }

        private readonly struct BoxGeometry
        {
            public readonly Vector3 Center;
            public readonly Vector3 AxisX;
            public readonly Vector3 AxisY;
            public readonly Vector3 AxisZ;
            private readonly Vector3 extents;

            public BoxGeometry(BoxCollider collider)
            {
                Center = collider.transform.TransformPoint(collider.center);
                AxisX = collider.transform.right.normalized;
                AxisY = collider.transform.up.normalized;
                AxisZ = collider.transform.forward.normalized;
                extents = Vector3.Scale(collider.size * 0.5f, Abs(collider.transform.lossyScale));
            }

            public float ProjectionRadius(Vector3 axis)
            {
                return Mathf.Abs(Vector3.Dot(axis, AxisX)) * extents.x +
                       Mathf.Abs(Vector3.Dot(axis, AxisY)) * extents.y +
                       Mathf.Abs(Vector3.Dot(axis, AxisZ)) * extents.z;
            }
        }

        private readonly struct ColliderPair : IEquatable<ColliderPair>
        {
            private readonly Collider candidate;
            private readonly Collider other;

            public ColliderPair(Collider candidate, Collider other)
            {
                this.candidate = candidate;
                this.other = other;
            }

            public bool Equals(ColliderPair value)
            {
                return ReferenceEquals(candidate, value.candidate) && ReferenceEquals(other, value.other);
            }

            public override bool Equals(object obj)
            {
                return obj is ColliderPair value && Equals(value);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((candidate != null ? candidate.GetHashCode() : 0) * 397) ^
                           (other != null ? other.GetHashCode() : 0);
                }
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
