using Unity.Profiling;
using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    /// <summary>Saved cargo slots with partial unloading and a bounded refill reserve.</summary>
    [DisallowMultipleComponent]
    public sealed class CargoTruck : MonoBehaviour
    {
        [SerializeField] private LivingTrafficAgent carrier;
        [SerializeField] private RuntimeCollectibleBody[] cargo = Array.Empty<RuntimeCollectibleBody>();
        [SerializeField] private Vector3[] loadingPositions = Array.Empty<Vector3>();
        [SerializeField] private Quaternion[] loadingRotations = Array.Empty<Quaternion>();
        [SerializeField] private int loadCapacity = 12;
        [SerializeField] private bool vegetableRefill;
        [SerializeField] private Transform bedSpace;
        [SerializeField] private BoxCollider[] bedSupports = Array.Empty<BoxCollider>();
        [SerializeField] private Bounds bedContainment;
        [SerializeField, Min(0.1f)] private float minimumImpactSpeed = .8f;
        [SerializeField, Min(0.1f)] private float minimumImpactImpulse = 0.7f;
        private const float WeakImpactDebounce = .4f;
        private const float RefillDelay = 8f;
        private const float RefillInterval = .35f;
        private const float LooseCargoLifetime = 30f;
        private const int HeldCargoQueryLayer = 2; // Existing Ignore Raycast layer; physical collision stays enabled.

        private PolarityArenaSession session;
        private bool initialized;
        private bool[] held;
        private bool[] carrierCollisionRestored;
        private float[] releasedAt;
        private int[] loadedIndices;
        private readonly Dictionary<RuntimeCollectibleBody, int> indices = new Dictionary<RuntimeCollectibleBody, int>();
        private readonly Dictionary<GameObject, int> authoredColliderLayers = new Dictionary<GameObject, int>();
        private readonly List<Bounds> looseCargoBounds = new List<Bounds>();
        private float occupancyCachedAt = -1f;
        private int loadedCount;
        private int weakHits;
        private bool refilling;
        private float nextRefillAt;
        private Vector3 preStepVelocity;
        private Vector3 releaseInertia;
        private float inertiaStartedAt;
        private float nextReleaseAt;
        private readonly List<int> pendingSlots = new List<int>();
        public int LoadCapacity => loadCapacity;
        public int LoadedCargoCount => initialized ? loadedCount : loadCapacity;
        public bool IsLoaded => LoadedCargoCount > 0;
        public bool IsRefilling => refilling;
        public int SpillCount { get; private set; }
        public int LastBundledCargoCount { get; private set; }
        public float LastSpillTime { get; private set; } = -1f;
        public string LastSpillCause { get; private set; } = string.Empty;
        public IReadOnlyList<RuntimeCollectibleBody> Cargo => cargo;
        public LivingTrafficAgent Carrier => carrier;

        public bool IsCarrying(RuntimeCollectibleBody item)
        {
            if (initialized) return indices.TryGetValue(item, out var index) && held[index];
            var savedIndex = Array.IndexOf(cargo, item);
            return savedIndex >= 0 && savedIndex < loadCapacity;
        }

        public void Configure(LivingTrafficAgent vehicle, RuntimeCollectibleBody[] savedCargo, int capacity, bool refill, Transform supportSpace, BoxCollider[] supports, Bounds containment)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Cargo must be saved before play.");
            carrier = vehicle;
            cargo = savedCargo;
            loadCapacity = capacity;
            vegetableRefill = refill;
            bedSpace = supportSpace;
            bedSupports = supports;
            bedContainment = containment;
            loadingPositions = new Vector3[capacity];
            loadingRotations = new Quaternion[capacity];
            for (var i = 0; i < cargo.Length; i++)
            {
                if (i < capacity)
                {
                    loadingPositions[i] = transform.InverseTransformPoint(cargo[i].transform.position);
                    loadingRotations[i] = Quaternion.Inverse(transform.rotation) * cargo[i].transform.rotation;
                }
                cargo[i].ConfigureCargoCarrier(this);
            }
        }

        public void ValidateOrThrow()
        {
            if (carrier == null || carrier.gameObject != gameObject || carrier.Role != LivingTrafficRole.Vehicle)
                throw new InvalidOperationException(name + " requires its own vehicle carrier.");
            if (loadCapacity <= 0 || loadCapacity % 2 != 0 || cargo == null ||
                cargo.Length != loadCapacity * (vegetableRefill ? 3 : 1) ||
                loadingPositions.Length != loadCapacity || loadingRotations.Length != loadCapacity)
                throw new InvalidOperationException(name + " requires an even saved load and its matching finite reserve.");
            if (bedSpace == null || !bedSpace.IsChildOf(transform) || bedSupports.Length != 5)
                throw new InvalidOperationException(name + " requires five measured bed support shapes.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var food in cargo)
                if (food == null || food.CargoCarrier != this || food.transform.IsChildOf(transform) ||
                    food.gameObject.scene != gameObject.scene || !ids.Add(food.StableInstanceId))
                    throw new InvalidOperationException(name + " has invalid or duplicate cargo ownership.");
        }

        public void ResetLoad(PolarityArenaSession owner)
        {
            session = owner;
            if (!initialized)
            {
                ValidateOrThrow();
                held = new bool[cargo.Length];
                carrierCollisionRestored = new bool[cargo.Length];
                releasedAt = new float[cargo.Length];
                loadedIndices = new int[loadCapacity];
                for (var i = 0; i < cargo.Length; i++) indices.Add(cargo[i], i);
                initialized = true;
            }
            loadedCount = loadCapacity;
            pendingSlots.Clear();
            preStepVelocity = Vector3.zero;
            releaseInertia = Vector3.zero;
            weakHits = 0;
            refilling = false;
            nextRefillAt = 0f;
            occupancyCachedAt = -1f;
            looseCargoBounds.Clear();
            SpillCount = 0;
            LastBundledCargoCount = 0;
            LastSpillTime = -1f;
            LastSpillCause = string.Empty;
            for (var i = 0; i < cargo.Length; i++)
            {
                var food = cargo[i];
                food.InitializeIfNeeded();
                SetHeldQueryLayer(food, false);
                held[i] = i < loadCapacity;
                releasedAt[i] = -1f;
                SetCarrierCollision(food, !held[i]);
                carrierCollisionRestored[i] = !held[i];
                if (held[i])
                {
                    loadedIndices[i] = i;
                    Hold(food);
                }
                else food.ReturnToCargoReserve(this, Time.fixedTime);
            }
            PlaceLoad(false);
        }

        private static readonly ProfilerMarker PerformanceMarker = new("PB.Cargo.Fixed");

        public void TickFixed()
        {
            using var sample = PerformanceMarker.Auto();
            if (!initialized || session == null || !session.GameplaySimulationActive) return;
            preStepVelocity = carrier.Body.linearVelocity;
            if (IsLoaded) PlaceLoad(false);
            if (pendingSlots.Count > 0 && Time.fixedTime >= nextReleaseAt)
            {
                ReleaseSlot(pendingSlots[0]);
                pendingSlots.RemoveAt(0);
                nextReleaseAt = Time.fixedTime + .04f;
                StartRefillIfEmpty(Time.fixedTime);
            }
            for (var i = 0; i < cargo.Length; i++)
            {
                if (held[i]) continue;
                if (!carrierCollisionRestored[i] && !OverlapsCarrier(cargo[i]))
                {
                    SetCarrierCollision(cargo[i], true);
                    carrierCollisionRestored[i] = true;
                }
                if (session.GrowthProfile != GrowthProfileId.GrandDistricts && vegetableRefill && releasedAt[i] >= 0f && Time.fixedTime - releasedAt[i] >= LooseCargoLifetime &&
                    cargo[i].State == CaptureLifecycleState.Grounded && CanRecycleLooseCargo(cargo[i]))
                {
                    cargo[i].ReturnToCargoReserve(this, Time.fixedTime);
                    releasedAt[i] = -1f;
                }
            }
            if (session.GrowthProfile == GrowthProfileId.GrandDistricts || !vegetableRefill || !refilling || !carrier.IsMotorEligible ||
                loadedCount >= loadCapacity || Time.fixedTime < nextRefillAt) return;
            nextRefillAt = Time.fixedTime + RefillInterval;
            for (var slot = 0; slot < loadCapacity; slot++)
            {
                if (loadedIndices[slot] >= 0 || SlotOccupiedByLooseCargo(slot)) continue;
                for (var i = slot; i < cargo.Length; i += loadCapacity)
                {
                    var food = cargo[i];
                    if (held[i] || food.State != CaptureLifecycleState.Pooled || food.IsRevealInProgress) continue;
                    food.BeginReveal(food.Generation + 1, Time.fixedTime, .1f);
                    food.CompleteReveal(Time.fixedTime);
                    if (loadedCount == 0) weakHits = 0;
                    held[i] = true;
                    releasedAt[i] = -1f;
                    loadedIndices[slot] = i;
                    loadedCount++;
                    SetCarrierCollision(food, false);
                    carrierCollisionRestored[i] = false;
                    Hold(food);
                    PlaceLoad(false);
                    if (loadedCount == loadCapacity) { refilling = false; weakHits = 0; }
                    return; // One item per interval, including after a pause or delayed frame.
                }
            }
        }

        internal bool CanRestoreCapturedCargo(RuntimeCollectibleBody food)
        {
            if (!initialized || session.GrowthProfile != GrowthProfileId.GrandDistricts ||
                !indices.TryGetValue(food, out var index) || index >= loadCapacity ||
                held[index] || loadedIndices[index] >= 0 || !food.ScoreCommitted || !food.CapturedWithCarrier ||
                food.State != CaptureLifecycleState.Pooled || food.IsRevealInProgress) return false;
            var vehicle = carrier.CollectibleBody;
            // Preflight checks the saved destination through the recovery slot;
            // it must not depend on a dormant Rigidbody synchronizing its pose.
            // Once the carrier is visible again, require the actual loading pose.
            return vehicle.State == CaptureLifecycleState.Pooled ||
                   vehicle.State == CaptureLifecycleState.Grounded &&
                   Vector3.Distance(carrier.Body.position, vehicle.SpawnPosition) < .02f &&
                   Quaternion.Angle(carrier.Body.rotation, vehicle.SpawnRotation) < .1f;
        }

        internal void ResetCarrierAfterRecovery()
        {
            pendingSlots.Clear();
            preStepVelocity = Vector3.zero;
            releaseInertia = Vector3.zero;
            weakHits = 0;
            refilling = false;
            nextRefillAt = 0f;
            occupancyCachedAt = -1f;
            looseCargoBounds.Clear();
        }

        internal void RestoreIndependentCargoMembership(RuntimeCollectibleBody food)
        {
            if (!initialized || !indices.TryGetValue(food, out var index) || held[index])
                throw new InvalidOperationException("Only released cargo can restore as an independent body.");
            SetHeldQueryLayer(food, false);
            releasedAt[index] = -1f;
            SetCarrierCollision(food, true);
            carrierCollisionRestored[index] = true;
            occupancyCachedAt = -1f;
        }

        internal void RestoreCapturedCargo(RuntimeCollectibleBody food, float now)
        {
            if (!CanRestoreCapturedCargo(food))
                throw new InvalidOperationException("Cargo recovery requires captured cargo and its carrier at the saved loading pose.");
            var index = indices[food];
            food.BeginReveal(food.Generation + 1, now, .01f);
            food.CompleteReveal(now);
            held[index] = true;
            releasedAt[index] = -1f;
            loadedIndices[index] = index;
            loadedCount++;
            carrierCollisionRestored[index] = false;
            SetCarrierCollision(food, false);
            Hold(food);
            PlaceLoad(false);
            weakHits = 0;
            refilling = false;
        }

        private bool SlotOccupiedByLooseCargo(int slot)
        {
            if (occupancyCachedAt != Time.fixedTime)
            {
                looseCargoBounds.Clear();
                foreach (var food in session.CollectibleBodies)
                    if (food.CargoCarrier != null && !food.IsTransportCarried && food.gameObject.activeInHierarchy &&
                        food.State != CaptureLifecycleState.Pooled) looseCargoBounds.Add(food.WorldBounds);
                occupancyCachedAt = Time.fixedTime;
            }
            var size = cargo[slot].Collectible.definition.normalizedDimensions;
            var rotation = carrier.Body.rotation * loadingRotations[slot];
            var x = rotation * new Vector3(size.x, 0f, 0f);
            var y = rotation * new Vector3(0f, size.y, 0f);
            var z = rotation * new Vector3(0f, 0f, size.z);
            var target = new Bounds(LoadingPosition(slot), new Vector3(
                Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y),
                Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z)) * .98f);
            foreach (var bounds in looseCargoBounds)
                if (target.Intersects(bounds)) return true;
            return false;
        }

        private bool CanRecycleLooseCargo(RuntimeCollectibleBody food)
        {
            if (food.IsRevealInProgress || session.GameplayCamera == null || IsRemainingBedCargo(food)) return false;
            var point = food.WorldBounds.center;
            var safetyDistance = Mathf.Max(12f, session.VisibleOpeningDiameter + 5f);
            if ((point - session.AperturePosition).sqrMagnitude < safetyDistance * safetyDistance) return false;
            var viewport = session.GameplayCamera.WorldToViewportPoint(point);
            return viewport.z < 0f || viewport.x < -.2f || viewport.x > 1.2f || viewport.y < -.2f || viewport.y > 1.2f;
        }

        private void Hold(RuntimeCollectibleBody food)
        {
            SetHeldQueryLayer(food, true);
            if (!food.Body.isKinematic)
            {
                food.Body.linearVelocity = Vector3.zero;
                food.Body.angularVelocity = Vector3.zero;
            }
            food.Body.isKinematic = true;
            food.Body.useGravity = false;
            food.Body.interpolation = RigidbodyInterpolation.None;
            for (var c = 0; c < food.CachedColliderCount; c++) food.CachedColliderAt(c).enabled = food.WasColliderAuthoredEnabled(c);
        }

        private void SetHeldQueryLayer(RuntimeCollectibleBody food, bool carrying)
        {
            for (var c = 0; c < food.CachedColliderCount; c++)
            {
                var target = food.CachedColliderAt(c).gameObject;
                if (!authoredColliderLayers.TryGetValue(target, out var authoredLayer))
                {
                    authoredLayer = target.layer;
                    authoredColliderLayers.Add(target, authoredLayer);
                }
                // The outer vehicle already represents this cargo to traffic sensors.
                // Keep held shapes physical, without treating them as separate obstacles.
                target.layer = carrying ? HeldCargoQueryLayer : authoredLayer;
            }
        }

        private void LateUpdate()
        {
            if (initialized && IsLoaded) PlaceLoad(true);
        }

        private void PlaceLoad(bool visualPose)
        {
            var rotation = visualPose ? transform.rotation : carrier.Body.rotation;
            var position = visualPose ? transform.position : carrier.Body.position;
            var scale = transform.lossyScale;
            for (var slot = 0; slot < loadCapacity; slot++)
            {
                if (loadedIndices[slot] < 0) continue;
                var food = cargo[loadedIndices[slot]];
                var worldPosition = position + rotation * Vector3.Scale(loadingPositions[slot], scale);
                var worldRotation = rotation * loadingRotations[slot];
                if (visualPose) food.transform.SetPositionAndRotation(worldPosition, worldRotation);
                else { food.Body.position = worldPosition; food.Body.rotation = worldRotation; }
            }
        }

        private Vector3 LoadingPosition(int slot) => carrier.Body.position + carrier.Body.rotation *
            Vector3.Scale(loadingPositions[slot], transform.lossyScale);

        private void OnCollisionEnter(Collision collision)
        {
            if (!initialized || !IsLoaded || session == null || !session.GameplaySimulationActive ||
                !carrier.IsMotorEligible || collision == null) return;
            if (collision.rigidbody != null && collision.rigidbody.TryGetComponent<RuntimeCollectibleBody>(out var other) &&
                other.CargoCarrier == this) return;
            var impulse = Vector3.ProjectOnPlane(collision.impulse, Vector3.up).magnitude;
            if (impulse < minimumImpactImpulse) return;
            var sideSpeed = 0f;
            for (var i = 0; i < collision.contactCount; i++)
            {
                var normal = collision.GetContact(i).normal;
                if (Mathf.Abs(normal.y) < .5f)
                    sideSpeed = Mathf.Max(sideSpeed, Mathf.Abs(Vector3.Dot(collision.relativeVelocity, normal)));
            }
            if (sideSpeed < minimumImpactSpeed) return;
            var before = Vector3.ProjectOnPlane(preStepVelocity, Vector3.up);
            var after = Vector3.ProjectOnPlane(carrier.Body.linearVelocity, Vector3.up);
            var speed = before.magnitude;
            var forwardLoss = speed - Vector3.Dot(after, before.normalized);
            var suddenStop = speed >= 2.4f && after.magnitude <= Mathf.Max(.65f, speed * .22f) && forwardLoss >= 1.8f;
            if (!suddenStop && LastSpillTime >= 0f && Time.fixedTime - LastSpillTime < WeakImpactDebounce) return;
            var jolt = (before - after).magnitude >= 1.1f || forwardLoss >= .9f ||
                (speed >= 1.5f && after.magnitude >= 1f && Vector3.Angle(before, after) >= 16f);
            var count = suddenStop || (jolt && weakHits > 0) ? loadedCount :
                jolt ? Mathf.Min(loadedCount, loadCapacity / 2) : Mathf.Min(loadedCount, Mathf.Max(2, loadCapacity / 16));
            if (jolt && !suddenStop) weakHits++;
            QueueRelease(count, before - after, suddenStop,
                suddenStop ? "collision-stop" : jolt ? "collision-jolt" : "collision-glance");
        }

        private void QueueRelease(int count, Vector3 inertia, bool immediate, string cause)
        {
            if (count <= 0 || !IsLoaded) return;
            refilling = false;
            SpillCount++;
            LastSpillTime = Time.fixedTime;
            LastSpillCause = cause;
            releaseInertia = inertia;
            inertiaStartedAt = Time.fixedTime;
            var wanted = Mathf.Min(loadedCount, pendingSlots.Count + count);
            var candidates = new List<int>();
            for (var slot = 0; slot < loadCapacity; slot++)
                if (loadedIndices[slot] >= 0 && !pendingSlots.Contains(slot)) candidates.Add(slot);
            var localDirection = Quaternion.Inverse(carrier.Body.rotation) * inertia.normalized;
            candidates.Sort((a, b) => ReleasePriority(b, localDirection).CompareTo(ReleasePriority(a, localDirection)));
            foreach (var slot in candidates)
            {
                if (pendingSlots.Count >= wanted) break;
                pendingSlots.Add(slot);
            }
            PlaceLoad(false);
            if (immediate)
            {
                foreach (var slot in pendingSlots) ReleaseSlot(slot);
                pendingSlots.Clear();
                StartRefillIfEmpty(Time.fixedTime);
            }
            else nextReleaseAt = Time.fixedTime;
        }

        private float ReleasePriority(int slot, Vector3 direction)
        {
            var p = Vector3.Scale(loadingPositions[slot], transform.lossyScale);
            return p.y * 4f + Vector3.Dot(p, direction) * .35f;
        }

        private void ReleaseSlot(int slot)
        {
            var index = loadedIndices[slot];
            if (index < 0) return;
            var food = cargo[index];
            loadedIndices[slot] = -1;
            loadedCount--;
            held[index] = false;
            SetHeldQueryLayer(food, false);
            releasedAt[index] = Time.fixedTime;
            var rb = food.Body;
            rb.isKinematic = food.AuthoredIsKinematic;
            rb.useGravity = food.AuthoredUseGravity;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            for (var c = 0; c < food.CachedColliderCount; c++)
                food.CachedColliderAt(c).enabled = food.WasColliderAuthoredEnabled(c);
            SetCarrierCollision(food, false);
            carrierCollisionRestored[index] = false;
            // A just-freed body preserves horizontal pre-impact momentum; friction dissipates it
            // over the short release sequence. No extra vertical launch or artificial spin.
            rb.linearVelocity = carrier.Body.GetPointVelocity(rb.position) +
                releaseInertia * Mathf.Exp(-(Time.fixedTime - inertiaStartedAt) * 1.5f);
            rb.angularVelocity = carrier.Body.angularVelocity;
            rb.WakeUp();
        }

        private void StartRefillIfEmpty(float now)
        {
            if (loadedCount != 0 || !vegetableRefill) return;
            refilling = true;
            nextRefillAt = now + RefillDelay;
        }

        internal bool IsRemainingBedCargo(RuntimeCollectibleBody food)
        {
            if (!indices.TryGetValue(food, out var index) || food.ScoreCommitted || food.IsRevealInProgress ||
                food.State == CaptureLifecycleState.Pooled || !food.gameObject.activeInHierarchy) return false;
            if (held[index]) return true;
            return bedContainment.Contains(bedSpace.InverseTransformPoint(food.Body.worldCenterOfMass));
        }

        internal void CommitRemainingLoad(float now)
        {
            if (carrier.CollectibleBody.State != CaptureLifecycleState.CaptureCommitted)
                throw new InvalidOperationException("Loaded cargo requires its carrier's completed physical capture.");
            LastBundledCargoCount = 0;
            pendingSlots.Clear();
            for (var index = 0; index < cargo.Length; index++)
            {
                if (!IsRemainingBedCargo(cargo[index])) continue;
                session.CommitCarriedCargo(this, cargo[index], now);
                LastBundledCargoCount++;
                held[index] = false;
            }
            loadedCount = 0;
            for (var slot = 0; slot < loadCapacity; slot++) loadedIndices[slot] = -1;
            StartRefillIfEmpty(now);
        }

        private bool OverlapsCarrier(RuntimeCollectibleBody food)
        {
            if (!food.gameObject.activeInHierarchy || !carrier.gameObject.activeInHierarchy) return false;
            for (var a = 0; a < food.CachedColliderCount; a++)
            for (var b = 0; b < carrier.CollectibleBody.CachedColliderCount; b++)
            {
                var left = food.CachedColliderAt(a);
                var right = carrier.CollectibleBody.CachedColliderAt(b);
                if (Array.IndexOf(bedSupports, right) < 0 && left.enabled && right.enabled && left.bounds.Intersects(right.bounds)) return true;
            }
            return false;
        }

        private void SetCarrierCollision(RuntimeCollectibleBody food, bool enabled)
        {
            for (var a = 0; a < food.CachedColliderCount; a++)
            for (var b = 0; b < carrier.CollectibleBody.CachedColliderCount; b++)
            {
                var support = carrier.CollectibleBody.CachedColliderAt(b);
                var ignore = Array.IndexOf(bedSupports, support) >= 0 ? IsCarrying(food) : !enabled;
                Physics.IgnoreCollision(food.CachedColliderAt(a), support, ignore);
            }
        }
    }
}
