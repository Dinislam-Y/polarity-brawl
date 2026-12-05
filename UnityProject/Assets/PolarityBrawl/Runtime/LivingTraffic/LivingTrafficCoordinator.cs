using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using Unity.Collections;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    [DisallowMultipleComponent]
    public sealed class LivingTrafficCoordinator : MonoBehaviour
    {
        public const int ExpectedAgentCount = 66;
        public const int ExpectedVehicleCount = 57;
        public const int ExpectedPersonCount = 9;
        public const int DecisionRateHz = 10;
        public const float DecisionIntervalSeconds = 1f / DecisionRateHz;

        internal const int ProbeHitCapacity = 96;
        private const float MinimumPlanarMagnitudeSquared = 0.000001f;
        private const float ProbeSideAngleDegrees = 38f;
        private const float MaximumProbeTurnDegrees = 65f;
        private const float ProbeFloorClearance = 0.04f;
        private const float ProbeSupportTolerance = 0.08f;
        private const float FootprintSafetyPadding = 0.04f;
        private const int ArcSegmentCount = 4;
        private const int VehicleManeuverHeadingCount = 15;
        private const float BlockedClearanceMetres = 0.06f;
        private const float BypassReleaseSeconds = 0.4f;
        private const float BypassSwitchAdvantageMetres = 0.7f;
        private const float PairPredictionSeconds = 1.25f;
        private const float PairSafetyPadding = 0.16f;
        private const float PairBroadphasePadding = 4f;
        private const float QueueCrawlSpeed = 1.2f;
        private const float QueueAttemptSeconds = 0.5f;
        private const float QueueRetrySeconds = 2f;
        private const float QueueReceiverClearance = 0.3f;
        private const float QueueMinimumProgress = 0.05f;
        private const float QueueMaximumBumperGap = 0.45f;
        private const float QueueHeadingAlignment = 0.85f;
        private const float ThreatCandidatePredictionSeconds = 0.9f;
        private const float ThreatScoreEpsilon = 0.01f;
        private const float BoundaryMomentumPredictionSeconds = 0.45f;
        private const float BoundaryMinimumSpeedScale = 0.32f;
        private const float CruiseVehicleMinimumSeconds = 2.4f;
        private const float CruiseVehicleRangeSeconds = 1.8f;
        private const float CruisePersonMinimumSeconds = 1.6f;
        private const float CruisePersonRangeSeconds = 1.4f;
        private const float VehicleManeuverMaximumSeconds = 16f;
        private const int VehicleManeuverMaximumAttempts = 4;
        // Fixed family namespaces do not alias when the live search ring changes.
        // Each family retains its 15 canonical continuation outcomes separately.
        private const int VehicleManeuverStagedFamilyCount = 15 * 3 * 8 * 6;
        private const int VehicleManeuverScheduledFamilyOffset = VehicleManeuverStagedFamilyCount;
        private const int VehicleManeuverPrimaryFamilyOffset = VehicleManeuverScheduledFamilyOffset + 15 * 6;
        private const int VehicleManeuverFamilyCount = VehicleManeuverPrimaryFamilyOffset + 6;
        private const int VehicleManeuverFailureKeyCount = VehicleManeuverFamilyCount * 15;
        private const int VehicleManeuverSearchAttempts = 18;
        private const float VehicleManeuverArrivalDistance = 0.35f;
        private const float VehicleManeuverMinimumRearProgress = 0.05f;
        private const float VehicleManeuverPoseTolerance = 0.35f;
        private const float VehicleManeuverRotationToleranceDegrees = 7f;
        private const float VehicleArrivalWindowStep = 0.1f;
        private const int VehicleArrivalWindowCapacity = 16;
        private const float CruiseVehicleMaximumTurnDegrees = 42f;
        private const float CruisePersonMaximumTurnDegrees = 65f;

        private bool isDestroying;
        private LivingTrafficAgent decisionGeometryAgent;
        private int vehicleSearchPhase;
        private ConvexArenaBoundary decisionGeometryBoundary;
        private const int DecisionSegmentCapacity = 4096;
        private readonly Dictionary<DecisionSegmentKey, int> decisionSegments =
            new Dictionary<DecisionSegmentKey, int>(256);
        private readonly DecisionPrefix[] decisionPrefixes = new DecisionPrefix[DecisionSegmentCapacity];
        private int decisionPrefixCount;

        private readonly Dictionary<PersonYawGeometryKey, int> decisionYawGeometry =
            new Dictionary<PersonYawGeometryKey, int>(64);
        private readonly PersonYawGeometry[] yawGeometryPool = new PersonYawGeometry[64];
        private int yawGeometryCount;

        private readonly struct PersonYawGeometryKey : IEquatable<PersonYawGeometryKey>
        {
            private readonly Footprint physical, padded, obstacle;
            private readonly Vector3 pivot;
            private readonly bool contact;
            public PersonYawGeometryKey(Footprint physical, Footprint padded, Footprint obstacle,
                Vector3 pivot, bool contact)
            { this.physical = physical; this.padded = padded; this.obstacle = obstacle; this.pivot = pivot; this.contact = contact; }
            private static bool Same(Footprint a, Footprint b) => a.Centre.Equals(b.Centre) &&
                a.HalfExtents.Equals(b.HalfExtents) && a.Rotation.Equals(b.Rotation);
            public bool Equals(PersonYawGeometryKey other) => Same(physical, other.physical) &&
                Same(padded, other.padded) && Same(obstacle, other.obstacle) && pivot.Equals(other.pivot) && contact == other.contact;
            public override bool Equals(object value) => value is PersonYawGeometryKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(physical.Centre, physical.HalfExtents, physical.Rotation,
                padded.Centre, padded.HalfExtents, padded.Rotation, obstacle.Centre,
                HashCode.Combine(obstacle.HalfExtents, obstacle.Rotation, pivot, contact));
        }

        private struct PivotCornerCoefficients
        {
            public float Centre, Cosine, Sine;
        }

        private sealed class PersonYawGeometry
        {
            public int Planes;
            public bool PaddedRequired;
            public readonly float[] PhysicalMinimum = new float[15];
            public readonly float[] PaddedMinimum = new float[15];
            public readonly PivotCornerCoefficients[] Physical = new PivotCornerCoefficients[120];
            public readonly PivotCornerCoefficients[] Padded = new PivotCornerCoefficients[120];
            public readonly Vector3[] PhysicalCorners = new Vector3[8];
            public readonly Vector3[] PaddedCorners = new Vector3[8];
        }

        private readonly struct DecisionSegmentKey : IEquatable<DecisionSegmentKey>
        {
            private readonly Vector3 centre, half, direction;
            private readonly Quaternion rotation;
            private readonly float distance, yaw;
            private readonly int flags;
            public DecisionSegmentKey(Footprint body, Vector3 direction, float distance, float yaw, int flags)
            {
                centre = body.Centre; half = body.HalfExtents; rotation = body.Rotation;
                this.direction = direction; this.distance = distance; this.yaw = yaw; this.flags = flags;
            }
            public bool Equals(DecisionSegmentKey other) => centre.Equals(other.centre) && half.Equals(other.half) &&
                rotation.Equals(other.rotation) && direction.Equals(other.direction) &&
                distance.Equals(other.distance) && yaw.Equals(other.yaw) && flags == other.flags;
            public override bool Equals(object value) => value is DecisionSegmentKey other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(centre, half, rotation, direction, distance, yaw, flags);
        }

        private struct DecisionPrefix
        {
            public int Next, Segments;
            public Footprint End, Previous;
            public float Travelled, Yaw;
            public bool Blocked;
            public float BlockedClearance;
            public Collider Blocker;
            public Vector3 BlockerPoint;
            public int BlockerReason;
        }

        private void RememberBlockedPrefix(int node, bool saturated, float clearance,
            Collider blocker, Vector3 point, int reason)
        {
            if (node < 0 || !saturated) return;
            ref var prefix = ref decisionPrefixes[node];
            prefix.Blocked = true;
            prefix.BlockedClearance = clearance;
            prefix.Blocker = blocker;
            prefix.BlockerPoint = point;
            prefix.BlockerReason = reason;
        }

        private void ClearDecisionGeometry()
        {
            decisionSegments.Clear();
            decisionPrefixCount = 0;
            decisionYawGeometry.Clear();
            yawGeometryCount = 0;
        }

        private readonly struct DecisionGeometryScope : IDisposable
        {
            private readonly LivingTrafficCoordinator owner;
            public DecisionGeometryScope(LivingTrafficCoordinator owner, LivingTrafficAgent agent,
                ConvexArenaBoundary boundary)
            {
                this.owner = owner;
                owner.decisionGeometryAgent = agent;
                owner.decisionGeometryBoundary = boundary;
                owner.ClearDecisionGeometry();
            }
            public void Dispose()
            {
                owner.decisionGeometryAgent = null;
                owner.decisionGeometryBoundary = null;
                owner.ClearDecisionGeometry();
            }
        }

        private Dictionary<int, PersonBoundaryMeshCertificate> personBoundaryMeshes;
        private List<Vector3> personBoundaryMeshVertices;
        private List<int> personBoundaryMeshTriangles;

        [SerializeField] private LivingTrafficAgent[] orderedAgents = Array.Empty<LivingTrafficAgent>();
        [SerializeField] private LayerMask obstacleMask = Physics.DefaultRaycastLayers;
        [SerializeField] private int authoredCityVehicleCount;
        [SerializeField] private int authoredCityPersonCount;
        [SerializeField] private bool grandDistrictsRoster;
        private CityMaps.GrandDistrictsRailway grandDistrictsRailway;
        private bool[] grandRailCrossingWait;

        public void ConfigureGrandDistrictsRoster(int vehicles, int people)
        {
            if (Application.isPlaying || vehicles < 1 || people < 1 || vehicles + people > 128 ||
                !string.Equals(gameObject.scene.path, CityMaps.CityMapSceneCatalog.GrandDistrictsScenePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Fourth-map traffic must be authored in its own scene.");
            grandDistrictsRoster = true;
            authoredCityVehicleCount = vehicles;
            authoredCityPersonCount = people;
        }

        /// <summary>Saved Downtown roster extension; zero keeps the strict original 57/9 contract.</summary>
        public void ConfigureDowntownRoster(int vehicles, int people)
        {
            if (Application.isPlaying || vehicles < ExpectedVehicleCount || people < ExpectedPersonCount ||
                vehicles + people > 128 || !IsDowntownScene())
                throw new InvalidOperationException("A larger traffic roster must be authored in saved Downtown before play.");
            authoredCityVehicleCount = vehicles;
            authoredCityPersonCount = people;
        }

        [SerializeField] private bool workshopRoster;
        public void ConfigureWorkshopRoster(LivingTrafficAgent[] agents)
        {
            if (Application.isPlaying || agents == null) throw new InvalidOperationException("Author the roster before Play.");
            workshopRoster = true; grandDistrictsRoster = false;
            authoredCityVehicleCount = 0; authoredCityPersonCount = 0;
            foreach (var agent in agents)
            {
                if (agent == null) throw new InvalidOperationException("Missing workshop traffic agent.");
                if (agent.Role == LivingTrafficRole.Vehicle) authoredCityVehicleCount++;
                else if (agent.Role == LivingTrafficRole.Person) authoredCityPersonCount++;
            }
            Configure(agents, obstacleMask.value == 0 ? Physics.DefaultRaycastLayers : obstacleMask);
        }
        private bool IsDowntownScene() => string.Equals(gameObject.scene.path,
            "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity", StringComparison.Ordinal);

        // ValidateOrThrow confines this saved roster opt-in to Downtown. Other
        // scenes and the original roster retain their six distances and 4/16 caps.
        private bool UsesExtendedDowntownManeuvers =>
            authoredCityVehicleCount + authoredCityPersonCount > ExpectedAgentCount;
        internal bool UsesPhysicalVehicleTraffic => UsesExtendedDowntownManeuvers || grandDistrictsRoster;
        private int VehicleRearDistanceChoices => UsesExtendedDowntownManeuvers ? 8 : 6;
        private int VehicleRearCombinations => VehicleManeuverHeadingCount * 3 * VehicleRearDistanceChoices;
        private int VehicleManeuverSearchCombinations(LivingTrafficAgent agent, float lookahead) =>
            VehicleRearCombinations * VehicleExitPlanningDistanceCount(agent, lookahead);

        private RaycastHit[] probeHits;
        private Dictionary<Rigidbody, int> agentOrdersByBody;
        private Footprint[] vehicleArrivalWindowPoses;
        private Vector3[] pairAvoidance;
        private Vector3[] predictedPairVelocities;
        private float[] pairSpeedScale;
        private int[] observedCruiseGenerations;
        private uint[] cruiseOrdinals;
        private Vector3[] cruiseHeadings;
        private float[] nextCruiseDecisionAt;
        private int[] observedAvoidanceGenerations;
        private BoxCollider[] footprintColliders;
        private Collider[] overlapHits;
        private Collider[] arcBroadphaseHits;
        private Bounds[] arcBroadphaseBounds;
        private int[] bypassSides;
        private float[] bypassClearSeconds;
        private bool[] obstacleBlocked;
        private bool[] pairTurnYield;
        private float[] blockedClearSeconds;
        private bool[] wasAvoiding;
        private bool[] wasFleeing;
        private bool[] personCourseActive;
        private Vector3[] personCourseHeadings;
        private Vector3[] personCourseOrigins;
        private float[] personCourseStartedAt;
        private float[] personCourseExtent;
        private bool[] personReturningToDistrict;
        private PersonRetreat[] personRetreats;
        private Vector3[] personProgressOrigins;
        private float[] personProgressAt;
        private struct PersonRetreat
        {
            public bool Active;
            public Vector3 Origin, Heading, Facing, ExitHeading;
            public float StartedAt, CooldownUntil;
            public Vector3[] Waypoints, Facings;
            public int NextWaypoint;
        }
        private const int PersonFailedCourseCapacity = 24;
        private FailedPersonCourse[] failedPersonCourses;
        private int[] nextFailedPersonCourse;
        private struct FailedPersonCourse
        {
            public bool Active;
            public Vector3 Origin, Heading;
            public float Extent;
            public Collider Blocker;
            public bool HadBlocker;
            public Vector3 BlockerPosition, BlockerBoundsSize;
            public Quaternion BlockerRotation;
        }
        private bool[] vehicleBypassCourseActive;
        private Vector3[] vehicleBypassCourseHeadings;
        private QueueApproach[] queueApproaches;
        private float[] queuePartnerRetryUntil;
        private int[] queueReceiverOwners;
        private VehicleManeuver[] vehicleManeuvers;
        private struct PhysicalVehicleEscape
        {
            public bool Active;
            public Vector3 Heading, OriginalHeading, Origin;
            public float NextProbeAt;
        }
        private PhysicalVehicleEscape[] physicalVehicleEscapes;
        private NativeHashMap<int, FailedVehicleManeuver>[] failedVehicleManeuvers;
        private Vector3[] failedVehiclePrimaryHeadings;
        private int[] expiredVehicleFailureKeys;
        private float[] nextVehicleManeuverSearchAt;
        private int[] vehicleManeuverSearchCursors;
        private float decisionAccumulator;
        private bool initialized;
        private bool wasSimulationEnabled;


        public IReadOnlyList<LivingTrafficAgent> Agents => orderedAgents;
        public int AgentCount => orderedAgents?.Length ?? 0;
        public LayerMask ObstacleMask => obstacleMask;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            isDestroying = true;
            DisposeFailureStorage();
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= DisposeFailureStorage;
#endif
        }

        private void DisposeFailureStorage()
        {
            if (failedVehicleManeuvers != null)
                for (var index = 0; index < failedVehicleManeuvers.Length; index++)
                    if (failedVehicleManeuvers[index].IsCreated) failedVehicleManeuvers[index].Dispose();
            failedVehicleManeuvers = null;
            initialized = false;
        }

#if UNITY_EDITOR
        // Read-only copies for the existing independent observers, outside measured calls.
        public Dictionary<int, object> DiagnosticFailureSnapshot(int index)
        {
            var result = new Dictionary<int, object>();
            if (failedVehicleManeuvers == null || !failedVehicleManeuvers[index].IsCreated) return result;
            foreach (var entry in failedVehicleManeuvers[index]) result.Add(entry.Key, entry.Value);
            return result;
        }

        public int DiagnosticFailureCapacity(int index) =>
            failedVehicleManeuvers != null && failedVehicleManeuvers[index].IsCreated
                ? failedVehicleManeuvers[index].Capacity : 0;
        public int DiagnosticFailureCount(int index) =>
            failedVehicleManeuvers != null && failedVehicleManeuvers[index].IsCreated
                ? failedVehicleManeuvers[index].Count : 0;
#endif

        public void Configure(LivingTrafficAgent[] agents, LayerMask raycastObstacleMask)
        {
            if (agents == null) throw new ArgumentNullException(nameof(agents));
            DisposeFailureStorage();
            orderedAgents = new LivingTrafficAgent[agents.Length];
            Array.Copy(agents, orderedAgents, agents.Length);
            obstacleMask = raycastObstacleMask;
            initialized = false;
            wasSimulationEnabled = false;
            decisionAccumulator = 0f;
            vehicleSearchPhase = 0;
        }

        public void InitializeIfNeeded()
        {
            if (initialized) return;
            ValidateOrThrow();
            if(grandDistrictsRoster)
                foreach(var root in gameObject.scene.GetRootGameObjects())
                    if(root.GetComponentInChildren<CityMaps.GrandDistrictsRailway>(true) is { } railway)
                    {
                        if(grandDistrictsRailway!=null && grandDistrictsRailway!=railway)throw new InvalidOperationException("Multiple fourth-map rail owners.");
                        grandDistrictsRailway=railway;
                    }
            probeHits = new RaycastHit[ProbeHitCapacity];
            personBoundaryMeshes = new Dictionary<int, PersonBoundaryMeshCertificate>(ProbeHitCapacity);
            personBoundaryMeshes.Add(0, default);
            personBoundaryMeshes.Clear();
            personBoundaryMeshVertices = new List<Vector3>(256);
            personBoundaryMeshTriangles = new List<int>(1536);
            agentOrdersByBody = new Dictionary<Rigidbody, int>(orderedAgents.Length);
            vehicleArrivalWindowPoses = new Footprint[VehicleArrivalWindowCapacity];
            pairAvoidance = new Vector3[orderedAgents.Length];
            predictedPairVelocities = new Vector3[orderedAgents.Length];
            pairSpeedScale = new float[orderedAgents.Length];
            grandRailCrossingWait = new bool[orderedAgents.Length];
            observedCruiseGenerations = new int[orderedAgents.Length];
            cruiseOrdinals = new uint[orderedAgents.Length];
            cruiseHeadings = new Vector3[orderedAgents.Length];
            nextCruiseDecisionAt = new float[orderedAgents.Length];
            observedAvoidanceGenerations = new int[orderedAgents.Length];
            footprintColliders = new BoxCollider[orderedAgents.Length];
            overlapHits = new Collider[ProbeHitCapacity];
            arcBroadphaseHits = new Collider[ProbeHitCapacity];
            arcBroadphaseBounds = new Bounds[ProbeHitCapacity];
            bypassSides = new int[orderedAgents.Length];
            bypassClearSeconds = new float[orderedAgents.Length];
            obstacleBlocked = new bool[orderedAgents.Length];
            pairTurnYield = new bool[orderedAgents.Length];
            blockedClearSeconds = new float[orderedAgents.Length];
            wasAvoiding = new bool[orderedAgents.Length];
            wasFleeing = new bool[orderedAgents.Length];
            personCourseActive = new bool[orderedAgents.Length];
            personCourseHeadings = new Vector3[orderedAgents.Length];
            personCourseOrigins = new Vector3[orderedAgents.Length];
            personCourseStartedAt = new float[orderedAgents.Length];
            personCourseExtent = new float[orderedAgents.Length];
            personReturningToDistrict = new bool[orderedAgents.Length];
            personRetreats = new PersonRetreat[orderedAgents.Length];
            personProgressOrigins = new Vector3[orderedAgents.Length];
            personProgressAt = new float[orderedAgents.Length];
            failedPersonCourses = new FailedPersonCourse[orderedAgents.Length * PersonFailedCourseCapacity];
            nextFailedPersonCourse = new int[orderedAgents.Length];
            vehicleBypassCourseActive = new bool[orderedAgents.Length];
            vehicleBypassCourseHeadings = new Vector3[orderedAgents.Length];
            queueApproaches = new QueueApproach[orderedAgents.Length];
            queuePartnerRetryUntil = new float[orderedAgents.Length * orderedAgents.Length];
            queueReceiverOwners = new int[orderedAgents.Length];
            vehicleManeuvers = new VehicleManeuver[orderedAgents.Length];
            physicalVehicleEscapes = new PhysicalVehicleEscape[orderedAgents.Length];
            // Sparse native storage preserves every live key without managed GC
            // on first failure/growth or a full roster by 33,840 managed matrix.
            failedVehicleManeuvers = new NativeHashMap<int, FailedVehicleManeuver>[orderedAgents.Length];
            for (var index = 0; index < orderedAgents.Length; index++)
                if (orderedAgents[index].Role == LivingTrafficRole.Vehicle)
                    failedVehicleManeuvers[index] = new NativeHashMap<int, FailedVehicleManeuver>(16, Allocator.Persistent);
            // Mono may allocate when generic native-container operations are first
            // compiled. Exercise lookup, growth and enumeration during initialization;
            // every actor still starts with an empty failure memory.
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                ref var records = ref failedVehicleManeuvers[index];
                if (!records.IsCreated) continue;
                var initialCapacity = records.Capacity;
                for (var key = 0; key <= initialCapacity; key++) records.Add(key, default);
                records.ContainsKey(0);
                records.TryGetValue(0, out _);
                foreach (var entry in records) { var unused = entry.Value; }
                records.Remove(0);
                records.Clear();
                break;
            }
            failedVehiclePrimaryHeadings = new Vector3[orderedAgents.Length];
            expiredVehicleFailureKeys = new int[VehicleManeuverFailureKeyCount];
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= DisposeFailureStorage;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += DisposeFailureStorage;
#endif
            nextVehicleManeuverSearchAt = new float[orderedAgents.Length];
            vehicleManeuverSearchCursors = new int[orderedAgents.Length];
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                observedCruiseGenerations[index] = int.MinValue;
                observedAvoidanceGenerations[index] = int.MinValue;
                pairSpeedScale[index] = 1f;
                orderedAgents[index].InitializeIfNeeded();
                agentOrdersByBody.Add(orderedAgents[index].Body, index);
                orderedAgents[index].BindManeuverOwner(this);
                footprintColliders[index] = orderedAgents[index].GetComponent<BoxCollider>();
                if (footprintColliders[index] == null)
                    throw new InvalidOperationException("Living traffic requires a cached root footprint collider.");
            }
            initialized = true;
        }

        /// <summary>
        /// Runs one physics-step of living traffic. The caller owns the threat buffer and includes only
        /// the local player and currently active ghost actors. No managed allocation occurs after initialization.
        /// </summary>
        public void TickFixed(
            float now,
            float fixedDeltaTime,
            bool simulationEnabled,
            ConvexArenaBoundary boundary,
            LivingTrafficThreatSnapshot[] threats,
            int threatCount)
        {
            InitializeIfNeeded();
            if (!float.IsFinite(now)) throw new ArgumentOutOfRangeException(nameof(now));
            if (!float.IsFinite(fixedDeltaTime) || fixedDeltaTime <= 0f)
                throw new ArgumentOutOfRangeException(nameof(fixedDeltaTime));
            if (boundary == null) throw new ArgumentNullException(nameof(boundary));
            if (threatCount < 0 || (threatCount > 0 && (threats == null || threatCount > threats.Length)))
                throw new ArgumentOutOfRangeException(nameof(threatCount));

            if (!simulationEnabled)
            {
                SuspendRuntime();
                return;
            }

            if (!wasSimulationEnabled)
                decisionAccumulator = DecisionIntervalSeconds;
            else
                decisionAccumulator += fixedDeltaTime;
            wasSimulationEnabled = true;

            // Observe actual physics poses at fixed-step frequency. A forward exit
            // can be entered and left between the slower steering decisions.
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                ref var plan = ref vehicleManeuvers[index];
                var agent = orderedAgents[index];
                if (plan.Active && plan.Phase == VehicleManeuverPhase.Forward &&
                    agent.IsMotorEligible && plan.Generation == agent.Generation &&
                    now - plan.StartedAt < VehicleManeuverDurationLimit(plan) &&
                    Planar(ReadFootprint(index).Centre - plan.ExitEndpoint).sqrMagnitude <=
                        VehicleManeuverArrivalDistance * VehicleManeuverArrivalDistance)
                    plan.ArrivalObserved = true;
            }

            if (decisionAccumulator + 0.000001f >= DecisionIntervalSeconds)
            {
                decisionAccumulator %= DecisionIntervalSeconds;
                vehicleSearchPhase = (vehicleSearchPhase + 1) % 4;
                DecideAll(now, boundary, threats, threatCount);
            }

            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                var movementBoundary = ResolveMovementBoundary(agent, boundary);
                agent.SetMotorBoundaryContext(movementBoundary, now);
                AdvanceQueueApproach(index, now, fixedDeltaTime);
                if (grandDistrictsRailway != null)
                {
                    grandRailCrossingWait[index] = agent.IsMotorEligible &&
                        grandDistrictsRailway.IsRoadCrossingBlocked(agent.Body.position, agent.MotorForward,
                            Mathf.Max(12f, agent.Body.linearVelocity.sqrMagnitude / (2f * agent.Profile.MaximumAcceleration)
                                + agent.CollectibleBody.WorldBounds.extents.magnitude + 3f), grandRailCrossingWait[index]);
                    agent.GetComponent<CityMaps.GrandDistrictsTrafficZone>().IsWaitingForRailway = grandRailCrossingWait[index];
                    if (grandRailCrossingWait[index]) agent.SetMotorDecision(agent.MotorForward, 0f, fixedDeltaTime);
                }
                agent.ApplyMotor(fixedDeltaTime, true);
                if (agent.IsMotorEligible) ConstrainBoundaryMomentum(agent, movementBoundary, fixedDeltaTime);
            }
        }

        private void LateUpdate()
        {
#if UNITY_EDITOR
            using var motionQaMeasurement = MotionRepairCallbackProbe.Measure(
                MotionRepairCallbackProbe.Portion.CentralReactionLateUpdate, -1, MotionRepairCallbackProbe.CountActiveReactions(orderedAgents));
#endif
            if (!initialized || !wasSimulationEnabled || Time.timeScale <= 0f) return;
            // Physics has now moved the root. Solving planted limbs in TickFixed
            // left them one physics step behind the body during a fast fall/rise.
            // Keep this single visual pass central; agents have no Update callback.
            for (var index = 0; index < orderedAgents.Length; index++)
                if (orderedAgents[index].PersonReaction != null && orderedAgents[index].PersonReaction.IsActive)
                    orderedAgents[index].RefreshPersonReactionVisuals();
        }

        private static void ConstrainBoundaryMomentum(
            LivingTrafficAgent agent, ConvexArenaBoundary boundary, float fixedDeltaTime)
        {
            var body = agent.Body;
            // Include this step's pending drive/grip force; inspecting only linearVelocity
            // would miss the last acceleration that can carry a footprint over the edge.
            var predictedVelocity = body.linearVelocity +
                                    body.GetAccumulatedForce(fixedDeltaTime) * (fixedDeltaTime / body.mass);
            var constrainedVelocity = predictedVelocity;
            var position = body.position;
            var inset = agent.PlacementClearanceRadius + LivingTrafficProfile.BoundaryInsetPadding;
            var vehicleBox = agent.Role == LivingTrafficRole.Vehicle ? agent.FootprintCollider : null;
            var physicalFootprint = vehicleBox != null ? ReadUntrimmedColliderFootprint(vehicleBox) : default;
            var yawEnvelope = 0f;
            var vehicleSphereRadius = 0f;
            var vertices = boundary.Vertices;
            if (vehicleBox != null)
            {
                position = body.worldCenterOfMass;
                // This COM-centred sphere contains every physical corner under any yaw.
                vehicleSphereRadius = (physicalFootprint.Centre - position).magnitude +
                                      physicalFootprint.HalfExtents.magnitude;
                yawEnvelope = Mathf.Min(Mathf.PI,
                    Mathf.Max(body.maxAngularVelocity, Mathf.Abs(body.angularVelocity.y)) * fixedDeltaTime);
                for (var index = 0; index < vertices.Count; index++)
                {
                    var a = vertices[index];
                    var b = vertices[(index + 1) % vertices.Count];
                    var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                    if (edge.sqrMagnitude < MinimumPlanarMagnitudeSquared) continue;
                    var inward = new Vector3(-edge.z, 0f, edge.x).normalized;
                    var distance = Vector3.Dot(position - new Vector3(a.X, position.y, a.Y), inward);
                    if (distance >= vehicleSphereRadius + LivingTrafficProfile.BoundaryInsetPadding) continue;
                    if (distance - RotatingBoundarySupport(physicalFootprint, position, inward, yawEnvelope) >=
                        LivingTrafficProfile.BoundaryInsetPadding) continue;
                    // A translation clamp cannot stop a rotating corner crossing the edge.
                    // Brake yaw for this step instead of pushing the vehicle sideways.
                    agent.BrakeVehicleYawForBoundary();
                    yawEnvelope = 0f;
                    break;
                }
            }
            for (var pass = 0; pass < 2; pass++)
            {
                for (var index = 0; index < vertices.Count; index++)
                {
                    var a = vertices[index];
                    var b = vertices[(index + 1) % vertices.Count];
                    var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                    if (edge.sqrMagnitude < MinimumPlanarMagnitudeSquared) continue;
                    var inward = new Vector3(-edge.z, 0f, edge.x).normalized;
                    var distance = Vector3.Dot(position - new Vector3(a.X, position.y, a.Y), inward);
                    var inwardSpeed = Vector3.Dot(constrainedVelocity, inward);
                    if (vehicleBox != null &&
                        distance - vehicleSphereRadius - LivingTrafficProfile.BoundaryInsetPadding >=
                        Mathf.Max(0f, -inwardSpeed * fixedDeltaTime)) continue;
                    var support = vehicleBox != null
                        ? RotatingBoundarySupport(physicalFootprint, position, inward, yawEnvelope) +
                          LivingTrafficProfile.BoundaryInsetPadding
                        : inset;
                    var clearance = distance - support;
                    var minimumInwardSpeed = -Mathf.Max(0f, clearance) / fixedDeltaTime;
                    if (inwardSpeed < minimumInwardSpeed)
                        constrainedVelocity += inward * (minimumInwardSpeed - inwardSpeed);
                }
            }
            var correction = constrainedVelocity - predictedVelocity;
            if (correction.sqrMagnitude > MinimumPlanarMagnitudeSquared)
                body.AddForce(correction, ForceMode.VelocityChange);
        }

        private static float RotatingBoundarySupport(
            Footprint footprint, Vector3 centreOfMass, Vector3 inward, float yawRadians)
        {
            var minimum = float.PositiveInfinity;
            for (var index = 0; index < 8; index++)
            {
                var local = new Vector3(
                    (index & 1) == 0 ? -footprint.HalfExtents.x : footprint.HalfExtents.x,
                    (index & 2) == 0 ? -footprint.HalfExtents.y : footprint.HalfExtents.y,
                    (index & 4) == 0 ? -footprint.HalfExtents.z : footprint.HalfExtents.z);
                var corner = footprint.Centre + footprint.Rotation * local - centreOfMass;
                var cosine = Vector3.Dot(corner, inward);
                var sine = Vector3.Dot(Vector3.Cross(Vector3.up, corner), inward);
                minimum = Mathf.Min(minimum, Mathf.Min(
                    MinimumRotatingCornerClearance(0f, 0f, cosine, sine, yawRadians),
                    MinimumRotatingCornerClearance(0f, 0f, cosine, sine, -yawRadians)));
            }
            return -minimum;
        }

        public void ResetAllRuntimeState()
        {
            foreach (var a in orderedAgents)
                if (a != null && a.TryGetComponent<Workshop.WorkshopRoadFollower>(out var road))
                { road.ResetRoute(); if (road.network != null) road.network.ResetReservations(); }

            InitializeIfNeeded();
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                orderedAgents[index].ResetRuntimeState();
                if (grandDistrictsRoster)
                {
                    orderedAgents[index].GetComponent<CityMaps.GrandDistrictsTrafficZone>()?.ResetRoute();
                    orderedAgents[index].GetComponent<CityMaps.GrandDistrictsTrafficZone>().IsWaitingForRailway = false;
                }
                pairAvoidance[index] = Vector3.zero;
                pairSpeedScale[index] = 1f;
                grandRailCrossingWait[index] = false;
                observedCruiseGenerations[index] = int.MinValue;
                observedAvoidanceGenerations[index] = int.MinValue;
                cruiseOrdinals[index] = 0u;
                cruiseHeadings[index] = Vector3.zero;
                nextCruiseDecisionAt[index] = float.NegativeInfinity;
                ClearAvoidanceState(index);
            }
            decisionAccumulator = DecisionIntervalSeconds;
            wasSimulationEnabled = false;
            vehicleSearchPhase = 0;
        }

        /// <summary>
        /// Stops force production and freezes current poses without changing deterministic roam state.
        /// Call this when time scale is suspended because no subsequent FixedUpdate is guaranteed.
        /// </summary>
        public void SuspendRuntime()
        {
            // Scene teardown can deliver the platform resume callback after this
            // coordinator has disposed its agents/storage. Never initialize it again.
            if (isDestroying) return;
            InitializeIfNeeded();
            SuspendAllMotors();
            wasSimulationEnabled = false;
            decisionAccumulator = 0f;
        }

        public bool TryGetAgent(RuntimeCollectibleBody collectibleBody, out LivingTrafficAgent agent)
        {
            InitializeIfNeeded();
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var candidate = orderedAgents[index];
                if (candidate.CollectibleBody != collectibleBody) continue;
                agent = candidate;
                return true;
            }
            agent = null;
            return false;
        }

        public void ValidateOrThrow()
        {
            var authored = workshopRoster || authoredCityVehicleCount != 0 || authoredCityPersonCount != 0;
            if (grandDistrictsRoster && (!authored || authoredCityVehicleCount < 1 || authoredCityPersonCount < 1 ||
                authoredCityVehicleCount + authoredCityPersonCount > 128 ||
                !string.Equals(gameObject.scene.path, CityMaps.CityMapSceneCatalog.GrandDistrictsScenePath, StringComparison.Ordinal)))
                throw new InvalidOperationException("Invalid saved fourth-map traffic roster.");
            if (!workshopRoster && !grandDistrictsRoster && authored && (!IsDowntownScene() || authoredCityVehicleCount < ExpectedVehicleCount ||
                             authoredCityPersonCount < ExpectedPersonCount || authoredCityVehicleCount + authoredCityPersonCount > 128))
                throw new InvalidOperationException("Invalid saved Downtown traffic roster.");
            var expectedVehicles = authored ? authoredCityVehicleCount : ExpectedVehicleCount;
            var expectedPeople = authored ? authoredCityPersonCount : ExpectedPersonCount;
            if (orderedAgents == null || orderedAgents.Length != expectedVehicles + expectedPeople)
                throw new InvalidOperationException(
                    $"Living traffic coordinator requires exactly {expectedVehicles + expectedPeople} ordered agents.");
            if (obstacleMask.value == 0)
                throw new InvalidOperationException("Living traffic obstacle mask cannot be empty.");

            var vehicleCount = 0;
            var personCount = 0;
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                if (agent == null)
                    throw new InvalidOperationException($"Living traffic agent {index} is missing.");
                agent.ValidateOrThrow();
                if (grandDistrictsRoster)
                {
                    var zone = agent.GetComponent<CityMaps.GrandDistrictsTrafficZone>();
                    if (zone == null) throw new InvalidOperationException("Fourth-map traffic requires a saved dry zone.");
                    zone.ResolveBoundary();
                    if (agent.Role == LivingTrafficRole.Person) zone.ValidateSavedRoute();
                }
                if (agent.CoordinatorOrder != index)
                    throw new InvalidOperationException(
                        $"Living traffic coordinator order mismatch at {index}: {agent.CoordinatorOrder}.");
                if (agent.Role == LivingTrafficRole.Vehicle) vehicleCount++;
                else if (agent.Role == LivingTrafficRole.Person) personCount++;
                for (var prior = 0; prior < index; prior++)
                {
                    if (orderedAgents[prior] == agent)
                        throw new InvalidOperationException($"Living traffic agent is duplicated at {prior}/{index}.");
                    if (string.Equals(orderedAgents[prior].StableInstanceId, agent.StableInstanceId,
                            StringComparison.Ordinal))
                        throw new InvalidOperationException(
                            $"Living traffic stable id is duplicated: {agent.StableInstanceId}");
                }
            }

            if (vehicleCount != expectedVehicles || personCount != expectedPeople)
                throw new InvalidOperationException(
                    $"Living traffic role counts differ from the frozen roster: vehicles={vehicleCount}, people={personCount}.");
        }

        private ConvexArenaBoundary ResolveMovementBoundary(LivingTrafficAgent agent, ConvexArenaBoundary mapBoundary)
        {
            if (!grandDistrictsRoster) return mapBoundary;
            var zone = agent.GetComponent<CityMaps.GrandDistrictsTrafficZone>();
            if (zone == null) throw new InvalidOperationException("Fourth-map traffic has no saved dry movement zone: " + agent.name);
            return zone.ResolveBoundary();
        }

        private void DecideAll(
            float now,
            ConvexArenaBoundary boundary,
            LivingTrafficThreatSnapshot[] threats,
            int threatCount)
        {
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                agent.SetMotorBoundaryContext(ResolveMovementBoundary(agent, boundary), now);
                if (agent.PrepareForDecision(now))
                {
                    if (observedAvoidanceGenerations[index] != agent.Generation)
                    {
                        ClearAvoidanceState(index);
                        observedAvoidanceGenerations[index] = agent.Generation;
                    }
                    continue;
                }
                observedCruiseGenerations[index] = int.MinValue;
                observedAvoidanceGenerations[index] = int.MinValue;
                cruiseOrdinals[index] = 0u;
                cruiseHeadings[index] = Vector3.zero;
                nextCruiseDecisionAt[index] = float.NegativeInfinity;
                ClearAvoidanceState(index);
            }

            BuildPairFlow(now, boundary);
            Workshop.WorkshopRoadFollower.PrepareAll(orderedAgents, now);

            var mapBoundary = boundary;
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                if (!agent.IsMotorEligible) continue;
                boundary = ResolveMovementBoundary(agent, mapBoundary);
                using var geometryScope = new DecisionGeometryScope(this, agent, boundary);
                if (agent.IsInPersonReaction)
                {
                    personRetreats[index] = default;
                    personProgressOrigins[index] = agent.Body.position;
                    personProgressAt[index] = now;
                    personCourseActive[index] = false;
                    agent.SetMotorDecision(agent.MotorForward, 0f, DecisionIntervalSeconds);
                    continue;
                }

                if (agent.Role == LivingTrafficRole.Person && AdvancePersonRetreat(agent, index, now, boundary))
                    continue;

                if (agent.TryGetComponent<Workshop.WorkshopRoadFollower>(out var roadFollower) && roadFollower.enabled &&
                    roadFollower.TryIntent(out var roadHeading, out var roadSpeed))
                {
                    ApplyBoundarySteering(agent, boundary, ref roadHeading, ref roadSpeed);
                    agent.SetMotorDecision(roadHeading, roadSpeed * pairSpeedScale[index], DecisionIntervalSeconds);
                    continue;
                }

                if (UsesPhysicalVehicleTraffic && agent.Role == LivingTrafficRole.Vehicle)
                {
                    DecidePhysicalVehicle(agent, index, now, boundary, threats, threatCount);
                    continue;
                }

                if (AdvanceVehicleManeuver(index, now, boundary))
                {
                    vehicleBypassCourseActive[index] = false;
                    continue;
                }

                var profile = agent.Profile;
                var motorForward = NormalizePlanar(agent.MotorForward, agent.SteeringHeading);
                var desiredHeading = BuildThreatHeading(
                    agent,
                    now,
                    boundary,
                    threats,
                    threatCount,
                    motorForward,
                    out var fleeing);
                if (grandDistrictsRoster || !fleeing)
                {
                    // A completed escape establishes the next free course. Returning to an
                    // obsolete pre-escape heading otherwise makes a second, unnecessary U-turn.
                    if (wasFleeing[index]) AdoptCruiseHeading(index, motorForward, now);
                    desiredHeading = SelectCruiseHeading(agent, index, now, motorForward);
                }
                wasFleeing[index] = fleeing;

                var baseSpeed = fleeing ? profile.FleeSpeed : profile.CruiseSpeed;
                if (UsesExtendedDowntownManeuvers && agent.Role == LivingTrafficRole.Vehicle &&
                    agent.AllowVehicleContactEscape(fleeing))
                {
                    var escapeHeading = desiredHeading;
                    var escapeSpeed = baseSpeed;
                    var boundarySteering = ApplyBoundarySteering(agent, boundary, ref escapeHeading, ref escapeSpeed);
                    // Near an arena edge the existing complete course certificate
                    // still owns movement. Interior escape is force-driven all the
                    // way to real contact, rather than braking before every bumper.
                    if (boundarySteering.sqrMagnitude <= MinimumPlanarMagnitudeSquared &&
                        IsVehicleBoundaryCourseAdmissible(agent, ReadFootprint(index), escapeHeading, boundary))
                    {
                        EndQueueApproach(index, now);
                        vehicleBypassCourseActive[index] = false;
                        obstacleBlocked[index] = false;
                        blockedClearSeconds[index] = 0f;
                        agent.SetBlockedByObstacle(false);
                        agent.SetMotorDecision(escapeHeading, escapeSpeed, DecisionIntervalSeconds);
                        continue;
                    }
                }
                RevalidatePersonTurn(agent, index, baseSpeed, boundary);
                var speed = baseSpeed;
                var separation = pairAvoidance[index];
                if (separation.sqrMagnitude > MinimumPlanarMagnitudeSquared)
                {
                    var separationWeight = Mathf.Min(separation.magnitude, 1.1f);
                    desiredHeading = NormalizePlanar(
                        desiredHeading + separation.normalized * separationWeight,
                        desiredHeading);
                }
                speed *= pairSpeedScale[index];

                if (queueApproaches[index].Active)
                {
                    desiredHeading = queueApproaches[index].Heading;
                    speed = Mathf.Min(speed, QueueCrawlSpeed);
                }
                var boundaryInward = ApplyBoundarySteering(agent, boundary, ref desiredHeading, ref speed);
                var retainedPersonSpeed = 0f;
                var retainPersonCourse = agent.Role == LivingTrafficRole.Person &&
                    separation.sqrMagnitude <= MinimumPlanarMagnitudeSquared &&
                    TryRetainPersonCourse(agent, index, now, boundary, threats, threatCount,
                        baseSpeed, out retainedPersonSpeed);
                ObstacleProbeResult obstacleResult;
                if (retainPersonCourse)
                {
                    // The entire brake/turn/first steps use one world-space intention.
                    // Re-scoring around the rotating body every tick caused back-to-back
                    // U-turns before a person could take a single forward step.
                    desiredHeading = personCourseHeadings[index];
                    speed = Mathf.Min(speed, retainedPersonSpeed);
                    obstacleResult = default;
                }
                else obstacleResult = ProbeObstacles(agent, index, desiredHeading, baseSpeed, boundary, boundaryInward);
                if (queueApproaches[index].Active &&
                    (Vector3.Dot(desiredHeading, queueApproaches[index].Heading) < 0.995f ||
                     obstacleResult.HasObstacle && Vector3.Dot(obstacleResult.SuggestedHeading,
                         queueApproaches[index].Heading) < 0.995f))
                {
                    EndQueueApproach(index, now);
                    // The exception covers only a straight approach to the named car.
                    // Recheck any boundary/obstacle turn with ordinary solid peer rules.
                    obstacleResult = ProbeObstacles(agent, index, desiredHeading, baseSpeed, boundary, boundaryInward);
                }
                if (obstacleResult.HasObstacle)
                {
                    desiredHeading = obstacleResult.SuggestedHeading;
                    speed = Mathf.Min(speed, baseSpeed * obstacleResult.SpeedScale);
                }
                if (agent.Role == LivingTrafficRole.Person && pairSpeedScale[index] < 1f &&
                    TryPersonContactDeparture(agent, index, baseSpeed, boundary, out var departureSpeed))
                {
                    desiredHeading = agent.MotorForward;
                    speed = departureSpeed;
                    obstacleResult = new ObstacleProbeResult(desiredHeading, 1f, departureSpeed / baseSpeed, false);
                    retainPersonCourse = false;
                    personCourseActive[index] = false;
                }
                // Cruise intent survives any safety brake (solid geometry, a queue,
                // or the boundary). A tiny/zero achievable command is not an idle order.
                var stoppedByConstraint = obstacleResult.Blocked ||
                    speed < (agent.Role == LivingTrafficRole.Vehicle
                        ? LivingTrafficProfile.VehicleStuckCommandSpeedThreshold
                        : LivingTrafficProfile.PersonMovingSpeedThreshold);
                if (queueApproaches[index].Active && !stoppedByConstraint && speed >= 0.65f)
                {
                    // This corridor was explicitly reclassified as a bounded contact
                    // approach, so a previous peer-only brake must not consume its timer.
                    obstacleBlocked[index] = false;
                    blockedClearSeconds[index] = 0f;
                }
                if (stoppedByConstraint)
                {
                    obstacleBlocked[index] = true;
                    blockedClearSeconds[index] = 0f;
                }
                else if (obstacleBlocked[index])
                {
                    var canReleaseBrake = agent.Role == LivingTrafficRole.Person
                        ? speed > LivingTrafficProfile.PersonMovingSpeedThreshold : speed >= 0.65f;
                    blockedClearSeconds[index] = canReleaseBrake
                        ? blockedClearSeconds[index] + DecisionIntervalSeconds : 0f;
                    if (blockedClearSeconds[index] >= 0.3f) obstacleBlocked[index] = false;
                }
                // Waiting for a progressing turn is an intentional zero command,
                // not a stalled attempt to drive. Keep the coordinator's safety
                // brake, including when that moving car crosses our front probe,
                // but do not start an unrelated recovery during that wait. A stopped
                // or blocked turn owner releases the yield on the next decision.
                agent.SetBlockedByObstacle(obstacleBlocked[index] &&
                    !(pairTurnYield[index] && !fleeing));
                if (obstacleBlocked[index]) speed = 0f;

                if (agent.Role == LivingTrafficRole.Person)
                {
                    var progress = Planar(agent.Body.position - personProgressOrigins[index]).magnitude;
                    if (progress >= 0.35f)
                    {
                        personProgressOrigins[index] = agent.Body.position;
                        personProgressAt[index] = now;
                    }
                    if (now - personProgressAt[index] >= 1.5f &&
                        TryBeginPersonRetreat(agent, index, now, boundary)) continue;
                }

                var avoiding = obstacleResult.HasObstacle ||
                               separation.sqrMagnitude > MinimumPlanarMagnitudeSquared;
                if (!fleeing && wasAvoiding[index] && !avoiding && !retainPersonCourse &&
                    !obstacleResult.RetainedVehicleCourse)
                {
                    AdoptCruiseHeading(index, motorForward, now);
                    desiredHeading = motorForward;
                }
                // A retained vehicle course already owns the world-space target.
                // Do not replace its final heading with the still-settling body axis
                // when the avoidance flag clears on this or the next decision.
                wasAvoiding[index] = avoiding && !obstacleResult.RetainedVehicleCourse;
                if (agent.Role == LivingTrafficRole.Person)
                {
                    if (obstacleBlocked[index]) personCourseActive[index] = false;
                    else if (!retainPersonCourse && speed > LivingTrafficProfile.PersonMovingSpeedThreshold)
                    {
                        RememberFailedPersonCourse(agent, index, boundary);
                        personCourseExtent[index] = 0f;
                        personCourseActive[index] = true;
                        personCourseHeadings[index] = desiredHeading;
                        personCourseOrigins[index] = agent.Body.position;
                        personCourseStartedAt[index] = now;
                    }
                }
                // A pair yield controls translation. A freshly certified pivot can
                // still open the gap while stopped; it never grants forward throttle
                // or bypasses the existing continuous yaw/obstacle certificates.
                var mayTurnWhileYielding = agent.Role == LivingTrafficRole.Person && pairSpeedScale[index] < 1f &&
                    !obstacleResult.Blocked && (!obstacleResult.HasObstacle ||
                     baseSpeed * obstacleResult.SpeedScale > LivingTrafficProfile.PersonMovingSpeedThreshold);
                agent.SetPersonCourseTurnContext(obstacleResult.HasObstacle || retainPersonCourse || mayTurnWhileYielding,
                    mayTurnWhileYielding);
                // Zero is a deliberate safe stop. The separate blocked signal preserves
                // recovery demand without applying throttle through a solid obstacle.
                agent.SetMotorDecision(desiredHeading, Mathf.Clamp(speed, 0f, profile.FleeSpeed),
                    DecisionIntervalSeconds);
            }
        }

        private void ClearAvoidanceState(int index)
        {
            if (decisionGeometryAgent != null) ClearDecisionGeometry();
            ClearVehicleManeuver(index);
            physicalVehicleEscapes[index] = default;
            bypassSides[index] = 0;
            bypassClearSeconds[index] = 0f;
            obstacleBlocked[index] = false;
            blockedClearSeconds[index] = 0f;
            wasAvoiding[index] = false;
            wasFleeing[index] = false;
            personCourseActive[index] = false;
            personCourseHeadings[index] = Vector3.zero;
            personCourseOrigins[index] = Vector3.zero;
            personCourseStartedAt[index] = 0f;
            personCourseExtent[index] = 0f;
            personReturningToDistrict[index] = false;
            personRetreats[index] = default;
            personProgressOrigins[index] = orderedAgents[index].Body.position;
            personProgressAt[index] = Time.fixedTime;
            nextFailedPersonCourse[index] = 0;
            Array.Clear(failedPersonCourses, index * PersonFailedCourseCapacity, PersonFailedCourseCapacity);
            vehicleBypassCourseActive[index] = false;
            vehicleBypassCourseHeadings[index] = Vector3.zero;
            queueApproaches[index] = default;
            for (var other = 0; other < orderedAgents.Length; other++)
            {
                queuePartnerRetryUntil[index * orderedAgents.Length + other] = 0f;
                queuePartnerRetryUntil[other * orderedAgents.Length + index] = 0f;
                if (queueApproaches[other].Active && queueApproaches[other].PartnerIndex == index)
                    queueApproaches[other] = default;
            }
        }

        private bool TryBeginPersonRetreat(LivingTrafficAgent agent, int index, float now,
            ConvexArenaBoundary boundary)
        {
            if (now < personRetreats[index].CooldownUntil || agent.IsInPersonReaction ||
                Planar(agent.Body.linearVelocity).magnitude > 0.15f ||
                Mathf.Abs(agent.Body.angularVelocity.y) > 5f * Mathf.Deg2Rad) return false;
            var facing = NormalizePlanar(agent.MotorForward, Vector3.forward);
            RememberFailedPersonCourse(agent, index, boundary);
            agent.ReleaseBlockedPersonTurn();
            agent.SetPersonCourseTurnContext(true, false);
            if (PersonRecoveryEndpointAvailable(agent, Vector3.zero) &&
                TryFindPersonContinuation(agent, Vector3.zero, facing, boundary, out var directHeading))
            {
                personCourseActive[index] = true;
                personCourseHeadings[index] = directHeading;
                personCourseOrigins[index] = agent.Body.position;
                personCourseStartedAt[index] = now;
                personCourseExtent[index] = 1f;
                personProgressAt[index] = now;
                personRetreats[index].CooldownUntil = now + 1f;
                agent.SetBlockedByObstacle(false);
                agent.SetMotorDecision(directHeading, 0.6f, DecisionIntervalSeconds);
                return true;
            }
            var path = FindPersonClearancePath(agent, boundary, out var exitHeading, out var facings);
            if (path == null)
            {
                personRetreats[index].CooldownUntil = now + 1f;
                return false;
            }
            var heading = NormalizePlanar(path[0] - agent.Body.position, -facing);
            RememberFailedPersonCourse(agent, index, boundary);
            personCourseActive[index] = false;
            personRetreats[index] = new PersonRetreat
            {
                Active = true, Origin = agent.Body.position, Heading = heading, Facing = facing,
                Waypoints = path, Facings = facings, ExitHeading = exitHeading, StartedAt = now
            };
            agent.SetBlockedByObstacle(false);
            agent.SetPersonRetreatDecision(heading, Planar(path[0] - agent.Body.position).magnitude <= .06f ? 0f : 0.6f);
            return true;
        }

        // A bounded local recovery search, used only after measured stagnation.
        // Each edge either translates the complete hull with facing held, or
        // continuously certifies an in-place pivot. No hypothetical pose is applied
        // to a Rigidbody; execution rechecks each edge from the actual stopped pose.
        private struct PersonClearanceNode
        {
            public int X, Z, Yaw, Parent;
            public Vector3 Offset;
        }
        private readonly PersonClearanceNode[] personClearanceNodes = new PersonClearanceNode[5776];
        private readonly int[] personClearanceVisited = new int[5776];
        private static readonly Vector2Int[] PersonClearanceDirections =
        {
            new(0, -1), new(-1, -1), new(1, -1), new(-1, 0), new(1, 0),
            new(-1, 1), new(1, 1), new(0, 1)
        };

        private Vector3[] FindPersonClearancePath(LivingTrafficAgent agent, ConvexArenaBoundary boundary, out Vector3 exitHeading, out Vector3[] facings)
        {
            exitHeading = Vector3.zero;
            facings = null;
            const int yawCount = 16;
            const float yawStep = 360f / yawCount;
            const int reach = 9, side = 19;
            const float spacing = 0.3f;
            Array.Fill(personClearanceVisited, -1);
            var facing = NormalizePlanar(agent.MotorForward, Vector3.forward);
            var gridForward = PersonRecoveryGridForward(agent, facing);
            var right = Vector3.Cross(Vector3.up, gridForward);
            personClearanceNodes[0] = new PersonClearanceNode { Parent = -1 };
            personClearanceVisited[(reach * side + reach) * yawCount] = 0;
            var count = 1;
            for (var current = 0; current < count; current++)
            {
                var node = personClearanceNodes[current];
                var nodeFacing = Quaternion.AngleAxis(node.Yaw * yawStep, Vector3.up) * facing;
                // The destination includes its exit orientation. Completing only a
                // position and hoping to turn afterwards repeats the old pocket loop.
                if (node.Offset.sqrMagnitude >= 0.6f * 0.6f && Vector3.Dot(nodeFacing, node.Offset) >= -0.001f &&
                    PersonRecoveryEndpointAvailable(agent, node.Offset) &&
                    PersonContinuationIsClear(agent, node.Offset, nodeFacing, boundary, node.Yaw * yawStep))
                {
                    exitHeading = nodeFacing;
                    var path = new List<Vector3>();
                    var turns = new List<Vector3>();
                    for (var back = current; back > 0; back = personClearanceNodes[back].Parent)
                    {
                        path.Add(agent.Body.position + personClearanceNodes[back].Offset);
                        turns.Add(Quaternion.AngleAxis(personClearanceNodes[back].Yaw * yawStep, Vector3.up) * facing);
                    }
                    path.Reverse(); turns.Reverse();
                    // Consecutive collinear translations have exactly the same
                    // swept volume as their union; avoid stopping every 30 cm.
                    for (var n = 1; n + 1 < path.Count;)
                    {
                        var before = Planar(path[n] - path[n - 1]);
                        var after = Planar(path[n + 1] - path[n]);
                        if (before.sqrMagnitude > .0001f && after.sqrMagnitude > .0001f &&
                            Vector3.Dot(before.normalized, after.normalized) > .9999f &&
                            Vector3.Dot(turns[n - 1], turns[n]) > .9999f && Vector3.Dot(turns[n], turns[n + 1]) > .9999f)
                        { path.RemoveAt(n); turns.RemoveAt(n); }
                        else n++;
                    }
                    facings = turns.ToArray();
                    return path.ToArray();
                }
                // Orientation is part of the visited state. A narrow exit may need
                // a short step, a partial pivot, and another step before a full turn.
                foreach (var sign in new[] { -1, 1 })
                {
                    var yaw = (node.Yaw + sign + yawCount) % yawCount;
                    var key = ((node.X + reach) * side + node.Z + reach) * yawCount + yaw;
                    if (personClearanceVisited[key] >= 0 ||
                        !CertifyPersonYaw(agent, sign * yawStep, boundary, out _, out _, out _, node.Offset, node.Yaw * yawStep)) continue;
                    personClearanceVisited[key] = count;
                    personClearanceNodes[count++] = new PersonClearanceNode { X = node.X, Z = node.Z, Yaw = yaw, Offset = node.Offset, Parent = current };
                }
                foreach (var direction in PersonClearanceDirections)
                {
                    var x = node.X + direction.x;
                    var z = node.Z + direction.y;
                    if (Mathf.Abs(x) > reach || Mathf.Abs(z) > reach) continue;
                    var key = ((x + reach) * side + z + reach) * yawCount + node.Yaw;
                    if (personClearanceVisited[key] >= 0) continue;
                    var offset = (right * x + gridForward * z) * spacing;
                    var motion = offset - node.Offset;
                    if (!PersonRetreatIsClear(agent, motion.normalized, motion.magnitude, boundary, node.Offset, node.Yaw * yawStep)) continue;
                    personClearanceVisited[key] = count;
                    personClearanceNodes[count++] = new PersonClearanceNode { X = x, Z = z, Yaw = node.Yaw, Offset = offset, Parent = current };
                }
            }
            return null;
        }

        private Vector3 PersonRecoveryGridForward(LivingTrafficAgent agent, Vector3 facing)
        {
            // A tiny contact-induced yaw must not tilt every translation edge
            // across a narrow corridor. Use the nearby wall's axis as the grid
            // basis; actual body orientation and every collision proof stay intact.
            var centre = agent.CollectibleBody.WorldBounds.center;
            var count = Physics.OverlapSphereNonAlloc(centre, 2f, overlapHits, obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == overlapHits.Length) return facing;
            var bestDistance = float.PositiveInfinity;
            var result = facing;
            for (var n = 0; n < count; n++)
            {
                var obstacle = overlapHits[n];
                if (obstacle == null || obstacle.attachedRigidbody == agent.Body ||
                    obstacle.bounds.max.y <= agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance ||
                    obstacle.GetComponentInParent<LivingTrafficAgent>() != null) continue;
                var closest = obstacle is BoxCollider ? obstacle.ClosestPoint(centre) : obstacle.bounds.ClosestPoint(centre);
                var distance = Planar(closest - centre).sqrMagnitude;
                if (distance >= bestDistance) continue;
                var x = Planar(obstacle.transform.right).normalized;
                var z = Planar(obstacle.transform.forward).normalized;
                var axis = Mathf.Abs(Vector3.Dot(x, facing)) > Mathf.Abs(Vector3.Dot(z, facing)) ? x : z;
                if (Mathf.Abs(Vector3.Dot(axis, facing)) < .95f) continue;
                result = Vector3.Dot(axis, facing) >= 0f ? axis : -axis;
                bestDistance = distance;
            }
            return result;
        }

        private bool PersonRecoveryEndpointAvailable(LivingTrafficAgent agent, Vector3 offset)
        {
            var physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(agent.FootprintCollider), agent.Body);
            var radius = 0f;
            for (var corner = 0; corner < 8; corner++)
                radius = Mathf.Max(radius, Planar(PersonPivotCorner(physical, agent.Body.position, corner)).magnitude);
            var centre = physical.Centre + offset;
            centre.x = agent.Body.position.x + offset.x;
            centre.z = agent.Body.position.z + offset.z;
            for (var peer = 0; peer < personRetreats.Length; peer++)
            {
                if (peer == agent.CoordinatorOrder || !personRetreats[peer].Active || !orderedAgents[peer].IsMotorEligible) continue;
                var path = personRetreats[peer].Waypoints;
                if (path == null) continue;
                var other = orderedAgents[peer];
                var otherShape = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(other.FootprintCollider), other.Body);
                var peerRadius = 0f;
                for (var corner = 0; corner < 8; corner++)
                    peerRadius = Mathf.Max(peerRadius, Planar(PersonPivotCorner(otherShape, other.Body.position, corner)).magnitude);
                if (Planar(path[path.Length - 1] - centre).magnitude < radius + peerRadius + .1f) return false;
            }
            return true;
        }

        private bool TryFindPersonContinuation(LivingTrafficAgent agent, Vector3 offset, Vector3 preferred,
            ConvexArenaBoundary boundary, out Vector3 heading, float startingYaw = 0f)
        {
            heading = NormalizePlanar(preferred, agent.MotorForward);
            foreach (var angle in new[] { 0f, -45f, 45f, -90f, 90f, -135f, 135f, 180f })
            {
                var candidate = Quaternion.AngleAxis(angle, Vector3.up) * heading;
                // Do not call a short course back into the old pocket an exit.
                if (offset.sqrMagnitude > 0.000001f && Vector3.Dot(candidate, offset.normalized) < -0.001f) continue;
                if (!PersonContinuationIsClear(agent, offset, candidate, boundary, startingYaw)) continue;
                if (offset.sqrMagnitude < 0.000001f && Mathf.Abs(startingYaw) < .001f)
                {
                    var measuredSpeed = Planar(agent.Body.linearVelocity).magnitude;
                    var distance = Mathf.Max(agent.Profile.ObstacleLookahead,
                        measuredSpeed * measuredSpeed / (2f * agent.Profile.MaximumAcceleration) +
                        measuredSpeed * DecisionIntervalSeconds + 0.85f);
                    var clearance = ProbeArcClearanceDetailed(agent, ReadFootprint(agent.CoordinatorOrder),
                        candidate, distance, false, boundary, false, out var blocker, out _, out _, true);
                    if (!PersonCourseCanAdvance(agent, clearance, distance, 0.6f) ||
                        RepeatsFailedPersonCourse(agent, agent.CoordinatorOrder, candidate, clearance, distance, blocker)) continue;
                }
                heading = candidate;
                return true;
            }
            return false;
        }

        private bool PersonContinuationIsClear(LivingTrafficAgent agent, Vector3 offset, Vector3 heading,
            ConvexArenaBoundary boundary, float startingYaw = 0f)
        {
            var yaw = Vector3.SignedAngle(agent.MotorForward, heading, Vector3.up);
            var turn = Mathf.DeltaAngle(startingYaw, yaw);
            if (Mathf.Abs(startingYaw) < .001f) turn = agent.PersonProbeYaw(agent.MotorForward, heading);
            return CertifyPersonYaw(agent, turn, boundary, out _, out _, out _, offset, startingYaw) &&
                   PersonRetreatIsClear(agent, heading, 1f, boundary, offset, yaw) &&
                   PersonExitHasWalkingClearance(agent, offset, yaw, heading, boundary);
        }

        private bool PersonExitHasWalkingClearance(LivingTrafficAgent agent, Vector3 offset,
            float yaw, Vector3 heading, ConvexArenaBoundary boundary)
        {
            // Recovery may slide a full body out of contact. Its endpoint must
            // additionally admit the padding used by ordinary forward walking.
            // Otherwise a physically valid pivot hands off to an immediate brake.
            var original = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(agent.FootprintCollider), agent.Body);
            var rotation = Quaternion.AngleAxis(yaw, Vector3.up);
            var shape = new Footprint(agent.Body.position + offset + rotation * (original.Centre - agent.Body.position),
                original.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding), rotation * original.Rotation);
            if (boundary != null && !IsBoundarySweepFeasible(boundary, shape, heading, 0f, shape)) return false;
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            var count = Physics.OverlapBoxNonAlloc(shape.Centre, shape.HalfExtents, overlapHits,
                shape.Rotation, obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == overlapHits.Length) return false;
            for (var n = 0; n < count; n++)
                if (overlapHits[n] != null && overlapHits[n].attachedRigidbody != agent.Body &&
                    overlapHits[n].bounds.max.y > supportY) return false;
            count = Physics.BoxCastNonAlloc(shape.Centre, shape.HalfExtents, heading, probeHits,
                shape.Rotation, 1f, obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == probeHits.Length) return false;
            for (var n = 0; n < count; n++)
                if (probeHits[n].collider != null && probeHits[n].collider.attachedRigidbody != agent.Body &&
                    probeHits[n].collider.bounds.max.y > supportY) return false;
            return true;
        }

        private bool AdvancePersonRetreat(LivingTrafficAgent agent, int index, float now,
            ConvexArenaBoundary boundary)
        {
            ref var retreat = ref personRetreats[index];
            if (!retreat.Active) return false;
            var delta = Planar(retreat.Waypoints[retreat.NextWaypoint] - agent.Body.position);
            var remaining = delta.magnitude;
            var arrived = remaining <= 0.06f;
            if (arrived)
            {
                // A straight-edge proof does not cover an inertial corner cut.
                // Come to rest at each vertex before changing translation heading.
                var targetFacing = retreat.Facings[retreat.NextWaypoint];
                var turn = agent.PersonProbeYaw(agent.MotorForward, targetFacing);
                if (Planar(agent.Body.linearVelocity).magnitude > 0.03f)
                {
                    agent.SetPersonRetreatDecision(retreat.Heading, 0f);
                    return true;
                }
                if (Mathf.Abs(turn) > .5f || Mathf.Abs(agent.Body.angularVelocity.y) > .03f)
                {
                    if (now - retreat.StartedAt < Mathf.Max(10f, retreat.Waypoints.Length * 2f + 3f) &&
                        CertifyPersonYaw(agent, turn, boundary, out _, out _, out _))
                    {
                        agent.SetBlockedByObstacle(false);
                        agent.SetPersonCourseTurnContext(true, true);
                        agent.SetMotorDecision(targetFacing, 0f, DecisionIntervalSeconds);
                        return true;
                    }
                    // A loose positional arrival can still be short of the pivot
                    // clearance. Approach the planned point before abandoning it.
                    if (remaining > .008f && now - retreat.StartedAt < Mathf.Max(10f, retreat.Waypoints.Length * 2f + 3f) &&
                        PersonRetreatIsClear(agent, delta.normalized, remaining, boundary))
                    {
                        agent.SetPersonRetreatDecision(delta.normalized, .3f);
                        return true;
                    }
                    retreat.Active = false;
                    retreat.CooldownUntil = now + .5f;
                    agent.SetPersonRetreatDecision(agent.MotorForward, 0f);
                    return true;
                }
                agent.SetPersonRetreatDecision(retreat.Heading, 0f);
                retreat.Facing = targetFacing;
                if (retreat.NextWaypoint + 1 < retreat.Waypoints.Length)
                {
                    var nextEdge = Planar(retreat.Waypoints[retreat.NextWaypoint + 1] - agent.Body.position);
                    // The arrival tolerance must not cut a tight translation corner.
                    // Finish the incoming edge if the next full-hull sweep is still
                    // blocked from the actual stopped pose; never snap to the vertex.
                    if (nextEdge.sqrMagnitude > .0001f &&
                        !PersonRetreatIsClear(agent, nextEdge.normalized, nextEdge.magnitude, boundary) &&
                        remaining > .002f && now - retreat.StartedAt < Mathf.Max(10f, retreat.Waypoints.Length * 2f + 3f) &&
                        PersonRetreatIsClear(agent, delta.normalized, remaining, boundary))
                    {
                        agent.SetPersonRetreatDecision(delta.normalized, Mathf.Min(.3f, remaining * 5f));
                        return true;
                    }
                    retreat.NextWaypoint++;
                    return true;
                }
            }
            var heading = NormalizePlanar(delta, retreat.Heading);
            if (now - retreat.StartedAt >= Mathf.Max(10f, retreat.Waypoints.Length * 2f + 3f) || arrived ||
                Vector3.Dot(agent.MotorForward, retreat.Facing) < 0.98f ||
                !PersonRetreatIsClear(agent, heading, remaining, boundary))
            {
                retreat.Active = false;
                retreat.CooldownUntil = now + 0.5f;
                agent.SetMotorDecision(agent.MotorForward, 0f, DecisionIntervalSeconds);
                personProgressOrigins[index] = agent.Body.position;
                personProgressAt[index] = now;
                agent.SetPersonCourseTurnContext(true, false);
                if (arrived && PersonRecoveryEndpointAvailable(agent, Vector3.zero) &&
                    PersonContinuationIsClear(agent, Vector3.zero, retreat.ExitHeading, boundary))
                {
                    personCourseActive[index] = true;
                    personCourseHeadings[index] = retreat.ExitHeading;
                    personCourseOrigins[index] = agent.Body.position;
                    personCourseStartedAt[index] = now;
                    personCourseExtent[index] = 0f;
                }
                return true;
            }
            retreat.Heading = heading;
            agent.SetBlockedByObstacle(false);
            agent.SetPersonRetreatDecision(heading, Mathf.Clamp(remaining * 5f, 0.3f, 0.8f));
            return true;
        }

        private bool PersonRetreatIsClear(LivingTrafficAgent agent, Vector3 heading, float distance,
            ConvexArenaBoundary boundary, Vector3 offset = default, float poseYaw = 0f)
        {
            var box = agent.FootprintCollider;
            if (box == null || distance <= 0f) return false;
            var original = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(box), agent.Body);
            var rotation = Quaternion.AngleAxis(poseYaw, Vector3.up);
            var current = new Footprint(agent.Body.position + offset + rotation * (original.Centre - agent.Body.position),
                original.HalfExtents, rotation * original.Rotation);
            // Recovery sweeps the entire physical hull. Extra planning padding would
            // incorrectly close a real narrow passage (especially beside meshes).
            var half = current.HalfExtents;
            var motion = heading * distance;
            var padded = new Footprint(current.Centre, half, current.Rotation);
            if (boundary != null && !IsBoundarySweepFeasible(boundary, padded, motion, 0f, padded)) return false;
            if (offset.sqrMagnitude < 0.000001f && !PersonCourseClearOfPriorPivots(agent, poseYaw, heading, distance, out _)) return false;
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            var count = Physics.OverlapBoxNonAlloc(current.Centre, half, overlapHits, current.Rotation,
                obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == overlapHits.Length) return false;
            for (var hit = 0; hit < count; hit++)
            {
                var obstacle = overlapHits[hit];
                if (obstacle == null || obstacle.attachedRigidbody == agent.Body || obstacle.bounds.max.y <= supportY) continue;
                if (!PersonRetreatSeparatesFrom(agent, obstacle, motion, offset, poseYaw)) return false;
            }
            count = Physics.BoxCastNonAlloc(current.Centre, half, heading, probeHits, current.Rotation,
                distance, obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == probeHits.Length) return false;
            for (var hit = 0; hit < count; hit++)
            {
                var obstacle = probeHits[hit].collider;
                if (obstacle == null || obstacle.attachedRigidbody == agent.Body || obstacle.bounds.max.y <= supportY) continue;
                // Only an existing contact may depart. A new solid behind the person
                // always stops the entire rear course, including mesh/compound shapes.
                if (probeHits[hit].distance > 0.001f || !PersonRetreatSeparatesFrom(agent, obstacle, motion, offset, poseYaw)) return false;
            }
            return true;
        }

        private static bool PersonRetreatSeparatesFrom(LivingTrafficAgent agent, Collider obstacle, Vector3 motion, Vector3 offset, float poseYaw)
        {
            var box = agent.FootprintCollider;
            var deltaRotation = agent.Body.rotation * Quaternion.Inverse(agent.Body.transform.rotation);
            var yaw = Quaternion.AngleAxis(poseYaw, Vector3.up);
            var pose = agent.Body.position + offset + yaw * (deltaRotation * (box.transform.position - agent.Body.transform.position));
            var rotation = yaw * deltaRotation * box.transform.rotation;
            var overlapped = Physics.ComputePenetration(box, pose, rotation, obstacle,
                obstacle.transform.position, obstacle.transform.rotation, out var away, out var depth);
            if (overlapped && depth > 0.001f && Vector3.Dot(motion, away) < -0.00001f) return false;
            // Query the actual shape (not its AABB) throughout departure. Existing
            // contact may only shrink; no collision flag, hull or pose is changed.
            var initialDepth = overlapped ? depth : 0f;
            var previousDepth = initialDepth;
            var steps = Mathf.Max(1, Mathf.CeilToInt(motion.magnitude / 0.025f));
            for (var step = 1; step <= steps; step++)
            {
                var penetrating = Physics.ComputePenetration(box, pose + motion * (step / (float)steps), rotation,
                    obstacle, obstacle.transform.position, obstacle.transform.rotation, out _, out depth);
                var nextDepth = penetrating ? depth : 0f;
                if (nextDepth > previousDepth + 0.0001f || nextDepth > initialDepth + 0.0001f) return false;
                previousDepth = nextDepth;
            }
            // A shallow existing solver contact may slide tangentially along a wall.
            // It must never deepen, and a deep overlap must actually separate.
            return previousDepth <= Mathf.Max(0.0001f, Mathf.Min(initialDepth, 0.005f));
        }

        private void RevalidatePersonTurn(LivingTrafficAgent agent, int index, float baseSpeed,
            ConvexArenaBoundary boundary)
        {
            if (!agent.TryGetActivePersonTurn(out var heading)) return;
            // The motor may still own an older heading than this decision's fresh
            // avoidance intent. Certify that held heading with the existing probe.
            var profile = agent.Profile;
            var measuredSpeed = Planar(agent.Body.linearVelocity).magnitude;
            var brakingDistance = measuredSpeed * measuredSpeed /
                                  (2f * Mathf.Max(0.01f, profile.MaximumAcceleration)) +
                                  measuredSpeed * DecisionIntervalSeconds + 0.15f;
            var lookahead = Mathf.Max(profile.ObstacleLookahead, brakingDistance + 0.7f);
            var clearance = ProbeArcClearance(agent, ReadFootprint(index), heading, lookahead, false, boundary, false, true);
            // Match ProbeObstacles' partial-course speed bound; a turn need not
            // have a completely clear 2m horizon to retain a usable safe command.
            var availableDistance = Mathf.Max(0f, clearance - ObstacleBrakingReserve(agent));
            var safeSpeed = Mathf.Sqrt(2f * profile.MaximumAcceleration * availableDistance);
            safeSpeed = Mathf.Max(0f, safeSpeed - profile.MaximumAcceleration * DecisionIntervalSeconds);
            var speedScale = clearance >= lookahead - 0.001f
                ? 1f : Mathf.Clamp01(safeSpeed / Mathf.Max(0.01f, baseSpeed));
            if (clearance > BlockedClearanceMetres &&
                baseSpeed * speedScale > LivingTrafficProfile.PersonMovingSpeedThreshold) return;
            RememberFailedPersonCourse(agent, index, boundary);
            agent.ReleaseBlockedPersonTurn();
            personCourseActive[index] = false;
        }

        private bool TryRetainPersonCourse(LivingTrafficAgent agent, int index, float now,
            ConvexArenaBoundary boundary, LivingTrafficThreatSnapshot[] threats, int threatCount,
            float speed, out float retainedSpeed)
        {
            retainedSpeed = 0f;
            if (!personCourseActive[index]) return false;
            var course = personCourseHeadings[index];
            var progress = Vector3.Dot(Planar(agent.Body.position - personCourseOrigins[index]), course);
            var headingError = Vector3.Angle(agent.MotorForward, course);
            // Bounded commitment: complete a turn and 0.6 m of real forward progress,
            // or re-evaluate after 4 s. A stalled actor never holds a target forever.
            if ((headingError <= 15f && progress >= 0.6f) || now - personCourseStartedAt[index] >= 4f)
            {
                RememberFailedPersonCourse(agent, index, boundary);
                return false;
            }
            var measuredSpeed = Planar(agent.Body.linearVelocity).magnitude;
            var brakingDistance = measuredSpeed * measuredSpeed /
                                  (2f * Mathf.Max(0.01f, agent.Profile.MaximumAcceleration)) +
                                  measuredSpeed * DecisionIntervalSeconds + 0.15f;
            var pathDistance = Mathf.Max(agent.Profile.ObstacleLookahead, brakingDistance + 0.7f);
            var clearance = ProbeArcClearance(agent, ReadFootprint(index), course, pathDistance, false, boundary, false, true);
            // A partial course keeps its target under the same stopping bound used
            // when selecting it. Requiring a fully clear horizon here discarded
            // a valid turn before its first step and repeatedly selected new turns.
            if (clearance >= pathDistance - 0.001f) personCourseExtent[index] = float.PositiveInfinity;
            else personCourseExtent[index] = Mathf.Max(personCourseExtent[index], progress + clearance);
            if (!PersonCourseCanAdvance(agent, clearance, pathDistance, speed))
            {
                RememberFailedPersonCourse(agent, index, boundary);
                return false;
            }
            var safeSpeed = Mathf.Sqrt(2f * agent.Profile.MaximumAcceleration *
                                      Mathf.Max(0f, clearance - ObstacleBrakingReserve(agent)));
            safeSpeed = Mathf.Max(0f, safeSpeed - agent.Profile.MaximumAcceleration * DecisionIntervalSeconds);
            retainedSpeed = clearance >= pathDistance - 0.001f ? speed : Mathf.Min(speed, safeSpeed);
            var projectedPosition = agent.Body.position + course * Mathf.Min(pathDistance, clearance);
            if (FindNearestInsetBoundary(boundary, projectedPosition,
                    agent.PlacementClearanceRadius + LivingTrafficProfile.BoundaryInsetPadding, out _) < 0f)
                return false;
            for (var threatIndex = 0; threatIndex < threatCount; threatIndex++)
            {
                var threat = threats[threatIndex];
                if (!threat.IsValid) continue;
                var away = Planar(agent.Body.position - threat.Position);
                var combinedRadius = agent.PlacementClearanceRadius + threat.Radius;
                var currentClearance = away.magnitude - combinedRadius;
                if (currentClearance > agent.Profile.ThreatEdgeDistance) continue;
                var relativeVelocity = course * speed - Planar(threat.Velocity);
                var closestAt = relativeVelocity.sqrMagnitude > MinimumPlanarMagnitudeSquared
                    ? Mathf.Clamp(-Vector3.Dot(away, relativeVelocity) / relativeVelocity.sqrMagnitude, 0f, 0.5f)
                    : 0f;
                var closestClearance = (away + relativeVelocity * closestAt).magnitude - combinedRadius;
                // A nearby pursuing hole is not itself a reason to restart a turn.
                // Change the committed course only if it would move materially closer
                // into the aperture rather than continue a safe escape.
                if (closestClearance < Mathf.Min(0f, currentClearance) - 0.15f) return false;
            }
            return true;
        }

        private void RememberFailedPersonCourse(LivingTrafficAgent agent, int index, ConvexArenaBoundary boundary)
        {
            var extent = personCourseExtent[index];
            if (!personCourseActive[index] || extent <= 0f || float.IsInfinity(extent)) return;
            var delta = Planar(agent.Body.position - personCourseOrigins[index]);
            var pocketExitDistance = Mathf.Max(0.6f, agent.Profile.ObstacleLookahead + agent.PlacementClearanceRadius * 2f);
            if (delta.sqrMagnitude >= pocketExitDistance * pocketExitDistance) return;
            ProbeArcClearanceDetailed(agent, ReadFootprint(index), personCourseHeadings[index],
                agent.Profile.ObstacleLookahead, false, boundary, false,
                out var blocker, out _, out _);
            var slot = index * PersonFailedCourseCapacity + nextFailedPersonCourse[index];
            failedPersonCourses[slot] = new FailedPersonCourse
            {
                Active = true, Origin = personCourseOrigins[index], Heading = personCourseHeadings[index], Extent = extent,
                Blocker = blocker, HadBlocker = blocker != null,
                BlockerPosition = blocker != null ? blocker.transform.position : Vector3.zero,
                BlockerRotation = blocker != null ? blocker.transform.rotation : Quaternion.identity,
                BlockerBoundsSize = blocker != null ? blocker.bounds.size : Vector3.zero
            };
            nextFailedPersonCourse[index] = (nextFailedPersonCourse[index] + 1) % PersonFailedCourseCapacity;
            personCourseExtent[index] = 0f;
        }

        private bool RepeatsFailedPersonCourse(LivingTrafficAgent agent, int index, Vector3 heading,
            float clearance, float requiredDistance, Collider blocker)
        {
            if (agent.Role != LivingTrafficRole.Person || clearance >= requiredDistance - 0.001f) return false;
            for (var option = 0; option < PersonFailedCourseCapacity; option++)
            {
                ref var failed = ref failedPersonCourses[index * PersonFailedCourseCapacity + option];
                if (!failed.Active) continue;
                var delta = Planar(agent.Body.position - failed.Origin);
                // Keep this memory throughout the old local probe neighbourhood.
                // A body-sized loop can still return to the same unchanged barrier;
                // leave the probe horizon plus the full footprint before forgetting.
                var pocketExitDistance = Mathf.Max(0.6f, agent.Profile.ObstacleLookahead + agent.PlacementClearanceRadius * 2f);
                if (delta.sqrMagnitude >= pocketExitDistance * pocketExitDistance)
                {
                    failed.Active = false;
                    continue;
                }
                var sameHeading = Vector3.Dot(heading, failed.Heading) >= 0.9659258f;
                var sameBlocker = failed.HadBlocker && blocker != null && blocker == failed.Blocker;
                if (!sameHeading && !sameBlocker) continue;
                if (failed.HadBlocker && (failed.Blocker == null || !failed.Blocker.enabled ||
                    !failed.Blocker.gameObject.activeInHierarchy ||
                    (failed.Blocker.transform.position - failed.BlockerPosition).sqrMagnitude > 0.0004f ||
                    Quaternion.Angle(failed.Blocker.transform.rotation, failed.BlockerRotation) > 1f ||
                    (failed.Blocker.bounds.size - failed.BlockerBoundsSize).sqrMagnitude > 0.0004f))
                {
                    failed.Active = false;
                    continue;
                }
                // Another partial course ending at the same unchanged obstacle is
                // not a new exit from this pocket. A full clear course always wins;
                // actual obstacle movement or leaving this neighbourhood reopens it.
                if (sameBlocker || sameHeading &&
                    Vector3.Dot(delta, failed.Heading) + clearance <= failed.Extent + 0.15f) return true;
            }
            return false;
        }

        private void DecidePhysicalVehicle(LivingTrafficAgent agent, int index, float now,
            ConvexArenaBoundary boundary, LivingTrafficThreatSnapshot[] threats, int threatCount)
        {
            // Downtown permits contact. A hypothetical collision-free turn must not
            // stop its physical motor or trigger the expensive complete-exit search.
            agent.SetVehicleManeuverControl(false);
            var forward = NormalizePlanar(agent.MotorForward, agent.SteeringHeading);
            ref var escape = ref physicalVehicleEscapes[index];
            // A saved lane already determines the return course after a real
            // contact/reverse burst. Downtown's retained free-space escape can
            // wait forever for a complete turn across an occupied neighbouring
            // lane; it does not own this map's route-guided traffic.
            if (grandDistrictsRoster) escape = default;
            if (!grandDistrictsRoster && !escape.Active && (agent.IsInStuckRecovery || agent.VehicleRecoveryRequested))
            {
                var side = (agent.StableSeed & 1u) == 0u ? -1f : 1f;
                escape = new PhysicalVehicleEscape
                {
                    Active = true, OriginalHeading = forward, Origin = agent.Body.position,
                    Heading = Quaternion.AngleAxis(side * 90f, Vector3.up) * forward,
                    NextProbeAt = now + (index % 4) * DecisionIntervalSeconds
                };
            }
            if (escape.Active)
            {
                // Keep the gained rearward space through cooldown. Driving at the
                // same front wall after every short burst creates endless rocking.
                if (!agent.IsInStuckRecovery && now >= escape.NextProbeAt)
                {
                    escape.NextProbeAt = now + .4f;
                    var footprint = ReadFootprint(index);
                    var partialHeading = Vector3.zero;
                    var partialClearance = .6f;
                    for (var option = 0; option < 3; option++)
                    {
                        var exit = option == 0 ? escape.Heading : option == 1 ? -escape.Heading : escape.OriginalHeading;
                        if (!IsVehicleBoundaryCourseAdmissible(agent, footprint, exit, boundary)) continue;
                        var distance = VehicleCoursePlanningDistance(agent, footprint, exit, agent.Profile.ObstacleLookahead);
                        // A short clear run back toward the original obstruction is
                        // not an exit. Reopened forward routes must pass that old pose.
                        if (option == 2)
                            distance = Mathf.Max(distance, Vector3.Dot(escape.Origin - agent.Body.position, exit) +
                                agent.Profile.ObstacleLookahead + footprint.HalfExtents.magnitude * 2f);
                        var clearance = ProbeVehicleManeuverArc(agent, footprint, forward, exit, distance, boundary,
                            out _, out _, out _);
                        if (option < 2 && clearance >= partialClearance)
                        {
                            partialHeading = exit;
                            partialClearance = clearance;
                        }
                        if (clearance < distance - .001f) continue;
                        escape.Active = false;
                        wasFleeing[index] = false;
                        AdoptCruiseHeading(index, exit, now);
                        break;
                    }
                    // Preserve rearward progress while backing remains possible. Once
                    // the rear closes, a locally clear turning arc is useful progress:
                    // Downtown contact driving must not wait for a whole future turn.
                    // Do not reopen the original straight course into the old wall.
                    if (escape.Active && partialHeading.sqrMagnitude > .5f &&
                        !agent.HasClearPhysicalVehicleRearRecovery())
                    {
                        escape.Active = false;
                        wasFleeing[index] = false;
                        AdoptCruiseHeading(index, partialHeading, now);
                    }
                }
                if (escape.Active)
                {
                    obstacleBlocked[index] = true;
                    agent.SetBlockedByObstacle(true);
                    agent.SetMotorDecision(escape.Heading, 0f, DecisionIntervalSeconds);
                    return;
                }
            }
            var heading = BuildThreatHeading(agent, now, boundary, threats, threatCount, forward, out var fleeing);
            if (grandDistrictsRoster || !fleeing)
            {
                if (wasFleeing[index]) AdoptCruiseHeading(index, forward, now);
                heading = SelectCruiseHeading(agent, index, now, forward);
            }
            wasFleeing[index] = fleeing;
            var speed = fleeing ? agent.Profile.FleeSpeed : agent.Profile.CruiseSpeed;
            // Saved dry routes also constrain escape from a hole. Panic changes
            // speed, not the admissible road: a perpendicular escape request
            // otherwise pins the vehicle against its own street boundary.
            if(grandDistrictsRoster)
                speed=GrandDistrictsFollowingSpeed(agent,forward,speed);
            ApplyBoundarySteering(agent, boundary, ref heading, ref speed);
            // Waiting for a moving queue is an intentional motor stop. Marking
            // it as an obstruction asks the physical recovery controller to
            // reverse and turn across neighbouring lanes after its timeout.
            obstacleBlocked[index] = !grandDistrictsRoster && speed < LivingTrafficProfile.VehicleStuckCommandSpeedThreshold;
            agent.SetBlockedByObstacle(obstacleBlocked[index]);
            agent.SetMotorDecision(heading, speed, DecisionIntervalSeconds);
        }

        private float GrandDistrictsFollowingSpeed(LivingTrafficAgent agent,Vector3 forward,float cruise)
        {
            var own=ReadFootprint(agent.CoordinatorOrder);
            var side=Vector3.Cross(Vector3.up,forward);
            var ownFront=own.Support(forward);
            var ownSide=own.Support(side);
            var limit=cruise;
            var route = agent.GetComponent<CityMaps.GrandDistrictsTrafficZone>();
            foreach(var other in orderedAgents)
            {
                if(other==agent || !other.IsMotorEligible)continue;
                // At a corner different lanes may enter each other's short
                // braking corridor while turning. Stable right of way prevents
                // a reciprocal wait; same-lane queues always follow their lead.
                if (other.Role == LivingTrafficRole.Vehicle)
                {
                    var otherRoute = other.GetComponent<CityMaps.GrandDistrictsTrafficZone>();
                    if (route.SharesRouteWith(otherRoute))
                    {
                        if (route.ForwardDistance(agent.Body.position, other.Body.position) > 40f) continue;
                    }
                    else if (route.RoutePriority < otherRoute.RoutePriority) continue;
                }
                // A world-axis box grows on both axes while a car turns. Using
                // that box a second time for a lane projection falsely puts
                // neighbouring turning cars in one another's braking corridor.
                var bounds=ReadFootprint(other.CoordinatorOrder);
                var delta=bounds.Centre-own.Centre;
                if(Mathf.Abs(delta.y)>own.Support(Vector3.up)+bounds.Support(Vector3.up))continue;
                var ahead=Vector3.Dot(delta,forward);
                if(ahead<=0 || ahead>40)continue;
                if(Mathf.Abs(Vector3.Dot(delta,side))>ownSide+bounds.Support(side)+.3f)continue;
                var gap=ahead-ownFront-bounds.Support(forward);
                var leadingSpeed=Mathf.Max(0,Vector3.Dot(other.Body.linearVelocity,forward));
                // Saved street traffic forms a physical queue before the signal.
                // Existing Downtown contact-driving policy remains unchanged.
                var safeSpeed=gap<=2f?0:leadingSpeed+Mathf.Sqrt(2f*agent.Profile.MaximumAcceleration*(gap-2f));
                limit=Mathf.Min(limit,safeSpeed);
            }
            return limit;
        }

        private void AdoptCruiseHeading(int index, Vector3 heading, float now)
        {
            var generation = orderedAgents[index].Generation;
            if (observedCruiseGenerations[index] != generation)
            {
                observedCruiseGenerations[index] = generation;
                cruiseOrdinals[index] = 0u;
            }
            cruiseHeadings[index] = heading;
            nextCruiseDecisionAt[index] = now + CruiseDecisionDuration(
                orderedAgents[index].Role,
                LivingTrafficAgent.MixHash(orderedAgents[index].StableSeed,
                    unchecked((uint)orderedAgents[index].Generation), cruiseOrdinals[index], 0x517cc1b7u));
        }

        private Vector3 SelectCruiseHeading(
            LivingTrafficAgent agent,
            int index,
            float now,
            Vector3 motorForward)
        {
            if (grandDistrictsRoster &&
                agent.GetComponent<CityMaps.GrandDistrictsTrafficZone>()
                    .TryResolvePedestrianHeading(agent.CollectibleBody, out var routeHeading))
            {
                personReturningToDistrict[index] = false;
                cruiseHeadings[index] = routeHeading;
                return routeHeading;
            }
            var generation = agent.Generation;
            if (observedCruiseGenerations[index] != generation)
            {
                observedCruiseGenerations[index] = generation;
                cruiseOrdinals[index] = 0u;
                cruiseHeadings[index] = motorForward;
                var initialDurationHash = LivingTrafficAgent.MixHash(
                    agent.StableSeed,
                    unchecked((uint)generation),
                    0u,
                    0x6d2b79f5u);
                nextCruiseDecisionAt[index] = now + CruiseDecisionDuration(agent.Role, initialDurationHash);
                return motorForward;
            }

            if (agent.Role == LivingTrafficRole.Person)
            {
                var home = Planar(agent.CollectibleBody.SpawnPosition - agent.Body.position);
                if (home.sqrMagnitude > 12f * 12f) personReturningToDistrict[index] = true;
                else if (home.sqrMagnitude < 6f * 6f) personReturningToDistrict[index] = false;
                if (personReturningToDistrict[index])
                {
                    // Fleeing is evaluated before cruise. Once danger is gone, return
                    // toward the authored city district instead of drifting to its edge.
                    var returnHeading = NormalizePlanar(home, motorForward);
                    cruiseHeadings[index] = returnHeading;
                    return returnHeading;
                }
            }

            var heading = NormalizePlanar(cruiseHeadings[index], motorForward);
            if (Vector3.Dot(heading, motorForward) < 0f)
                heading = NormalizePlanar(heading + motorForward * 1.1f, motorForward);
            if (now + 0.000001f < nextCruiseDecisionAt[index] ||
                agent.Role == LivingTrafficRole.Vehicle && !obstacleBlocked[index])
            {
                cruiseHeadings[index] = heading;
                return heading;
            }

            var ordinal = unchecked(cruiseOrdinals[index] + 1u);
            if (ordinal == 0u) ordinal = 1u;
            cruiseOrdinals[index] = ordinal;
            var turnHash = LivingTrafficAgent.MixHash(
                agent.StableSeed,
                unchecked((uint)generation),
                ordinal,
                0xa24baed5u);
            var durationHash = LivingTrafficAgent.MixHash(
                agent.StableSeed,
                ordinal,
                unchecked((uint)generation),
                0x9fb21c65u);
            var maximumTurn = agent.Role == LivingTrafficRole.Vehicle
                ? CruiseVehicleMaximumTurnDegrees
                : CruisePersonMaximumTurnDegrees;
            var signedTurn = (LivingTrafficAgent.HashToUnitFloat(turnHash) * 2f - 1f) * maximumTurn;
            heading = NormalizePlanar(
                Quaternion.AngleAxis(signedTurn, Vector3.up) * motorForward,
                motorForward);
            if (Vector3.Dot(heading, motorForward) < 0f) heading = motorForward;
            cruiseHeadings[index] = heading;
            nextCruiseDecisionAt[index] = now + CruiseDecisionDuration(agent.Role, durationHash);
            return heading;
        }

        private static float CruiseDecisionDuration(LivingTrafficRole role, uint hash)
        {
            var minimum = role == LivingTrafficRole.Vehicle
                ? CruiseVehicleMinimumSeconds
                : CruisePersonMinimumSeconds;
            var range = role == LivingTrafficRole.Vehicle
                ? CruiseVehicleRangeSeconds
                : CruisePersonRangeSeconds;
            return minimum + LivingTrafficAgent.HashToUnitFloat(hash) * range;
        }

        private static Vector3 BuildThreatHeading(
            LivingTrafficAgent agent,
            float now,
            ConvexArenaBoundary boundary,
            LivingTrafficThreatSnapshot[] threats,
            int threatCount,
            Vector3 motorForward,
            out bool fleeing)
        {
            var weightedHeading = Vector3.zero;
            var totalWeight = 0f;
            var closestAway = Vector3.zero;
            var closestEdgeDistance = float.PositiveInfinity;
            var activeThreatCount = 0;
            var agentPosition = agent.Body.position;
            var agentVelocity = Planar(agent.Body.linearVelocity);
            var agentRadius = agent.PlacementClearanceRadius;
            var reactionDistance = agent.Profile.ThreatEdgeDistance;

            for (var threatIndex = 0; threatIndex < threatCount; threatIndex++)
            {
                var threat = threats[threatIndex];
                if (!threat.IsValid) continue;
                var away = Planar(agentPosition - threat.Position);
                var centerDistance = away.magnitude;
                var relativeVelocity = agentVelocity - Planar(threat.Velocity);
                var edgeDistance = MinimumRelativeDistance(
                    away,
                    away + relativeVelocity * LivingTrafficProfile.ThreatPredictionSeconds) -
                    agentRadius - threat.Radius;
                if (edgeDistance > reactionDistance) continue;
                // Prediction determines urgency, never which side of the real hole
                // the actor occupies. A fast pursuer can cross the actor's current
                // point in 0.35 s; using that future point as "away" reversed escape.
                if (away.sqrMagnitude <= MinimumPlanarMagnitudeSquared)
                    away = agent.DeterministicDirection(unchecked((uint)threatIndex + 0x632be5abu));
                else
                    away /= centerDistance;
                var boundedEdgeDistance = Mathf.Max(0.5f, edgeDistance);
                var weight = 1f / (boundedEdgeDistance * boundedEdgeDistance);
                weightedHeading += away * weight;
                totalWeight += weight;
                activeThreatCount++;
                if (edgeDistance < closestEdgeDistance)
                {
                    closestEdgeDistance = edgeDistance;
                    closestAway = away;
                }
            }

            if (activeThreatCount > 0)
            {
                var cancellationThreshold = totalWeight * 0.08f;
                var reference = weightedHeading.sqrMagnitude >
                                cancellationThreshold * cancellationThreshold
                    ? weightedHeading.normalized
                    : NormalizePlanar(closestAway, motorForward);
                if (activeThreatCount == 1)
                {
                    // A pursuer re-aims as the actor moves. Optimizing against a fixed
                    // future threat velocity repeatedly chose a perpendicular dodge,
                    // producing an orbit even on an empty floor. One threat means a
                    // direct escape from its actual position; boundary, obstacle and
                    // pair-flow steering still resolve the real path afterwards.
                    agent.RememberFleeHeading(reference, now + agent.Profile.ThreatMemorySeconds);
                    fleeing = true;
                    return reference;
                }
                var stableSide = (LivingTrafficAgent.MixHash(
                    agent.StableSeed,
                    unchecked((uint)agent.Generation),
                    unchecked((uint)activeThreatCount),
                    0x3c6ef372u) & 1u) == 0u ? -1f : 1f;
                var bestHeading = reference;
                var bestEvaluation = default(ThreatCandidateEvaluation);
                var hasBest = false;

                ConsiderThreatCandidate(
                    agent,
                    boundary,
                    threats,
                    threatCount,
                    motorForward,
                    reference,
                    ref bestHeading,
                    ref bestEvaluation,
                    ref hasBest);
                ConsiderThreatCandidate(
                    agent,
                    boundary,
                    threats,
                    threatCount,
                    motorForward,
                    NormalizePlanar(closestAway, reference),
                    ref bestHeading,
                    ref bestEvaluation,
                    ref hasBest);
                ConsiderThreatCandidate(
                    agent,
                    boundary,
                    threats,
                    threatCount,
                    motorForward,
                    motorForward,
                    ref bestHeading,
                    ref bestEvaluation,
                    ref hasBest);

                for (var turnIndex = 1; turnIndex <= 4; turnIndex++)
                {
                    var angle = turnIndex * 45f;
                    ConsiderThreatCandidate(
                        agent,
                        boundary,
                        threats,
                        threatCount,
                        motorForward,
                        Quaternion.AngleAxis(stableSide * angle, Vector3.up) * reference,
                        ref bestHeading,
                        ref bestEvaluation,
                        ref hasBest);
                    ConsiderThreatCandidate(
                        agent,
                        boundary,
                        threats,
                        threatCount,
                        motorForward,
                        Quaternion.AngleAxis(-stableSide * angle, Vector3.up) * reference,
                        ref bestHeading,
                        ref bestEvaluation,
                        ref hasBest);
                }

                bestHeading = NormalizePlanar(bestHeading, reference);
                agent.RememberFleeHeading(bestHeading, now + agent.Profile.ThreatMemorySeconds);
                fleeing = true;
                return bestHeading;
            }
            if (agent.TryRecallFleeHeading(now, out var rememberedHeading))
            {
                fleeing = true;
                return rememberedHeading;
            }
            fleeing = false;
            return motorForward;
        }

        private static void ConsiderThreatCandidate(
            LivingTrafficAgent agent,
            ConvexArenaBoundary boundary,
            LivingTrafficThreatSnapshot[] threats,
            int threatCount,
            Vector3 motorForward,
            Vector3 candidate,
            ref Vector3 bestHeading,
            ref ThreatCandidateEvaluation bestEvaluation,
            ref bool hasBest)
        {
            candidate = NormalizePlanar(candidate, motorForward);
            var evaluation = EvaluateThreatCandidate(
                agent,
                boundary,
                threats,
                threatCount,
                motorForward,
                candidate);
            if (hasBest && !IsBetterThreatCandidate(evaluation, bestEvaluation)) return;
            bestHeading = candidate;
            bestEvaluation = evaluation;
            hasBest = true;
        }

        private static ThreatCandidateEvaluation EvaluateThreatCandidate(
            LivingTrafficAgent agent,
            ConvexArenaBoundary boundary,
            LivingTrafficThreatSnapshot[] threats,
            int threatCount,
            Vector3 motorForward,
            Vector3 candidate)
        {
            var agentPosition = agent.Body.position;
            var currentVelocity = Planar(agent.Body.linearVelocity);
            var turnAwareHeading = NormalizePlanar(motorForward * 0.35f + candidate * 0.65f, candidate);
            var reactionAgentPosition = agentPosition +
                                        currentVelocity * LivingTrafficProfile.ThreatPredictionSeconds;
            var predictedAgentPosition = reactionAgentPosition +
                turnAwareHeading * agent.Profile.FleeSpeed * ThreatCandidatePredictionSeconds;
            var worstThreatClearance = float.PositiveInfinity;
            var activeThreatCount = 0;

            for (var threatIndex = 0; threatIndex < threatCount; threatIndex++)
            {
                var threat = threats[threatIndex];
                if (!threat.IsValid) continue;
                var threatVelocity = Planar(threat.Velocity);
                var currentDelta = Planar(agentPosition - threat.Position);
                var reactionPosition = threat.Position +
                                       threatVelocity * LivingTrafficProfile.ThreatPredictionSeconds;
                var reactionDelta = Planar(reactionAgentPosition - reactionPosition);
                var combinedRadius = agent.PlacementClearanceRadius + threat.Radius;
                var reactionDistance = MinimumRelativeDistance(currentDelta, reactionDelta);
                var currentEdgeDistance = reactionDistance - combinedRadius;
                if (currentEdgeDistance > agent.Profile.ThreatEdgeDistance) continue;

                var predictedThreatPosition = reactionPosition +
                                              threatVelocity * ThreatCandidatePredictionSeconds;
                var futureDelta = Planar(predictedAgentPosition - predictedThreatPosition);
                // Both actors are compared at the same times, including the closest
                // point between endpoints. Driving toward a pursuing hole must not
                // look safe just because their predicted paths pass through each other.
                var sweptDistance = Mathf.Min(reactionDistance,
                    MinimumRelativeDistance(reactionDelta, futureDelta));
                worstThreatClearance = Mathf.Min(worstThreatClearance, sweptDistance - combinedRadius);
                activeThreatCount++;
            }

            if (activeThreatCount == 0) worstThreatClearance = float.NegativeInfinity;
            var inset = agent.PlacementClearanceRadius + LivingTrafficProfile.BoundaryInsetPadding;
            var boundaryClearance = FindNearestInsetBoundary(
                boundary,
                predictedAgentPosition,
                inset,
                out _);
            return new ThreatCandidateEvaluation(
                boundaryClearance >= 0f,
                worstThreatClearance,
                boundaryClearance,
                Vector3.Dot(candidate, motorForward));
        }

        private static bool IsBetterThreatCandidate(
            ThreatCandidateEvaluation candidate,
            ThreatCandidateEvaluation current)
        {
            if (candidate.BoundaryFeasible != current.BoundaryFeasible)
                return candidate.BoundaryFeasible;
            if (!candidate.BoundaryFeasible)
            {
                if (candidate.BoundaryClearance > current.BoundaryClearance + ThreatScoreEpsilon)
                    return true;
                if (candidate.BoundaryClearance + ThreatScoreEpsilon < current.BoundaryClearance)
                    return false;
            }
            if (candidate.WorstThreatClearance > current.WorstThreatClearance + ThreatScoreEpsilon)
                return true;
            if (candidate.WorstThreatClearance + ThreatScoreEpsilon < current.WorstThreatClearance)
                return false;
            // Once both routes remain inside the arena and are equally safe, finish
            // the existing turn instead of repeatedly turning toward extra empty space.
            if (candidate.ForwardAlignment > current.ForwardAlignment + ThreatScoreEpsilon)
                return true;
            if (candidate.ForwardAlignment + ThreatScoreEpsilon < current.ForwardAlignment)
                return false;
            if (candidate.BoundaryClearance > current.BoundaryClearance + ThreatScoreEpsilon)
                return true;
            if (candidate.BoundaryClearance + ThreatScoreEpsilon < current.BoundaryClearance)
                return false;
            return false;
        }

        private static float MinimumRelativeDistance(Vector3 start, Vector3 end)
        {
            var segment = end - start;
            var fraction = segment.sqrMagnitude > MinimumPlanarMagnitudeSquared
                ? Mathf.Clamp01(-Vector3.Dot(start, segment) / segment.sqrMagnitude)
                : 0f;
            return (start + segment * fraction).magnitude;
        }

        private Vector3 ApplyBoundarySteering(
            LivingTrafficAgent agent,
            ConvexArenaBoundary boundary,
            ref Vector3 desiredHeading,
            ref float speed)
        {
            // Saved road routes supply their own forward intent. Arena-edge
            // roaming treats both sides of a narrow street as hazards and turns
            // drivers across their lane. Physical hull/boundary constraints and
            // obstacle/contact handling still run for these agents.
            if (grandDistrictsRoster) return Vector3.zero;
            var inset = agent.PlacementClearanceRadius + LivingTrafficProfile.BoundaryInsetPadding;
            var position = agent.Body.position;
            var velocity = Planar(agent.Body.linearVelocity);
            var planarSpeed = velocity.magnitude;
            var stoppingDistance = planarSpeed * planarSpeed /
                                   (2f * Mathf.Max(0.01f, agent.Profile.MaximumAcceleration));
            var steeringDistance = Mathf.Max(
                LivingTrafficProfile.BoundarySteeringDistance,
                stoppingDistance + planarSpeed * BoundaryMomentumPredictionSeconds + 0.5f);
            if (agent.Role == LivingTrafficRole.Vehicle)
            {
                var turningRadius = agent.MotionRig.WheelbaseMetres /
                    Mathf.Tan(LivingTrafficProfile.VehicleMaximumFrontSteerDegrees * Mathf.Deg2Rad);
                steeringDistance = Mathf.Max(steeringDistance,
                    turningRadius + stoppingDistance + planarSpeed * BoundaryMomentumPredictionSeconds + 0.75f);
                // Begin boundary intent using the same complete quarter-turn
                // horizon as course probes, including alignment and obstacle lookahead.
                var footprint = ReadFootprint(agent.CoordinatorOrder);
                var forward = agent.MotionRig.WorldPlanarForward(footprint.Rotation);
                steeringDistance = Mathf.Max(steeringDistance,
                    VehicleCoursePlanningDistance(agent, footprint, Vector3.Cross(Vector3.up, forward),
                        agent.Profile.ObstacleLookahead));
            }
            var predictedPosition = position + velocity * BoundaryMomentumPredictionSeconds;
            var inwardBlend = Vector3.zero;
            var closestTangent = Vector3.zero;
            var closestInward = Vector3.forward;
            var closestRiskDistance = float.PositiveInfinity;
            var maximumStrength = 0f;
            var constrainedEdgeCount = 0;
            var vertices = boundary.Vertices;

            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex];
                var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edgeX = b.X - a.X;
                var edgeZ = b.Y - a.Y;
                var edgeLength = Mathf.Sqrt(edgeX * edgeX + edgeZ * edgeZ);
                if (edgeLength <= 0.00001f) continue;

                var tangent = new Vector3(edgeX / edgeLength, 0f, edgeZ / edgeLength);
                var inward = new Vector3(-tangent.z, 0f, tangent.x);
                var currentDistance = Vector3.Dot(position - new Vector3(a.X, position.y, a.Y), inward) - inset;
                var predictedDistance =
                    Vector3.Dot(predictedPosition - new Vector3(a.X, predictedPosition.y, a.Y), inward) - inset;
                var riskDistance = Mathf.Min(currentDistance, predictedDistance);
                if (riskDistance >= steeringDistance) continue;
                if (currentDistance > 0.05f && Vector3.Dot(desiredHeading, inward) >= 0.25f &&
                    Vector3.Dot(velocity, inward) >= 0f) continue;

                var strength = Mathf.Clamp01((steeringDistance - riskDistance) / steeringDistance);
                if (predictedDistance <= 0f || currentDistance <= 0f) strength = 1f;
                var outwardDemand = Mathf.Max(0f, -Vector3.Dot(desiredHeading, inward));
                inwardBlend += inward * strength * Mathf.Lerp(0.75f, 2.35f, outwardDemand);
                maximumStrength = Mathf.Max(maximumStrength, strength);
                constrainedEdgeCount++;
                if (riskDistance >= closestRiskDistance) continue;
                closestRiskDistance = riskDistance;
                closestTangent = tangent;
                closestInward = inward;
            }

            if (constrainedEdgeCount == 0) return Vector3.zero;
            var inwardSolution = NormalizePlanar(inwardBlend, closestInward);
            var targetSolution = inwardSolution;
            if (constrainedEdgeCount == 1 && closestTangent.sqrMagnitude > MinimumPlanarMagnitudeSquared)
            {
                var reference = desiredHeading;
                if (velocity.sqrMagnitude > 0.04f) reference += velocity.normalized * 0.5f;
                if (Mathf.Abs(Vector3.Dot(reference, closestTangent)) <= 0.05f)
                {
                    var stableSign = (agent.StableSeed & 1u) == 0u ? -1f : 1f;
                    closestTangent *= stableSign;
                }
                else if (Vector3.Dot(reference, closestTangent) < 0f)
                {
                    closestTangent = -closestTangent;
                }
                targetSolution = NormalizePlanar(
                    closestTangent * (1f - maximumStrength * 0.55f) +
                    inwardSolution * (0.35f + maximumStrength),
                    inwardSolution);
            }

            desiredHeading = NormalizePlanar(
                desiredHeading * (1f - maximumStrength) + targetSolution * maximumStrength,
                targetSolution);
            speed *= Mathf.Lerp(1f, BoundaryMinimumSpeedScale, maximumStrength);
            return agent.Role == LivingTrafficRole.Vehicle ? inwardSolution : Vector3.zero;
        }

        private ObstacleProbeResult ProbeObstacles(
            LivingTrafficAgent agent, int index, Vector3 heading, float targetSpeed,
            ConvexArenaBoundary boundary, Vector3 boundaryInward)
        {
            var forward = NormalizePlanar(agent.MotorForward, heading);
            heading = NormalizePlanar(heading, forward);
            var requestedHeading = heading;
            var footprint = ReadFootprint(index);
            var measuredSpeed = Planar(agent.Body.linearVelocity).magnitude;
            var brakingDistance = measuredSpeed * measuredSpeed /
                                  (2f * Mathf.Max(0.01f, agent.Profile.MaximumAcceleration)) +
                                  measuredSpeed * DecisionIntervalSeconds + 0.15f;
            var minimumCourseDistance = Mathf.Max(agent.Profile.ObstacleLookahead, brakingDistance + 0.7f);
            var exploratoryLookahead = minimumCourseDistance;
            if (agent.Role == LivingTrafficRole.Vehicle)
            {
                // Preserve the existing local exit families independently of the
                // complete course's body/stopping tail after heading alignment.
                exploratoryLookahead = Mathf.Max(exploratoryLookahead, VehicleTurnPlanningDistance(agent, footprint));
                heading = NormalizePlanar(Vector3.RotateTowards(forward, heading,
                    MaximumProbeTurnDegrees * Mathf.Deg2Rad, 0f), forward);
            }

            var recoveryRequested = agent.VehicleRecoveryRequested;
            var mayRetainVehicleCourse = agent.Role == LivingTrafficRole.Vehicle &&
                !wasFleeing[index] && !queueApproaches[index].Active &&
                queueReceiverOwners[index] < 0 && !recoveryRequested;
            if (!mayRetainVehicleCourse) vehicleBypassCourseActive[index] = false;
            if (vehicleBypassCourseActive[index])
            {
                var course = vehicleBypassCourseHeadings[index];
                // Keep the accepted world heading, not MotorForward +/- a fan angle.
                // Recheck the entire current body and full planning horizon against
                // every solid and the boundary on every decision.
                var courseAdmissible = IsVehicleBoundaryCourseAdmissible(agent, footprint, course, boundary);
                var courseRequiredDistance = VehicleCoursePlanningDistance(agent, footprint, course, minimumCourseDistance);
                var clearance = ProbeVehicleManeuverArc(agent, footprint, forward, course,
                    courseRequiredDistance, boundary, out _, out var courseBlocker, out _);
                if (courseAdmissible && clearance >= courseRequiredDistance - 0.001f)
                {
                    if (Vector3.Dot(forward, course) >= 0.999f)
                    {
                        vehicleBypassCourseActive[index] = false;
                        bypassSides[index] = 0;
                        bypassClearSeconds[index] = 0f;
                        AdoptCruiseHeading(index, course, Time.fixedTime);
                    }
                    return new ObstacleProbeResult(course, 1f, 1f, false, true);
                }
                var livingBlocker = courseBlocker != null
                    ? courseBlocker.GetComponentInParent<LivingTrafficAgent>() : null;
                if (courseAdmissible && !vehicleManeuvers[index].Active && livingBlocker != null && livingBlocker != agent &&
                    livingBlocker.IsMotorEligible && courseBlocker.attachedRigidbody == livingBlocker.Body &&
                    !livingBlocker.CollectibleBody.IsAnchoredWhileGrounded &&
                    (livingBlocker.Body.constraints & (RigidbodyConstraints.FreezePositionX |
                        RigidbodyConstraints.FreezePositionZ)) == RigidbodyConstraints.None &&
                    !HasFailedVehicleManeuver(index))
                {
                    // Retain only the ordinary intent, not a full-clear remainder.
                    // Wait at this pose for a full recheck; never drive an unchecked tail.
                    // Failed-pocket control suppresses ordinary stuck demand, so it
                    // must use the existing search/memory path instead of waiting here.
                    // With no such control, real stall requests recovery as before.
                    return new ObstacleProbeResult(course, 1f, 0f, true, true);
                }
                vehicleBypassCourseActive[index] = false;
            }

            var desiredRequiredDistance = agent.Role == LivingTrafficRole.Vehicle
                ? VehicleCoursePlanningDistance(agent, footprint, heading, minimumCourseDistance) : exploratoryLookahead;
            var desiredClearance = ProbeArcClearanceDetailed(agent, footprint, heading, desiredRequiredDistance,
                false, boundary, false, out var desiredBlocker, out _, out _);
            var desiredAdmissible = IsVehicleBoundaryCourseAdmissible(agent, footprint, heading, boundary) &&
                                    !RepeatsFailedPersonCourse(agent, index, heading, desiredClearance, desiredRequiredDistance, desiredBlocker);
            // Geometric clearance and terminal boundary intent are separate checks.
            var directClear = desiredAdmissible && desiredClearance >= desiredRequiredDistance - 0.001f;
            var preferBoundaryInward = agent.Role == LivingTrafficRole.Vehicle && !directClear &&
                boundaryInward.sqrMagnitude > MinimumPlanarMagnitudeSquared;
            var stableSide = (LivingTrafficAgent.MixHash(agent.StableSeed,
                unchecked((uint)agent.Generation), 0x510e527fu, 0x1f83d9abu) & 1u) == 0u ? -1 : 1;
            var preferredSide = bypassSides[index] == 0 ? stableSide : bypassSides[index];
            if (directClear && mayRetainVehicleCourse &&
                boundaryInward.sqrMagnitude > MinimumPlanarMagnitudeSquared &&
                Vector3.Dot(forward, boundaryInward) < -0.001f)
            {
                // A clear outward course can consume the remaining turn room.
                // Retain a complete tangent/inward course while one is still feasible.
                var foundBoundaryCourse = false;
                var boundaryCourse = forward;
                var boundaryCourseDot = float.NegativeInfinity;
                var boundaryCourseScore = float.NegativeInfinity;
                var boundaryCourseSide = 0;
                for (var option = 0; option < VehicleManeuverHeadingCount; option++)
                {
                    var candidate = VehicleFanHeading(forward, option, preferredSide);
                    if (!IsVehicleBoundaryCourseAdmissible(agent, footprint, candidate, boundary)) continue;
                    var inwardDot = Vector3.Dot(candidate, boundaryInward);
                    if (inwardDot < -0.001f ||
                        foundBoundaryCourse && inwardDot < boundaryCourseDot - 0.001f) continue;
                    var requiredDistance = VehicleCoursePlanningDistance(agent, footprint, candidate, minimumCourseDistance);
                    var side = option == 0 ? 0 : (option % 2 == 1 ? preferredSide : -preferredSide);
                    // A complete-clear score is an upper bound, so a tied/lower
                    // candidate cannot improve the result and needs no extra sweep.
                    if (foundBoundaryCourse && Mathf.Abs(inwardDot - boundaryCourseDot) <= 0.001f &&
                        ScoreArc(candidate, heading, requiredDistance, requiredDistance, side, preferredSide) <=
                        boundaryCourseScore + 0.001f) continue;
                    var clearance = ProbeVehicleManeuverArc(agent, footprint, forward, candidate, requiredDistance,
                        boundary, out _, out _, out _);
                    if (clearance < requiredDistance - 0.001f) continue;
                    var score = ScoreArc(candidate, heading, clearance, requiredDistance, side, preferredSide);
                    if (foundBoundaryCourse && Mathf.Abs(inwardDot - boundaryCourseDot) <= 0.001f &&
                        score <= boundaryCourseScore + 0.001f) continue;
                    foundBoundaryCourse = true;
                    boundaryCourse = candidate;
                    boundaryCourseDot = inwardDot;
                    boundaryCourseScore = score;
                    boundaryCourseSide = side;
                }
                if (foundBoundaryCourse)
                {
                    vehicleBypassCourseActive[index] = true;
                    vehicleBypassCourseHeadings[index] = boundaryCourse;
                    bypassSides[index] = boundaryCourseSide;
                    bypassClearSeconds[index] = 0f;
                    return new ObstacleProbeResult(boundaryCourse, 1f, 1f, false, true);
                }
            }
            if (directClear && mayRetainVehicleCourse &&
                Vector3.Dot(forward, heading) >= 0.999f &&
                !HasFailedVehicleManeuver(index) &&
                VehicleSearchIsDue(index, Time.fixedTime))
            {
                // A short straight tail can be clear after the last complete turn
                // has begun to disappear. Check the existing geometric H90 before
                // taking the direct-clear shortcut, using the shared search budget.
                nextVehicleManeuverSearchAt[index] = Time.fixedTime + 0.4f;
                var anticipatoryDistance = VehicleCoursePlanningDistance(agent, footprint,
                    Vector3.Cross(Vector3.up, forward), minimumCourseDistance);
                var forwardClearance = ProbeVehicleManeuverArc(agent, footprint, forward, heading,
                    anticipatoryDistance, boundary, out _, out var forwardBlocker, out _);
                // A dynamic peer is current solid geometry, not an immovable wall.
                // Boundary/capacity failures with no named collider do not trigger
                // this optional scan; their existing decision paths remain in charge.
                if (forwardClearance < anticipatoryDistance - 0.001f && forwardBlocker != null &&
                    !IsNudgeableLightProp(forwardBlocker, agent.Body))
                {
                    var selectedCourse = heading;
                    // The distant straight course failed. It is not a certified
                    // incumbent; rank only the alternatives that pass their full arc.
                    var selectedScore = float.NegativeInfinity;
                    var selectedSide = 0;
                    for (var option = 1; option < VehicleManeuverHeadingCount; option++)
                    {
                        var candidate = VehicleFanHeading(forward, option, preferredSide);
                        var side = option % 2 == 1 ? preferredSide : -preferredSide;
                        // A full-clear score is an upper bound. Reuse the current
                        // score; never rank a partial longer sweep as a safe route.
                        var score = ScoreArc(candidate, heading, 1f, 1f, side, preferredSide);
                        if (score <= selectedScore + 0.001f ||
                            !IsVehicleBoundaryCourseAdmissible(agent, footprint, candidate, boundary)) continue;
                        var requiredDistance = VehicleCoursePlanningDistance(agent, footprint,
                            candidate, minimumCourseDistance);
                        var clearance = ProbeVehicleManeuverArc(agent, footprint, forward, candidate,
                            requiredDistance, boundary, out _, out _, out _);
                        if (clearance < requiredDistance - 0.001f) continue;
                        selectedCourse = candidate;
                        selectedScore = score;
                        selectedSide = side;
                    }
                    if (selectedSide != 0)
                    {
                        vehicleBypassCourseActive[index] = true;
                        vehicleBypassCourseHeadings[index] = selectedCourse;
                        bypassSides[index] = selectedSide;
                        bypassClearSeconds[index] = 0f;
                        return new ObstacleProbeResult(selectedCourse, 1f, 1f, false, true);
                    }
                }
            }
            if (directClear && !recoveryRequested)
            {
                bypassClearSeconds[index] += DecisionIntervalSeconds;
                if (bypassSides[index] == 0 || bypassClearSeconds[index] >= BypassReleaseSeconds)
                {
                    bypassSides[index] = 0;
                    return Vector3.Dot(requestedHeading, heading) < 0.999f
                        ? new ObstacleProbeResult(heading, 1f, 1f, false) : default;
                }
            }
            else bypassClearSeconds[index] = 0f;

            var basis = agent.Role == LivingTrafficRole.Vehicle ? forward : heading;
            var bestHeading = heading;
            var bestClearance = desiredClearance;
            var bestRequiredDistance = desiredRequiredDistance;
            var bestAdmissible = desiredAdmissible;
            var bestScore = desiredAdmissible
                ? ScoreArc(heading, heading, desiredClearance, bestRequiredDistance,
                    Mathf.Sign(Vector3.SignedAngle(basis, heading, Vector3.up)), preferredSide)
                : float.NegativeInfinity;
            var bestSide = Mathf.Abs(Vector3.SignedAngle(basis, heading, Vector3.up)) < 5f
                ? 0 : (int)Mathf.Sign(Vector3.SignedAngle(basis, heading, Vector3.up));
            if (bypassSides[index] != 0 && bestSide == -bypassSides[index])
                bestScore -= 2f * BypassSwitchAdvantageMetres / bestRequiredDistance;

            // Compare complete swept footprints, including the body's turn. A wide
            // vehicle's nose/side cannot pass merely because a centre sphere is clear.
            var candidateCount = agent.Role == LivingTrafficRole.Person ? 80 : VehicleManeuverHeadingCount;
            var liveCandidateCount = agent.Role == LivingTrafficRole.Person ? 13 : 3;
            var extraCount = candidateCount - liveCandidateCount;
            var fanPhase = (vehicleSearchPhase + index) % 4;
            var extraStart = extraCount * fanPhase / 4;
            var extraEnd = extraCount * (fanPhase + 1) / 4;
            // The requested/retained course and ordinary immediate fan remain
            // live every pass. Continue the fine/wide fallback in four bounded
            // groups; no cached score or physical clearance crosses a pass.
            for (var candidateStep = 0; candidateStep < liveCandidateCount + extraEnd - extraStart; candidateStep++)
            {
                var candidateIndex = candidateStep < liveCandidateCount ? candidateStep : candidateStep + extraStart;
                // When the ordinary fan has only a partial step, also search its
                // gaps for a complete course. A short usable step may end in a pocket;
                // every fallback still uses the complete swept-body certificate.
                if (agent.Role == LivingTrafficRole.Person && candidateIndex >= 13 &&
                    (pairSpeedScale[index] <= 0f || bestAdmissible &&
                     bestClearance >= bestRequiredDistance - 0.001f)) break;
                var side = candidateIndex == 0 ? 0 : (candidateIndex % 2 == 1 ? preferredSide : -preferredSide);
                var angle = agent.Role == LivingTrafficRole.Vehicle
                    ? candidateIndex <= 2 ? 10f : candidateIndex <= 4 ? 20f :
                        candidateIndex <= 6 ? ProbeSideAngleDegrees : candidateIndex <= 8 ? MaximumProbeTurnDegrees :
                        candidateIndex <= 10 ? 90f : candidateIndex <= 12 ? 125f : 179f
                    : candidateIndex <= 2 ? ProbeSideAngleDegrees :
                        candidateIndex <= 4 ? MaximumProbeTurnDegrees : candidateIndex <= 6 ? 125f : 180f;
                var candidate = side == 0 ? basis : Quaternion.AngleAxis(side * angle, Vector3.up) * basis;
                if (agent.Role == LivingTrafficRole.Person && candidateIndex >= 8)
                {
                    // A blocked desired course can differ from the body's facing.
                    // Preserve the existing fan, and also test the actual forward
                    // step and small turns that can leave a constrained contact.
                    var localOption = candidateIndex - 8;
                    var localAngle = localOption == 0 ? 0f :
                        (localOption % 2 == 1 ? preferredSide : -preferredSide) *
                        (localOption <= 2 ? 5f : 10f);
                    if (candidateIndex >= 13)
                    {
                        var fineOption = candidateIndex - 13;
                        localAngle = (fineOption % 2 == 0 ? preferredSide : -preferredSide) *
                            (15f + (fineOption / 2) * 5f);
                        if (localAngle > 180f) localAngle -= 360f;
                        if (localAngle < -180f) localAngle += 360f;
                    }
                    candidate = Quaternion.AngleAxis(localAngle, Vector3.up) * forward;
                    var relativeAngle = Vector3.SignedAngle(basis, candidate, Vector3.up);
                    side = Mathf.Abs(relativeAngle) < 5f ? 0 : (int)Mathf.Sign(relativeAngle);
                }
                if (!IsVehicleBoundaryCourseAdmissible(agent, footprint, candidate, boundary)) continue;
                var candidateRequiredDistance = agent.Role == LivingTrafficRole.Vehicle
                    ? VehicleCoursePlanningDistance(agent, footprint, candidate, minimumCourseDistance) : exploratoryLookahead;
                var bestClear = bestAdmissible && bestClearance >= bestRequiredDistance - 0.001f;
                var inwardAdvantageUpperBound = preferBoundaryInward
                    ? Vector3.Dot(candidate - bestHeading, boundaryInward) : 0f;
                // Full clearance bounds the score, but inward progress outranks it
                // near the boundary. Skip only a candidate that cannot win either.
                if (UsesExtendedDowntownManeuvers && agent.Role == LivingTrafficRole.Vehicle && bestClear &&
                    (preferBoundaryInward && inwardAdvantageUpperBound < -0.001f ||
                     (!preferBoundaryInward || Mathf.Abs(inwardAdvantageUpperBound) <= 0.001f) &&
                     ScoreArc(candidate, heading, 1f, 1f, side, preferredSide) <= bestScore + 0.001f))
                    continue;
                var clearance = ProbeArcClearanceDetailed(agent, footprint, candidate, candidateRequiredDistance,
                    false, boundary, false, out var candidateBlocker, out _, out _);
                if (RepeatsFailedPersonCourse(agent, index, candidate, clearance, candidateRequiredDistance, candidateBlocker)) continue;
                var score = ScoreArc(candidate, heading, clearance, candidateRequiredDistance, side, preferredSide);
                var candidateClear = clearance >= candidateRequiredDistance - 0.001f;
                // A continuity bonus must not select a stationary course over a
                // physically usable one. Use the same braking bound as the command;
                // this changes ranking only, never the probe or its clearance.
                var preferUsablePersonCourse = false;
                if (agent.Role == LivingTrafficRole.Person)
                {
                    var bestUsable = bestAdmissible && PersonCourseCanAdvance(agent, bestClearance,
                        bestRequiredDistance, targetSpeed);
                    var candidateUsable = PersonCourseCanAdvance(agent, clearance,
                        candidateRequiredDistance, targetSpeed);
                    if (bestUsable && !candidateUsable) continue;
                    preferUsablePersonCourse = candidateUsable && !bestUsable;
                    if (bestUsable && candidateUsable && !bestClear && !candidateClear)
                    {
                        // A partial opening is not an escape. Take an already safe
                        // forward step before turning toward a longer blind pocket;
                        // clearance ranking alone chained near-U-turns without travel.
                        // Fully clear routes still take priority over every partial.
                        var candidateTurn = Vector3.Angle(forward, candidate);
                        var bestTurn = Vector3.Angle(forward, bestHeading);
                        if (candidateTurn > bestTurn + 2f) continue;
                        if (candidateTurn < bestTurn - 2f) preferUsablePersonCourse = true;
                    }
                }
                // Keep an established bypass side until the other side has a material
                // clearance advantage. Small hit-distance fluctuations cannot reverse it.
                if (!preferUsablePersonCourse && bestAdmissible && !candidateClear && bypassSides[index] != 0 && side == -bypassSides[index] &&
                    clearance < bestClearance + BypassSwitchAdvantageMetres &&
                    bestClearance > BlockedClearanceMetres) continue;
                if (!candidateClear && bestClear) continue;
                if (!preferUsablePersonCourse && candidateClear == bestClear)
                {
                    if (preferBoundaryInward && candidateClear)
                    {
                        // Among complete clear courses, favour turning away from the
                        // constrained boundary before continuity with the blocked intent.
                        var inwardAdvantage = Vector3.Dot(candidate - bestHeading, boundaryInward);
                        if (inwardAdvantage < -0.001f) continue;
                        if (Mathf.Abs(inwardAdvantage) <= 0.001f && score <= bestScore + 0.001f) continue;
                    }
                    else if (score <= bestScore + 0.001f) continue;
                }
                bestHeading = candidate;
                bestAdmissible = true;
                bestClearance = clearance;
                bestRequiredDistance = candidateRequiredDistance;
                bestScore = score;
                bestSide = side;
            }

            if (agent.Role == LivingTrafficRole.Vehicle &&
                (recoveryRequested || !bestAdmissible || bestClearance < bestRequiredDistance - 0.001f) &&
                !queueApproaches[index].Active && queueReceiverOwners[index] < 0 &&
                VehicleSearchIsDue(index, Time.fixedTime))
            {
                // Both exit families share the existing search budget. A failed
                // forward certificate must not bypass the rear-search throttle.
                nextVehicleManeuverSearchAt[index] = Time.fixedTime + 0.4f;
                // Prefer the current intended course, including boundary steering,
                // while a rotating alternative covers every existing fan heading.
                // Both checks share the rear search's admission timer.
                var exitDistanceCount = VehicleExitPlanningDistanceCount(agent, exploratoryLookahead);
                // Check bounded distances for one forward heading before rotating
                // to the next. A failed staged pass advances this shared cursor by
                // 18, so an uninterrupted search covers the straight distances first.
                var forwardSearchRound = (vehicleManeuverSearchCursors[index] %
                    VehicleManeuverSearchCombinations(agent, exploratoryLookahead)) / VehicleManeuverSearchAttempts;
                var forwardHeadingOption = forwardSearchRound / exitDistanceCount % VehicleManeuverHeadingCount;
                var forwardExitHeading = VehicleFanHeading(forward, forwardHeadingOption, preferredSide);
                var distanceOption = forwardSearchRound % exitDistanceCount;
                var exitDistance = VehicleExitPlanningDistance(agent, exploratoryLookahead, distanceOption);
                // Only M16's extra primary family freezes after a failure. Ordinary
                // steering and its full-course discovery above remain live.
                var primaryHeading = HasFailedVehicleManeuver(index) ? failedVehiclePrimaryHeadings[index] : heading;
                if (TrySelectForwardVehicleExit(agent, index, footprint, primaryHeading, preferredSide,
                        exitDistance, boundary, VehicleManeuverPrimaryFamilyOffset + distanceOption, primaryHeading))
                    return new ObstacleProbeResult(primaryHeading, 1f, 0f, true);
                if (Vector3.Dot(primaryHeading, forwardExitHeading) < 0.999f &&
                    TrySelectForwardVehicleExit(agent, index, footprint, forwardExitHeading, preferredSide,
                        exitDistance, boundary, VehicleManeuverScheduledFamilyOffset + distanceOption * 15 +
                            CanonicalVehicleFanOption(forwardHeadingOption, preferredSide), primaryHeading))
                    return new ObstacleProbeResult(forwardExitHeading, 1f, 0f, true);
                if (TrySelectStagedVehicleBypass(agent, index, footprint, preferredSide, exploratoryLookahead, boundary,
                    primaryHeading, out var stagedHeading, out var stagedSide))
                {
                    // Preserve the verified exit direction while bounded recovery
                    // creates the required turn room, instead of entering a dead end.
                    bypassSides[index] = stagedSide;
                    bypassClearSeconds[index] = 0f;
                    return new ObstacleProbeResult(stagedHeading, 1f, 0f, true);
                }
            }
            // A pending recovery request restricts reverse admission, not ordinary
            // forward motion. Keep the swept-footprint braking limit below so a
            // newly opened gap can release a queue while the search continues.
            // Keep the turn room while the bounded complete-route search runs.
            // Advancing along a truncated arc spends the only space from which a
            // certified exit can still be reached, then strands the car at the bumper.
            var blocked = !bestAdmissible || bestClearance <= BlockedClearanceMetres ||
                agent.Role == LivingTrafficRole.Vehicle && bestClearance < bestRequiredDistance - 0.001f;
            if (!directClear && bestSide != 0) bypassSides[index] = bestSide;
            var availableDistance = Mathf.Max(0f, bestClearance - ObstacleBrakingReserve(agent));
            var safeSpeed = Mathf.Sqrt(2f * agent.Profile.MaximumAcceleration * availableDistance);
            safeSpeed = Mathf.Max(0f, safeSpeed - agent.Profile.MaximumAcceleration * DecisionIntervalSeconds);
            var speedScale = bestClearance >= bestRequiredDistance - 0.001f
                ? 1f : Mathf.Clamp01(safeSpeed / Mathf.Max(0.01f, targetSpeed));
            var retainedVehicleCourse = mayRetainVehicleCourse && !blocked &&
                Vector3.Dot(forward, bestHeading) < 0.999f &&
                ProbeVehicleManeuverArc(agent, footprint, forward, bestHeading, bestRequiredDistance,
                    boundary, out _, out _, out _) >= bestRequiredDistance - 0.001f;
            if (retainedVehicleCourse)
            {
                vehicleBypassCourseActive[index] = true;
                vehicleBypassCourseHeadings[index] = bestHeading;
            }
            return new ObstacleProbeResult(bestHeading, 1f, blocked ? 0f : speedScale, blocked,
                retainedVehicleCourse);
        }

        private static float ObstacleBrakingReserve(LivingTrafficAgent agent)
        {
            if (agent.Role != LivingTrafficRole.Person || agent.FootprintCollider == null) return 0.12f;
            // A partial straight course must leave room to change facing at its
            // end. Otherwise it spends the corner clearance and brakes in a pocket
            // from which the full authored body can no longer turn away.
            var physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(agent.FootprintCollider), agent.Body);
            var radius = 0f;
            for (var corner = 0; corner < 8; corner++)
                radius = Mathf.Max(radius, Planar(PersonPivotCorner(physical, agent.Body.position, corner)).magnitude);
            var minimumSide = Mathf.Min(physical.HalfExtents.x, physical.HalfExtents.z);
            return 0.12f + Mathf.Max(0f, radius - minimumSide);
        }

        private static bool PersonCourseCanAdvance(LivingTrafficAgent agent, float clearance,
            float requiredDistance, float targetSpeed)
        {
            if (clearance <= BlockedClearanceMetres) return false;
            var safeSpeed = Mathf.Sqrt(2f * agent.Profile.MaximumAcceleration * Mathf.Max(0f, clearance - ObstacleBrakingReserve(agent)));
            safeSpeed = Mathf.Max(0f, safeSpeed - agent.Profile.MaximumAcceleration * DecisionIntervalSeconds);
            var commandSpeed = clearance >= requiredDistance - 0.001f ? targetSpeed : Mathf.Min(targetSpeed, safeSpeed);
            return commandSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold;
        }

        private enum VehicleManeuverPhase { None, WaitingForReverse, Reversing, Braking, Forward, Completed, Cancelled }

        private struct VehicleManeuver
        {
            public bool Active, ArrivalObserved;
            public VehicleManeuverPhase Phase;
            public int Generation, Side, ReverseSteerSign, ReverseAttempts, FailureReason;
            public int RouteBaseKey, RouteKey;
            public Vector3 SearchPrimaryHeading;
            public Vector3 Origin, RearEndpoint, ExitEndpoint, ExitHeading, ContinuationHeading;
            public Quaternion RearRotation;
            public float StartedAt, FinishedAt, RearDistance, ReverseTravel, ForwardHorizon;
            public float BestExitDistance, LastProgressAt, RearDistanceBeforeBurst;
            public Collider InitialBlocker;
        }

        private struct FailedVehicleManeuver
        {
            public bool Active, HadBlocker;
            public Vector3 Pocket, RearEndpoint, ExitEndpoint, ExitHeading, ContinuationHeading;
            public Vector3 BlockerPosition, BlockerScale, BlockerBoundsSize;
            public Quaternion RearRotation, BlockerRotation;
            public int BlockerInstanceId;
            public Collider Blocker
            {
                get => BlockerInstanceId != 0 ? Resources.InstanceIDToObject(BlockerInstanceId) as Collider : null;
                set => BlockerInstanceId = value != null ? value.GetInstanceID() : 0;
            }
            public int BlockerGeneration, Generation, FailureReason;
        }

        // Observation only: the caller may record this value, never drive a phase.
        public bool TryGetVehicleManeuver(int order, out int phase, out Vector3 rearTarget,
            out Vector3 exitTarget, out Vector3 exitHeading, out int reverseAttempts,
            out float rearRemaining, out float spatialProgress, out float elapsed, out int failureReason)
        {
            InitializeIfNeeded();
            if (order < 0 || order >= orderedAgents.Length) throw new ArgumentOutOfRangeException(nameof(order));
            var plan = vehicleManeuvers[order];
            phase = (int)plan.Phase;
            rearTarget = plan.RearEndpoint;
            exitTarget = plan.ExitEndpoint;
            exitHeading = plan.ExitHeading;
            reverseAttempts = plan.ReverseAttempts;
            var hasPlan = plan.Phase != VehicleManeuverPhase.None;
            rearRemaining = hasPlan ? Planar(ReadFootprint(order).Centre - plan.RearEndpoint).magnitude : 0f;
            spatialProgress = hasPlan ? Planar(orderedAgents[order].Body.position - plan.Origin).magnitude : 0f;
            elapsed = hasPlan ? Mathf.Max(0f, (plan.Active ? Time.fixedTime : plan.FinishedAt) - plan.StartedAt) : 0f;
            failureReason = plan.FailureReason;
            return plan.Active;
        }

        private float VehicleManeuverDurationLimit(VehicleManeuver plan) =>
            VehicleManeuverMaximumSeconds * (UsesExtendedDowntownManeuvers &&
                plan.RearDistance > LivingTrafficProfile.VehicleRearClearanceDistance * 2f ? 2f : 1f);

        private bool AdvanceVehicleManeuver(int index, float now, ConvexArenaBoundary boundary)
        {
            var agent = orderedAgents[index];
            if (agent.Role != LivingTrafficRole.Vehicle) return false;
            ref var plan = ref vehicleManeuvers[index];
            var failedInPocket = HasFailedVehicleManeuver(index);
            agent.SetVehicleManeuverControl(plan.Active || failedInPocket);
            if (!plan.Active) return false;
            if (!agent.IsMotorEligible || plan.Generation != agent.Generation)
            {
                ClearVehicleManeuver(index);
                return false;
            }
            var extendedRear = UsesExtendedDowntownManeuvers &&
                plan.RearDistance > LivingTrafficProfile.VehicleRearClearanceDistance * 2f;
            // A fixed pose reached the exit before the deadline. Complete that
            // observed arrival at this decision, still checking the actual continuation.
            if (!plan.ArrivalObserved && now - plan.StartedAt >= VehicleManeuverDurationLimit(plan))
                return CancelVehicleManeuver(index, now, 1, null);

            var footprint = ReadFootprint(index);
            var speed = Planar(agent.Body.linearVelocity).magnitude;
            agent.SetBlockedByObstacle(true);
            agent.SetVehicleManeuverDecision(plan.ExitHeading, 0f);
            if (plan.Phase == VehicleManeuverPhase.Reversing)
            {
                if (agent.IsInStuckRecovery) return true;
                plan.ReverseTravel += agent.PlannedReverseTravel;
                var actualRearProgress = plan.RearDistanceBeforeBurst -
                    Planar(footprint.Centre - plan.RearEndpoint).magnitude;
                if (agent.PlannedReverseTravel < VehicleManeuverMinimumRearProgress || actualRearProgress < VehicleManeuverMinimumRearProgress)
                    return CancelVehicleManeuver(index, now, 7, null);
                plan.Phase = VehicleManeuverPhase.Braking;
            }
            if (plan.Phase != VehicleManeuverPhase.Forward)
            {
                // Reverse and forward must not fight each other during the mandatory
                // cooldown or while the body still carries rearward momentum.
                if (speed > LivingTrafficProfile.VehicleStuckProgressSpeed) return true;
                Collider blockedExit = null;
                if (plan.ReverseAttempts > 0 && TryRefreshVehicleManeuverExit(agent, footprint, ref plan,
                    boundary, out blockedExit, out _))
                {
                    plan.Phase = VehicleManeuverPhase.Forward;
                    plan.BestExitDistance = Planar(plan.ExitEndpoint - footprint.Centre).magnitude;
                    plan.LastProgressAt = now;
                }
                else
                {
                    if (now < plan.StartedAt + LivingTrafficProfile.VehicleStuckTriggerSeconds ||
                        now < agent.VehicleRecoveryCooldownUntil) return true;
                    var maximumAttempts = VehicleManeuverMaximumAttempts * (extendedRear ? 2 : 1);
                    if (plan.ReverseAttempts >= maximumAttempts)
                        return CancelVehicleManeuver(index, now, 3, blockedExit);
                    var remaining = Mathf.Max(0f, plan.RearDistance - plan.ReverseTravel);
                    if (remaining < 0.12f)
                        return CancelVehicleManeuver(index, now, 3, blockedExit);
                    var clearance = ProbeVehicleReverseClearance(agent, footprint, agent.MotorForward,
                        remaining, plan.ReverseSteerSign * LivingTrafficProfile.VehicleRecoverySteerDegrees,
                        boundary, overlapHits, probeHits, out var predictedRear, out var blocker, out _, out _);
                    if (clearance < remaining - 0.001f)
                        return CancelVehicleManeuver(index, now, 2, blocker);
                    // Measured travel can disagree with pose after a collision. Do not
                    // continue a nominal arc whose real end has drifted off the plan.
                    if (Planar(predictedRear.Centre - plan.RearEndpoint).magnitude > VehicleManeuverPoseTolerance ||
                        Quaternion.Angle(predictedRear.Rotation, plan.RearRotation) > VehicleManeuverRotationToleranceDegrees)
                        return CancelVehicleManeuver(index, now, 5, null);
                    // Waiting and braking can outlive the original route certificate.
                    // Revalidate the complete exit and continuation before every burst,
                    // including the first; a clear rear leg alone is not an escape.
                    if (!TryProbeVehicleManeuverExit(agent, predictedRear, plan, boundary,
                        out var plannedExitBlocker, out _))
                        return CancelVehicleManeuver(index, now, 3, plannedExitBlocker);
                    if (!agent.TryBeginPlannedVehicleReverse(now, plan.ReverseSteerSign,
                        Mathf.Min(remaining, LivingTrafficProfile.VehicleRearClearanceDistance)))
                        return CancelVehicleManeuver(index, now, 6, null);
                    plan.RearDistanceBeforeBurst = Planar(footprint.Centre - plan.RearEndpoint).magnitude;
                    plan.ReverseAttempts++;
                    plan.Phase = VehicleManeuverPhase.Reversing;
                    return true;
                }
            }

            var distanceToExit = Planar(plan.ExitEndpoint - footprint.Centre).magnitude;
            if (plan.ArrivalObserved || distanceToExit <= VehicleManeuverArrivalDistance)
            {
                if (!TryRefreshVehicleExitContinuation(agent, footprint, ref plan, boundary,
                    out var continuationBlocker, out _))
                    return CancelVehicleManeuver(index, now, 8, continuationBlocker);
                plan.Active = false;
                plan.ArrivalObserved = false;
                plan.Phase = VehicleManeuverPhase.Completed;
                plan.FinishedAt = now;
                agent.SetVehicleManeuverControl(false);
                obstacleBlocked[index] = false;
                blockedClearSeconds[index] = 0f;
                bypassSides[index] = 0;
                wasAvoiding[index] = false;
                // This completed route already establishes the post-escape course.
                // A stale Flee flag must not overwrite it in the ordinary decision
                // below; a currently active threat can still select a fresh escape.
                wasFleeing[index] = false;
                AdoptCruiseHeading(index, plan.ContinuationHeading, now);
                // Transfer the exact certified world course to ordinary retention.
                // Cruise blending and a fresh relative fan must not replace it on
                // the handoff tick; retained-course safety still rechecks every decision.
                vehicleBypassCourseHeadings[index] = plan.ContinuationHeading;
                vehicleBypassCourseActive[index] = true;
                // Resume the ordinary safety decision in this same tick.
                return false;
            }
            if (!TryRefreshVehicleManeuverExit(agent, footprint, ref plan, boundary, out var exitBlocker, out _))
                return CancelVehicleManeuver(index, now, 3, exitBlocker);
            if (distanceToExit < plan.BestExitDistance - 0.05f)
            {
                plan.BestExitDistance = distanceToExit;
                plan.LastProgressAt = now;
            }
            if (now - plan.LastProgressAt > LivingTrafficProfile.VehicleRecoveryCooldownSeconds)
                return CancelVehicleManeuver(index, now, 4, null);
            var targetSpeed = agent.Profile.CruiseSpeed * pairSpeedScale[index];
            var blocked = targetSpeed < LivingTrafficProfile.VehicleStuckCommandSpeedThreshold;
            obstacleBlocked[index] = blocked;
            blockedClearSeconds[index] = 0f;
            agent.SetBlockedByObstacle(blocked);
            // Follow the same retained world heading used to certify the arc.
            // The actual endpoint distance still determines progress and completion.
            agent.SetVehicleManeuverDecision(plan.ExitHeading, blocked ? 0f : targetSpeed);
            return true;
        }

        private bool TryRefreshVehicleManeuverExit(LivingTrafficAgent agent, Footprint footprint,
            ref VehicleManeuver plan, ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point)
        {
            if (!TryBuildVehicleArrivalWindow(agent, footprint, plan.ExitHeading, plan.ForwardHorizon,
                plan.ExitEndpoint, boundary, out var arrivalPose, out var count, out blocker, out point)) return false;
            if (HasVehicleArrivalWindowContinuation(agent, count, plan.ContinuationHeading, boundary,
                out blocker, out point)) return true;
            if (!TrySelectUnfailedVehicleArrivalWindowContinuation(agent, agent.CoordinatorOrder, arrivalPose,
                count, plan.Side, boundary, plan.RouteBaseKey, out var continuation, out var routeKey)) return false;
            plan.ContinuationHeading = continuation;
            plan.RouteKey = routeKey;
            blocker = null;
            point = Vector3.zero;
            return true;
        }

        private bool TryRefreshVehicleExitContinuation(LivingTrafficAgent agent, Footprint arrivalPose,
            ref VehicleManeuver plan, ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point)
        {
            if (HasVehicleExitContinuation(agent, arrivalPose, plan.ContinuationHeading, boundary,
                out blocker, out point)) return true;
            // Keep both retained endpoints and the route to the exit unchanged.
            // Physical drift or a moving obstacle can invalidate its old continuation;
            // admit a replacement only after the same complete physical arc check
            // from the arrival pose predicted from the current body, or the reached exit.
            if (!TrySelectUnfailedVehicleExitContinuation(agent, agent.CoordinatorOrder, arrivalPose,
                plan.Side, boundary, plan.RouteBaseKey, out var continuation, out var routeKey)) return false;
            plan.ContinuationHeading = continuation;
            plan.RouteKey = routeKey;
            blocker = null;
            point = Vector3.zero;
            return true;
        }

        private bool TryProbeVehicleManeuverExit(LivingTrafficAgent agent, Footprint footprint,
            VehicleManeuver plan, ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point)
        {
            return TryBuildVehicleArrivalWindow(agent, footprint, plan.ExitHeading, plan.ForwardHorizon,
                plan.ExitEndpoint, boundary, out _, out var count, out blocker, out point) &&
                HasVehicleArrivalWindowContinuation(agent, count, plan.ContinuationHeading, boundary, out blocker, out point);
        }

        private bool TryProbeVehicleManeuverArrival(LivingTrafficAgent agent, Footprint footprint,
            Vector3 heading, float horizon, Vector3 endpoint, ConvexArenaBoundary boundary,
            out Footprint arrivalPose, out Collider blocker, out Vector3 point)
        {
            var physicalForward = agent.MotionRig.WorldPlanarForward(footprint.Rotation);
            var clearance = ProbeFootprintArcClearanceToHeadingTarget(agent, footprint, physicalForward,
                heading, horizon, boundary, endpoint,
                out arrivalPose, out var reached, out blocker, out point, out _);
            return reached && clearance >= horizon - 0.001f;
        }

        private bool TrySelectForwardVehicleExit(LivingTrafficAgent agent, int index, Footprint footprint,
            Vector3 heading, int preferredSide, float lookahead, ConvexArenaBoundary boundary,
            int routeBaseKey, Vector3 primaryHeading)
        {
            if (queueApproaches[index].Active || queueReceiverOwners[index] >= 0) return false;
            // Retain the endpoint of the physical turning arc, rather than a point
            // projected along its final heading that the arc never actually visits.
            var clearance = ProbeVehicleManeuverArc(agent, footprint, agent.MotorForward,
                heading, lookahead, boundary, out var exitPose, out _, out _);
            if (clearance < lookahead - 0.001f) return false;
            var endpoint = exitPose.Centre;
            var horizon = lookahead * 1.5f;
            // The 10Hz handoff can pass the first predicted arrival pose. Require
            // one continuation across the complete sampled arrival window and tail.
            if (!TryBuildVehicleArrivalWindow(agent, footprint, heading, horizon, endpoint, boundary,
                    out var arrivalPose, out var count, out _, out _) ||
                !TrySelectUnfailedVehicleArrivalWindowContinuation(agent, index, arrivalPose, count,
                    preferredSide, boundary, routeBaseKey, out var continuation, out var routeKey)) return false;
            var now = Time.fixedTime;
            var proposed = new VehicleManeuver
            {
                Active = true, Phase = VehicleManeuverPhase.Forward,
                Generation = agent.Generation, Side = preferredSide,
                RouteBaseKey = routeBaseKey, RouteKey = routeKey, SearchPrimaryHeading = primaryHeading,
                Origin = agent.Body.position, RearEndpoint = footprint.Centre, RearRotation = footprint.Rotation,
                ExitEndpoint = endpoint, ExitHeading = heading, ContinuationHeading = continuation,
                RearDistance = 0f, ForwardHorizon = horizon, StartedAt = now,
                BestExitDistance = Planar(endpoint - footprint.Centre).magnitude, LastProgressAt = now
            };
            // Admission and execution must certify the same arrival band and the
            // same continuation pose. The exact-distance exploratory endpoint alone
            // can pass while the retained-target query rejects this unchanged pose.
            if (!TryProbeVehicleManeuverExit(agent, footprint, proposed, boundary, out _, out _)) return false;
            // A newly cleared forward route must not require rear space. Revisit
            // this certificate after braking, before retaining the stopped pose.
            if (Planar(agent.Body.linearVelocity).magnitude > LivingTrafficProfile.VehicleStuckProgressSpeed)
                return true;
            vehicleManeuvers[index] = proposed;
            agent.SetVehicleManeuverControl(true);
            return true;
        }

        private bool TrySelectStagedVehicleBypass(LivingTrafficAgent agent, int index, Footprint footprint,
            int preferredSide, float lookahead, ConvexArenaBoundary boundary,
            Vector3 primaryHeading, out Vector3 heading, out int side)
        {
            heading = agent.MotorForward;
            side = 0;
            if (queueApproaches[index].Active || queueReceiverOwners[index] >= 0) return false;
            var forward = NormalizePlanar(agent.MotorForward, Vector3.forward);
            var rearKey = -1;
            var rearClear = false;
            var staged = default(Footprint);
            // Include local turns back out of a pocket. Requested course angles do
            // not relax the motor's front-steering or curvature limits. The existing
            // per-decision query budget remains bounded while the cursor covers them.
            const int headingsPerRear = VehicleManeuverHeadingCount;
            const int rearChoicesPerDistance = 3;
            var distanceChoices = VehicleRearDistanceChoices;
            var rearCombinations = VehicleRearCombinations;
            var combinations = VehicleManeuverSearchCombinations(agent, lookahead);
            for (var attempt = 0; attempt < VehicleManeuverSearchAttempts; attempt++)
            {
                // A changed lookahead can shrink the ring; keep both families in
                // its current range without clearing search or failure memory.
                var cursor = vehicleManeuverSearchCursors[index] % combinations;
                vehicleManeuverSearchCursors[index] = (cursor + 1) % combinations;
                var distanceIndex = cursor / (headingsPerRear * rearChoicesPerDistance) % distanceChoices;
                var reverseOption = cursor / headingsPerRear % rearChoicesPerDistance;
                var headingOption = cursor % headingsPerRear;
                var reverseDistance = distanceIndex == 0 ? 0.12f : distanceIndex == 1 ? 0.2875f :
                    distanceIndex == 2 ? 0.575f : distanceIndex == 3 ? 0.8f :
                    LivingTrafficProfile.VehicleRearClearanceDistance * (distanceIndex - 3);
                var reverseSign = reverseOption == 2 ? 0 : reverseOption == 0 ? -preferredSide : preferredSide;
                var key = distanceIndex * rearChoicesPerDistance + reverseOption;
                if (key != rearKey)
                {
                    rearKey = key;
                    rearClear = ProbeVehicleReverseClearance(agent, footprint, forward, reverseDistance,
                        reverseSign * LivingTrafficProfile.VehicleRecoverySteerDegrees, boundary,
                        overlapHits, probeHits, out staged, out _, out _, out _) >= reverseDistance - 0.001f;
                }
                if (!rearClear) continue;
                var stagedForward = agent.MotionRig.WorldPlanarForward(staged.Rotation);
                var candidate = VehicleFanHeading(stagedForward, headingOption, preferredSide);
                var distanceOption = cursor / rearCombinations;
                var routeBaseKey = VehicleStagedFamilyKey(distanceOption, distanceIndex, reverseSign,
                    CanonicalVehicleFanOption(headingOption, preferredSide));
                var exitDistance = VehicleExitPlanningDistance(agent, lookahead, distanceOption);
                var clearance = ProbeVehicleManeuverArc(agent, staged, stagedForward,
                    candidate, exitDistance, boundary, out var exitPose, out _, out _);
                if (clearance < exitDistance - 0.001f) continue;
                var endpoint = exitPose.Centre;
                var horizon = exitDistance * 1.5f;
                // Certify the complete arrival window from this post-reverse pose;
                // a course that only fits its first arrival sample is not an exit.
                if (!TryBuildVehicleArrivalWindow(agent, staged, candidate, horizon, endpoint, boundary,
                        out var arrivalPose, out var count, out _, out _) ||
                    !TrySelectUnfailedVehicleArrivalWindowContinuation(agent, index, arrivalPose, count,
                        preferredSide, boundary, routeBaseKey, out var continuation, out var routeKey)) continue;
                ProbeArcClearanceDetailed(agent, footprint, forward, lookahead, false, boundary,
                    false, out var initialBlocker, out _, out _);
                var proposed = new VehicleManeuver
                {
                    Active = true, Phase = VehicleManeuverPhase.WaitingForReverse,
                    Generation = agent.Generation, Side = preferredSide, ReverseSteerSign = reverseSign,
                    RouteBaseKey = routeBaseKey, RouteKey = routeKey, SearchPrimaryHeading = primaryHeading,
                    Origin = agent.Body.position, RearEndpoint = staged.Centre, RearRotation = staged.Rotation,
                    ExitEndpoint = endpoint, ExitHeading = candidate, ContinuationHeading = continuation,
                    RearDistance = reverseDistance, ForwardHorizon = horizon,
                    StartedAt = Time.fixedTime, InitialBlocker = initialBlocker
                };
                // The first reverse burst revalidates this exact predicted rear pose
                // with the retained-target query. Reject an inconsistent certificate
                // now, before storing an episode or spending its failure-memory slot.
                if (!TryProbeVehicleManeuverExit(agent, staged, proposed, boundary, out _, out _)) continue;
                if (Planar(agent.Body.linearVelocity).magnitude > LivingTrafficProfile.VehicleStuckProgressSpeed)
                {
                    // A braking hint is not yet a stored maneuver. Revisit this exact
                    // candidate from the stopped pose before fixing both endpoints.
                    vehicleManeuverSearchCursors[index] = cursor;
                    heading = candidate;
                    side = preferredSide;
                    return true;
                }
                vehicleManeuvers[index] = proposed;
                EndQueueApproach(index, Time.fixedTime);
                for (var other = 0; other < orderedAgents.Length; other++)
                    if (queueApproaches[other].Active && queueApproaches[other].PartnerIndex == index)
                        EndQueueApproach(other, Time.fixedTime);
                agent.SetVehicleManeuverControl(true);
                heading = candidate;
                side = preferredSide;
                return true;
            }
            return false;
        }

        private static Vector3 VehicleFanHeading(Vector3 forward, int option, int preferredSide)
        {
            if (option == 0) return forward;
            var side = (option & 1) == 1 ? preferredSide : -preferredSide;
            var angle = option <= 2 ? 10f : option <= 4 ? 20f :
                option <= 6 ? ProbeSideAngleDegrees : option <= 8 ? MaximumProbeTurnDegrees :
                option <= 10 ? 90f : option <= 12 ? 125f : 179f;
            return Quaternion.AngleAxis(side * angle, Vector3.up) * forward;
        }

        private bool TryBuildVehicleArrivalWindow(LivingTrafficAgent agent, Footprint footprint,
            Vector3 heading, float horizon, Vector3 endpoint, ConvexArenaBoundary boundary,
            out Footprint arrivalPose, out int count, out Collider blocker, out Vector3 point)
        {
            count = 0;
            var forward = agent.MotionRig.WorldPlanarForward(footprint.Rotation);
            // Arrival and every continuation use the same accepted strict physical
            // rules as the retained course; ordinary contact exceptions do not apply.
            var clearance = ProbeFootprintArcClearanceWithSteeringCore(agent, footprint, forward, heading,
                horizon, false, boundary, false, endpoint, false, true,
                out arrivalPose, out var reached, out blocker, out point, out _, out var travelled,
                out var precedingPose);
            if (!reached || clearance < horizon - 0.001f) return false;
            vehicleArrivalWindowPoses[count++] = arrivalPose;
            // The initial sweep already certified this preceding spatial sample.
            // Reusing its exact pose avoids replaying the complete prefix with a
            // slightly different segment length solely to recover the last pose.
            if (travelled > 0.001f) vehicleArrivalWindowPoses[count++] = precedingPose;
            var pose = arrivalPose;
            var distance = travelled;
            // Follow the same retained heading until this actual start's arc has
            // passed its closest approach to the immutable endpoint. This derives
            // the remaining route during execution instead of replaying the original
            // exploratory distance from a body that has already advanced.
            while (Vector3.Dot(Planar(endpoint - pose.Centre),
                agent.MotionRig.WorldPlanarForward(pose.Rotation)) > 0f)
            {
                if (count >= vehicleArrivalWindowPoses.Length) return false;
                distance += VehicleArrivalWindowStep;
                // Continue from the certified frontier. Every new piece retains
                // the same complete-body query and boundary/contact certificates;
                // no collision result survives beyond this synchronous call.
                var start = pose;
                if (ProbeVehicleManeuverArc(agent, start, agent.MotionRig.WorldPlanarForward(start.Rotation),
                    heading, VehicleArrivalWindowStep, boundary, out pose, out blocker, out point) <
                    VehicleArrivalWindowStep - 0.001f) return false;
                vehicleArrivalWindowPoses[count++] = pose;
            }
            var speed = Mathf.Max(agent.Profile.CruiseSpeed, Planar(agent.Body.linearVelocity).magnitude);
            var tail = Mathf.Max(0f, speed * DecisionIntervalSeconds - VehicleManeuverArrivalDistance) +
                speed * Time.fixedDeltaTime;
            // First reached is at or after the theoretical band entry. Cover a
            // whole decision interval plus one fixed step from that later point as
            // well, including a tangential band crossing whose closest point lies
            // less than .35m after entry. Never shorten that handoff-time window.
            var endDistance = Mathf.Max(distance + tail,
                travelled + speed * (DecisionIntervalSeconds + Time.fixedDeltaTime));
            while (distance < endDistance - 0.001f)
            {
                if (count >= vehicleArrivalWindowPoses.Length) return false;
                var step = Mathf.Min(endDistance - distance, VehicleArrivalWindowStep);
                distance += step;
                var start = pose;
                if (ProbeVehicleManeuverArc(agent, start, agent.MotionRig.WorldPlanarForward(start.Rotation),
                    heading, step, boundary, out pose, out blocker, out point) < step - 0.001f) return false;
                vehicleArrivalWindowPoses[count++] = pose;
            }
            return true;
        }

        private bool HasVehicleArrivalWindowContinuation(LivingTrafficAgent agent, int count,
            Vector3 continuation, ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point)
        {
            blocker = null;
            point = Vector3.zero;
            for (var sample = 0; sample < count; sample++)
                if (!HasVehicleExitContinuation(agent, vehicleArrivalWindowPoses[sample], continuation,
                    boundary, out blocker, out point)) return false;
            return count > 0;
        }

        private bool TrySelectVehicleArrivalWindowContinuation(LivingTrafficAgent agent, Footprint arrivalPose,
            int count, int preferredSide, ConvexArenaBoundary boundary, out Vector3 continuation)
        {
            var forward = agent.MotionRig.WorldPlanarForward(arrivalPose.Rotation);
            for (var option = 0; option < VehicleManeuverHeadingCount; option++)
            {
                var candidate = VehicleFanHeading(forward, option, preferredSide);
                if (!HasVehicleArrivalWindowContinuation(agent, count, candidate, boundary, out _, out _)) continue;
                continuation = candidate;
                return true;
            }
            continuation = Vector3.zero;
            return false;
        }

        private bool TrySelectVehicleExitContinuation(LivingTrafficAgent agent, Footprint exitPose,
            int preferredSide, ConvexArenaBoundary boundary, out Vector3 continuation)
        {
            var forward = agent.MotionRig.WorldPlanarForward(exitPose.Rotation);
            for (var option = 0; option < VehicleManeuverHeadingCount; option++)
            {
                var candidate = VehicleFanHeading(forward, option, preferredSide);
                if (!HasVehicleExitContinuation(agent, exitPose, candidate, boundary, out _, out _)) continue;
                continuation = candidate;
                return true;
            }
            continuation = Vector3.zero;
            return false;
        }

        private bool TrySelectUnfailedVehicleArrivalWindowContinuation(LivingTrafficAgent agent, int index,
            Footprint arrivalPose, int count, int preferredSide, ConvexArenaBoundary boundary,
            int routeBaseKey, out Vector3 continuation, out int routeKey)
        {
            HasFailedVehicleManeuver(index);
            var forward = agent.MotionRig.WorldPlanarForward(arrivalPose.Rotation);
            for (var option = 0; option < VehicleManeuverHeadingCount; option++)
            {
                var key = VehicleManeuverRouteKey(routeBaseKey, CanonicalVehicleFanOption(option, preferredSide));
                if (IsVehicleManeuverRouteFailed(index, key)) continue;
                var candidate = VehicleFanHeading(forward, option, preferredSide);
                if (!HasVehicleArrivalWindowContinuation(agent, count, candidate, boundary, out _, out _)) continue;
                continuation = candidate;
                routeKey = key;
                return true;
            }
            continuation = Vector3.zero;
            routeKey = -1;
            return false;
        }

        private bool TrySelectUnfailedVehicleExitContinuation(LivingTrafficAgent agent, int index,
            Footprint exitPose, int preferredSide, ConvexArenaBoundary boundary,
            int routeBaseKey, out Vector3 continuation, out int routeKey)
        {
            HasFailedVehicleManeuver(index);
            var forward = agent.MotionRig.WorldPlanarForward(exitPose.Rotation);
            for (var option = 0; option < VehicleManeuverHeadingCount; option++)
            {
                var key = VehicleManeuverRouteKey(routeBaseKey, CanonicalVehicleFanOption(option, preferredSide));
                if (IsVehicleManeuverRouteFailed(index, key)) continue;
                var candidate = VehicleFanHeading(forward, option, preferredSide);
                if (!HasVehicleExitContinuation(agent, exitPose, candidate, boundary, out _, out _)) continue;
                continuation = candidate;
                routeKey = key;
                return true;
            }
            continuation = Vector3.zero;
            routeKey = -1;
            return false;
        }

        private bool HasVehicleExitContinuation(LivingTrafficAgent agent, Footprint exitPose,
            Vector3 continuation, ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point)
        {
            if (!IsVehicleBoundaryCourseAdmissible(agent, exitPose, continuation, boundary))
            {
                blocker = null;
                point = exitPose.Centre;
                return false;
            }
            // Completion returns to ordinary driving, which requires the complete
            // turning horizon. A short sensing-only arc can admit every requested
            // heading while they still share the same initial maximum-steer curve,
            // consuming the last turn room before that heading is reachable.
            var speed = agent.Profile.FleeSpeed;
            var stoppingDistance = speed * speed / (2f * Mathf.Max(0.01f, agent.Profile.MaximumAcceleration)) +
                speed * DecisionIntervalSeconds + 0.15f;
            // Ordinary driving retains a full sensing/stopping tail at every
            // decision. Certify one lookahead of actual progress in addition to
            // that tail; otherwise a short reverse can be marked completed and
            // drive straight back to the same braking point without escaping.
            var distance = Mathf.Max(agent.Profile.ObstacleLookahead, stoppingDistance) +
                           agent.Profile.ObstacleLookahead;
            distance = VehicleCoursePlanningDistance(agent, exitPose, continuation, distance);
            if (ProbeVehicleManeuverArc(agent, exitPose,
                agent.MotionRig.WorldPlanarForward(exitPose.Rotation), continuation, distance,
                boundary, out var continuationEnd, out blocker, out point) < distance - 0.001f) return false;
            // Ordinary driving applies its early boundary-turn zone again as the
            // car advances. A physically clear outward tail that enters that zone
            // would brake almost immediately and replay the same escape pocket.
            if (!IsVehicleBoundaryCourseAdmissible(agent, continuationEnd, continuation, boundary))
            {
                blocker = null;
                point = continuationEnd.Centre;
                return false;
            }
            return true;
        }

        private bool CancelVehicleManeuver(int index, float now, int reason, Collider blocker)
        {
            ref var plan = ref vehicleManeuvers[index];
            plan.Active = false;
            plan.ArrivalObserved = false;
            plan.Phase = VehicleManeuverPhase.Cancelled;
            plan.FinishedAt = now;
            plan.FailureReason = reason;
            var agent = orderedAgents[index];
            agent.CancelPlannedVehicleReverse(now);
            // Expire only the existing physical pocket/generation/witness facts.
            // A successful geometric certificate never erases failed execution.
            HasFailedVehicleManeuver(index);
            if (plan.RouteKey < 0 || plan.RouteKey >= VehicleManeuverFailureKeyCount)
                throw new InvalidOperationException("Vehicle maneuver failure key is outside its finite family domain.");
            ref var records = ref failedVehicleManeuvers[index];
            if (records.Count == 0)
                failedVehiclePrimaryHeadings[index] = plan.SearchPrimaryHeading;
            // Never evict an older still-valid failure, including a duplicate key.
            // Other untried family/continuation keys remain eligible for search.
            if (!records.ContainsKey(plan.RouteKey))
            {
                var failed = new FailedVehicleManeuver
                {
                    Active = true, Pocket = agent.Body.position, Generation = agent.Generation, FailureReason = reason,
                    RearEndpoint = plan.RearEndpoint, RearRotation = plan.RearRotation,
                    ExitEndpoint = plan.ExitEndpoint, ExitHeading = plan.ExitHeading,
                    ContinuationHeading = plan.ContinuationHeading, Blocker = blocker, HadBlocker = blocker != null
                };
                // A supplied blocker is the actual failing query's witness. Timeout,
                // stall, pose drift and unnamed boundary failures stay unnamed; the
                // admission-time InitialBlocker is not evidence of their cause.
                if (blocker != null)
                {
                    failed.BlockerPosition = blocker.transform.position;
                    failed.BlockerRotation = blocker.transform.rotation;
                    failed.BlockerScale = blocker.transform.lossyScale;
                    failed.BlockerBoundsSize = blocker.bounds.size;
                    var owner = blocker.GetComponentInParent<LivingTrafficAgent>();
                    failed.BlockerGeneration = owner != null ? owner.Generation : -1;
                }
                records.Add(plan.RouteKey, failed);
            }
            obstacleBlocked[index] = true;
            agent.SetBlockedByObstacle(true);
            agent.SetVehicleManeuverControl(true);
            agent.SetVehicleManeuverDecision(plan.ExitHeading, 0f);
            return true;
        }

        private bool HasFailedVehicleManeuver(int index)
        {
            var expiredCount = 0;
            var records = failedVehicleManeuvers[index];
            if (!records.IsCreated || records.Count == 0) return false;
            foreach (var entry in records)
                if (!IsFailedVehicleManeuverCurrent(index, entry.Value)) expiredVehicleFailureKeys[expiredCount++] = entry.Key;
            for (var expired = 0; expired < expiredCount; expired++)
            {
                records.Remove(expiredVehicleFailureKeys[expired]);
                expiredVehicleFailureKeys[expired] = 0;
            }
            if (records.Count != 0) return true;
            failedVehiclePrimaryHeadings[index] = Vector3.zero;
            return false;
        }

        // Pure witness predicate, also usable by read-only diagnostics. Own rotation,
        // small reverse travel, changed desired headings and fresh certificates do
        // not expire a failure in the same two-metre physical pocket.
        private bool IsFailedVehicleManeuverCurrent(int index, FailedVehicleManeuver failed)
        {
            if (!failed.Active || failed.Generation != orderedAgents[index].Generation ||
                Planar(orderedAgents[index].Body.position - failed.Pocket).sqrMagnitude > 4f) return false;
            if (!failed.HadBlocker) return true;
            var blocker = failed.Blocker;
            if (blocker == null || !blocker.enabled || !blocker.gameObject.activeInHierarchy) return false;
            var owner = blocker.GetComponentInParent<LivingTrafficAgent>();
            return (blocker.transform.position - failed.BlockerPosition).sqrMagnitude <= 0.0625f &&
                Quaternion.Angle(blocker.transform.rotation, failed.BlockerRotation) <= 10f &&
                (blocker.transform.lossyScale - failed.BlockerScale).sqrMagnitude <= 0.0001f &&
                (blocker.bounds.size - failed.BlockerBoundsSize).sqrMagnitude <= 0.0001f &&
                (owner == null || owner.Generation == failed.BlockerGeneration);
        }

        private bool IsVehicleManeuverRouteFailed(int index, int routeKey)
        {
            var records = failedVehicleManeuvers[index];
            if (!records.IsCreated) return false;
            if (records.ContainsKey(routeKey)) return true;
            // Timeout/no progress before arrival and failed rear execution do
            // not depend on continuation. Changing only the continuation must
            // not replay that same failed prefix fifteen times.
            var firstSibling = routeKey / VehicleManeuverHeadingCount * VehicleManeuverHeadingCount;
            for (var option = 0; option < VehicleManeuverHeadingCount; option++)
                if (records.TryGetValue(firstSibling + option, out var failed) &&
                    IsVehicleManeuverPrefixFailure(failed.FailureReason)) return true;
            return false;
        }

        private static bool IsVehicleManeuverPrefixFailure(int reason) =>
            reason == 1 || reason == 2 || reason == 4 || reason == 5 || reason == 6 || reason == 7;

        private static int CanonicalVehicleFanOption(int option, int preferredSide)
        {
            if (option == 0) return 0;
            var sign = (option & 1) == 1 ? preferredSide : -preferredSide;
            return ((option - 1) / 2) * 2 + (sign < 0 ? 1 : 2);
        }

        private static int VehicleStagedFamilyKey(int distanceOption, int rearDistanceOption,
            int reverseSign, int canonicalHeading)
        {
            var reverseOption = reverseSign < 0 ? 0 : reverseSign > 0 ? 1 : 2;
            return ((distanceOption * 8 + rearDistanceOption) * 3 + reverseOption) * 15 + canonicalHeading;
        }

        private static int VehicleManeuverRouteKey(int routeBaseKey, int canonicalContinuation)
        {
            if (routeBaseKey < 0 || routeBaseKey >= VehicleManeuverFamilyCount ||
                canonicalContinuation < 0 || canonicalContinuation >= VehicleManeuverHeadingCount)
                throw new ArgumentOutOfRangeException(nameof(routeBaseKey));
            return routeBaseKey * VehicleManeuverHeadingCount + canonicalContinuation;
        }



        internal void OnAgentMotorStateReset(LivingTrafficAgent agent)
        {
            if (!initialized || agent == null) return;
            var index = agent.CoordinatorOrder;
            if (index >= 0 && index < orderedAgents.Length && orderedAgents[index] == agent)
            {
                ClearVehicleManeuver(index);
                physicalVehicleEscapes[index] = default;
            }
        }

        private bool VehicleSearchIsDue(int index, float now)
        {
            // Keep every ordinary decision and physical safety check at 10 Hz.
            // Only the existing 0.4 s optional search is phased: four equal
            // cohorts preserve its rate with at most three initial decision waits.
            return index % 4 == vehicleSearchPhase && now + 0.0001f >= nextVehicleManeuverSearchAt[index];
        }

        private void ClearVehicleManeuver(int index)
        {
            vehicleManeuvers[index] = default;
            nextVehicleManeuverSearchAt[index] = 0f;
            vehicleManeuverSearchCursors[index] = 0;
            if (failedVehicleManeuvers[index].IsCreated) failedVehicleManeuvers[index].Clear();
            failedVehiclePrimaryHeadings[index] = Vector3.zero;
            orderedAgents[index].CancelPlannedVehicleReverse(Time.fixedTime);
            orderedAgents[index].SetVehicleManeuverControl(false);
        }

        private static int VehicleExitPlanningDistanceCount(LivingTrafficAgent agent, float lookahead)
        {
            var step = Mathf.Max(0.01f, agent.Profile.ObstacleLookahead);
            return Mathf.Clamp(Mathf.CeilToInt(lookahead / step), 1, 6);
        }

        private static float VehicleExitPlanningDistance(LivingTrafficAgent agent, float lookahead, int option)
        {
            // Include the intermediate straight approach lengths where a complete
            // turn first becomes possible. The final option keeps the exact legacy
            // endpoint, including horizons longer than the bounded regular grid.
            var count = VehicleExitPlanningDistanceCount(agent, lookahead);
            return option >= count - 1 ? lookahead :
                Mathf.Min(lookahead, Mathf.Max(0.01f, agent.Profile.ObstacleLookahead) * (option + 1));
        }

        private static float VehicleTurnPlanningDistance(LivingTrafficAgent agent, Footprint footprint)
        {
            var maximumCurvature = LivingTrafficAgent.VehicleSteeringCurvature(
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees, agent.MotionRig.WheelbaseMetres);
            var quarterTurnDistance = Mathf.PI * 0.5f / Mathf.Max(0.0001f, maximumCurvature);
            return footprint.Support(agent.MotionRig.WorldPlanarForward(footprint.Rotation)) * 2f + quarterTurnDistance;
        }

        private static float VehicleCoursePlanningDistance(LivingTrafficAgent agent, Footprint footprint,
            Vector3 heading, float minimumDistance)
        {
            var forward = agent.MotionRig.WorldPlanarForward(footprint.Rotation);
            var turnRadians = Mathf.Abs(Vector3.SignedAngle(forward,
                NormalizePlanar(heading, forward), Vector3.up)) * Mathf.Deg2Rad;
            var alignedRadians = Mathf.Acos(0.999f);
            var tailDistance = Mathf.Max(agent.Profile.ObstacleLookahead, minimumDistance);
            if (turnRadians <= alignedRadians) return tailDistance;

            var maximumSteerRadians = LivingTrafficProfile.VehicleMaximumFrontSteerDegrees * Mathf.Deg2Rad;
            var wheelbase = Mathf.Max(0.3f, agent.MotionRig.WheelbaseMetres);
            var maximumCurvature = LivingTrafficAgent.VehicleSteeringCurvature(
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees, wheelbase);
            // Integrate distance to heading alignment with the same steering law as
            // the footprint sweep: constant maximum curvature, then tan(error)/wheelbase.
            // The sweep's explicit spatial steps reduce error at least as fast as
            // this continuous bound. After alignment, retain the full obstacle/stopping
            // distance required by the same course check on the next decision.
            var turnDistance = Mathf.Max(0f, turnRadians - maximumSteerRadians) / maximumCurvature +
                wheelbase * Mathf.Log(Mathf.Sin(Mathf.Min(turnRadians, maximumSteerRadians)) /
                    Mathf.Sin(alignedRadians));
            return turnDistance + tailDistance;
        }

        private static bool IsVehicleBoundaryCourseAdmissible(LivingTrafficAgent agent, Footprint footprint,
            Vector3 heading, ConvexArenaBoundary boundary)
        {
            if (agent.Role != LivingTrafficRole.Vehicle || boundary == null) return true;
            var forward = agent.MotionRig.WorldPlanarForward(footprint.Rotation);
            heading = NormalizePlanar(heading, forward);
            // H90 is a conservative planning zone, not normal stopping distance.
            // Keep it fixed while braking; the full sweep separately checks actual
            // stopping room. A finite outward tail cannot establish a boundary exit.
            var speed = agent.Profile.FleeSpeed;
            var minimum = Mathf.Max(agent.Profile.ObstacleLookahead,
                speed * speed / (2f * Mathf.Max(0.01f, agent.Profile.MaximumAcceleration)) +
                speed * DecisionIntervalSeconds + 0.85f);
            var planningZone = VehicleCoursePlanningDistance(agent, footprint,
                Vector3.Cross(Vector3.up, forward), minimum);
            var vertices = boundary.Vertices;
            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex];
                var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                if (edge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                var inward = Vector3.Cross(edge.normalized, Vector3.up);
                var distance = Vector3.Dot(footprint.Centre -
                    new Vector3(a.X, footprint.Centre.y, a.Y), inward) - footprint.Support(inward) -
                    LivingTrafficProfile.BoundaryInsetPadding;
                if (distance <= planningZone && Vector3.Dot(heading, inward) < -0.001f) return false;
            }
            return true;
        }

        private static float ScoreArc(Vector3 candidate, Vector3 desired, float clearance,
            float lookahead, float side, int preferredSide)
        {
            var progress = Mathf.Clamp01(clearance / lookahead);
            var continuity = Vector3.Dot(candidate, desired) * 0.2f;
            var commitment = side == preferredSide ? 0.14f : 0f;
            return progress * 2f + continuity + commitment;
        }

        private Footprint ReadFootprint(int index)
        {
            return ReadColliderFootprint(footprintColliders[index]);
        }

        internal static Footprint ReadColliderFootprint(BoxCollider collider)
        {
            var scale = collider.transform.lossyScale;
            var half = Vector3.Scale(collider.size,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))) * 0.5f;
            var centre = collider.transform.TransformPoint(collider.center);
            // Use the complete physical body: a lower-body sensor missed fences and
            // overhangs that collide with a person's torso or a vehicle's upper body.
            // Trim only the floor contact skin; supporting floors are filtered below.
            var floorSkin = Mathf.Abs(Vector3.Dot(collider.transform.up, Vector3.up)) >= 0.999f
                ? Mathf.Min(ProbeFloorClearance, half.y * 0.2f) : 0f;
            centre.y += floorSkin * 0.5f;
            half.y -= floorSkin * 0.5f;
            return new Footprint(centre, half, collider.transform.rotation);
        }

        private float ProbeArcClearance(
            LivingTrafficAgent agent, Footprint footprint, Vector3 heading, float lookahead,
            bool requireEmptyVolume = false, ConvexArenaBoundary boundary = null,
            bool allowLightPropContact = false, bool pivotThenTranslate = false)
        {
            return ProbeArcClearanceDetailed(agent, footprint, heading, lookahead,
                requireEmptyVolume, boundary, allowLightPropContact, out _, out _, out _, pivotThenTranslate);
        }

        private float ProbeArcClearanceDetailed(
            LivingTrafficAgent agent, Footprint footprint, Vector3 heading, float lookahead,
            bool requireEmptyVolume, ConvexArenaBoundary boundary, bool allowLightPropContact,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason, bool pivotThenTranslate = false)
        {
            return ProbeFootprintArcClearanceDetailed(agent, footprint, agent.MotorForward,
                heading, lookahead, requireEmptyVolume, boundary, allowLightPropContact,
                out blocker, out blockerPoint, out blockerReason, pivotThenTranslate);
        }

        private float ProbeFootprintArcClearanceDetailed(
            LivingTrafficAgent agent, Footprint footprint, Vector3 physicalForward, Vector3 heading,
            float lookahead, bool requireEmptyVolume, ConvexArenaBoundary boundary, bool allowLightPropContact,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason, bool pivotThenTranslate = false)
        {
            return ProbeFootprintArcClearanceCore(agent, footprint, physicalForward, heading,
                lookahead, requireEmptyVolume, boundary, allowLightPropContact, null,
                out _, out _, out blocker, out blockerPoint, out blockerReason, pivotThenTranslate);
        }

        private float ProbeFootprintArcClearanceToTarget(LivingTrafficAgent agent, Footprint footprint,
            Vector3 physicalForward, Vector3 heading, float lookahead, ConvexArenaBoundary boundary,
            Vector3 target, out Footprint endFootprint, out bool targetReached,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason)
        {
            return ProbeFootprintArcClearanceCore(agent, footprint, physicalForward, heading,
                lookahead, false, boundary, false, target, out endFootprint, out targetReached,
                out blocker, out blockerPoint, out blockerReason);
        }

        private float ProbeFootprintArcClearanceToHeadingTarget(LivingTrafficAgent agent, Footprint footprint,
            Vector3 physicalForward, Vector3 heading, float lookahead, ConvexArenaBoundary boundary,
            Vector3 target, out Footprint endFootprint, out bool targetReached,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason)
        {
            return ProbeFootprintArcClearanceWithSteering(agent, footprint, physicalForward, heading,
                lookahead, false, boundary, false, target, false, true, out endFootprint, out targetReached,
                out blocker, out blockerPoint, out blockerReason);
        }

        private float ProbeFootprintArcClearanceCore(
            LivingTrafficAgent agent, Footprint footprint, Vector3 physicalForward, Vector3 heading,
            float lookahead, bool requireEmptyVolume, ConvexArenaBoundary boundary, bool allowLightPropContact,
            Vector3? worldTarget, out Footprint endFootprint, out bool targetReached,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason, bool pivotThenTranslate = false)
        {
            return ProbeFootprintArcClearanceWithSteering(agent, footprint, physicalForward, heading,
                lookahead, requireEmptyVolume, boundary, allowLightPropContact, worldTarget, true, false,
                out endFootprint, out targetReached, out blocker, out blockerPoint, out blockerReason, pivotThenTranslate);
        }

        private float ProbeVehicleManeuverArc(LivingTrafficAgent agent, Footprint footprint,
            Vector3 physicalForward, Vector3 heading, float distance, ConvexArenaBoundary boundary,
            out Footprint endFootprint, out Collider blocker, out Vector3 point)
        {
            // A retained multi-second route cannot assume that a peer will vacate
            // its current body merely because pair prediction gives it a velocity.
            return ProbeFootprintArcClearanceWithSteering(agent, footprint, physicalForward, heading,
                distance, false, boundary, false, null, false, true,
                out endFootprint, out _, out blocker, out point, out _);
        }

        private float ProbeFootprintArcClearanceWithSteering(
            LivingTrafficAgent agent, Footprint footprint, Vector3 physicalForward, Vector3 heading,
            float lookahead, bool requireEmptyVolume, ConvexArenaBoundary boundary, bool allowLightPropContact,
            Vector3? worldTarget, bool steerToTarget, bool fullPhysicalObstacles, out Footprint endFootprint, out bool targetReached,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason, bool pivotThenTranslate = false)
        {
            return ProbeFootprintArcClearanceWithSteeringCore(agent, footprint, physicalForward, heading,
                lookahead, requireEmptyVolume, boundary, allowLightPropContact, worldTarget, steerToTarget,
                fullPhysicalObstacles, out endFootprint, out targetReached, out blocker, out blockerPoint,
                out blockerReason, out _, out _, pivotThenTranslate);
        }

        private float ProbeFootprintArcClearanceWithSteeringCore(
            LivingTrafficAgent agent, Footprint footprint, Vector3 physicalForward, Vector3 heading,
            float lookahead, bool requireEmptyVolume, ConvexArenaBoundary boundary, bool allowLightPropContact,
            Vector3? worldTarget, bool steerToTarget, bool fullPhysicalObstacles, out Footprint endFootprint, out bool targetReached,
            out Collider blocker, out Vector3 blockerPoint, out int blockerReason, out float travelled,
            out Footprint previousSegmentPose, bool pivotThenTranslate = false)
        {
            if (agent.Role == LivingTrafficRole.Person)
                footprint = PersonPhysicsFootprint(footprint, agent.Body);
            endFootprint = footprint;
            previousSegmentPose = footprint;
            targetReached = false;
            // Outputs are passive observations of this exact query. Reason codes:
            // 0 clear, 1 initial overlap, 2 cast hit, 3 boundary, 4 query capacity.
            blocker = null;
            blockerPoint = footprint.Centre;
            blockerReason = 0;
            var forward = requireEmptyVolume ? NormalizePlanar(heading, physicalForward) :
                NormalizePlanar(physicalForward, heading);
            var turn = Vector3.SignedAngle(forward, heading, Vector3.up);
            var initialYaw = agent.Role == LivingTrafficRole.Vehicle ? 0f : turn;
            travelled = 0f;
            if (agent.Role == LivingTrafficRole.Person)
            {
                forward = NormalizePlanar(physicalForward, heading);
                initialYaw = agent.PersonProbeYaw(forward, heading);
                if (!PersonCourseClearOfPriorPivots(agent, initialYaw, heading, lookahead, out blocker))
                {
                    blockerPoint = blocker != null ? blocker.bounds.center : agent.Body.position;
                    blockerReason = 1;
                    return 0f;
                }
                if (!CertifyPersonYaw(agent, initialYaw, boundary,
                    out blocker, out blockerPoint, out blockerReason)) return 0f;
            }
            var rotation = Quaternion.AngleAxis(initialYaw, Vector3.up) * footprint.Rotation;
            var centre = agent.Role == LivingTrafficRole.Person
                ? agent.Body.position + Quaternion.AngleAxis(initialYaw, Vector3.up) *
                  (footprint.Centre - agent.Body.position)
                : footprint.Centre;
            var half = footprint.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding);
            // A certified in-place pivot vacates the old orientation before
            // translation. Keep the union for ordinary moving turns, whose actual
            // motor follows an arc instead of a pivot-then-straight course.
            if (agent.Role == LivingTrafficRole.Person && !pivotThenTranslate)
            {
                half.x = Mathf.Max(half.x, footprint.Support(rotation * Vector3.right) + FootprintSafetyPadding);
                half.z = Mathf.Max(half.z, footprint.Support(rotation * Vector3.forward) + FootprintSafetyPadding);
            }
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            travelled = 0f;
            var vehicleCurve = !requireEmptyVolume && agent.Role == LivingTrafficRole.Vehicle;
            // Use the same spatial resolution for admission and actual-pose
            // revalidation. Coarse turning segments inflate the swept box and can
            // reject a narrow, physically clear arc before the body reaches it.
            var segmentCount = vehicleCurve ? Mathf.Max(ArcSegmentCount,
                Mathf.CeilToInt(lookahead / 0.1f)) : ArcSegmentCount;
            // A canonical <=10 cm prefix does not depend on a route's total
            // lookahead. Saturated steering fans can therefore share exactly the
            // same early segments; the final shorter segment retains its full test.
            var nominalSegmentDistance = vehicleCurve
                ? Mathf.Min(0.1f, lookahead / ArcSegmentCount) : lookahead / segmentCount;
            var accumulatedYaw = initialYaw;
            var cornerRadius = new Vector2(half.x, half.z).magnitude;
            var maximumCurvature = vehicleCurve ? LivingTrafficAgent.VehicleSteeringCurvature(
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees, agent.MotionRig.WheelbaseMetres) : 0f;
            var maximumStepYaw = maximumCurvature * nominalSegmentDistance * Mathf.Rad2Deg;
            var cachedStepYaw = float.NaN;
            var cachedStepRotation = Quaternion.identity;
            var cachedHalfRotation = Quaternion.identity;
            var cachedTurnPadding = 0f;
            var broadphaseCount = -1;
            var certifyInterior = UsesExtendedDowntownManeuvers && vehicleCurve && boundary != null;
            var boundaryChunkInside = false;
            var boundarySweepRadius = 0f;
            if (certifyInterior)
            {
                // Bound every padded midpoint box, even for a tilted footprint.
                // Its centre is the actual collider centre (including its offset),
                // and sin(a) <= min(1, a) bounds each segment's turn padding.
                var maximumPadding = cornerRadius * Mathf.Min(1f, maximumCurvature * nominalSegmentDistance * 0.5f);
                boundarySweepRadius = (half + new Vector3(maximumPadding, 0f, maximumPadding)).magnitude;
            }
            // Share only the saturated steering prefix: its geometry does not
            // depend on the fan heading or route length. The synchronous scope
            // binds actor/boundary; a queue-state change invalidates certificates.
            var prefixNode = -1;
            var startSegment = 0;
            if (vehicleCurve && !worldTarget.HasValue && decisionGeometryAgent == agent &&
                ReferenceEquals(decisionGeometryBoundary, boundary) &&
                Mathf.Abs(turn) > LivingTrafficProfile.VehicleMaximumFrontSteerDegrees + 0.01f)
            {
                var prefixKey = new DecisionSegmentKey(footprint, forward, nominalSegmentDistance,
                    Mathf.Sign(turn), (allowLightPropContact ? 4 : 0) | (fullPhysicalObstacles ? 8 : 0));
                if (!decisionSegments.TryGetValue(prefixKey, out prefixNode))
                {
                    if (decisionPrefixCount < DecisionSegmentCapacity && decisionSegments.Count < 256)
                    {
                        prefixNode = decisionPrefixCount++;
                        decisionPrefixes[prefixNode] = new DecisionPrefix
                            { Next = -1, End = footprint, Previous = footprint };
                        decisionSegments.Add(prefixKey, prefixNode);
                    }
                    else prefixNode = -1;
                }
                while (prefixNode >= 0 && decisionPrefixes[prefixNode].Next >= 0)
                {
                    var next = decisionPrefixes[prefixNode].Next;
                    var cached = decisionPrefixes[next];
                    if (cached.Travelled >= lookahead - 0.001f || cached.Segments >= segmentCount ||
                        Mathf.Abs(turn) - Mathf.Abs(accumulatedYaw) <=
                        LivingTrafficProfile.VehicleMaximumFrontSteerDegrees + 0.01f) break;
                    prefixNode = next;
                    startSegment = cached.Segments;
                    endFootprint = cached.End;
                    previousSegmentPose = cached.Previous;
                    centre = cached.End.Centre;
                    rotation = cached.End.Rotation;
                    travelled = cached.Travelled;
                    accumulatedYaw = cached.Yaw;
                }
                if (prefixNode >= 0 && decisionPrefixes[prefixNode].Blocked &&
                    travelled + nominalSegmentDistance < lookahead - 0.001f &&
                    Mathf.Abs(turn) - Mathf.Abs(accumulatedYaw) >
                    LivingTrafficProfile.VehicleMaximumFrontSteerDegrees + 0.01f)
                {
                    var failed = decisionPrefixes[prefixNode];
                    blocker = failed.Blocker;
                    blockerPoint = failed.BlockerPoint;
                    blockerReason = failed.BlockerReason;
                    return travelled + failed.BlockedClearance;
                }
            }
            for (var segment = startSegment; segment < segmentCount; segment++)
            {
                var segmentDistance = Mathf.Min(nominalSegmentDistance, Mathf.Max(0f, lookahead - travelled));
                if (worldTarget.HasValue)
                {
                    var toTarget = Planar(worldTarget.GetValueOrDefault() - centre);
                    if (toTarget.magnitude <= VehicleManeuverArrivalDistance)
                    {
                        targetReached = true;
                        return lookahead;
                    }
                    if (steerToTarget) heading = NormalizePlanar(toTarget, heading);
                    segmentDistance = Mathf.Min(segmentDistance, toTarget.magnitude);
                }
                var segmentYaw = 0f;
                var saturatedPrefixStep = false;
                var constantSteeringStep = false;
                if (vehicleCurve)
                {
                    var remainingTurn = turn - accumulatedYaw;
                    // A fixed planar heading has a known remaining yaw. Away from
                    // saturation and +/-180 boundaries it selects the same clamped
                    // steering angle; retain SignedAngle in every ambiguous case.
                    constantSteeringStep = !steerToTarget && segmentDistance == nominalSegmentDistance &&
                        Mathf.Abs(remainingTurn) > LivingTrafficProfile.VehicleMaximumFrontSteerDegrees + 0.1f &&
                        Mathf.Abs(remainingTurn) < 179.9f && maximumStepYaw < Mathf.Abs(remainingTurn) - 0.1f;
                    if (!constantSteeringStep)
                    {
                        var currentForward = Quaternion.AngleAxis(accumulatedYaw, Vector3.up) * forward;
                        remainingTurn = Vector3.SignedAngle(currentForward, heading, Vector3.up);
                    }
                    saturatedPrefixStep = prefixNode >= 0 && segmentDistance == nominalSegmentDistance &&
                        Mathf.Sign(remainingTurn) == Mathf.Sign(turn) && Mathf.Abs(remainingTurn) >
                        LivingTrafficProfile.VehicleMaximumFrontSteerDegrees + 0.01f;
                    if (constantSteeringStep) segmentYaw = Mathf.Sign(remainingTurn) * maximumStepYaw;
                    else
                    {
                        var curvature = LivingTrafficAgent.VehicleSteeringCurvature(remainingTurn, agent.MotionRig.WheelbaseMetres);
                        segmentYaw = curvature * segmentDistance * Mathf.Rad2Deg;
                        segmentYaw = Mathf.Clamp(segmentYaw, -Mathf.Abs(remainingTurn), Mathf.Abs(remainingTurn));
                    }
                }
                if (constantSteeringStep && cachedStepYaw != segmentYaw)
                {
                    cachedStepYaw = segmentYaw;
                    cachedStepRotation = Quaternion.AngleAxis(segmentYaw, Vector3.up);
                    cachedHalfRotation = Quaternion.AngleAxis(segmentYaw * 0.5f, Vector3.up);
                    cachedTurnPadding = cornerRadius * Mathf.Sin(Mathf.Abs(segmentYaw) * 0.5f * Mathf.Deg2Rad);
                }
                var stepRotation = constantSteeringStep ? cachedStepRotation : Quaternion.AngleAxis(segmentYaw, Vector3.up);
                var halfStepRotation = constantSteeringStep ? cachedHalfRotation : Quaternion.AngleAxis(segmentYaw * 0.5f, Vector3.up);
                var midYaw = accumulatedYaw + segmentYaw * 0.5f;
                var direction = Quaternion.AngleAxis(midYaw, Vector3.up) * forward;
                var sweepRotation = halfStepRotation * rotation;
                // Rotational sweep between the endpoints is covered conservatively by
                // the midpoint box plus the maximum corner travel over half a segment.
                var turnPadding = constantSteeringStep ? cachedTurnPadding :
                    cornerRadius * Mathf.Sin(Mathf.Abs(segmentYaw) * 0.5f * Mathf.Deg2Rad);
                var sweepHalf = half + new Vector3(turnPadding, 0f, turnPadding);
                var currentBody = new Footprint(centre, footprint.HalfExtents, rotation);
                var nextBody = new Footprint(centre + direction * segmentDistance, footprint.HalfExtents,
                    stepRotation * rotation);
                if (certifyInterior && segment % 20 == 0)
                {
                    // Triangle inequality bounds all centre travel in this chunk.
                    // The extra existing safety padding is a conservative proof
                    // margin only; no precise footprint or solver tolerance changes.
                    var chunkTravel = nominalSegmentDistance * Mathf.Min(20, segmentCount - segment);
                    var interiorDistance = boundary.SignedDistance(new Float2(centre.x, centre.z));
                    boundaryChunkInside = interiorDistance > chunkTravel + boundarySweepRadius +
                        LivingTrafficProfile.BoundaryInsetPadding + FootprintSafetyPadding;
                }
                if (boundary != null && !boundaryChunkInside)
                {
                    var sweptFootprint = new Footprint(centre, sweepHalf, sweepRotation);
                    if (!IsBoundarySweepFeasible(boundary,
                        new Footprint(centre, half, rotation), direction * segmentDistance,
                        segmentYaw, sweptFootprint))
                    {
                        blockerReason = 3;
                        blockerPoint = centre;
                        RememberBlockedPrefix(prefixNode, saturatedPrefixStep, 0f, null, centre, 3);
                        return travelled;
                    }
                }
                var initialClearance = segmentDistance;
                if (segment == 0)
                {
                    var overlapCount = Physics.OverlapBoxNonAlloc(centre, sweepHalf, overlapHits,
                        sweepRotation, obstacleMask, QueryTriggerInteraction.Ignore);
                    if (overlapCount == overlapHits.Length) { blockerReason = 4; return travelled; }
                    for (var hitIndex = 0; hitIndex < overlapCount; hitIndex++)
                    {
                        var overlap = overlapHits[hitIndex];
                        // This contact exception is used only by the reverse planning
                        // leg. Queue receiver/chain clearance remains strictly empty.
                        if (allowLightPropContact && IsNudgeableLightProp(overlap, agent.Body)) continue;
                        if (IsBlockingCollider(overlap, agent, supportY, direction, requireEmptyVolume, fullPhysicalObstacles) &&
                            !IsSeparatingProbeContact(overlap, agent, currentBody, nextBody, segmentYaw, requireEmptyVolume))
                        {
                            var prefix = agent.Role == LivingTrafficRole.Person && !requireEmptyVolume &&
                                overlap is BoxCollider overlapBox && segmentYaw == 0f
                                ? CertifiedPersonBoxTranslationPrefix(overlapBox, agent, currentBody, nextBody) : 0f;
                            if (prefix > 0f)
                            {
                                if (prefix < initialClearance)
                                {
                                    initialClearance = prefix;
                                    blocker = overlap;
                                    blockerPoint = DiagnosticBlockerPoint(overlap, centre);
                                    blockerReason = 1;
                                }
                                // Other overlaps and all casts still bound this prefix.
                                continue;
                            }
                            blocker = overlap;
                            blockerPoint = DiagnosticBlockerPoint(overlap, centre);
                            blockerReason = 1;
                            RememberBlockedPrefix(prefixNode, saturatedPrefixStep, 0f, blocker, blockerPoint, 1);
                            return travelled;
                        }
                    }
                }
                // Only prove empty swept boxes. Every potentially occupied segment
                // retains the original precise query and all contact classifiers.
                // Delay the broadphase so immediately blocked fans pay no extra query.
                if (vehicleCurve && segment >= 8 && (segment - 8) % 20 == 0 && segmentCount >= 16)
                    broadphaseCount = CollectArcBroadphase(agent, centre, half, cornerRadius,
                        nominalSegmentDistance, nominalSegmentDistance * Mathf.Min(20, segmentCount - segment));
                var castRequired = broadphaseCount < 0 || ArcSegmentMayContainObstacle(
                    centre, sweepHalf, sweepRotation, direction * segmentDistance, broadphaseCount);
                var hitCount = castRequired ? Physics.BoxCastNonAlloc(centre, sweepHalf, direction, probeHits,
                    sweepRotation, segmentDistance, obstacleMask, QueryTriggerInteraction.Ignore) : 0;
                if (hitCount == probeHits.Length) { blockerReason = 4; return travelled; }
                var nearest = initialClearance;
                for (var hitIndex = 0; hitIndex < hitCount; hitIndex++)
                {
                    var hit = probeHits[hitIndex];
                    if (allowLightPropContact && IsNudgeableLightProp(hit.collider, agent.Body)) continue;
                    if (IsBlockingCollider(hit.collider, agent, supportY, direction, requireEmptyVolume, fullPhysicalObstacles) &&
                        // The person's orientation envelope can report a future box
                        // hit even when the complete authored body and its padding
                        // remain continuously separated throughout this whole segment.
                        !((hit.distance <= 0.001f || agent.Role == LivingTrafficRole.Person &&
                            !requireEmptyVolume && hit.collider is BoxCollider) && IsSeparatingProbeContact(
                            hit.collider, agent, currentBody, nextBody, segmentYaw, requireEmptyVolume)) &&
                        hit.distance < nearest)
                    {
                        var hitClearance = hit.distance;
                        if (agent.Role == LivingTrafficRole.Person && !requireEmptyVolume &&
                            hit.collider is BoxCollider hitBox && segmentYaw == 0f)
                            hitClearance = Mathf.Max(hitClearance,
                                CertifiedPersonBoxTranslationPrefix(hitBox, agent, currentBody, nextBody));
                        if (hitClearance >= nearest) continue;
                        nearest = hitClearance;
                        blocker = hit.collider;
                        blockerPoint = hit.point;
                        blockerReason = 2;
                    }
                }
                if (nearest < segmentDistance - 0.0001f)
                {
                    RememberBlockedPrefix(prefixNode, saturatedPrefixStep, nearest, blocker, blockerPoint, blockerReason);
                    return travelled + nearest;
                }
                centre += direction * segmentDistance;
                rotation = stepRotation * rotation;
                accumulatedYaw += segmentYaw;
                travelled += segmentDistance;
                previousSegmentPose = endFootprint;
                endFootprint = new Footprint(centre, footprint.HalfExtents, rotation);
                if (saturatedPrefixStep && decisionPrefixes[prefixNode].Next < 0 &&
                    decisionPrefixCount < DecisionSegmentCapacity)
                {
                    var added = decisionPrefixCount++;
                    decisionPrefixes[added] = new DecisionPrefix { Next = -1, Segments = segment + 1,
                        End = endFootprint, Previous = previousSegmentPose, Travelled = travelled, Yaw = accumulatedYaw };
                    decisionPrefixes[prefixNode].Next = added;
                    prefixNode = added;
                }
                else prefixNode = -1;
            }
            targetReached = worldTarget.HasValue &&
                Planar(worldTarget.GetValueOrDefault() - centre).magnitude <= VehicleManeuverArrivalDistance;
            return lookahead;
        }

        private bool PersonCourseClearOfPriorPivots(LivingTrafficAgent agent, float yawDegrees,
            Vector3 heading, float distance, out Collider blocker)
        {
            blocker = null;
            agent.TryGetPlannedPersonTurn(out _, out var ourTurnActive);
            var physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(agent.FootprintCollider), agent.Body);
            var padded = new Footprint(physical.Centre,
                physical.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding), physical.Rotation);
            for (var otherIndex = 0; otherIndex < orderedAgents.Length; otherIndex++)
            {
                if (otherIndex == agent.CoordinatorOrder) continue;
                var other = orderedAgents[otherIndex];
                if (!other.TryGetPlannedPersonTurn(out var peerHeading, out var otherTurnActive)) continue;
                // A progressing pivot keeps ownership. Otherwise the stable
                // coordinator order resolves two newly planned, conflicting turns.
                if (ourTurnActive && !otherTurnActive || ourTurnActive == otherTurnActive &&
                    otherIndex > agent.CoordinatorOrder) continue;
                var peer = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(other.FootprintCollider), other.Body);
                var radius = 0f;
                for (var corner = 0; corner < 8; corner++)
                    radius = Mathf.Max(radius, Planar(PersonPivotCorner(peer, other.Body.position, corner)).magnitude);
                var ownRadius = 0f;
                for (var corner = 0; corner < 8; corner++)
                    ownRadius = Mathf.Max(ownRadius, Planar(PersonPivotCorner(padded, agent.Body.position, corner)).magnitude);
                var relativePivot = Planar(other.Body.position - agent.Body.position);
                var courseMotion = Planar(heading * distance);
                var closestAt = courseMotion.sqrMagnitude > .000001f
                    ? Mathf.Clamp01(Vector3.Dot(relativePivot, courseMotion) / courseMotion.sqrMagnitude) : 0f;
                // Full pivot disks bound every authored corner for every yaw.
                // A separated disk and capsule prove the whole course clear; the
                // corners of the enclosing peer square must not invent a contact.
                if ((relativePivot - courseMotion * closestAt).magnitude > ownRadius + radius + .001f) continue;
                var reach = radius + padded.HalfExtents.magnitude + distance;
                if (Planar(other.Body.position - agent.Body.position).sqrMagnitude > reach * reach) continue;
                // Reserve the actual remaining pivot, not an unrelated full turn.
                // A single plane must separate both complete swept hulls, allowing
                // either actor to advance at any rate within its certified course.
                var peerYaw = other.PersonProbeYaw(other.MotorForward, peerHeading);
                if (PersonCoursesHaveSeparatingPlane(physical, agent.Body.position, yawDegrees,
                    heading * distance, peer, other.Body.position, peerYaw)) continue;
                blocker = other.FootprintCollider;
                return false;
            }
            return true;
        }

        private static bool PersonCoursesHaveSeparatingPlane(Footprint own, Vector3 ownPivot,
            float ownYaw, Vector3 translation, Footprint peer, Vector3 peerPivot, float peerYaw)
        {
            var ownEndRotation = Quaternion.AngleAxis(ownYaw, Vector3.up) * own.Rotation;
            var peerEndRotation = Quaternion.AngleAxis(peerYaw, Vector3.up) * peer.Rotation;
            for (var n = 0; n < 8; n++)
            {
                var rotation = n < 2 ? own.Rotation : n < 4 ? ownEndRotation :
                    n < 6 ? peer.Rotation : peerEndRotation;
                var axis = rotation * ((n & 1) == 0 ? Vector3.right : Vector3.forward);
                axis = Planar(axis).normalized;
                if (Vector3.Dot(own.Centre - peer.Centre, axis) < 0f) axis = -axis;
                var ownMin = MinimumPersonPivotPlaneGap(own, ownPivot, Vector3.zero, 0f, axis, ownYaw);
                var yaw = Quaternion.AngleAxis(ownYaw, Vector3.up);
                var after = new Footprint(ownPivot + yaw * (own.Centre - ownPivot), own.HalfExtents, ownEndRotation);
                ownMin = Mathf.Min(ownMin, Vector3.Dot(after.Centre, axis) - after.Support(axis) +
                    Mathf.Min(0f, Vector3.Dot(translation, axis)));
                var peerMax = -MinimumPersonPivotPlaneGap(peer, peerPivot, Vector3.zero, 0f, -axis, peerYaw);
                if (ownMin - peerMax >= .001f) return true;
            }
            return false;
        }

        private bool CertifyPersonYaw(LivingTrafficAgent agent, float yawDegrees,
            ConvexArenaBoundary boundary, out Collider blocker, out Vector3 point, out int reason, Vector3 poseOffset = default, float startingYaw = 0f)
        {
            blocker = null;
            point = agent.Body.position + poseOffset;
            reason = 0;
            if (Mathf.Abs(yawDegrees) <= 0.00001f) return true;
            var ownBox = agent.FootprintCollider;
            if (ownBox == null) { reason = 4; return false; }
            var physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(ownBox), agent.Body);
            var startRotation = Quaternion.AngleAxis(startingYaw, Vector3.up);
            physical = new Footprint(agent.Body.position + poseOffset + startRotation * (physical.Centre - agent.Body.position),
                physical.HalfExtents, startRotation * physical.Rotation);
            var padded = new Footprint(physical.Centre,
                physical.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding),
                physical.Rotation);
            var pivot = agent.Body.position + poseOffset;
            if (boundary != null && !PersonYawInsideBoundary(boundary, padded, pivot, yawDegrees))
            { reason = 3; return false; }
            // An existing out-of-boundary contact may pass the nonworsening
            // boundary rule. Only a strictly inset start plus that continuous
            // certificate can excuse a mesh proven wholly outside the boundary.
            var insideCertifiedBoundary = boundary != null &&
                FootprintBoundaryClearance(boundary, padded, Vector3.zero) >= 0f;
            // The sphere encloses every padded authored corner for every yaw about
            // the Rigidbody pivot, including a nonzero local collider centre.
            var radius = 0f;
            for (var cornerIndex = 0; cornerIndex < 8; cornerIndex++)
                radius = Mathf.Max(radius, PersonPivotCorner(padded, pivot, cornerIndex).magnitude);
            var count = Physics.OverlapSphereNonAlloc(pivot, radius + 0.001f, overlapHits,
                obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == overlapHits.Length) { reason = 4; return false; }
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            // This is a partition into continuous certificates, not sampled poses.
            // A fixed separating plane must hold over every complete <=10 degree interval.
            var intervals = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(yawDegrees) / 10f));
            var step = yawDegrees / intervals;
            for (var colliderIndex = 0; colliderIndex < count; colliderIndex++)
            {
                var collider = overlapHits[colliderIndex];
                if (collider == null || collider.attachedRigidbody == agent.Body ||
                    collider.bounds.max.y <= supportY) continue;
                if (insideCertifiedBoundary && IsPersonMeshOutsideBoundary(collider, boundary)) continue;
                // In-place yaw cannot inherit translational following/behind-peer
                // exemptions: every nearby solid body remains an obstacle.
                var box = collider as BoxCollider;
                var obstacle = box != null
                    ? PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(box), box.attachedRigidbody)
                    : PersonNonBoxBounds(collider);
                // Most remote solids have one plane that proves the complete turn;
                // subdivide only when that tighter local proof is necessary.
                if (CachedPersonYawHasSeparation(physical, padded, obstacle, pivot, yawDegrees, box != null))
                    continue;
                for (var interval = 0; interval < intervals; interval++)
                {
                    var yaw = Quaternion.AngleAxis(step * interval, Vector3.up);
                    var current = new Footprint(pivot + yaw * (physical.Centre - pivot),
                        physical.HalfExtents, yaw * physical.Rotation);
                    var currentPadded = new Footprint(pivot + yaw * (padded.Centre - pivot),
                        padded.HalfExtents, yaw * padded.Rotation);
                    if (PersonYawHasRefinedSeparation(current, currentPadded, obstacle, pivot, step,
                        box != null, 10)) continue;
                    blocker = collider;
                    point = DiagnosticBlockerPoint(collider, current.Centre);
                    reason = 1;
                    return false;
                }
            }
            return true;
        }

        private static bool PersonYawHasRefinedSeparation(Footprint physical, Footprint padded,
            Footprint obstacle, Vector3 pivot, float yawDegrees, bool allowSupportedContact, int depth)
        {
            if (PersonYawHasSeparation(physical, padded, obstacle, pivot, yawDegrees, allowSupportedContact)) return true;
            if (depth == 0) return false;
            // Near two touching corners the separating plane itself changes during
            // a safe turn. Refine the continuous interval; do not replace it with
            // endpoint samples or relax the full-body collision/skin criterion.
            var half = yawDegrees * .5f;
            if (!PersonYawHasRefinedSeparation(physical, padded, obstacle, pivot, half, allowSupportedContact, depth - 1)) return false;
            var yaw = Quaternion.AngleAxis(half, Vector3.up);
            var next = new Footprint(pivot + yaw * (physical.Centre - pivot), physical.HalfExtents, yaw * physical.Rotation);
            var nextPadded = new Footprint(pivot + yaw * (padded.Centre - pivot), padded.HalfExtents, yaw * padded.Rotation);
            return PersonYawHasRefinedSeparation(next, nextPadded, obstacle, pivot, half, allowSupportedContact, depth - 1);
        }

        private static Footprint PersonPhysicsFootprint(Footprint footprint, Rigidbody body)
        {
            if (body == null) return footprint;
            var delta = body.rotation * Quaternion.Inverse(body.transform.rotation);
            return new Footprint(body.position + delta * (footprint.Centre - body.transform.position),
                footprint.HalfExtents, delta * footprint.Rotation);
        }

        private static Footprint PersonNonBoxBounds(Collider collider)
        {
            // Capsules, spheres, convex/non-convex meshes and terrain receive no
            // contact waiver. Their complete bounds must remain separated. Retain
            // both reported and reconstructed physics-pose bounds conservatively.
            var bounds = collider.bounds;
            var original = new Footprint(bounds.center, bounds.extents, Quaternion.identity);
            var physical = PersonPhysicsFootprint(original, collider.attachedRigidbody);
            for (var index = 0; index < 8; index++)
                bounds.Encapsulate(physical.Centre + PersonPivotCorner(physical, physical.Centre, index));
            return new Footprint(bounds.center, bounds.extents, Quaternion.identity);
        }

        private static Vector3 PersonPivotCorner(Footprint shape, Vector3 pivot, int index)
        {
            return shape.Centre - pivot + shape.Rotation * new Vector3(
                (index & 1) == 0 ? -shape.HalfExtents.x : shape.HalfExtents.x,
                (index & 2) == 0 ? -shape.HalfExtents.y : shape.HalfExtents.y,
                (index & 4) == 0 ? -shape.HalfExtents.z : shape.HalfExtents.z);
        }

        private static float MinimumPersonPivotPlaneGap(Footprint shape, Vector3 pivot,
            Vector3 planePoint, float obstacleSupport, Vector3 axis, float yawDegrees)
        {
            var centreDistance = Vector3.Dot(pivot - planePoint, axis) - obstacleSupport;
            var minimum = float.PositiveInfinity;
            for (var index = 0; index < 8; index++)
            {
                var corner = PersonPivotCorner(shape, pivot, index);
                var vertical = corner.y * axis.y;
                minimum = Mathf.Min(minimum, MinimumRotatingCornerClearance(
                    centreDistance + vertical, 0f, Vector3.Dot(corner, axis) - vertical,
                    Vector3.Dot(Vector3.Cross(Vector3.up, corner), axis), yawDegrees * Mathf.Deg2Rad));
            }
            return minimum;
        }

        private bool CachedPersonYawHasSeparation(Footprint physical, Footprint padded,
            Footprint obstacle, Vector3 pivot, float yawDegrees, bool allowSupportedContact)
        {
            if (decisionGeometryAgent == null)
                return PersonYawHasSeparation(physical, padded, obstacle, pivot, yawDegrees, allowSupportedContact);
            var key = new PersonYawGeometryKey(physical, padded, obstacle, pivot, allowSupportedContact);
            if (!decisionYawGeometry.TryGetValue(key, out var slot))
            {
                if (yawGeometryCount >= yawGeometryPool.Length)
                    return PersonYawHasSeparation(physical, padded, obstacle, pivot, yawDegrees, allowSupportedContact);
                slot = yawGeometryCount++;
                var created = yawGeometryPool[slot] ?? (yawGeometryPool[slot] = new PersonYawGeometry());
                BuildPersonYawGeometry(created, physical, padded, obstacle, pivot, allowSupportedContact);
                decisionYawGeometry.Add(key, slot);
            }
            var geometry = yawGeometryPool[slot];
            var radians = yawDegrees * Mathf.Deg2Rad;
            var cosine = Mathf.Cos(radians);
            var sine = Mathf.Sin(radians);
            for (var plane = 0; plane < geometry.Planes; plane++)
            {
                if (!CachedPivotPlaneStaysAbove(geometry.Physical, plane, radians, cosine, sine,
                        geometry.PhysicalMinimum[plane])) continue;
                if (geometry.PaddedRequired && !CachedPivotPlaneStaysAbove(geometry.Padded, plane,
                        radians, cosine, sine, geometry.PaddedMinimum[plane])) continue;
                return true;
            }
            return false;
        }

        private static PivotCornerCoefficients MakePivotCornerCoefficients(Vector3 corner,
            Vector3 axis, float centreDistance)
        {
            var vertical = corner.y * axis.y;
            return new PivotCornerCoefficients
            {
                Centre = centreDistance + vertical,
                Cosine = Vector3.Dot(corner, axis) - vertical,
                Sine = Vector3.Dot(Vector3.Cross(Vector3.up, corner), axis)
            };
        }

        private static bool CachedPivotPlaneStaysAbove(PivotCornerCoefficients[] corners, int plane,
            float radians, float cosine, float sine, float minimum)
        {
            for (var index = plane * 8; index < plane * 8 + 8; index++)
            {
                var corner = corners[index];
                if (!PivotCornerStaysAbove(corner.Centre, corner.Cosine, corner.Sine,
                        radians, cosine, sine, minimum)) return false;
            }
            return true;
        }

        private static void BuildPersonYawGeometry(PersonYawGeometry geometry, Footprint physical, Footprint padded,
            Footprint obstacle, Vector3 pivot, bool allowSupportedContact)
        {
            geometry.Planes = 0;
            geometry.PaddedRequired = !allowSupportedContact;
            for (var corner = 0; corner < 8; corner++)
            {
                geometry.PhysicalCorners[corner] = PersonPivotCorner(physical, pivot, corner);
                if (!allowSupportedContact)
                    geometry.PaddedCorners[corner] = PersonPivotCorner(padded, pivot, corner);
            }
            var delta = physical.Centre - obstacle.Centre;
            var physicalRight = physical.Rotation * Vector3.right;
            var physicalUp = physical.Rotation * Vector3.up;
            var physicalForward = physical.Rotation * Vector3.forward;
            var paddedRight = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.right;
            var paddedUp = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.up;
            var paddedForward = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.forward;
            var obstacleRight = obstacle.Rotation * Vector3.right;
            var obstacleUp = obstacle.Rotation * Vector3.up;
            var obstacleForward = obstacle.Rotation * Vector3.forward;
            for (var axisIndex = 0; axisIndex < 15; axisIndex++)
            {
                var axis = axisIndex < 3 ? SelectBoxAxis(axisIndex, physicalRight, physicalUp, physicalForward) :
                    axisIndex < 6 ? SelectBoxAxis(axisIndex - 3, obstacleRight, obstacleUp, obstacleForward) :
                    Vector3.Cross(SelectBoxAxis((axisIndex - 6) / 3, physicalRight, physicalUp, physicalForward),
                        SelectBoxAxis((axisIndex - 6) % 3, obstacleRight, obstacleUp, obstacleForward));
                if (axis.sqrMagnitude <= 0.00000001f) continue;
                axis.Normalize();
                if (Vector3.Dot(delta, axis) < 0f) axis = -axis;
                var support = BoxSupport(axis, obstacle.HalfExtents, obstacleRight, obstacleUp, obstacleForward);
                var physicalGap = Vector3.Dot(delta, axis) -
                    BoxSupport(axis, physical.HalfExtents, physicalRight, physicalUp, physicalForward) - support;
                if (physicalGap < -0.005f || !allowSupportedContact && physicalGap < 0f) continue;
                var paddedGap = allowSupportedContact ? 0f : Vector3.Dot(padded.Centre - obstacle.Centre, axis) -
                    BoxSupport(axis, padded.HalfExtents, paddedRight, paddedUp, paddedForward) - support;
                if (!allowSupportedContact && paddedGap < 0f)
                    continue;
                var physicalMinimum = allowSupportedContact ? Mathf.Max(-0.005f, Mathf.Min(0f, physicalGap) - 0.00001f) : 0f;
                var paddedMinimum = allowSupportedContact ? Mathf.Min(0f, paddedGap) - 0.00001f : 0f;
                var plane = geometry.Planes++;
                geometry.PhysicalMinimum[plane] = physicalMinimum;
                geometry.PaddedMinimum[plane] = paddedMinimum;
                var centreDistance = Vector3.Dot(pivot - obstacle.Centre, axis) - support;
                for (var corner = 0; corner < 8; corner++)
                {
                    geometry.Physical[plane * 8 + corner] = MakePivotCornerCoefficients(
                        geometry.PhysicalCorners[corner], axis, centreDistance);
                    if (!allowSupportedContact)
                        geometry.Padded[plane * 8 + corner] = MakePivotCornerCoefficients(
                            geometry.PaddedCorners[corner], axis, centreDistance);
                }
            }
        }

        private static bool PersonYawHasSeparation(Footprint physical, Footprint padded,
            Footprint obstacle, Vector3 pivot, float yawDegrees, bool allowSupportedContact)
        {
            var delta = physical.Centre - obstacle.Centre;
            var physicalRight = physical.Rotation * Vector3.right;
            var physicalUp = physical.Rotation * Vector3.up;
            var physicalForward = physical.Rotation * Vector3.forward;
            var paddedRight = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.right;
            var paddedUp = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.up;
            var paddedForward = allowSupportedContact ? Vector3.zero : padded.Rotation * Vector3.forward;
            var obstacleRight = obstacle.Rotation * Vector3.right;
            var obstacleUp = obstacle.Rotation * Vector3.up;
            var obstacleForward = obstacle.Rotation * Vector3.forward;
            for (var axisIndex = 0; axisIndex < 15; axisIndex++)
            {
                var axis = axisIndex < 3 ? SelectBoxAxis(axisIndex, physicalRight, physicalUp, physicalForward) :
                    axisIndex < 6 ? SelectBoxAxis(axisIndex - 3, obstacleRight, obstacleUp, obstacleForward) :
                    Vector3.Cross(SelectBoxAxis((axisIndex - 6) / 3, physicalRight, physicalUp, physicalForward),
                        SelectBoxAxis((axisIndex - 6) % 3, obstacleRight, obstacleUp, obstacleForward));
                if (axis.sqrMagnitude <= 0.00000001f) continue;
                axis.Normalize();
                if (Vector3.Dot(delta, axis) < 0f) axis = -axis;
                var support = BoxSupport(axis, obstacle.HalfExtents, obstacleRight, obstacleUp, obstacleForward);
                var physicalGap = Vector3.Dot(delta, axis) -
                    BoxSupport(axis, physical.HalfExtents, physicalRight, physicalUp, physicalForward) - support;
                if (physicalGap < -0.005f || !allowSupportedContact && physicalGap < 0f) continue;
                var paddedGap = allowSupportedContact ? 0f : Vector3.Dot(padded.Centre - obstacle.Centre, axis) -
                    BoxSupport(axis, padded.HalfExtents, paddedRight, paddedUp, paddedForward) - support;
                if (!allowSupportedContact && paddedGap < 0f)
                    continue;
                var physicalMinimum = allowSupportedContact ? Mathf.Max(-0.005f, Mathf.Min(0f, physicalGap) - 0.00001f) : 0f;
                var paddedMinimum = allowSupportedContact ? Mathf.Min(0f, paddedGap) - 0.00001f : 0f;
                if (!PersonPivotPlaneStaysAbove(physical, pivot, obstacle.Centre, support, axis, yawDegrees, physicalMinimum) ||
                    !allowSupportedContact &&
                    !PersonPivotPlaneStaysAbove(padded, pivot, obstacle.Centre, support, axis, yawDegrees, paddedMinimum))
                    continue;
                return true;
            }
            return false;
        }

        private static Vector3 SelectBoxAxis(int axis, Vector3 right, Vector3 up, Vector3 forward) =>
            axis == 0 ? right : axis == 1 ? up : forward;

        private static float BoxSupport(Vector3 axis, Vector3 half, Vector3 right, Vector3 up, Vector3 forward) =>
            Mathf.Abs(Vector3.Dot(axis, right)) * half.x + Mathf.Abs(Vector3.Dot(axis, up)) * half.y +
            Mathf.Abs(Vector3.Dot(axis, forward)) * half.z;

        private static bool PersonPivotPlaneStaysAbove(Footprint shape, Vector3 pivot,
            Vector3 planePoint, float obstacleSupport, Vector3 axis, float yawDegrees, float minimum)
        {
            var centreDistance = Vector3.Dot(pivot - planePoint, axis) - obstacleSupport;
            var radians = yawDegrees * Mathf.Deg2Rad;
            var endCosine = Mathf.Cos(radians);
            var endSine = Mathf.Sin(radians);
            // The caller needs a certificate, not the value of an already failed
            // minimum. One violating corner conclusively rejects this plane.
            for (var index = 0; index < 8; index++)
            {
                var corner = PersonPivotCorner(shape, pivot, index);
                var vertical = corner.y * axis.y;
                if (!PivotCornerStaysAbove(centreDistance + vertical,
                    Vector3.Dot(corner, axis) - vertical,
                    Vector3.Dot(Vector3.Cross(Vector3.up, corner), axis), radians,
                    endCosine, endSine, minimum))
                    return false;
            }
            return true;
        }

        private static bool PivotCornerStaysAbove(float centre, float cosine, float sine,
            float radians, float endCosine, float endSine, float required)
        {
            var endpoint = Mathf.Min(centre + cosine, centre + cosine * endCosine + sine * endSine);
            // A failed endpoint already disproves the continuous certificate.
            if (endpoint < required) return false;
            if (Mathf.Abs(radians) <= 0.000001f) return true;
            if (Mathf.Abs(radians) <= Mathf.PI)
            {
                // With no translation the only interior minimum is opposite
                // (cosine,sine). A wedge test locates it without atan/acos/roots.
                var orientedSine = sine * Mathf.Sign(radians);
                var firstCross = -orientedSine;
                var secondCross = orientedSine * endCosine - cosine * endSine * Mathf.Sign(radians);
                if (Mathf.Abs(firstCross) > 0.0001f && Mathf.Abs(secondCross) > 0.0001f)
                {
                    var minimum = firstCross >= 0f && secondCross >= 0f
                        ? Mathf.Min(endpoint, centre - Mathf.Sqrt(cosine * cosine + sine * sine)) : endpoint;
                    // Preserve the original arithmetic at contact thresholds.
                    if (Mathf.Abs(minimum - required) > 0.0001f) return minimum >= required;
                }
            }
            return MinimumRotatingCornerClearance(centre, 0f, cosine, sine, radians) >= required;
        }

        private static bool PersonYawInsideBoundary(ConvexArenaBoundary boundary, Footprint padded,
            Vector3 pivot, float yawDegrees)
        {
            // A circle about the physical pivot encloses every authored corner
            // for the entire yaw. Strict interior admission avoids repeating the
            // corner/plane trigonometry; near any edge retain the exact certificate.
            var radiusSquared = 0f;
            for (var corner = 0; corner < 8; corner++)
                radiusSquared = Mathf.Max(radiusSquared,
                    Planar(PersonPivotCorner(padded, pivot, corner)).sqrMagnitude);
            if (boundary.SignedDistance(new Float2(pivot.x, pivot.z)) >
                Mathf.Sqrt(radiusSquared) + LivingTrafficProfile.BoundaryInsetPadding + 0.001f)
                return true;
            var vertices = boundary.Vertices;
            var yaw = Quaternion.AngleAxis(yawDegrees, Vector3.up);
            var end = new Footprint(pivot + yaw * (padded.Centre - pivot), padded.HalfExtents,
                yaw * padded.Rotation);
            for (var index = 0; index < vertices.Count; index++)
            {
                var a = vertices[index];
                var b = vertices[(index + 1) % vertices.Count];
                var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                if (edge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                var inward = Vector3.Cross(edge.normalized, Vector3.up);
                var point = new Vector3(a.X, pivot.y, a.Y);
                var inset = LivingTrafficProfile.BoundaryInsetPadding;
                var startGap = Vector3.Dot(padded.Centre - point, inward) - padded.Support(inward) - inset;
                var endGap = Vector3.Dot(end.Centre - point, inward) - end.Support(inward) - inset;
                if (startGap <= 0f ? endGap <= startGap + 0.00001f : endGap < 0f) return false;
                if (MinimumPersonPivotPlaneGap(padded, pivot, point, inset, inward, yawDegrees) <
                    Mathf.Min(0f, startGap) - 0.00001f) return false;
            }
            return true;
        }

        private int CollectArcBroadphase(LivingTrafficAgent agent, Vector3 centre, Vector3 half,
            float cornerRadius, float segmentDistance, float remainingDistance)
        {
            // The centre cannot travel farther than the sum of the next 20 segments.
            // Rebuild this local candidate set at each chunk boundary; a large whole
            // route box retained too many unrelated collider bounds to be useful.
            // Include the same rotational sweep padding as every precise box, using
            // sin(a) <= a and the motor's maximum curvature for a conservative bound.
            var maximumCurvature = Mathf.Abs(LivingTrafficAgent.VehicleSteeringCurvature(
                LivingTrafficProfile.VehicleMaximumFrontSteerDegrees, agent.MotionRig.WheelbaseMetres));
            var maximumPadding = cornerRadius * Mathf.Min(1f, maximumCurvature * segmentDistance * 0.5f);
            var sweepRadius = (half + new Vector3(maximumPadding, 0f, maximumPadding)).magnitude + 0.001f;
            var extent = new Vector3(remainingDistance + sweepRadius, sweepRadius, remainingDistance + sweepRadius);
            var count = Physics.OverlapBoxNonAlloc(centre, extent, arcBroadphaseHits,
                Quaternion.identity, obstacleMask, QueryTriggerInteraction.Ignore);
            if (count == arcBroadphaseHits.Length)
            {
                return -1;
            }
            var kept = 0;
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            for (var index = 0; index < count; index++)
            {
                var collider = arcBroadphaseHits[index];
                if (collider == null || collider.attachedRigidbody == agent.Body) continue;
                var bounds = collider.bounds;
                if (collider.attachedRigidbody == null && bounds.max.y <= supportY) continue;
                arcBroadphaseBounds[kept++] = bounds;
            }
            return kept;
        }

        private bool ArcSegmentMayContainObstacle(Vector3 centre, Vector3 half, Quaternion rotation,
            Vector3 displacement, int count)
        {
            var right = rotation * Vector3.right;
            var up = rotation * Vector3.up;
            var forward = rotation * Vector3.forward;
            var extent = new Vector3(
                Mathf.Abs(right.x) * half.x + Mathf.Abs(up.x) * half.y + Mathf.Abs(forward.x) * half.z,
                Mathf.Abs(right.y) * half.x + Mathf.Abs(up.y) * half.y + Mathf.Abs(forward.y) * half.z,
                Mathf.Abs(right.z) * half.x + Mathf.Abs(up.z) * half.y + Mathf.Abs(forward.z) * half.z);
            extent += new Vector3(Mathf.Abs(displacement.x), Mathf.Abs(displacement.y), Mathf.Abs(displacement.z)) * 0.5f;
            // Roundoff may only retain an unnecessary precise query, never hide one.
            extent += Vector3.one * 0.001f;
            var sweepBounds = new Bounds(centre + displacement * 0.5f, extent * 2f);
            for (var index = 0; index < count; index++)
            {
                var obstacle = arcBroadphaseBounds[index];
                if (!sweepBounds.Intersects(obstacle)) continue;
                // World-axis overlap is only a loose enclosure for a long turned
                // vehicle. Two body axes can prove the entire translated box is
                // separate; all uncertain pairs still use the original PhysX cast.
                var delta = obstacle.center - sweepBounds.center;
                var obstacleHalf = obstacle.extents;
                if (ArcProjectionSeparated(delta, obstacleHalf, half, right, up, forward, displacement, right) ||
                    ArcProjectionSeparated(delta, obstacleHalf, half, right, up, forward, displacement, forward)) continue;
                return true;
            }
            return false;
        }

        private static bool ArcProjectionSeparated(Vector3 delta, Vector3 obstacleHalf, Vector3 half,
            Vector3 right, Vector3 up, Vector3 forward, Vector3 displacement, Vector3 axis)
        {
            var support = Mathf.Abs(Vector3.Dot(right, axis)) * half.x +
                Mathf.Abs(Vector3.Dot(up, axis)) * half.y + Mathf.Abs(Vector3.Dot(forward, axis)) * half.z +
                Mathf.Abs(Vector3.Dot(displacement, axis)) * 0.5f +
                Mathf.Abs(axis.x) * obstacleHalf.x + Mathf.Abs(axis.y) * obstacleHalf.y +
                Mathf.Abs(axis.z) * obstacleHalf.z;
            return Mathf.Abs(Vector3.Dot(delta, axis)) > support + 0.002f;
        }

        internal static float ProbeVehicleReverseClearance(
            LivingTrafficAgent agent, Footprint footprint, Vector3 forward, float distance,
            float steeringDegrees, ConvexArenaBoundary boundary, Collider[] overlaps, RaycastHit[] casts,
            out Footprint endFootprint, out Collider blocker, out Vector3 blockerPoint, out int blockerReason)
        {
            // The motor and staged route use this exact complete physical sweep.
            // A side/rear slice used a different padding and falsely rejected valid
            // passages. Neither solid peer bodies nor upper-body obstacles disappear.
            endFootprint = footprint;
            blocker = null;
            blockerPoint = footprint.Centre;
            blockerReason = 0;
            if (overlaps == null || casts == null) { blockerReason = 4; return 0f; }
            forward = NormalizePlanar(forward, Vector3.forward);
            var reverse = -forward;
            var curvature = -LivingTrafficAgent.VehicleSteeringCurvature(steeringDegrees, agent.MotionRig.WheelbaseMetres);
            var segmentCount = Mathf.Max(1, Mathf.CeilToInt(distance / 0.1f));
            var segmentDistance = distance / segmentCount;
            var segmentYaw = curvature * segmentDistance * Mathf.Rad2Deg;
            var half = footprint.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding);
            var supportY = agent.CollectibleBody.WorldBounds.min.y + ProbeSupportTolerance;
            var centre = footprint.Centre;
            var rotation = footprint.Rotation;
            var travelled = 0f;
            for (var segment = 0; segment < segmentCount; segment++)
            {
                var direction = Quaternion.AngleAxis(segmentYaw * (segment + 0.5f), Vector3.up) * reverse;
                var nextCentre = centre + direction * segmentDistance;
                var nextRotation = Quaternion.AngleAxis(segmentYaw, Vector3.up) * rotation;
                var currentBody = new Footprint(centre, footprint.HalfExtents, rotation);
                var nextBody = new Footprint(nextCentre, footprint.HalfExtents, nextRotation);
                var sweepRotation = Quaternion.AngleAxis(segmentYaw * 0.5f, Vector3.up) * rotation;
                var turnPadding = new Vector2(half.x, half.z).magnitude *
                                  Mathf.Sin(Mathf.Abs(segmentYaw) * 0.5f * Mathf.Deg2Rad);
                var sweepHalf = half + new Vector3(turnPadding, 0f, turnPadding);
                if (boundary != null)
                {
                    var swept = new Footprint(centre, sweepHalf, sweepRotation);
                    if (!IsBoundarySweepFeasible(boundary,
                        new Footprint(centre, half, rotation), direction * segmentDistance,
                        segmentYaw, swept))
                    { blockerReason = 3; blockerPoint = centre; return travelled; }
                }
                var count = Physics.OverlapBoxNonAlloc(centre, sweepHalf, overlaps, sweepRotation,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (count == overlaps.Length) { blockerReason = 4; return travelled; }
                for (var hitIndex = 0; hitIndex < count; hitIndex++)
                {
                    var collider = overlaps[hitIndex];
                    if (!IsReverseSolid(collider, agent, supportY) ||
                        IsSeparatingFullFootprint(collider, agent, currentBody, nextBody, segmentYaw)) continue;
                    blocker = collider; blockerReason = 1;
                    blockerPoint = DiagnosticBlockerPoint(collider, centre);
                    return travelled;
                }
                count = Physics.BoxCastNonAlloc(centre, sweepHalf, direction, casts, sweepRotation,
                    segmentDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (count == casts.Length) { blockerReason = 4; return travelled; }
                var nearest = segmentDistance;
                for (var hitIndex = 0; hitIndex < count; hitIndex++)
                {
                    var hit = casts[hitIndex];
                    if (!IsReverseSolid(hit.collider, agent, supportY) ||
                        hit.distance <= 0.001f && IsSeparatingFullFootprint(hit.collider, agent, currentBody, nextBody, segmentYaw) ||
                        hit.distance >= nearest) continue;
                    nearest = hit.distance; blocker = hit.collider; blockerPoint = hit.point; blockerReason = 2;
                }
                if (nearest < segmentDistance - 0.0001f) return travelled + nearest;
                centre = nextCentre;
                rotation = nextRotation;
                endFootprint = nextBody;
                travelled += segmentDistance;
            }
            return distance;
        }

        private static bool IsReverseSolid(Collider collider, LivingTrafficAgent agent, float supportY)
        {
            return collider != null && collider.attachedRigidbody != agent.Body &&
                   collider.bounds.max.y > supportY && !IsNudgeableLightProp(collider, agent.Body) &&
                   !IsNudgeableReleasedCargo(collider, agent.Body);
        }

        private static bool IsSeparatingFullFootprint(Collider collider, LivingTrafficAgent agent,
            Footprint current, Footprint next, float yawDegrees)
        {
            if (collider is BoxCollider obstacleBox)
            {
                var ownBox = agent.FootprintCollider;
                if (ownBox == null) return false;
                var ownScale = ownBox.transform.lossyScale;
                var physicalHalf = Vector3.Scale(ownBox.size * 0.5f,
                    new Vector3(Mathf.Abs(ownScale.x), Mathf.Abs(ownScale.y), Mathf.Abs(ownScale.z)));
                // Restore the floor skin only for actual-intersection certification;
                // the padded query retains exactly the ordinary sensor dimensions.
                var floorOffset = Mathf.Max(0f, physicalHalf.y - current.HalfExtents.y);
                var physical = new Footprint(current.Centre - Vector3.up * floorOffset,
                    physicalHalf, current.Rotation);
                var padded = new Footprint(current.Centre,
                    current.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding),
                    current.Rotation);
                var obstacleScale = obstacleBox.transform.lossyScale;
                var obstacle = new Footprint(obstacleBox.transform.TransformPoint(obstacleBox.center),
                    Vector3.Scale(obstacleBox.size * 0.5f,
                        new Vector3(Mathf.Abs(obstacleScale.x), Mathf.Abs(obstacleScale.y), Mathf.Abs(obstacleScale.z))),
                    obstacleBox.transform.rotation);
                return HasNonWorseningBoxSeparation(physical, padded, obstacle,
                    next.Centre - current.Centre, yawDegrees);
            }
            // A front contact may safely be left behind. Include rotation of every
            // corner: centre motion alone must not excuse swinging the rear into a wall.
            var supported = collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider ||
                            collider is MeshCollider mesh && mesh.convex;
            if (!supported) return false;
            var point = collider.ClosestPoint(current.Centre);
            var normal = Planar(current.Centre - point);
            if (normal.sqrMagnitude <= MinimumPlanarMagnitudeSquared) return false;
            normal.Normalize();
            var currentGap = Vector3.Dot(current.Centre - point, normal) - current.Support(normal);
            var nextGap = Vector3.Dot(next.Centre - point, normal) - next.Support(normal);
            return nextGap > currentGap + 0.0001f && nextGap >= -0.005f;
        }

        private static bool HasNonWorseningBoxSeparation(Footprint physical, Footprint padded,
            Footprint obstacle, Vector3 displacement, float yawDegrees)
        {
            // Certify one fixed 3D SAT plane through the entire step. A tangent
            // contact may remain constant; a genuine new/deeper intersection may not.
            // The same test applies to a wall, vehicle, upright or fallen person.
            var delta = physical.Centre - obstacle.Centre;
            var yaw = yawDegrees * Mathf.Deg2Rad;
            for (var axisIndex = 0; axisIndex < 15; axisIndex++)
            {
                var axis = axisIndex < 3 ? physical.Rotation * LocalBoxAxis(axisIndex) :
                    axisIndex < 6 ? obstacle.Rotation * LocalBoxAxis(axisIndex - 3) :
                    Vector3.Cross(physical.Rotation * LocalBoxAxis((axisIndex - 6) / 3),
                        obstacle.Rotation * LocalBoxAxis((axisIndex - 6) % 3));
                if (axis.sqrMagnitude <= 0.00000001f) continue;
                axis.Normalize();
                if (Vector3.Dot(delta, axis) < 0f) axis = -axis;
                var obstacleSupport = obstacle.Support(axis);
                var physicalGap = Vector3.Dot(delta, axis) - physical.Support(axis) - obstacleSupport;
                if (physicalGap < -0.005f) continue;
                var paddedGap = Vector3.Dot(padded.Centre - obstacle.Centre, axis) -
                    padded.Support(axis) - obstacleSupport;
                // A free padded plane stays free. Existing padding overlap cannot
                // grow, and the actual body independently stays within contact skin.
                var paddedMinimum = Mathf.Min(0f, paddedGap);
                if (MinimumFootprintPlaneGap(physical, obstacle.Centre, obstacleSupport,
                        axis, displacement, yaw) < -0.005f ||
                    MinimumFootprintPlaneGap(padded, obstacle.Centre, obstacleSupport,
                        axis, displacement, yaw) < paddedMinimum - 0.00001f) continue;
                return true;
            }
            return false;
        }

        private static Vector3 LocalBoxAxis(int index) =>
            index == 0 ? Vector3.right : index == 1 ? Vector3.up : Vector3.forward;

        private static float MinimumFootprintPlaneGap(Footprint shape, Vector3 obstacleCentre,
            float obstacleSupport, Vector3 axis, Vector3 displacement, float yawRadians)
        {
            var centreDistance = Vector3.Dot(shape.Centre - obstacleCentre, axis) - obstacleSupport;
            var advance = Vector3.Dot(displacement, axis);
            // With no rotation each corner's distance is affine in translation;
            // its minimum occurs at an endpoint. Keep the original arithmetic
            // near the contact thresholds to avoid widening a floating-point waiver.
            if (yawRadians == 0f)
            {
                var linearMinimum = centreDistance - shape.Support(axis) + Mathf.Min(0f, advance);
                if (linearMinimum > 0.001f || linearMinimum < -0.006f)
                    return linearMinimum;
            }
            var minimum = float.PositiveInfinity;
            for (var index = 0; index < 8; index++)
            {
                var corner = shape.Rotation * new Vector3(
                    (index & 1) == 0 ? -shape.HalfExtents.x : shape.HalfExtents.x,
                    (index & 2) == 0 ? -shape.HalfExtents.y : shape.HalfExtents.y,
                    (index & 4) == 0 ? -shape.HalfExtents.z : shape.HalfExtents.z);
                // Yaw leaves the vertical component fixed. Keeping it here is what
                // preserves the real support plane instead of flattening it to XZ.
                var vertical = corner.y * axis.y;
                var cosine = Vector3.Dot(corner, axis) - vertical;
                var sine = Vector3.Dot(Vector3.Cross(Vector3.up, corner), axis);
                minimum = Mathf.Min(minimum, MinimumRotatingCornerClearance(
                    centreDistance + vertical, advance, cosine, sine, yawRadians));
            }
            return minimum;
        }

        private static Vector3 DiagnosticBlockerPoint(Collider collider, Vector3 centre)
        {
            if (collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider ||
                collider is MeshCollider mesh && mesh.convex) return collider.ClosestPoint(centre);
            return collider.bounds.ClosestPoint(centre);
        }

        private static bool IsSeparatingProbeContact(Collider collider, LivingTrafficAgent agent,
            Footprint current, Footprint next, float yawDegrees, bool requireEmptyVolume)
        {
            // A conservative person sensor may overlap even when the complete
            // authored body can continuously leave or remain tangent to this box.
            // Strict receiver-volume queries retain their existing policy.
            if (agent.Role == LivingTrafficRole.Person && !requireEmptyVolume && collider is BoxCollider personBox)
                return IsSeparatingPersonBoxFootprint(personBox, agent, current, next, yawDegrees);
            // Ordinary vehicle travel and reverse use the same full-body contact certificate.
            if (agent.Role == LivingTrafficRole.Vehicle && !requireEmptyVolume && collider is BoxCollider)
                return IsSeparatingFullFootprint(collider, agent, current, next, yawDegrees);
            return IsSeparatingFromOverlap(collider, current.Centre,
                NormalizePlanar(next.Centre - current.Centre, agent.MotorForward));
        }

        private struct PersonBoundaryMeshCertificate
        {
            public MeshCollider Collider;
            public Mesh Mesh;
            public ConvexArenaBoundary Boundary;
            public Matrix4x4 LocalToWorld;
            public Bounds Bounds;
            public int VertexCount;
            public uint IndexCount;
            public bool Outside;
        }

        private bool IsPersonMeshOutsideBoundary(Collider collider, ConvexArenaBoundary boundary)
        {
            if (boundary == null || !(collider is MeshCollider meshCollider) || meshCollider.convex ||
                meshCollider.attachedRigidbody != null) return false;
            var mesh = meshCollider.sharedMesh;
            if (mesh == null || !mesh.isReadable || mesh.subMeshCount != 1 ||
                mesh.GetTopology(0) != MeshTopology.Triangles) return false;
            var matrix = meshCollider.transform.localToWorldMatrix;
            var vertexCount = mesh.vertexCount;
            var indexCount = mesh.subMeshCount == 1 ? mesh.GetIndexCount(0) : 0;
            var bounds = mesh.bounds;
            var id = meshCollider.GetInstanceID();
            if (personBoundaryMeshes.TryGetValue(id, out var cached) && cached.Collider == meshCollider &&
                cached.Mesh == mesh && ReferenceEquals(cached.Boundary, boundary) &&
                cached.LocalToWorld.Equals(matrix) && cached.Bounds.Equals(bounds) &&
                cached.VertexCount == vertexCount && cached.IndexCount == indexCount)
                return cached.Outside;
            var outside = false;
            // This is a bounded proof for authored static meshes, not an exemption
            // for arbitrary non-convex geometry or an enclosing mesh AABB.
            if (mesh.isReadable && vertexCount >= 3 && vertexCount <= 256 &&
                indexCount >= 3 && indexCount <= 1536 && indexCount % 3 == 0 &&
                mesh.GetTopology(0) == MeshTopology.Triangles)
            {
                mesh.GetVertices(personBoundaryMeshVertices);
                mesh.GetTriangles(personBoundaryMeshTriangles, 0);
                outside = PersonMeshTrianglesOutsideBoundary(boundary, matrix);
            }
            // A full cache only loses the optimisation, never the geometric
            // certificate. New static colliders therefore cannot grow managed storage.
            if (personBoundaryMeshes.ContainsKey(id) || personBoundaryMeshes.Count < ProbeHitCapacity)
            personBoundaryMeshes[id] = new PersonBoundaryMeshCertificate
            {
                Collider = meshCollider, Mesh = mesh, Boundary = boundary, LocalToWorld = matrix,
                Bounds = bounds, VertexCount = vertexCount, IndexCount = indexCount, Outside = outside
            };
            return outside;
        }

        private bool PersonMeshTrianglesOutsideBoundary(ConvexArenaBoundary boundary, Matrix4x4 matrix)
        {
            var vertices = personBoundaryMeshVertices;
            var triangles = personBoundaryMeshTriangles;
            if (triangles.Count == 0 || triangles.Count % 3 != 0) return false;
            for (var i = 0; i < vertices.Count; i++)
            {
                var point = matrix.MultiplyPoint3x4(vertices[i]);
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return false;
                vertices[i] = point;
            }
            var edges = boundary.Vertices;
            for (var i = 0; i < triangles.Count; i += 3)
            {
                var ia = triangles[i]; var ib = triangles[i + 1]; var ic = triangles[i + 2];
                if (ia < 0 || ia >= vertices.Count || ib < 0 || ib >= vertices.Count ||
                    ic < 0 || ic >= vertices.Count) return false;
                var a = vertices[ia]; var b = vertices[ib]; var c = vertices[ic];
                if (Vector3.Cross(b - a, c - a).sqrMagnitude <= 0.000000000001f) return false;
                var triangleOutside = false;
                for (var edgeIndex = 0; edgeIndex < edges.Count; edgeIndex++)
                {
                    var start = edges[edgeIndex]; var end = edges[(edgeIndex + 1) % edges.Count];
                    if (!float.IsFinite(start.X) || !float.IsFinite(start.Y) ||
                        !float.IsFinite(end.X) || !float.IsFinite(end.Y)) return false;
                    var edge = new Vector3(end.X - start.X, 0f, end.Y - start.Y);
                    if (edge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                    var inward = Vector3.Cross(edge.normalized, Vector3.up);
                    var point = new Vector3(start.X, 0f, start.Y);
                    // A triangle is a convex combination of its vertices. One
                    // exterior half-plane containing all three contains the whole
                    // triangle. The 10 um float tolerance is far below the existing
                    // 0.15 m inset retained by the continuous person certificate.
                    if (Vector3.Dot(a - point, inward) > 0.00001f ||
                        Vector3.Dot(b - point, inward) > 0.00001f ||
                        Vector3.Dot(c - point, inward) > 0.00001f) continue;
                    triangleOutside = true;
                    break;
                }
                if (!triangleOutside) return false;
            }
            return true;
        }

        private static bool IsSeparatingPersonBoxFootprint(BoxCollider obstacleBox, LivingTrafficAgent agent,
            Footprint current, Footprint next, float yawDegrees)
        {
            // Person segments are straight after the separate pivot-yaw certificate.
            if (Mathf.Abs(yawDegrees) > 0.000001f ||
                !TryReadPersonTranslationFootprints(obstacleBox, agent, current,
                    out var physical, out var padded, out var obstacle)) return false;
            return HasNonWorseningBoxSeparation(physical, padded, obstacle,
                next.Centre - current.Centre, yawDegrees);
        }

        private static bool TryReadPersonTranslationFootprints(BoxCollider obstacleBox, LivingTrafficAgent agent,
            Footprint current, out Footprint physical, out Footprint padded, out Footprint obstacle)
        {
            physical = padded = obstacle = default;
            var ownBox = agent.FootprintCollider;
            if (ownBox == null) return false;
            physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(ownBox), agent.Body);
            var sensor = PersonPhysicsFootprint(ReadColliderFootprint(ownBox), agent.Body);
            // Restore the full authored hull and its complete floor-trim offset at
            // the already-yawed pose. Both whole-segment and prefix checks use it.
            var delta = current.Rotation * Quaternion.Inverse(sensor.Rotation);
            physical = new Footprint(current.Centre + delta * (physical.Centre - sensor.Centre),
                physical.HalfExtents, current.Rotation);
            padded = new Footprint(current.Centre,
                current.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding),
                current.Rotation);
            obstacle = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(obstacleBox),
                obstacleBox.attachedRigidbody);
            return true;
        }

        private static float CertifiedPersonBoxTranslationPrefix(BoxCollider obstacleBox, LivingTrafficAgent agent,
            Footprint current, Footprint next)
        {
            if (!TryReadPersonTranslationFootprints(obstacleBox, agent, current,
                out var physical, out var padded, out var obstacle)) return 0f;
            var displacement = next.Centre - current.Centre;
            var distance = displacement.magnitude;
            if (distance <= 0.001f) return 0f;
            var delta = physical.Centre - obstacle.Centre;
            var bestFraction = 0f;
            // For a straight segment each fixed separating-plane gap is linear.
            // Solve the same physical-skin and nonworsening-padding inequalities
            // as the whole-segment certificate, then verify the returned prefix
            // with that unchanged certificate. This adds no physics queries.
            for (var axisIndex = 0; axisIndex < 15; axisIndex++)
            {
                var axis = axisIndex < 3 ? physical.Rotation * LocalBoxAxis(axisIndex) :
                    axisIndex < 6 ? obstacle.Rotation * LocalBoxAxis(axisIndex - 3) :
                    Vector3.Cross(physical.Rotation * LocalBoxAxis((axisIndex - 6) / 3),
                        obstacle.Rotation * LocalBoxAxis((axisIndex - 6) % 3));
                if (axis.sqrMagnitude <= 0.00000001f) continue;
                axis.Normalize();
                if (Vector3.Dot(delta, axis) < 0f) axis = -axis;
                var support = obstacle.Support(axis);
                var physicalGap = Vector3.Dot(delta, axis) - physical.Support(axis) - support;
                if (physicalGap < -0.005f) continue;
                var paddedGap = Vector3.Dot(padded.Centre - obstacle.Centre, axis) - padded.Support(axis) - support;
                var advance = Vector3.Dot(displacement, axis);
                var fraction = advance >= 0f ? 1f : Mathf.Min(1f,
                    Mathf.Min((physicalGap + 0.005f) / -advance,
                        (Mathf.Max(0f, paddedGap) + 0.00001f) / -advance));
                bestFraction = Mathf.Max(bestFraction, fraction);
            }
            // Stay inside the solved limit and below the caller's full-step epsilon.
            var prefix = Mathf.Max(0f, bestFraction * distance - 0.001f);
            return prefix > 0f && HasNonWorseningBoxSeparation(physical, padded, obstacle,
                displacement * (prefix / distance), 0f) ? prefix : 0f;
        }

        private static bool IsSeparatingFromOverlap(Collider collider, Vector3 centre, Vector3 direction)
        {
            if (collider == null) return false;
            // Unity does not support ClosestPoint on terrain or non-convex meshes.
            // Those shapes retain conservative blocking rather than guessing a normal.
            var supportsClosestPoint = collider is BoxCollider || collider is SphereCollider ||
                                       collider is CapsuleCollider || collider is MeshCollider mesh && mesh.convex;
            if (!supportsClosestPoint) return false;
            var away = Planar(centre - collider.ClosestPoint(centre));
            // A padded sensor touching a wall behind the actor must not forbid an
            // outward escape. A centre inside the solid has no reliable escape normal
            // and remains blocked; physical contacts are still resolved by Rigidbody.
            return away.sqrMagnitude > MinimumPlanarMagnitudeSquared &&
                   Vector3.Dot(away.normalized, direction) > 0.25f;
        }

        private bool IsBlockingCollider(
            Collider collider, LivingTrafficAgent agent, float supportY, Vector3 travelDirection,
            bool requireEmptyVolume = false, bool fullPhysicalObstacles = false)
        {
            if (collider == null) return false;
            var obstacleBody = collider.attachedRigidbody;
            if (obstacleBody == agent.Body) return false;
            if (obstacleBody == null) return collider.bounds.max.y > supportY;
            // The receiver's displacement must contain no unchecked body or chain.
            // This strict query intentionally does not inherit contact exceptions.
            if (requireEmptyVolume) return collider.bounds.max.y > supportY;
            // Released cargo can still overlap its carrier's enclosing footprint
            // while resting on the physical bed. Treating each loose vegetable as
            // an immovable wall prevents every certified post-impact exit.
            if (agent.Role == LivingTrafficRole.Vehicle && IsNudgeableReleasedCargo(collider, agent.Body)) return false;
            if (fullPhysicalObstacles) return collider.bounds.max.y > supportY;
            // Pair prediction owns moving peers. A same-speed leader is not a parked
            // wall at its current position, and a follower must not stop its leader.
            if (agentOrdersByBody.TryGetValue(obstacleBody, out var otherIndex) &&
                orderedAgents[otherIndex].IsMotorEligible)
            {
                var other = orderedAgents[otherIndex];
                if (agent.Role == LivingTrafficRole.Vehicle)
                {
                    if (other.Role == LivingTrafficRole.Person && !other.IsInPersonReaction &&
                        Vector3.Dot(other.Body.rotation * Vector3.up, Vector3.up) > 0.95f)
                        return false;
                    var approach = queueApproaches[agent.CoordinatorOrder];
                    if (approach.Active && approach.PartnerIndex == otherIndex &&
                        Vector3.Dot(travelDirection, approach.Heading) >= 0.995f) return false;
                }
                var ourVelocity = predictedPairVelocities[agent.CoordinatorOrder];
                var otherVelocity = predictedPairVelocities[otherIndex];
                var sameDirection = Vector3.Dot(agent.MotorForward, other.MotorForward) > 0.85f &&
                                    Vector3.Dot(travelDirection, other.MotorForward) > 0.8f;
                if (sameDirection)
                {
                    var relativePosition = other.Body.position - agent.Body.position;
                    if (Vector3.Dot(relativePosition, travelDirection) < -0.1f) return false;
                    if (otherVelocity.sqrMagnitude > 0.0225f &&
                        Vector3.Dot(otherVelocity - ourVelocity, travelDirection) >= -0.05f) return false;
                }
                return true;
            }
            // Tiny, light, freely dynamic props can be nudged by the accepted physical
            // car motor. Treating them as immovable walls creates a traffic barricade.
            // Heavy/tall objects, position constraints and kinematic bodies stay solid.
            if (agent.Role == LivingTrafficRole.Vehicle &&
                (UsesExtendedDowntownManeuvers
                    ? IsDowntownForwardNudgeableProp(collider, agent.Body)
                    : IsNudgeableLightProp(collider, agent.Body))) return false;
            return true;
        }

        private bool IsDowntownForwardNudgeableProp(Collider collider, Rigidbody vehicleBody)
        {
            // Reached only by ordinary forward sensing: strict empty volumes and
            // full retained-route certificates return earlier in IsBlockingCollider.
            // Use the complete physical union, never a small child collider alone.
            if (!UsesExtendedDowntownManeuvers || collider == null || vehicleBody == null) return false;
            var obstacleBody = collider.attachedRigidbody;
            if (obstacleBody == null || obstacleBody == vehicleBody || obstacleBody.isKinematic ||
                (obstacleBody.constraints & RigidbodyConstraints.FreezePosition) != 0 ||
                obstacleBody.mass > vehicleBody.mass * 0.3f ||
                obstacleBody.TryGetComponent<LivingTrafficAgent>(out _) ||
                !obstacleBody.TryGetComponent<RuntimeCollectibleBody>(out var collectible) ||
                collectible.State != CaptureLifecycleState.Grounded || collectible.IsRevealInProgress ||
                collectible.IsAnchoredWhileGrounded) return false;
            var bounds = new Bounds();
            var foundSolid = false;
            for (var index = 0; index < collectible.CachedColliderCount; index++)
            {
                var solid = collectible.CachedColliderAt(index);
                if (solid == null || !solid.enabled || !solid.gameObject.activeInHierarchy ||
                    solid.isTrigger || solid.attachedRigidbody != obstacleBody) continue;
                if (foundSolid) bounds.Encapsulate(solid.bounds);
                else { bounds = solid.bounds; foundSolid = true; }
            }
            var size = bounds.size;
            return foundSolid && size.y <= 1.05f && Mathf.Max(size.x, size.z) <= 1.5f;
        }

        private static bool IsNudgeableReleasedCargo(Collider collider, Rigidbody vehicleBody)
        {
            var other = collider != null ? collider.attachedRigidbody : null;
            if (other == null || other == vehicleBody || other.isKinematic ||
                (other.constraints & RigidbodyConstraints.FreezePosition) != 0 ||
                other.mass > vehicleBody.mass * .3f ||
                !other.TryGetComponent<RuntimeCollectibleBody>(out var food) ||
                food.CargoCarrier == null || food.CargoCarrier.IsCarrying(food) ||
                food.State != CaptureLifecycleState.Grounded || food.IsRevealInProgress ||
                food.IsAnchoredWhileGrounded) return false;
            var size = food.WorldBounds.size;
            return size.y <= 1.05f && Mathf.Max(size.x, size.z) <= 1.5f;
        }

        internal static bool IsNudgeableLightProp(Collider collider, Rigidbody vehicleBody)
        {
            if (collider == null || vehicleBody == null) return false;
            var obstacleBody = collider.attachedRigidbody;
            if (obstacleBody == null || obstacleBody == vehicleBody || obstacleBody.isKinematic ||
                (obstacleBody.constraints & RigidbodyConstraints.FreezePosition) != 0 ||
                obstacleBody.TryGetComponent<LivingTrafficAgent>(out _)) return false;
            if (obstacleBody.TryGetComponent<RuntimeCollectibleBody>(out var collectible) &&
                (collectible.State != CaptureLifecycleState.Grounded || collectible.IsRevealInProgress ||
                 collectible.IsAnchoredWhileGrounded)) return false;
            var size = collider.bounds.size;
            return obstacleBody.mass <= vehicleBody.mass * 0.3f && size.y <= 0.5f &&
                   Mathf.Max(size.x, size.z) <= 1f;
        }

        private bool WouldEnterRetainedVehicleTurn(int ownerIndex, int yieldingIndex)
        {
            var owner = orderedAgents[ownerIndex];
            var yielding = orderedAgents[yieldingIndex];
            if (owner.Role != LivingTrafficRole.Vehicle || yielding.Role != LivingTrafficRole.Vehicle ||
                !vehicleBypassCourseActive[ownerIndex] || obstacleBlocked[ownerIndex] ||
                owner.CommandedSpeed <= 0.1f || Planar(owner.Body.linearVelocity).sqrMagnitude <= 0.0225f ||
                wasFleeing[ownerIndex] || wasFleeing[yieldingIndex] ||
                vehicleManeuvers[ownerIndex].Active || vehicleManeuvers[yieldingIndex].Active ||
                owner.IsInStuckRecovery || yielding.IsInStuckRecovery ||
                owner.VehicleRecoveryRequested || yielding.VehicleRecoveryRequested ||
                queueApproaches[ownerIndex].Active || queueApproaches[yieldingIndex].Active ||
                queueReceiverOwners[ownerIndex] >= 0 || queueReceiverOwners[yieldingIndex] >= 0 ||
                Vector3.Dot(owner.MotorForward, yielding.MotorForward) > 0.65f ||
                Vector3.Dot(owner.Body.rotation * Vector3.up, Vector3.up) < 0.95f ||
                Vector3.Dot(yielding.Body.rotation * Vector3.up, Vector3.up) < 0.95f) return false;

            var heading = vehicleBypassCourseHeadings[ownerIndex];
            if (Vector3.Dot(owner.MotorForward, heading) >= 0.999f) return false;
            var footprint = ReadFootprint(ownerIndex);
            var peer = ReadFootprint(yieldingIndex);
            var distance = VehicleCoursePlanningDistance(owner, footprint, heading, owner.Profile.ObstacleLookahead);
            // Test the next unyielded cruise command as well as measured momentum.
            // Using the already-yielded zero command would release and brake again
            // each decision while the same turn is still being completed.
            var speed = Mathf.Max(yielding.Profile.CruiseSpeed, Planar(yielding.Body.linearVelocity).magnitude);
            var stoppingDistance = speed * speed / (2f * Mathf.Max(0.01f, yielding.Profile.MaximumAcceleration)) +
                speed * DecisionIntervalSeconds + 0.15f;
            var broadphase = distance + footprint.HalfExtents.magnitude + peer.HalfExtents.magnitude + stoppingDistance;
            if (Planar(peer.Centre - footprint.Centre).sqrMagnitude > broadphase * broadphase) return false;
            var peerTravel = NormalizePlanar(yielding.MotorForward, yielding.SteeringHeading) * stoppingDistance;
            var peerLocalTravel = Quaternion.Inverse(peer.Rotation) * peerTravel * 0.5f;
            var entryEnvelope = new Footprint(peer.Centre + peerTravel * 0.5f,
                peer.HalfExtents + new Vector3(Mathf.Abs(peerLocalTravel.x), Mathf.Abs(peerLocalTravel.y),
                    Mathf.Abs(peerLocalTravel.z)), peer.Rotation);
            var forward = owner.MotorForward;
            var count = Mathf.Max(ArcSegmentCount, Mathf.CeilToInt(distance / 0.1f));
            var step = distance / count;
            var enters = false;
            for (var segment = 0; segment < count; segment++)
            {
                var turn = Vector3.SignedAngle(forward, heading, Vector3.up);
                var yaw = LivingTrafficAgent.VehicleSteeringCurvature(turn, owner.MotionRig.WheelbaseMetres) * step * Mathf.Rad2Deg;
                yaw = Mathf.Clamp(yaw, -Mathf.Abs(turn), Mathf.Abs(turn));
                var midpointRotation = Quaternion.AngleAxis(yaw * 0.5f, Vector3.up);
                var travel = midpointRotation * forward * step;
                var rotation = midpointRotation * footprint.Rotation;
                var half = footprint.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding);
                var padding = new Vector2(half.x, half.z).magnitude * Mathf.Sin(Mathf.Abs(yaw) * 0.5f * Mathf.Deg2Rad);
                var localTravel = Quaternion.Inverse(rotation) * travel * 0.5f;
                var swept = new Footprint(footprint.Centre + travel * 0.5f,
                    half + new Vector3(padding + Mathf.Abs(localTravel.x), Mathf.Abs(localTravel.y),
                        padding + Mathf.Abs(localTravel.z)), rotation);
                // Never hold a peer that already occupies the route: it must be
                // free to leave. This guard only prevents a new entry, and has no
                // latch after the owner stops, loses its course or finishes turning.
                if (PredictFootprintConflict(swept, peer, Planar(peer.Centre - swept.Centre),
                    Vector3.zero, 0f, out _)) return false;
                if (PredictFootprintConflict(swept, entryEnvelope, Planar(entryEnvelope.Centre - swept.Centre),
                    Vector3.zero, 0f, out _)) enters = true;
                footprint = new Footprint(footprint.Centre + travel, footprint.HalfExtents,
                    Quaternion.AngleAxis(yaw, Vector3.up) * footprint.Rotation);
                forward = Quaternion.AngleAxis(yaw, Vector3.up) * forward;
            }
            return enters;
        }

        private bool TryPersonContactDeparture(LivingTrafficAgent agent, int index, float baseSpeed,
            ConvexArenaBoundary boundary, out float speed)
        {
            speed = 0f;
            if (agent.IsInPersonReaction || agent.TryGetActivePersonTurn(out _) ||
                agent.Body.angularVelocity.sqrMagnitude > 0.000001f) return false;
            var heading = agent.MotorForward;
            var measured = Planar(agent.Body.linearVelocity);
            if ((measured - heading * Vector3.Dot(measured, heading)).sqrMagnitude > 0.0004f) return false;
            var boundaryHeading = heading;
            var boundedSpeed = baseSpeed;
            ApplyBoundarySteering(agent, boundary, ref boundaryHeading, ref boundedSpeed);
            if ((boundaryHeading - heading).sqrMagnitude > 0.00000001f) return false;
            var lookahead = Mathf.Max(agent.Profile.ObstacleLookahead,
                measured.sqrMagnitude / (2f * agent.Profile.MaximumAcceleration) +
                measured.magnitude * DecisionIntervalSeconds + 0.85f);
            var clearance = ProbeArcClearance(agent, ReadFootprint(index), heading, lookahead, false, boundary);
            if (!PersonCourseCanAdvance(agent, clearance, lookahead, boundedSpeed)) return false;
            var safeSpeed = Mathf.Max(0f, Mathf.Sqrt(2f * agent.Profile.MaximumAcceleration *
                Mathf.Max(0f, clearance - ObstacleBrakingReserve(agent))) -
                agent.Profile.MaximumAcceleration * DecisionIntervalSeconds);
            var proposedSpeed = clearance >= lookahead - 0.001f ? boundedSpeed : Mathf.Min(boundedSpeed, safeSpeed);
            var physical = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(agent.FootprintCollider), agent.Body);
            var padded = new Footprint(physical.Centre,
                physical.HalfExtents + new Vector3(PairSafetyPadding, 0f, PairSafetyPadding), physical.Rotation);
            var velocity = heading * Mathf.Max(proposedSpeed, measured.magnitude);
            for (var otherIndex = 0; otherIndex < orderedAgents.Length; otherIndex++)
            {
                if (otherIndex == index) continue;
                var other = orderedAgents[otherIndex];
                if (!other.IsMotorEligible) continue;
                var peer = PersonPhysicsFootprint(ReadUntrimmedColliderFootprint(other.FootprintCollider), other.Body);
                var relativePosition = Planar(peer.Centre - physical.Centre);
                var relativeVelocity = predictedPairVelocities[otherIndex] - velocity;
                if (!PredictFootprintConflict(physical, peer, relativePosition, relativeVelocity,
                    PairSafetyPadding, out _)) continue;
                // A stationary peer's padded contact may be left tangentially only
                // when a continuous full-body SAT plane remains separated. Keep the
                // full pair padding: an existing overlap of that padding cannot grow.
                if (other.Role != LivingTrafficRole.Person || other.IsInPersonReaction ||
                    other.CommandedSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold ||
                    Planar(other.Body.linearVelocity).sqrMagnitude > 0.0004f ||
                    other.Body.angularVelocity.sqrMagnitude > 0.000001f ||
                    PredictFootprintConflict(physical, peer, relativePosition, Vector3.zero, 0f, out _) ||
                    !HasNonWorseningBoxSeparation(physical, padded, peer,
                        -relativeVelocity * PairPredictionSeconds, 0f)) return false;
            }
            speed = proposedSpeed;
            return true;
        }

        private void BuildPairFlow(float now, ConvexArenaBoundary boundary)
        {
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                pairAvoidance[index] = Vector3.zero;
                pairSpeedScale[index] = 1f;
                pairTurnYield[index] = false;
                predictedPairVelocities[index] = orderedAgents[index].IsMotorEligible
                    ? PairPredictionVelocity(orderedAgents[index], index) : Vector3.zero;
            }

            UpdateQueueApproaches(now, boundary);
            for (var firstIndex = 0; firstIndex < orderedAgents.Length; firstIndex++)
            {
                var first = orderedAgents[firstIndex];
                if (!first.IsMotorEligible) continue;
                var firstFootprint = ReadFootprint(firstIndex);
                for (var secondIndex = firstIndex + 1; secondIndex < orderedAgents.Length; secondIndex++)
                {
                    var second = orderedAgents[secondIndex];
                    if (!second.IsMotorEligible) continue;
                    var turnYieldingIndex = FirstAgentYields(first, second) ? firstIndex : secondIndex;
                    var turnOwnerIndex = turnYieldingIndex == firstIndex ? secondIndex : firstIndex;
                    if (WouldEnterRetainedVehicleTurn(turnOwnerIndex, turnYieldingIndex))
                    {
                        pairSpeedScale[turnYieldingIndex] = 0f;
                        pairTurnYield[turnYieldingIndex] = true;
                    }
                    var relativePosition = Planar(second.Body.position - first.Body.position);
                    var firstPrediction = predictedPairVelocities[firstIndex];
                    var secondPrediction = predictedPairVelocities[secondIndex];
                    var relativeVelocity = secondPrediction - firstPrediction;
                    var broadphaseDistance = first.PlacementClearanceRadius + second.PlacementClearanceRadius +
                                             PairBroadphasePadding + relativeVelocity.magnitude * PairPredictionSeconds;
                    if (relativePosition.sqrMagnitude > broadphaseDistance * broadphaseDistance) continue;
                    var secondFootprint = ReadFootprint(secondIndex);
                    relativePosition = Planar(secondFootprint.Centre - firstFootprint.Centre);
                    var touching = PredictFootprintConflict(firstFootprint, secondFootprint,
                        relativePosition, Vector3.zero, 0.01f, out _);
                    if (!PredictFootprintConflict(firstFootprint, secondFootprint,
                            relativePosition, relativeVelocity, PairSafetyPadding, out var collisionAt)) continue;
                    if (!touching && collisionAt <= 0.0001f &&
                        Vector3.Dot(relativePosition, relativeVelocity) >= 0f) continue;

                    var urgency = touching ? 1f : 1f - Mathf.Clamp01(collisionAt / PairPredictionSeconds);
                    if (urgency <= 0.001f) continue;
                    if (first.Role != second.Role)
                    {
                        var vehicleIndex = first.Role == LivingTrafficRole.Vehicle ? firstIndex : secondIndex;
                        var personIndex = first.Role == LivingTrafficRole.Person ? firstIndex : secondIndex;
                        var vehicle = orderedAgents[vehicleIndex];
                        var person = orderedAgents[personIndex];
                        var awayFromCar = Planar(person.Body.position - vehicle.Body.position);
                        var lateral = NormalizePlanar(Vector3.Cross(Vector3.up, vehicle.MotorForward), Vector3.right);
                        var sideDistance = Vector3.Dot(awayFromCar, lateral);
                        if (sideDistance < -0.01f || Mathf.Abs(sideDistance) <= 0.01f &&
                            (LivingTrafficAgent.MixHash(vehicle.StableSeed, person.StableSeed, 0x46bc92efu, 0x970b612du) & 1u) != 0u)
                            lateral = -lateral;
                        if (!person.IsInPersonReaction &&
                            Vector3.Dot(person.Body.rotation * Vector3.up, Vector3.up) > 0.95f)
                        {
                            // Upright people receive escape intent; the car keeps its
                            // physical course instead of braking before every contact.
                            pairAvoidance[personIndex] += NormalizePlanar(
                                lateral + NormalizePlanar(awayFromCar, lateral) * 0.35f, lateral) * urgency;
                        }
                        else
                        {
                            // XZ overlap can persist while a car safely leaves a
                            // supported person's side/roof contact. Keep future
                            // crossing/oncoming yields unless the complete relative
                            // physical course is continuously separated in full3D.
                            if (touching && HasSeparatedVehicleCoursePastDownPerson(vehicleIndex, personIndex))
                                continue;
                            pairAvoidance[vehicleIndex] += NormalizePlanar(
                                -awayFromCar + lateral * 0.6f, lateral) * urgency;
                            pairSpeedScale[vehicleIndex] = Mathf.Min(pairSpeedScale[vehicleIndex],
                                Mathf.Clamp01(collisionAt / 0.8f));
                        }
                        continue;
                    }
                    if (queueApproaches[firstIndex].Active && queueApproaches[firstIndex].PartnerIndex == secondIndex ||
                        queueApproaches[secondIndex].Active && queueApproaches[secondIndex].PartnerIndex == firstIndex)
                        continue;
                    var axis = NormalizePlanar(relativePosition, first.MotorForward);
                    var firstForward = NormalizePlanar(first.MotorForward, axis);
                    var secondForward = NormalizePlanar(second.MotorForward, -axis);
                    var aligned = Vector3.Dot(firstForward, secondForward) > 0.65f;
                    var following = aligned && Mathf.Abs(Vector3.Dot(axis, firstForward)) > 0.55f;
                    var firstYields = following ? Vector3.Dot(axis, firstForward) > 0f : FirstAgentYields(first, second);
                    var pairHash = LivingTrafficAgent.MixHash(first.StableSeed, second.StableSeed,
                        0x9e3779b9u, 0x243f6a88u);
                    var side = (pairHash & 1u) == 0u ? -1f : 1f;
                    var tangent = Quaternion.AngleAxis(side * 90f, Vector3.up) * axis;
                    var firstEscape = NormalizePlanar(tangent - axis * (touching ? 0.4f : 0.1f), tangent);
                    var firstAvoidance = firstYields ? 1f : (following ? 0f : 0.3f);
                    var secondAvoidance = firstYields ? (following ? 0f : 0.3f) : 1f;
                    pairAvoidance[firstIndex] += firstEscape * urgency * firstAvoidance;
                    pairAvoidance[secondIndex] -= firstEscape * urgency * secondAvoidance;

                    // Only the trailing/yielding actor loses cruise speed. A leader must
                    // be allowed to open the gap; parallel/diverging boxes never get here.
                    var yieldingScale = Mathf.Clamp01(collisionAt / 0.8f);
                    if (firstYields) pairSpeedScale[firstIndex] = Mathf.Min(pairSpeedScale[firstIndex], yieldingScale);
                    else pairSpeedScale[secondIndex] = Mathf.Min(pairSpeedScale[secondIndex], yieldingScale);
                }
            }
        }

        public bool TryGetQueueApproach(int order, out int partnerOrder, out float elapsedSeconds,
            out float recipientProgress, out bool madeProgress)
        {
            InitializeIfNeeded();
            if (order < 0 || order >= orderedAgents.Length) throw new ArgumentOutOfRangeException(nameof(order));
            var approach = queueApproaches[order];
            partnerOrder = approach.HasAttempt ? approach.PartnerIndex : -1;
            elapsedSeconds = approach.Elapsed;
            recipientProgress = approach.Progress;
            madeProgress = approach.Progress >= QueueMinimumProgress;
            return approach.Active;
        }

        private void EndQueueApproach(int index, float now)
        {
            ref var approach = ref queueApproaches[index];
            if (!approach.Active) return;
            if (decisionGeometryAgent != null) ClearDecisionGeometry();
            queuePartnerRetryUntil[index * orderedAgents.Length + approach.PartnerIndex] = now + QueueRetrySeconds;
            approach.Active = false;
        }

        private void AdvanceQueueApproach(int index, float now, float fixedDeltaTime)
        {
            ref var approach = ref queueApproaches[index];
            if (!approach.Active) return;
            var recipient = orderedAgents[approach.PartnerIndex];
            approach.Progress = Vector3.Dot(Planar(recipient.Body.position - approach.RecipientStart), approach.Heading);
            if (!orderedAgents[index].IsMotorEligible || !recipient.IsMotorEligible ||
                recipient.Generation != approach.PartnerGeneration ||
                approach.Elapsed + fixedDeltaTime > QueueAttemptSeconds + 0.000001f ||
                approach.Progress >= QueueReceiverClearance)
            {
                EndQueueApproach(index, now);
                // Enforce the time cap at physics frequency, not the 10 Hz decision rate.
                obstacleBlocked[index] = true;
                blockedClearSeconds[index] = 0f;
                orderedAgents[index].SetBlockedByObstacle(true);
                orderedAgents[index].SetMotorDecision(approach.Heading, 0f, fixedDeltaTime);
                return;
            }
            approach.Elapsed += fixedDeltaTime;
        }

        private void UpdateQueueApproaches(float now, ConvexArenaBoundary boundary)
        {
            for (var index = 0; index < orderedAgents.Length; index++) queueReceiverOwners[index] = -1;
            // Ordinary physical contact no longer needs a certified queue exception.
            if (UsesPhysicalVehicleTraffic) return;
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                ref var approach = ref queueApproaches[index];
                if (!approach.Active) continue;
                var recipient = approach.PartnerIndex;
                if (!CanApproachQueuedVehicle(index, recipient, boundary) || HasClearQueueBypass(index, boundary))
                    EndQueueApproach(index, now);
                else queueReceiverOwners[recipient] = index;
            }
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                if (vehicleManeuvers[index].Active || queueApproaches[index].Active || queueReceiverOwners[index] >= 0 ||
                    !agent.IsMotorEligible || agent.Role != LivingTrafficRole.Vehicle ||
                    agent.IsInStuckRecovery || Planar(agent.Body.linearVelocity).magnitude > QueueCrawlSpeed ||
                    !obstacleBlocked[index]) continue;
                var selected = -1;
                var nearestGap = float.PositiveInfinity;
                for (var other = 0; other < orderedAgents.Length; other++)
                {
                    if (other == index || queueReceiverOwners[other] >= 0 || queueApproaches[other].Active ||
                        now < queuePartnerRetryUntil[index * orderedAgents.Length + other] ||
                        !CanApproachQueuedVehicle(index, other, boundary)) continue;
                    var gap = Vector3.Dot(orderedAgents[other].Body.position - agent.Body.position, agent.MotorForward);
                    if (gap < nearestGap) { nearestGap = gap; selected = other; }
                }
                // Certify a bypass only when a receiver can actually be approached.
                // A lone car stopped at geometry has no queue exception to admit.
                if (selected < 0 || HasClearQueueBypass(index, boundary)) continue;
                queueApproaches[index] = new QueueApproach
                {
                    Active = true, HasAttempt = true, PartnerIndex = selected,
                    PartnerGeneration = orderedAgents[selected].Generation,
                    Heading = NormalizePlanar(agent.MotorForward, Vector3.forward),
                    RecipientStart = orderedAgents[selected].Body.position
                };
                queueReceiverOwners[selected] = index;
            }
        }

        private bool CanApproachQueuedVehicle(int index, int otherIndex, ConvexArenaBoundary boundary)
        {
            if (vehicleManeuvers[index].Active || vehicleManeuvers[otherIndex].Active) return false;
            var agent = orderedAgents[index];
            var other = orderedAgents[otherIndex];
            if (!agent.IsMotorEligible || !other.IsMotorEligible || agent.Role != LivingTrafficRole.Vehicle ||
                other.Role != LivingTrafficRole.Vehicle || agent.IsInStuckRecovery || other.IsInStuckRecovery ||
                other.Body.isKinematic ||
                (other.Body.constraints & RigidbodyConstraints.FreezePosition) != 0 ||
                Vector3.Dot(agent.MotorForward, other.MotorForward) < QueueHeadingAlignment) return false;
            var forward = NormalizePlanar(agent.MotorForward, Vector3.forward);
            var ourFootprint = ReadFootprint(index);
            var otherFootprint = ReadFootprint(otherIndex);
            var delta = Planar(otherFootprint.Centre - ourFootprint.Centre);
            var ahead = Vector3.Dot(delta, forward);
            var gap = ahead - ourFootprint.Support(forward) - otherFootprint.Support(forward);
            if (ahead <= 0f || gap > QueueMaximumBumperGap || gap < -0.05f ||
                Vector3.Dot(NormalizePlanar(delta, forward), forward) < 0.95f) return false;
            if (FootprintBoundaryClearance(boundary, otherFootprint, Vector3.zero) < QueueReceiverClearance ||
                FootprintBoundaryClearance(boundary, otherFootprint, forward * QueueReceiverClearance) < 0f)
                return false;
            return ProbeArcClearance(other, otherFootprint, forward, QueueReceiverClearance, true, boundary) >=
                   QueueReceiverClearance - 0.001f;
        }

        private bool HasClearQueueBypass(int index, ConvexArenaBoundary boundary)
        {
            var agent = orderedAgents[index];
            var footprint = ReadFootprint(index);
            var minimumCourseDistance = agent.Profile.ObstacleLookahead;
            for (var sideIndex = 0; sideIndex < 8; sideIndex++)
            {
                var magnitude = sideIndex < 2 ? 10f : sideIndex < 4 ? 20f :
                    sideIndex < 6 ? ProbeSideAngleDegrees : MaximumProbeTurnDegrees;
                var angle = magnitude * ((sideIndex & 1) == 0 ? -1f : 1f);
                var heading = Quaternion.AngleAxis(angle, Vector3.up) * agent.MotorForward;
                var requiredDistance = VehicleCoursePlanningDistance(agent, footprint, heading, minimumCourseDistance);
                if (ProbeArcClearance(agent, footprint, heading, requiredDistance, false, boundary) >=
                    requiredDistance - 0.001f) return true;
            }
            return false;
        }

        private static bool IsBoundarySweepFeasible(ConvexArenaBoundary boundary,
            Footprint start, Vector3 displacement, float yawDegrees, Footprint conservativeSweep)
        {
            // Check every edge separately. A better minimum distance alone could hide
            // a different corner crossing another edge while leaving the first one.
            // Every edge uses the same swept box. Rotate its axes once while
            // retaining the exact Support dot-product and addition order below.
            var sweepRight = conservativeSweep.Rotation * Vector3.right;
            var sweepUp = conservativeSweep.Rotation * Vector3.up;
            var sweepForward = conservativeSweep.Rotation * Vector3.forward;
            var end = default(Footprint);
            var hasEnd = false;
            var yawRadians = yawDegrees * Mathf.Deg2Rad;
            var vertices = boundary.Vertices;
            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex];
                var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                if (edge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                var inward = Vector3.Cross(edge.normalized, Vector3.up);
                var centreDistance = Vector3.Dot(start.Centre -
                    new Vector3(a.X, start.Centre.y, a.Y), inward) - LivingTrafficProfile.BoundaryInsetPadding;
                var advance = Vector3.Dot(displacement, inward);
                var sweepSupport = Mathf.Abs(Vector3.Dot(inward, sweepRight)) * conservativeSweep.HalfExtents.x +
                                   Mathf.Abs(Vector3.Dot(inward, sweepUp)) * conservativeSweep.HalfExtents.y +
                                   Mathf.Abs(Vector3.Dot(inward, sweepForward)) * conservativeSweep.HalfExtents.z;
                var conservativeStart = centreDistance - sweepSupport;
                if (Mathf.Min(conservativeStart, conservativeStart + advance) >= 0f) continue;

                // The full rotating-corner fallback needs an end pose only when
                // this conservative box reaches an edge. Interior casts avoid it.
                if (!hasEnd)
                {
                    var endRotation = Quaternion.AngleAxis(yawDegrees, Vector3.up) * start.Rotation;
                    end = new Footprint(start.Centre + displacement, start.HalfExtents, endRotation);
                    hasEnd = true;
                }
                var startClearance = centreDistance - start.Support(inward);
                var endClearance = centreDistance + advance - end.Support(inward);
                var touching = startClearance <= 0f;
                if (touching ? endClearance <= startClearance + 0.00001f : endClearance < 0f)
                    return false;
                var allowedMinimum = touching ? startClearance : 0f;
                // An initial padded contact can leave only if the complete body never
                // moves farther out through this edge and has gained space at the end.
                // For a previously clear edge, no corner may cross it during the turn.
                for (var cornerIndex = 0; cornerIndex < 8; cornerIndex++)
                {
                    var localCorner = new Vector3(
                        (cornerIndex & 1) == 0 ? -start.HalfExtents.x : start.HalfExtents.x,
                        (cornerIndex & 2) == 0 ? -start.HalfExtents.y : start.HalfExtents.y,
                        (cornerIndex & 4) == 0 ? -start.HalfExtents.z : start.HalfExtents.z);
                    var corner = start.Rotation * localCorner;
                    var cosine = Vector3.Dot(corner, inward);
                    var sine = Vector3.Dot(Vector3.Cross(Vector3.up, corner), inward);
                    if (MinimumRotatingCornerClearance(centreDistance, advance, cosine, sine, yawRadians) <
                        allowedMinimum - 0.00001f) return false;
                }
            }
            return true;
        }

        private static float MinimumRotatingCornerClearance(
            float centreDistance, float advance, float cosine, float sine, float yawRadians)
        {
            // Over one swept segment a corner is C + D*t + A*cos(yaw*t) + B*sin(yaw*t).
            // Inspect derivative roots as well as endpoints; a middle-of-turn corner
            // excursion must not disappear merely because both endpoints are clear.
            var minimum = Mathf.Min(centreDistance + cosine,
                centreDistance + advance + cosine * Mathf.Cos(yawRadians) + sine * Mathf.Sin(yawRadians));
            if (Mathf.Abs(yawRadians) <= 0.000001f) return minimum;
            var derivativeCosine = yawRadians * sine;
            var derivativeSine = -yawRadians * cosine;
            var amplitude = Mathf.Sqrt(derivativeCosine * derivativeCosine + derivativeSine * derivativeSine);
            if (amplitude <= Mathf.Abs(advance) || amplitude <= 0.0000001f) return minimum;
            var phase = Mathf.Atan2(derivativeSine, derivativeCosine);
            var rootOffset = Mathf.Acos(Mathf.Clamp(-advance / amplitude, -1f, 1f));
            var from = Mathf.Min(0f, yawRadians);
            var to = Mathf.Max(0f, yawRadians);
            const float fullTurn = Mathf.PI * 2f;
            for (var branch = 0; branch < 2; branch++)
            {
                var root = phase + (branch == 0 ? -rootOffset : rootOffset);
                root += Mathf.Ceil((from - root) / fullTurn) * fullTurn;
                for (; root <= to; root += fullTurn)
                {
                    var fraction = root / yawRadians;
                    var clearance = centreDistance + advance * fraction +
                        cosine * Mathf.Cos(root) + sine * Mathf.Sin(root);
                    minimum = Mathf.Min(minimum, clearance);
                }
            }
            return minimum;
        }

        private static float FootprintBoundaryClearance(ConvexArenaBoundary boundary, Footprint footprint,
            Vector3 displacement)
        {
            var minimum = float.PositiveInfinity;
            var vertices = boundary.Vertices;
            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex];
                var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                if (edge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                var inward = Vector3.Cross(edge.normalized, Vector3.up);
                var distance = Vector3.Dot(footprint.Centre + displacement -
                    new Vector3(a.X, footprint.Centre.y, a.Y), inward) - footprint.Support(inward) -
                    LivingTrafficProfile.BoundaryInsetPadding;
                minimum = Mathf.Min(minimum, distance);
            }
            return minimum;
        }

        private struct QueueApproach
        {
            public bool Active;
            public bool HasAttempt;
            public int PartnerIndex;
            public int PartnerGeneration;
            public float Elapsed;
            public float Progress;
            public Vector3 RecipientStart;
            public Vector3 Heading;
        }

        private bool HasSeparatedVehicleCoursePastDownPerson(int vehicleIndex, int personIndex)
        {
            var vehicle = orderedAgents[vehicleIndex];
            var person = orderedAgents[personIndex];
            // A currently supported Down body is a physical obstacle, not an upright
            // person contact exception. Airborne impacts and get-up growth retain the
            // ordinary predictive yield. Support alone never certifies a passage.
            if (person.PersonReaction == null ||
                person.PersonReaction.State != LivingTrafficPersonReactionState.Down ||
                !person.PersonReaction.HasGroundSupport) return false;
            var vehicleBox = footprintColliders[vehicleIndex];
            var personBox = footprintColliders[personIndex];
            if (vehicleBox == null || personBox == null) return false;
            var physical = ReadUntrimmedColliderFootprint(vehicleBox);
            var obstacle = ReadUntrimmedColliderFootprint(personBox);
            var forward = vehicle.MotorForward;
            var heading = NormalizePlanar(vehicle.SteeringHeading, forward);
            var velocity = vehicle.Body.linearVelocity;
            var speed = Mathf.Max(Planar(velocity).magnitude,
                Mathf.Max(vehicle.CommandedSpeed, vehicle.Profile.CruiseSpeed));
            var distance = speed * PairPredictionSeconds;
            var count = Mathf.Max(4, Mathf.CeilToInt(distance / 0.25f));
            var stepDistance = distance / count;
            var stepTime = PairPredictionSeconds / count;
            var otherVelocity = person.Body.linearVelocity;
            // Bound every possible corner excursion from the person's measured
            // angular velocity throughout this horizon. A moving/tilting support
            // cannot be treated as the same fixed box merely because it is Down.
            var angularTravel = Mathf.Min(Mathf.PI, person.Body.angularVelocity.magnitude * PairPredictionSeconds);
            var rotationEnvelope = obstacle.HalfExtents.magnitude * 2f * Mathf.Sin(angularTravel * 0.5f);
            obstacle = new Footprint(obstacle.Centre,
                obstacle.HalfExtents + Vector3.one * rotationEnvelope, obstacle.Rotation);
            var lateral = Planar(velocity) - forward * Vector3.Dot(Planar(velocity), forward);
            // Contact sliding is resolved by the ordinary conflict path. The course
            // certificate is for stopped or longitudinally travelling vehicles.
            if (lateral.sqrMagnitude > 0.0225f || Mathf.Abs(velocity.y) > 0.05f) return false;
            for (var step = 0; step < count; step++)
            {
                var turn = Vector3.SignedAngle(forward, heading, Vector3.up);
                var yaw = LivingTrafficAgent.VehicleSteeringCurvature(turn, vehicle.MotionRig.WheelbaseMetres) *
                    stepDistance * Mathf.Rad2Deg;
                yaw = Mathf.Clamp(yaw, -Mathf.Abs(turn), Mathf.Abs(turn));
                var displacement = Quaternion.AngleAxis(yaw * 0.5f, Vector3.up) * forward * stepDistance;
                var padded = new Footprint(physical.Centre,
                    physical.HalfExtents + new Vector3(FootprintSafetyPadding, 0f, FootprintSafetyPadding),
                    physical.Rotation);
                // This is the same full3D fixed-plane certificate as the motor's
                // physical sweep, now in relative translation for both real bodies.
                // Each whole segment must retain a plane; endpoint-only clearance
                // or merely non-overlapping XZ centres is insufficient.
                if (!HasNonWorseningBoxSeparation(physical, padded, obstacle,
                    displacement - otherVelocity * stepTime, yaw)) return false;
                physical = new Footprint(physical.Centre + displacement, physical.HalfExtents,
                    Quaternion.AngleAxis(yaw, Vector3.up) * physical.Rotation);
                obstacle = new Footprint(obstacle.Centre + otherVelocity * stepTime,
                    obstacle.HalfExtents, obstacle.Rotation);
                forward = Quaternion.AngleAxis(yaw, Vector3.up) * forward;
            }
            return true;
        }

        private static Footprint ReadUntrimmedColliderFootprint(BoxCollider collider)
        {
            var scale = collider.transform.lossyScale;
            return new Footprint(collider.transform.TransformPoint(collider.center),
                Vector3.Scale(collider.size * 0.5f,
                    new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))),
                collider.transform.rotation);
        }

        private Vector3 PairPredictionVelocity(LivingTrafficAgent agent, int index)
        {
            var measured = Planar(agent.Body.linearVelocity);
            if (agent.IsInPersonReaction || measured.sqrMagnitude > 0.0225f) return measured;
            if (obstacleBlocked[index]) return Vector3.zero;
            var speed = agent.CommandedSpeed;
            if (observedCruiseGenerations[index] != agent.Generation && speed <= 0.01f)
                speed = agent.Profile.CruiseSpeed;
            // Cars cannot instantly travel sideways along a future steering command.
            return NormalizePlanar(agent.MotorForward, agent.SteeringHeading) * speed;
        }

        private static bool PredictFootprintConflict(Footprint first, Footprint second,
            Vector3 relativePosition, Vector3 relativeVelocity, float padding, out float collisionAt)
        {
            var entry = 0f;
            var exit = PairPredictionSeconds;
            for (var axisIndex = 0; axisIndex < 6; axisIndex++)
            {
                var box = axisIndex < 3 ? first : second;
                var localIndex = axisIndex % 3;
                var localAxis = localIndex == 0 ? Vector3.right : localIndex == 1 ? Vector3.up : Vector3.forward;
                var projectedEdge = Planar(box.Rotation * localAxis);
                if (projectedEdge.sqrMagnitude <= MinimumPlanarMagnitudeSquared) continue;
                // A tilted box projects to a polygon, including its former vertical
                // edge. Its separating axes are normals to all projected box edges.
                var axis = Vector3.Cross(Vector3.up, projectedEdge).normalized;
                var extent = first.Support(axis) + second.Support(axis) + padding;
                var separation = Vector3.Dot(relativePosition, axis);
                var closingSpeed = Vector3.Dot(relativeVelocity, axis);
                if (Mathf.Abs(closingSpeed) <= 0.0001f)
                {
                    if (Mathf.Abs(separation) > extent) { collisionAt = 0f; return false; }
                    continue;
                }
                var firstTime = (-extent - separation) / closingSpeed;
                var secondTime = (extent - separation) / closingSpeed;
                entry = Mathf.Max(entry, Mathf.Min(firstTime, secondTime));
                exit = Mathf.Min(exit, Mathf.Max(firstTime, secondTime));
                if (entry > exit) { collisionAt = 0f; return false; }
            }
            collisionAt = Mathf.Max(0f, entry);
            return exit >= 0f && entry <= PairPredictionSeconds;
        }

        private static bool FirstAgentYields(LivingTrafficAgent first, LivingTrafficAgent second)
        {
            if (first.StableSeed != second.StableSeed) return first.StableSeed > second.StableSeed;
            return first.CoordinatorOrder > second.CoordinatorOrder;
        }

        private static float FindNearestInsetBoundary(
            ConvexArenaBoundary boundary,
            Vector3 position,
            float inset,
            out Vector3 inwardNormal)
        {
            var nearestDistance = float.PositiveInfinity;
            inwardNormal = Vector3.forward;
            var vertices = boundary.Vertices;
            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex];
                var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edgeX = b.X - a.X;
                var edgeZ = b.Y - a.Y;
                var edgeLength = Mathf.Sqrt(edgeX * edgeX + edgeZ * edgeZ);
                if (edgeLength <= 0.00001f) continue;
                var inward = new Vector3(-edgeZ / edgeLength, 0f, edgeX / edgeLength);
                var distance = inward.x * (position.x - a.X) + inward.z * (position.z - a.Y) - inset;
                if (distance >= nearestDistance) continue;
                nearestDistance = distance;
                inwardNormal = inward;
            }
            return nearestDistance;
        }

        private void SuspendAllMotors()
        {
            for (var index = 0; index < orderedAgents.Length; index++)
            {
                var agent = orderedAgents[index];
                if (agent == null) continue;
                if (agent.IsMotorEligible) agent.PauseMotor();
                else agent.SuspendMotor();
            }
        }

        private static Vector3 NormalizePlanar(Vector3 value, Vector3 fallback)
        {
            value.y = 0f;
            if (value.sqrMagnitude > MinimumPlanarMagnitudeSquared) return value.normalized;
            fallback.y = 0f;
            return fallback.sqrMagnitude > MinimumPlanarMagnitudeSquared ? fallback.normalized : Vector3.forward;
        }

        private static Vector3 Planar(Vector3 value)
        {
            value.y = 0f;
            return value;
        }

        internal readonly struct Footprint
        {
            public Footprint(Vector3 centre, Vector3 halfExtents, Quaternion rotation)
            {
                Centre = centre;
                HalfExtents = halfExtents;
                Rotation = rotation;
            }

            public Vector3 Centre { get; }
            public Vector3 HalfExtents { get; }
            public Quaternion Rotation { get; }

            public float Support(Vector3 direction)
            {
                return Mathf.Abs(Vector3.Dot(direction, Rotation * Vector3.right)) * HalfExtents.x +
                       Mathf.Abs(Vector3.Dot(direction, Rotation * Vector3.up)) * HalfExtents.y +
                       Mathf.Abs(Vector3.Dot(direction, Rotation * Vector3.forward)) * HalfExtents.z;
            }
        }

        private readonly struct ObstacleProbeResult
        {
            public ObstacleProbeResult(
                Vector3 suggestedHeading,
                float steeringStrength,
                float speedScale,
                bool blocked,
                bool retainedVehicleCourse = false)
            {
                SuggestedHeading = suggestedHeading;
                SteeringStrength = steeringStrength;
                SpeedScale = speedScale;
                Blocked = blocked;
                HasObstacle = true;
                RetainedVehicleCourse = retainedVehicleCourse;
            }

            public bool RetainedVehicleCourse { get; }
            public Vector3 SuggestedHeading { get; }
            public float SteeringStrength { get; }
            public float SpeedScale { get; }
            public bool Blocked { get; }
            public bool HasObstacle { get; }
        }

        private readonly struct ThreatCandidateEvaluation
        {
            public ThreatCandidateEvaluation(
                bool boundaryFeasible,
                float worstThreatClearance,
                float boundaryClearance,
                float forwardAlignment)
            {
                BoundaryFeasible = boundaryFeasible;
                WorstThreatClearance = worstThreatClearance;
                BoundaryClearance = boundaryClearance;
                ForwardAlignment = forwardAlignment;
            }

            public bool BoundaryFeasible { get; }
            public float WorstThreatClearance { get; }
            public float BoundaryClearance { get; }
            public float ForwardAlignment { get; }
        }
    }
}
