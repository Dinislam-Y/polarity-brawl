using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>
    /// One local-pilot authority for independent saved recovery slots. Full-size
    /// objects return sequentially outside the camera; whole districts never wait
    /// for an atomic clear. External observer authority must be bound before this
    /// component can be used in a network match.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class GrandDistrictsRecovery : MonoBehaviour
    {
        public const float CameraMarginMetres = 1f;
        public const float PooledDelaySeconds = 2f;
        public const float StartCadenceSeconds = .2f;
        public const float ContinuousClearanceSeconds = .2f;

        [Serializable]
        public sealed class Slot
        {
            public RuntimeCollectibleBody body;
            public ArenaMicroScene section;
            public Bounds authoredVisualBounds;
            public Collider[] requiredSupports = Array.Empty<Collider>();
        }

        [SerializeField] private PolarityArenaSession session;
        [SerializeField] private Slot[] slots = Array.Empty<Slot>();
        [SerializeField] private Camera[] observers = Array.Empty<Camera>();
        [SerializeField] private bool requiresExternalObserverAuthority;
        private float[] clearSince;
        private Plane[][] planes;
        private bool[] slotIsRailPart;
        private float nextStartAt;
        private int nextSlot;
        private bool initialized;
        private bool externalSimulation;
        private Func<Bounds, float, bool> externalClearance;
        private Func<IReadOnlyList<GrandDistrictsRestoreRequest>, float, bool> externalCommit;
        private readonly List<GrandDistrictsRestoreRequest> restoreBatch = new List<GrandDistrictsRestoreRequest>(65);
        private readonly Dictionary<RuntimeCollectibleBody, int> slotIndices = new Dictionary<RuntimeCollectibleBody, int>();
        private readonly Dictionary<Collider, Bounds> supportBounds = new Dictionary<Collider, Bounds>();
        private Bounds[] verifiedVisualBounds;

        public IReadOnlyList<Slot> Slots => slots;
        public int RestoredCount { get; private set; }
        public string LastRestoredId { get; private set; }
        public bool ObserverAuthorityAvailable => externalSimulation
            ? externalClearance != null
            : !requiresExternalObserverAuthority && ObserversValid();

        public void Configure(PolarityArenaSession owner, Slot[] savedSlots, Camera[] localObservers)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Recovery slots must be authored before play.");
            session = owner;
            slots = savedSlots ?? throw new ArgumentNullException(nameof(savedSlots));
            observers = localObservers ?? throw new ArgumentNullException(nameof(localObservers));
            requiresExternalObserverAuthority = false;
            ValidateOrThrow();
        }

        public void ValidateOrThrow()
        {
            if (session == null || session.gameObject.scene != gameObject.scene || slots.Length == 0)
                throw new InvalidOperationException("Fourth-map recovery requires its saved session and nonempty slots.");
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in slots)
            {
                if (slot == null || slot.body == null || slot.section == null ||
                    slot.body.gameObject.scene != gameObject.scene || slot.section.gameObject.scene != gameObject.scene ||
                    !identities.Add(slot.body.StableInstanceId))
                    throw new InvalidOperationException("Fourth-map recovery contains a missing, foreign or duplicate slot.");
                var size = slot.authoredVisualBounds.size;
                if (!Finite(slot.authoredVisualBounds.center) || !Finite(size) || size.x <= 0 || size.y <= 0 || size.z <= 0)
                    throw new InvalidOperationException("Recovery must store the complete authored visual volume: " + slot.body.StableInstanceId);
                {
                    var measured = initialized ? verifiedVisualBounds[slotIndices[slot.body]] : slot.body.VisibleWorldBounds;
                    var toleranceBounds = slot.authoredVisualBounds;
                    toleranceBounds.Expand(.002f);
                    if (!Finite(measured.center) || !Finite(measured.size) || measured.size.sqrMagnitude <= 0 ||
                        !toleranceBounds.Contains(measured.min) || !toleranceBounds.Contains(measured.max))
                        throw new InvalidOperationException("Recovery bounds underestimate authored visible geometry: " + slot.body.StableInstanceId);
                }
                if (slot.requiredSupports == null || slot.requiredSupports.Length == 0)
                    throw new InvalidOperationException("Recovery slot requires an explicit persistent support dependency.");
                foreach (var support in slot.requiredSupports)
                    if (support == null || support.gameObject.scene != gameObject.scene || support.attachedRigidbody != null)
                        throw new InvalidOperationException("Persistent recovery support must be a saved static collider in this scene.");
                if (slot.section.ReplenishmentEnabled)
                    throw new InvalidOperationException("An independent slot cannot also have atomic group recovery.");
                bool member = false;
                foreach (var candidate in slot.section.Bodies) if (candidate == slot.body) member = true;
                if (!member) throw new InvalidOperationException("Recovery slot is outside its saved section receipt.");
            }
            if (identities.Count != session.CollectibleBodies.Count)
                throw new InvalidOperationException("Independent recovery must cover the complete fourth-map roster.");
            foreach (var body in session.CollectibleBodies)
                if (!identities.Contains(body.StableInstanceId))
                    throw new InvalidOperationException("Independent recovery omitted a saved body.");
            if (!externalSimulation && !requiresExternalObserverAuthority && !ObserversValid())
                throw new InvalidOperationException("Local pilot recovery requires explicit saved gameplay cameras.");
        }

        private void Start()
        {
            ValidateOrThrow();
            if (session.GrowthProfile != GrowthProfileId.GrandDistricts)
                throw new InvalidOperationException("Independent recovery belongs only to Grand Districts.");
            clearSince = new float[slots.Length];
            planes = new Plane[observers.Length][];
            for (var i = 0; i < planes.Length; i++) planes[i] = new Plane[6];
            verifiedVisualBounds = new Bounds[slots.Length];
            slotIsRailPart = new bool[slots.Length];
            for (var i = 0; i < slots.Length; i++)
            {
                slotIndices.Add(slots[i].body, i);
                verifiedVisualBounds[i] = slots[i].authoredVisualBounds;
                // Rail membership is authored at bake time and never changes at runtime.
                slotIsRailPart[i] = slots[i].body.TryGetComponent<GrandDistrictsRailPart>(out _);
                foreach (var support in slots[i].requiredSupports)
                    if (!supportBounds.ContainsKey(support)) supportBounds.Add(support, support.bounds);
            }
            initialized = true;
            ResetQueue();
        }

        public void ResetQueue()
        {
            nextStartAt = 0f;
            nextSlot = 0;
            RestoredCount = 0;
            LastRestoredId = null;
            if (clearSince != null) Array.Fill(clearSince, -1f);
        }

        private void FixedUpdate()
        {
            if (!externalSimulation && session.GameplaySimulationActive)
                Tick(Time.fixedTime);
        }

        /// <summary>Clearance receives the complete future bounds, without the observer margin.
        /// The server collector must validate every observer and aperture, including freshness.
        /// A missing collector blocks restoration while retaining external tick ownership.</summary>
        public void SetExternalSimulation(bool enabled, Func<Bounds, float, bool> clearance,
            Func<IReadOnlyList<GrandDistrictsRestoreRequest>, float, bool> commit = null)
        {
            externalSimulation = enabled;
            externalClearance = enabled ? clearance : null;
            externalCommit = enabled ? commit : null;
            if (clearSince != null) Array.Fill(clearSince, -1f);
        }

        public void TickExternal(float now, float deltaTime)
        {
            if (!externalSimulation)
                throw new InvalidOperationException("External recovery ownership is not active.");
            if (!float.IsFinite(now) || now < 0 || !float.IsFinite(deltaTime) || deltaTime <= 0 || deltaTime > .25f)
                return;
            Tick(now);
        }

        private void Tick(float now)
        {
            if (!initialized) return;
            if (!ObserverAuthorityAvailable)
            {
                Array.Fill(clearSince, -1f);
                return;
            }
            if (!externalSimulation)
                for (var i = 0; i < observers.Length; i++) GeometryUtility.CalculateFrustumPlanes(observers[i], planes[i]);
            // Move the cursor only after an admitted start. A blocked item is
            // examined again on later ticks but cannot block a different item.
            for (var offset = 0; offset < slots.Length; offset++)
            {
                var index = (nextSlot + offset) % slots.Length;
                var slot = slots[index];
                var body = slot.body;
                // Train parts rejoin their own moving consist slot under the railway's
                // all-observer clearance check; a fixed home restore would split it.
                if (slotIsRailPart[index] || body.CapturedWithCarrier || body.State != CaptureLifecycleState.Pooled || !body.ScoreCommitted || body.IsRevealInProgress ||
                    now - body.StateEnteredAt < PooledDelaySeconds || !CanRestore(index, now))
                {
                    clearSince[index] = -1f;
                    continue;
                }
                if (clearSince[index] < 0f) clearSince[index] = now;
                if (now < nextStartAt || now - clearSince[index] < ContinuousClearanceSeconds) continue;

                // The server must commit every dependent generation together before
                // any body becomes available for a new capture. It must not retain
                // this reusable request list or mutate the local bodies itself.
                restoreBatch.Clear();
                restoreBatch.Add(new GrandDistrictsRestoreRequest(body));
                if (body.TryGetComponent<CargoTruck>(out var carrier))
                    foreach (var cargo in carrier.Cargo)
                        if (cargo.CapturedWithCarrier) restoreBatch.Add(new GrandDistrictsRestoreRequest(cargo));
                var valid = true;
                foreach (var request in restoreBatch) valid &= request.IsCurrent;
                if (!valid || externalSimulation && (externalCommit == null || !externalCommit(restoreBatch, now)))
                {
                    clearSince[index] = -1f;
                    continue;
                }

                // Begin/Complete use the existing generation and physics-policy
                // restoration. No visible tween is needed outside every view.
                body.BeginReveal(body.Generation + 1, now, .01f);
                body.CompleteReveal(now);
                if (body.CargoCarrier != null) body.CargoCarrier.RestoreIndependentCargoMembership(body);
                if (body.TryGetComponent<CargoTruck>(out var truck))
                {
                    truck.ResetCarrierAfterRecovery();
                    foreach (var cargo in truck.Cargo)
                        if (cargo.CapturedWithCarrier) truck.RestoreCapturedCargo(cargo, now);
                }
                Physics.SyncTransforms();
                clearSince[index] = -1f;
                nextStartAt = now + StartCadenceSeconds;
                nextSlot = (index + 1) % slots.Length;
                RestoredCount++;
                LastRestoredId = body.StableInstanceId;
                return;
            }
        }

        private bool CanRestore(int index, float now)
        {
            var slot = slots[index];
            if (!SlotVolumeClear(index, now)) return false;
            if (slot.body.TryGetComponent<CargoTruck>(out var truck))
            {
                // A captured load is a dependency of its vehicle. Released cargo
                // still in the world remains untouched and retains its generation.
                foreach (var cargo in truck.Cargo)
                {
                    if (!cargo.CapturedWithCarrier) continue;
                    if (!slotIndices.TryGetValue(cargo, out var cargoIndex) ||
                        !truck.CanRestoreCapturedCargo(cargo) ||
                        now - cargo.StateEnteredAt < PooledDelaySeconds || !SlotVolumeClear(cargoIndex, now))
                        return false;
                }
            }
            return true;
        }

        private bool SlotVolumeClear(int index, float now)
        {
            var slot = slots[index];
            foreach (var support in slot.requiredSupports)
                if (support == null || !support.enabled || !support.gameObject.activeInHierarchy ||
                    !supportBounds.TryGetValue(support, out var original) ||
                    (support.bounds.center - original.center).sqrMagnitude > .000001f ||
                    (support.bounds.size - original.size).sqrMagnitude > .000001f) return false;
            var futureBounds = verifiedVisualBounds[index];
            if (externalSimulation)
            {
                if (externalClearance == null || !externalClearance(futureBounds, now)) return false;
                return slot.section.IsIndependentSlotPhysicallyClear(slot.body);
            }
            var expanded = futureBounds;
            expanded.Expand(CameraMarginMetres * 2f); // Bounds.Expand changes full size.
            foreach (var frustum in planes)
                if (GeometryUtility.TestPlanesAABB(frustum, expanded)) return false;
            return slot.section.IsIndependentSlotClear(slot.body, session.AperturePosition,
                session.VisualDiameter * .5f);
        }

        private bool ObserversValid()
        {
            if (observers == null || observers.Length == 0) return false;
            foreach (var observer in observers)
                if (observer == null || !observer.isActiveAndEnabled || observer.gameObject.scene != gameObject.scene)
                    return false;
            return true;
        }

        private static bool Finite(Vector3 value) => float.IsFinite(value.x) &&
            float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
