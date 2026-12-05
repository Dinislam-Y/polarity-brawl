using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using System.Globalization;
using System.IO;
using System.Reflection;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Read-only Editor observations of the actual production coordinator.
    internal sealed class MotionRepairManeuverObservations : IDisposable
    {
        private readonly StreamWriter writer;
        private readonly string admissionPath;
        private StreamWriter admissionWriter;
        private bool admissionSnapshotDone;
        private readonly Dictionary<string, float> observedFailures = new Dictionary<string, float>();
        private readonly Dictionary<string, float> observedCancellationRecords = new Dictionary<string, float>();
        private readonly Dictionary<string, float> observedExitFailures = new Dictionary<string, float>();
        private readonly Dictionary<string, float> observedPlanStarts = new Dictionary<string, float>();
        private readonly HashSet<string> observedFirstPlanSnapshots = new HashSet<string>();
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly FieldInfo PlansField = typeof(LivingTrafficCoordinator).GetField(
            "vehicleManeuvers", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ContinuationField = PlansField?.FieldType.GetElementType()?.GetField(
            "ContinuationHeading", BindingFlags.Instance | BindingFlags.Public);
        private static readonly FieldInfo HorizonField = PlansField?.FieldType.GetElementType()?.GetField(
            "ForwardHorizon", BindingFlags.Instance | BindingFlags.Public);
        private static readonly FieldInfo CourseActiveField = typeof(LivingTrafficCoordinator).GetField(
            "vehicleBypassCourseActive", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CourseHeadingField = typeof(LivingTrafficCoordinator).GetField(
            "vehicleBypassCourseHeadings", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CruiseHeadingField = typeof(LivingTrafficCoordinator).GetField(
            "cruiseHeadings", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PairAvoidanceField = typeof(LivingTrafficCoordinator).GetField(
            "pairAvoidance", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FleeingField = typeof(LivingTrafficCoordinator).GetField(
            "wasFleeing", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly PropertyInfo SteeringProperty = typeof(LivingTrafficAgent).GetProperty(
            "SteeringHeading", BindingFlags.Instance | BindingFlags.NonPublic);
        internal MotionRepairManeuverObservations(string path)
        {
            if (PlansField == null || ContinuationField == null || HorizonField == null ||
                CruiseHeadingField == null ||
                PairAvoidanceField == null || FleeingField == null || SteeringProperty == null)
                throw new MissingFieldException("Vehicle maneuver observation fields are unavailable.");
            if (CourseActiveField == null && new[] { "PB_COURSE_DECISION_ORDER", "PB_COURSE_HORIZON_DIAGNOSTIC",
                "PB_ADMISSION_DIAGNOSTIC", "PB_MOTION_LATE_BLOCKED_FANS" }.Any(key => Environment.GetEnvironmentVariable(key) == "1"))
                throw new InvalidOperationException("Legacy planner diagnostics need explicit adaptation to the accepted expanded planner.");
            if (LateFullAdmission && (Environment.GetEnvironmentVariable("PB_COURSE_DECISION_ORDER") != "1" ||
                Environment.GetEnvironmentVariable("PB_MOTION_LATE_BLOCKED_FANS") != "1"))
                throw new InvalidOperationException("Late admission requires PB_COURSE_DECISION_ORDER=1 and PB_MOTION_LATE_BLOCKED_FANS=1.");
            if (LateFullAdmission && Environment.GetEnvironmentVariable("PB_ADMISSION_DIAGNOSTIC") == "1")
                throw new InvalidOperationException("PB_ADMISSION_DIAGNOSTIC caps CitySmoke at 25s; leave it unset for late admission.");
            if (FamilyStreak && (!LateOnly || !LateFullAdmission ||
                Environment.GetEnvironmentVariable("PB_MOTION_LATE_INITIAL_LEGS") == "1"))
                throw new InvalidOperationException("Family streak requires late-only full admission; leave late-initial-legs unset.");
            admissionPath = Path.Combine(Path.GetDirectoryName(path), "admission-diagnostic.txt");
            writer = new StreamWriter(path) { AutoFlush = true };
            InstallFixedOrder(Path.GetDirectoryName(path));
            writer.WriteLine("time,fixedTime,frame,scenario,order,id,generation,eligible,captureState,active,phase,rearX,rearY,rearZ,exitX,exitY,exitZ,headingX,headingY,headingZ,attempts,rearRemaining,spatialProgress,elapsed,failureReason,x,y,z,vx,vy,vz,continuationX,continuationY,continuationZ,forwardHorizon,bypassCourseActive,bypassCourseX,bypassCourseY,bypassCourseZ,cruiseX,cruiseY,cruiseZ,pairAvoidanceX,pairAvoidanceY,pairAvoidanceZ,steeringX,steeringY,steeringZ,fleeing");
        }
        internal void Sample(float time, string scenario, LivingTrafficCoordinator coordinator)
        {
            if (coordinator == null) return;
            var courseActive = (bool[])CourseActiveField?.GetValue(coordinator);
            var courses = (Vector3[])CourseHeadingField?.GetValue(coordinator);
            var cruise = (Vector3[])CruiseHeadingField.GetValue(coordinator);
            var pair = (Vector3[])PairAvoidanceField.GetValue(coordinator);
            var fleeing = (bool[])FleeingField.GetValue(coordinator);
            foreach (var actor in coordinator.Agents)
            {
                if (actor.Role != LivingTrafficRole.Vehicle) continue;
                var active = coordinator.TryGetVehicleManeuver(actor.CoordinatorOrder, out var phase,
                    out var rear, out var exit, out var heading, out var attempts, out var remaining,
                    out var progress, out var elapsed, out var reason);
                // Observe the retained certificate without adding a runtime test API
                // or performing any planning/physics query from the recorder.
                var plans = (Array)PlansField.GetValue(coordinator);
                var plan = plans.GetValue(actor.CoordinatorOrder);
                var continuation = (Vector3)ContinuationField.GetValue(plan);
                var horizon = (float)HorizonField.GetValue(plan);
                if (fixedOrderWriter != null && phase == 6 && reason != 0)
                {
                    var finished = ReadField<float>(plan, "FinishedAt");
                    if (!observedCancellationRecords.TryGetValue(actor.StableInstanceId, out var previous) || previous != finished)
                    {
                        observedCancellationRecords[actor.StableInstanceId] = finished;
                        var routeKey = ReadField<int>(plan, "RouteKey");
                        var records = DiagnosticFailureRecords(coordinator, actor, false);
                        records.TryGetValue(routeKey, out var failure);
                        fixedOrderWriter.WriteLine("ACTUAL_CANCEL_WITNESS time=" + F(time) + " fixed=" + F(Time.fixedTime) +
                            " id=" + actor.StableInstanceId + " finished=" + F(finished) + " reason=" + reason +
                            " routeKey=" + routeKey + " body=" + V(actor.Body.position) + " recordPresent=" + (failure != null) +
                            (failure == null ? "" : " blocker=" + ColliderId(ReadField<Collider>(failure, "Blocker")) +
                            " hadBlocker=" + ReadField<bool>(failure, "HadBlocker") +
                            " blockerPositionAtFailure=" + V(ReadField<Vector3>(failure, "BlockerPosition")) +
                            " blockerBoundsSizeAtFailure=" + V(ReadField<Vector3>(failure, "BlockerBoundsSize")) +
                            " blockerRotationAtFailure=" + ReadField<Quaternion>(failure, "BlockerRotation").ToString("F9") +
                            " blockerGenerationAtFailure=" + ReadField<int>(failure, "BlockerGeneration")) +
                            " source=stored-actual-cancellation;no-query-or-state-write");
                    }
                }
                writer.WriteLine(string.Join(",", new[] { F(time), F(Time.fixedTime), Time.frameCount.ToString(),
                    scenario, actor.CoordinatorOrder.ToString(), actor.StableInstanceId,
                    actor.CollectibleBody.Generation.ToString(), actor.IsMotorEligible ? "1" : "0",
                    actor.CollectibleBody.State.ToString(), active ? "1" : "0", phase.ToString(),
                    V(rear), V(exit), V(heading), attempts.ToString(), F(remaining), F(progress), F(elapsed),
                    reason.ToString(), V(actor.Body.position), V(actor.Body.linearVelocity),
                    V(continuation), F(horizon), courseActive == null ? "" : courseActive[actor.CoordinatorOrder] ? "1" : "0",
                    courses == null ? ",," : V(courses[actor.CoordinatorOrder]), V(cruise[actor.CoordinatorOrder]),
                    V(pair[actor.CoordinatorOrder]), V((Vector3)SteeringProperty.GetValue(actor)),
                    fleeing[actor.CoordinatorOrder] ? "1" : "0" }));
            }
            ObserveCourseHorizons(time, coordinator);
            ObserveAdmission(time, coordinator);
        }
        // One-shot, opt-in observations. No coordinator decisions/state setters or
        // Physics simulation run here: every query sees the actual live snapshot.
        private GameObject fixedOrderHost;
        private StreamWriter fixedOrderWriter;
        private LivingTrafficCoordinator fixedOrderCoordinator;
        private object fixedOrderBoundary;
        private float fixedOrderStartedAt, fixedOrderBeforeTime = -1f, fixedOrderFirstStopAt = float.PositiveInfinity;
        private float fixedOrderAccumulatorBefore;
        private int fixedOrderPairs, fixedOrderDrops, fixedOrder113Losses;
        private bool fixedOrder113Moved;
        private readonly List<FixedCourseState> fixedOrderBefore = new List<FixedCourseState>(2);
        private Dictionary<string, string> fixedOrderGeometryBefore;

        private sealed class FixedCourseState
        {
            public LivingTrafficAgent Actor;
            public object Shape;
            public Vector3 BodyPosition, Velocity, AngularVelocity, Forward, Course, Cruise, Pair, Steering, QueueHeading;
            public Quaternion BodyRotation;
            public float Required, Minimum, Command, PairScale, NextCruise;
            public int Receiver, Partner, CruiseGeneration, Generation, PlanRouteBaseKey, PlanRouteKey;
            public Vector3 PlanSearchPrimary;
            public uint CruiseOrdinal;
            public bool Retained, Queue, Recovery, StuckRecovery, Fleeing, Blocked, CoordinatorBlocked, PlanActive;
            public string Phase;
            public HorizonProbe BeforeProbe;
            public string Fields() => "body=" + V(BodyPosition) + " bodyRotation=" + BodyRotation.ToString("F9") +
                " shape=" + V(Centre(Shape)) + " shapeRotation=" + Rotation(Shape).ToString("F9") +
                " shapeHalf=" + V((Vector3)Shape.GetType().GetProperty("HalfExtents").GetValue(Shape)) +
                " velocity=" + V(Velocity) + " angularVelocity=" + V(AngularVelocity) + " forward=" + V(Forward) +
                " retained=" + Retained + " course=" + V(Course) + " required=" + F(Required) + " minimum=" + F(Minimum) +
                " cruise=" + V(Cruise) + " nextCruise=" + F(NextCruise) + " cruiseOrdinal=" + CruiseOrdinal +
                " cruiseGeneration=" + CruiseGeneration + " generation=" + Generation +
                " pair=" + V(Pair) + " pairScale=" + F(PairScale) + " steering=" + V(Steering) + " command=" + F(Command) +
                " queue=" + Queue + " queueHeading=" + V(QueueHeading) + " partner=" + Partner + " receiver=" + Receiver +
                " recovery=" + Recovery + " stuckRecovery=" + StuckRecovery + " fleeing=" + Fleeing +
                " blocked=" + Blocked + " coordinatorBlocked=" + CoordinatorBlocked + " planActive=" + PlanActive + " phase=" + Phase +
                " planRouteBaseKey=" + PlanRouteBaseKey + " planRouteKey=" + PlanRouteKey + " planSearchPrimary=" + V(PlanSearchPrimary);
        }

        private void InstallFixedOrder(string outputDirectory)
        {
            if (Environment.GetEnvironmentVariable("PB_COURSE_DECISION_ORDER") != "1") return;
            var coordinators = UnityEngine.Object.FindObjectsByType<LivingTrafficCoordinator>(FindObjectsSortMode.None);
            if (coordinators.Length != 1) throw new InvalidOperationException("Fixed course observer requires one coordinator.");
            fixedOrderCoordinator = coordinators[0];
            if (diagnosticIds != null && diagnosticIds.Any(id => !fixedOrderCoordinator.Agents.Any(a =>
                a.StableInstanceId == id && a.Role == LivingTrafficRole.Vehicle)))
                throw new InvalidOperationException("PB_MOTION_PROBE_IDS contains an unknown/non-vehicle ID.");
            AssertDiagnosticConstants();
            var sessions = fixedOrderCoordinator.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PolarityArenaSession>(true)).ToArray();
            if (sessions.Length != 1 || UnityEditor.MonoImporter.GetExecutionOrder(UnityEditor.MonoScript.FromMonoBehaviour(sessions[0])) != 0)
                throw new InvalidOperationException("Fixed course observer requires the actual session at execution order zero.");
            fixedOrderBoundary = ReadField<object>(sessions[0], "boundary");
            fixedOrderStartedAt = Time.fixedTime;
            fixedOrderWriter = new StreamWriter(Path.Combine(outputDirectory, "fixed-course-decision.txt")) { AutoFlush = true };
            fixedOrderWriter.WriteLine("FIXED_COURSE_SCOPE beforeOrder=-10000 sessionOrder=0 afterOrder=10000 maxSeconds=14 maxDecisionPairs=150 maxDrops=4 boundaryIntent=counterfactual-copied-cruise-no-SelectCruise-or-BuildThreat query=existing-core-strict-or-forecast no-Decide-no-PhysicsSimulation no-gameplay-writes queryScratch=overlapHits-probeHits-arcBroadphaseHits-arcBroadphaseBounds-vehicleArrivalWindowPoses afterIncludes=AdvanceQueueApproach-ApplyMotor-ConstrainBoundaryMomentum returnReason=not-observed boundaryReads=post-callback-Actor-position-velocity sourceBeforeCruise=saved-inputs-only geometryScope=living-cohort");
            fixedOrderHost = new GameObject("FixedCourseDecisionObservation_EDITOR_ONLY");
            fixedOrderHost.AddComponent<MotionRepairCourseFixedBefore>().Owner = this;
            fixedOrderHost.AddComponent<MotionRepairCourseFixedAfter>().Owner = this;
        }

        private float early138PairBeforeTime = -1f;

        private void BeforeEarly138PairDecision()
        {
            early138PairBeforeTime = -1f;
            if (Environment.GetEnvironmentVariable("PB_MOTION_EARLY138_PAIR") != "1" ||
                fixedOrderCoordinator == null || fixedOrderWriter == null ||
                Time.fixedTime - fixedOrderStartedAt > 6f) return;
            var accumulator = ReadField<float>(fixedOrderCoordinator, "decisionAccumulator");
            if (ReadField<bool>(fixedOrderCoordinator, "wasSimulationEnabled") &&
                accumulator + Time.fixedDeltaTime + .000001f < LivingTrafficCoordinator.DecisionIntervalSeconds) return;
            early138PairBeforeTime = Time.fixedTime;
            ObserveEarly138Pair("before");
        }

        private void AfterEarly138PairDecision()
        {
            if (early138PairBeforeTime == Time.fixedTime) ObserveEarly138Pair("after");
        }

        private void ObserveEarly138Pair(string when)
        {
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-138-993432d7");
            var peer = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-cars-003-9c92406c");
            if (actor == null || peer == null) throw new InvalidOperationException("Early138 pair actors are missing.");
            var fingerprint = HorizonStateFingerprint(c);
            var state = ReadFixedCourseState(actor);
            var peerState = ReadFixedCourseState(peer);
            var key = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " when=" + when + " sourceRevision=" +
                (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree");
            var predictions = ReadField<Vector3[]>(c, "predictedPairVelocities");
            fixedOrderWriter.WriteLine("EARLY138_PAIR_STATE " + key + " id=" + actor.StableInstanceId +
                " predictionCache=" + V(predictions[actor.CoordinatorOrder]) +
                " pairTurnYield=" + ReadField<bool[]>(c, "pairTurnYield")[actor.CoordinatorOrder] + " " + state.Fields());
            fixedOrderWriter.WriteLine("EARLY138_PAIR_STATE " + key + " id=" + peer.StableInstanceId +
                " predictionCache=" + V(predictions[peer.CoordinatorOrder]) +
                " pairTurnYield=" + ReadField<bool[]>(c, "pairTurnYield")[peer.CoordinatorOrder] + " " + peerState.Fields());
            if (state.Retained)
            {
                // Invoke the actual retained-course wrapper on this live pose. This
                // measures clearance; it does not admit a route or run a decision.
                var args = new object[] { actor, state.Shape, state.Forward, state.Course,
                    state.Required, fixedOrderBoundary, null, null, null };
                var clearance = (float)CallArgs(c, "ProbeVehicleManeuverArc", args);
                var blocker = args[7] as Collider;
                var blockerBody = blocker != null ? blocker.attachedRigidbody : null;
                fixedOrderWriter.WriteLine("EARLY138_PAIR_QUERY " + key + " id=" + actor.StableInstanceId +
                    " actualRuntimeAdmission=False query=ProbeVehicleManeuverArc required=" + F(state.Required) +
                    " clearance=" + F(clearance) + " pass=" + (clearance >= state.Required - .001f) +
                    " blocker=" + ColliderId(blocker) + " point=" + V((Vector3)args[8]) +
                    " blockerCentre=" + V(blocker != null ? blocker.bounds.center : Vector3.zero) +
                    " blockerSize=" + V(blocker != null ? blocker.bounds.size : Vector3.zero) +
                    " blockerVelocity=" + V(blockerBody != null ? blockerBody.linearVelocity : Vector3.zero) +
                    " endCentre=" + V(Centre(args[6])) + " endRotation=" + Rotation(args[6]).ToString("F9"));
            }
            if (fingerprint != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Early138 pair query changed protected coordinator/body state.");
            fixedOrderWriter.WriteLine("EARLY138_PAIR_STATE_UNCHANGED " + key + " allQueries=True");
        }

        private static float CoordinatorConstant(string name) =>
            (float)typeof(LivingTrafficCoordinator).GetField(name, DiagnosticFlags).GetRawConstantValue();

        private static T ActorProperty<T>(LivingTrafficAgent actor, string name) =>
            (T)typeof(LivingTrafficAgent).GetProperty(name, DiagnosticFlags).GetValue(actor);

        private FixedCourseState ReadFixedCourseState(LivingTrafficAgent actor)
        {
            var c = fixedOrderCoordinator; var index = actor.CoordinatorOrder;
            var shape = Call(c, "ReadFootprint", index);
            var course = ReadField<Vector3[]>(c, "vehicleBypassCourseHeadings")[index];
            var minimum = HorizonMinimum(actor, false);
            var queue = ReadField<Array>(c, "queueApproaches").GetValue(index);
            var plan = ReadField<Array>(c, "vehicleManeuvers").GetValue(index);
            return new FixedCourseState { Actor = actor, Shape = shape, BodyPosition = actor.Body.position,
                BodyRotation = actor.Body.rotation, Velocity = actor.Body.linearVelocity, AngularVelocity = actor.Body.angularVelocity,
                PlanRouteBaseKey = ReadField<int>(plan, "RouteBaseKey"), PlanRouteKey = ReadField<int>(plan, "RouteKey"),
                PlanSearchPrimary = ReadField<Vector3>(plan, "SearchPrimaryHeading"),
                Forward = Forward(actor, shape), Course = course, Minimum = minimum,
                Required = HorizonDistance(c, actor, shape, course, minimum, false),
                Retained = ReadField<bool[]>(c, "vehicleBypassCourseActive")[index],
                Cruise = ReadField<Vector3[]>(c, "cruiseHeadings")[index],
                NextCruise = ReadField<float[]>(c, "nextCruiseDecisionAt")[index],
                CruiseOrdinal = ReadField<uint[]>(c, "cruiseOrdinals")[index],
                CruiseGeneration = ReadField<int[]>(c, "observedCruiseGenerations")[index], Generation = actor.CollectibleBody.Generation,
                Pair = ReadField<Vector3[]>(c, "pairAvoidance")[index], PairScale = ReadField<float[]>(c, "pairSpeedScale")[index],
                Steering = ActorProperty<Vector3>(actor, "SteeringHeading"), Command = ActorProperty<float>(actor, "CommandedSpeed"),
                Queue = ReadField<bool>(queue, "Active"), QueueHeading = ReadField<Vector3>(queue, "Heading"),
                Partner = ReadField<int>(queue, "PartnerIndex"), Receiver = ReadField<int[]>(c, "queueReceiverOwners")[index],
                Recovery = ActorProperty<bool>(actor, "VehicleRecoveryRequested"),
                StuckRecovery = ActorProperty<bool>(actor, "IsInStuckRecovery"), Fleeing = ReadField<bool[]>(c, "wasFleeing")[index],
                Blocked = ActorProperty<bool>(actor, "IsObstacleBlocked"), CoordinatorBlocked = ReadField<bool[]>(c, "obstacleBlocked")[index],
                PlanActive = ReadField<bool>(plan, "Active"), Phase = ReadField<object>(plan, "Phase").ToString() };
        }

        internal void BeforeFixedCourseDecision()
        {
            BeforeFamilyStreakDecision();
            if (LateOnly) return;
            BeforeEarly138PairDecision();
            BeforeCancel138Decision();
            fixedOrderBeforeTime = -1f;
            if (fixedOrderCoordinator == null || fixedOrderWriter == null || fixedOrderPairs >= 150 ||
                Time.fixedTime - fixedOrderStartedAt > 14f) return;
            fixedOrderAccumulatorBefore = ReadField<float>(fixedOrderCoordinator, "decisionAccumulator");
            if (ReadField<bool>(fixedOrderCoordinator, "wasSimulationEnabled") &&
                fixedOrderAccumulatorBefore + Time.fixedDeltaTime + .000001f < LivingTrafficCoordinator.DecisionIntervalSeconds) return;
            fixedOrderBeforeTime = Time.fixedTime;
            fixedOrderBefore.Clear();
            var beforeQuery = HorizonStateFingerprint(fixedOrderCoordinator);
            foreach (var actor in fixedOrderCoordinator.Agents)
            {
                var is106 = actor.StableInstanceId == "dapa-city-106-a8a6e2e2";
                var is113 = actor.StableInstanceId == "dapa-city-113-f0ffa104";
                if (!is106 && !is113 || is113 && (Time.fixedTime - fixedOrderStartedAt > 6f || Time.fixedTime > fixedOrderFirstStopAt + .3f)) continue;
                var state = ReadFixedCourseState(actor);
                if (state.Retained && (is106 && fixedOrderDrops < 4 ||
                    is113 && Time.fixedTime - fixedOrderStartedAt <= 2f && fixedOrder113Losses < 2))
                    state.BeforeProbe = HorizonQuery(fixedOrderCoordinator, actor, state.Shape, state.Course,
                        state.Required, fixedOrderBoundary, true);
                fixedOrderBefore.Add(state);
            }
            if (beforeQuery != HorizonStateFingerprint(fixedOrderCoordinator))
                throw new InvalidOperationException("Before-fixed pure course query changed protected state.");
            fixedOrderGeometryBefore = FixedCourseGeometry();
        }

        internal void AfterFixedCourseDecision()
        {
            AfterFamilyStreakDecision();
            SeedFamilyStreak();
            if (LateOnly) { ObserveLateBlockedFans(); return; }
            AfterEarly138PairDecision();
            AfterCancel138Decision();
            ObserveLateBlockedFans();
            ObserveEarly138Fan();
            ObserveEarly126Fan();
            Observe118AuthoredPoses();
            Observe106ForwardGrid();
            Observe106BoundaryFan();
            Observe113TerminalFans();
            ObserveEarly113Fan();
            ObserveFrozenCourseWait();
            if (fixedOrderWriter == null || fixedOrderBeforeTime != Time.fixedTime) return;
            fixedOrderPairs++;
            var geometryAfter = FixedCourseGeometry();
            var changed = fixedOrderGeometryBefore.Where(kv => !geometryAfter.TryGetValue(kv.Key, out var value) || value != kv.Value)
                .Select(kv => kv.Key).ToArray();
            var prefix = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedBefore=" + F(fixedOrderBeforeTime) +
                " fixedAfter=" + F(Time.fixedTime) + " frame=" + Time.frameCount;
            var beforeQuery = HorizonStateFingerprint(fixedOrderCoordinator);
            foreach (var prior in fixedOrderBefore)
            {
                var current = ReadFixedCourseState(prior.Actor);
                var id = prior.Actor.StableInstanceId;
                var key = prefix + " id=" + id;
                fixedOrderWriter.WriteLine("FIXED_COURSE_STATE " + key + " when=before " + prior.Fields());
                fixedOrderWriter.WriteLine("FIXED_COURSE_STATE " + key + " when=after " + current.Fields());
                fixedOrderWriter.WriteLine("FIXED_COURSE_POSE " + key + " bodyPositionEqual=" + prior.BodyPosition.Equals(current.BodyPosition) +
                    " bodyRotationEqual=" + prior.BodyRotation.Equals(current.BodyRotation) +
                    " bodyVelocityEqual=" + prior.Velocity.Equals(current.Velocity) + " velocityDelta=" + V(current.Velocity - prior.Velocity) +
                    " shapeCentreEqual=" + Centre(prior.Shape).Equals(Centre(current.Shape)) +
                    " shapeRotationEqual=" + Rotation(prior.Shape).Equals(Rotation(current.Shape)) +
                    " shapeHalfEqual=" + prior.Shape.GetType().GetProperty("HalfExtents").GetValue(prior.Shape).Equals(current.Shape.GetType().GetProperty("HalfExtents").GetValue(current.Shape)) +
                    " allLivingGeometryEqual=" + (changed.Length == 0) + " changedBodies=" + (changed.Length == 0 ? "none" : string.Join(",", changed)) +
                    " accumulatorBefore=" + F(fixedOrderAccumulatorBefore) + " accumulatorAfter=" + F(ReadField<float>(fixedOrderCoordinator, "decisionAccumulator")));
                if (prior.BeforeProbe != null)
                    fixedOrderWriter.WriteLine("FIXED_COURSE_QUERY " + key + " when=before kind=retained strict=True course=" + V(prior.Course) + " " + prior.BeforeProbe.Fields());
                var dropped = prior.Retained && !current.Retained;
                var acquired = !prior.Retained && current.Retained;
                if (id == "dapa-city-106-a8a6e2e2" && (dropped || acquired) && fixedOrderDrops < 4)
                {
                    if (dropped) fixedOrderDrops++;
                    var course = dropped ? prior.Course : current.Course;
                    var required = HorizonDistance(fixedOrderCoordinator, current.Actor, current.Shape, course, current.Minimum, false);
                    var query = HorizonQuery(fixedOrderCoordinator, current.Actor, current.Shape, course, required, fixedOrderBoundary, true);
                    fixedOrderWriter.WriteLine("FIXED_COURSE_TRANSITION " + key + " dropped=" + dropped + " acquired=" + acquired +
                        " course=" + V(course) + " " + query.Fields());
                    if (dropped && Vector3.Dot(current.Forward, course) < .999f && frozenWaitActor == null)
                    {
                        frozenWaitActor = current.Actor;
                        frozenWaitPose = current.Shape;
                        frozenWaitCourse = course;
                        frozenWaitRequired = required;
                        frozenWaitStartedAt = Time.fixedTime;
                        frozenWaitNextAt = Time.fixedTime + LivingTrafficCoordinator.DecisionIntervalSeconds;
                        frozenWaitBodyY = current.BodyPosition.y;
                        frozenWaitGeneration = current.Generation;
                        fixedOrderWriter.WriteLine("FIXED_FROZEN_WAIT_START " + key + " pose=" + V(Centre(current.Shape)) +
                            " course=" + V(course) + " required=" + F(required) + " " + query.Fields() +
                            " counterfactual=frozen-pose-course-H-in-actual-evolving-world maxSeconds=5 maxSamples=50 alternative-wait-simulation=False");
                    }
                }
                if (id != "dapa-city-113-f0ffa104") continue;
                var replaced113 = prior.Retained && current.Retained &&
                    Vector3.Dot(prior.Course, current.Course) < .999999f;
                if (Time.fixedTime - fixedOrderStartedAt <= 2f && fixedOrder113Losses < 2 &&
                    (dropped || replaced113))
                {
                    fixedOrder113Losses++;
                    // Query exactly the prior retained world course and distance;
                    // active can stay true when ordinary fan replaces its heading.
                    var oldCourseQuery = HorizonQuery(fixedOrderCoordinator, current.Actor, current.Shape,
                        prior.Course, prior.Required, fixedOrderBoundary, true);
                    fixedOrderWriter.WriteLine("FIXED_113_RETAINED_LOSS " + key + " event=" + fixedOrder113Losses +
                        " dropped=" + dropped + " replaced=" + replaced113 + " oldCourse=" + V(prior.Course) +
                        " currentCourse=" + V(current.Course) + " oldRequired=" + F(prior.Required) +
                        " currentOldCourseRequired=" + F(HorizonDistance(fixedOrderCoordinator, current.Actor,
                            current.Shape, prior.Course, current.Minimum, false)) +
                        " strict=True when=after priorHorizonReused=True returnReason=not-observed " + oldCourseQuery.Fields());
                }
                fixedOrder113Moved |= current.Command > .65f;
                var stopped = fixedOrder113Moved && !prior.Blocked && current.Blocked && !current.PlanActive;
                if (stopped && float.IsPositiveInfinity(fixedOrderFirstStopAt)) fixedOrderFirstStopAt = Time.fixedTime;
                WriteCopiedBoundaryIntent(key, "before-cruise", prior);
                WriteCopiedBoundaryIntent(key, "after-cruise", current);
                WriteFixedHeadingQuery(key, "actual-selected", current, current.Steering);
                if (!stopped) continue;
                fixedOrderWriter.WriteLine("FIXED_COURSE_FIRST_STOP " + key);
                var side = HorizonSide(fixedOrderCoordinator, current.Actor);
                for (var option = 0; option < 15; option++)
                    WriteFixedHeadingQuery(key, "stop-fan-" + option, current,
                        HorizonCourse(fixedOrderCoordinator, current.Forward, option, side, false));
            }
            if (beforeQuery != HorizonStateFingerprint(fixedOrderCoordinator))
                throw new InvalidOperationException("After-fixed pure course queries changed protected state.");
            fixedOrderWriter.WriteLine("FIXED_COURSE_QUERY_STATE_UNCHANGED " + prefix + " beforeAndAfterQueries=True pair=" + fixedOrderPairs);
        }

        // Bounded event observations: current full horizon, local arrival poses,
        // and no planner call or production arrival-window scratch mutation.
        private int terminal113Admissions, terminal113OrdinaryChanges;
        private float terminal113LastStart = float.NegativeInfinity;
        private bool terminal113PreviousRetained;
        private Vector3 terminal113PreviousCourse;

        private void Observe113TerminalFans()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null ||
                fixedOrderBeforeTime != Time.fixedTime || Time.fixedTime - fixedOrderStartedAt > 8f) return;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-113-f0ffa104");
            if (actor == null) throw new InvalidOperationException("Terminal fan observer requires actual 113.");
            var state = ReadFixedCourseState(actor);
            var plan = ReadField<Array>(c, "vehicleManeuvers").GetValue(actor.CoordinatorOrder);
            var active = ReadField<bool>(plan, "Active");
            var started = ReadField<float>(plan, "StartedAt");
            var key = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId + " when=after-coordinator";
            if (active && terminal113Admissions < 2 && started != terminal113LastStart)
            {
                terminal113LastStart = started;
                terminal113Admissions++;
                var before = HorizonStateFingerprint(c);
                var staged = Activator.CreateInstance(state.Shape.GetType(), new object[] {
                    ReadField<Vector3>(plan, "RearEndpoint"),
                    state.Shape.GetType().GetProperty("HalfExtents").GetValue(state.Shape),
                    ReadField<Quaternion>(plan, "RearRotation") });
                var heading = ReadField<Vector3>(plan, "ExitHeading");
                var endpoint = ReadField<Vector3>(plan, "ExitEndpoint");
                var selected = ReadField<Vector3>(plan, "ContinuationHeading");
                var side = ReadField<int>(plan, "Side");
                var eventKey = key + " event=" + terminal113Admissions + " started=" + F(started) +
                    " observerOffset=" + F(Time.fixedTime - started);
                fixedOrderWriter.WriteLine("TERMINAL113_ADMISSION " + eventKey + " " + state.Fields() +
                    " staged=" + V(Centre(staged)) + " stagedRotation=" + Rotation(staged).ToString("F9") +
                    " exitHeading=" + V(heading) + " endpoint=" + V(endpoint) + " selected=" + V(selected));
                var poses = new List<object>(16);
                var window = BuildHorizonWindow(c, actor, staged, heading,
                    ReadField<float>(plan, "ForwardHorizon"), endpoint, fixedOrderBoundary,
                    poses, out var stage, out var failure);
                fixedOrderWriter.WriteLine("TERMINAL113_WINDOW " + eventKey + " pass=" + window +
                    " stage=" + stage + " count=" + poses.Count + " " + (failure == null ? "failure=none" : failure.Fields()));
                if (window)
                {
                    for (var sample = 0; sample < poses.Count; sample++)
                        fixedOrderWriter.WriteLine("TERMINAL113_WINDOW_POSE " + eventKey + " sample=" + sample +
                            " centre=" + V(Centre(poses[sample])) + " rotation=" + Rotation(poses[sample]).ToString("F9") +
                            " forward=" + V(Forward(actor, poses[sample])) +
                            " half=" + V((Vector3)poses[sample].GetType().GetProperty("HalfExtents").GetValue(poses[sample])));
                    for (var option = 0; option < 16; option++)
                    {
                        var candidate = option == 15 ? selected : HorizonCourse(c, Forward(actor, poses[0]), option, side, false);
                        var sample = 0;
                        HorizonProbe query = null;
                        for (; sample < poses.Count; sample++)
                        {
                            var required = HorizonDistance(c, actor, poses[sample], candidate, HorizonMinimum(actor, true), false);
                            query = HorizonQuery(c, actor, poses[sample], candidate, required, fixedOrderBoundary, true);
                            if (!query.Pass) break;
                        }
                        var common = sample == poses.Count;
                        fixedOrderWriter.WriteLine("TERMINAL113_CONTINUATION " + eventKey +
                            " kind=" + (option == 15 ? "actual-selected" : "fullfan-" + option) + " strict=True" +
                            " course=" + V(candidate) + " fullCertificate=" + common +
                            " checkedSamples=" + (common ? sample : sample + 1) + " windowCount=" + poses.Count +
                            " sample=" + (common ? sample - 1 : sample) + " " + query.Fields());
                    }
                }
                if (before != HorizonStateFingerprint(c))
                    throw new InvalidOperationException("Terminal113 admission queries changed protected owner/maneuver/course state.");
                fixedOrderWriter.WriteLine("TERMINAL113_STATE_UNCHANGED " + eventKey + " kind=admission allQueries=True arrivalScratch=bounded-query-expected");
            }
            var changed = state.Retained && (!terminal113PreviousRetained ||
                Vector3.Dot(terminal113PreviousCourse, state.Course) < .999999f);
            if (!active && state.Phase == "Completed" && changed && terminal113OrdinaryChanges < 2)
            {
                terminal113OrdinaryChanges++;
                var before = HorizonStateFingerprint(c);
                var eventKey = key + " event=" + terminal113OrdinaryChanges;
                fixedOrderWriter.WriteLine("TERMINAL113_ORDINARY " + eventKey + " priorRetained=" +
                    terminal113PreviousRetained + " priorCourse=" + V(terminal113PreviousCourse) + " " + state.Fields());
                var side = HorizonSide(c, actor);
                for (var option = 0; option < 16; option++)
                {
                    var candidate = option == 15 ? state.Course : HorizonCourse(c, state.Forward, option, side, false);
                    var required = HorizonDistance(c, actor, state.Shape, candidate, state.Minimum, false);
                    var query = HorizonQuery(c, actor, state.Shape, candidate, required, fixedOrderBoundary, true);
                    fixedOrderWriter.WriteLine("TERMINAL113_ORDINARY_QUERY " + eventKey +
                        " kind=" + (option == 15 ? "actual-selected" : "fullfan-" + option) + " strict=True" +
                        " retainedIntent=" + state.Retained + " fullCertificate=" + query.Pass +
                        " course=" + V(candidate) + " " + query.Fields());
                }
                if (before != HorizonStateFingerprint(c))
                    throw new InvalidOperationException("Terminal113 ordinary queries changed protected owner/maneuver/course state.");
                fixedOrderWriter.WriteLine("TERMINAL113_STATE_UNCHANGED " + eventKey + " kind=ordinary allQueries=True arrivalScratch=bounded-query-expected");
            }
            terminal113PreviousRetained = state.Retained;
            terminal113PreviousCourse = state.Course;
        }

        private static readonly float[] Boundary106Times = { .1f, 1f, 5f };
        private int boundary106Sample;

        private void Observe106BoundaryFan()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || boundary106Sample >= Boundary106Times.Length) return;
            var elapsed = Time.fixedTime - fixedOrderStartedAt;
            var requested = Boundary106Times[boundary106Sample];
            if (elapsed + .000001f < requested) return;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-106-a8a6e2e2");
            if (actor == null) throw new InvalidOperationException("Boundary fan observer requires actual 106.");
            var before = HorizonStateFingerprint(c);
            var state = ReadFixedCourseState(actor);
            boundary106Sample++;
            var key = "time=" + F(elapsed) + " requestedTime=" + F(requested) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " sample=" + boundary106Sample + " id=" + actor.StableInstanceId;
            var planningSpeed = actor.Profile.FleeSpeed;
            var planningMinimum = Mathf.Max(actor.Profile.ObstacleLookahead,
                planningSpeed * planningSpeed / (2f * Mathf.Max(.01f, actor.Profile.MaximumAcceleration)) +
                planningSpeed * LivingTrafficCoordinator.DecisionIntervalSeconds + .85f);
            var zone = HorizonDistance(c, actor, state.Shape, Vector3.Cross(Vector3.up, state.Forward), planningMinimum, false);
            var wheelbase = (float)typeof(LivingTrafficMotionRig).GetProperty("WheelbaseMetres", DiagnosticFlags)
                .GetValue(actor.MotionRig);
            fixedOrderWriter.WriteLine("BOUNDARY106_STATE " + key + " when=after-fixed " + state.Fields() +
                " fixedPlanningSpeed=" + F(planningSpeed) + " planningMinimum=" + F(planningMinimum) +
                " planningZone=" + F(zone) + " wheelbase=" + F(wheelbase));
            var vertices = ((PolarityBrawl.Core.ConvexArenaBoundary)fixedOrderBoundary).Vertices;
            var normals = new List<Vector3>();
            for (var edgeIndex = 0; edgeIndex < vertices.Count; edgeIndex++)
            {
                var a = vertices[edgeIndex]; var b = vertices[(edgeIndex + 1) % vertices.Count];
                var edge = new Vector3(b.X - a.X, 0f, b.Y - a.Y);
                if (edge.sqrMagnitude <= CoordinatorConstant("MinimumPlanarMagnitudeSquared")) continue;
                var inward = Vector3.Cross(edge.normalized, Vector3.up);
                normals.Add(inward);
                var centreDistance = Vector3.Dot(Centre(state.Shape) - new Vector3(a.X, Centre(state.Shape).y, a.Y), inward);
                var support = (float)Call(state.Shape, "Support", inward);
                var distance = centreDistance - support - LivingTrafficProfile.BoundaryInsetPadding;
                fixedOrderWriter.WriteLine("BOUNDARY106_EDGE " + key + " edge=" + edgeIndex +
                    " a=" + F(a.X) + "," + F(a.Y) + " b=" + F(b.X) + "," + F(b.Y) + " inward=" + V(inward) +
                    " centreDistance=" + F(centreDistance) + " support=" + F(support) +
                    " padding=" + F(LivingTrafficProfile.BoundaryInsetPadding) + " distance=" + F(distance) +
                    " zone=" + F(zone) + " active=" + (distance <= zone));
            }
            var side = HorizonSide(c, actor);
            for (var option = 0; option < 16; option++)
            {
                var candidate = option == 15 ? state.Steering : HorizonCourse(c, state.Forward, option, side, false);
                var queryBefore = HorizonStateFingerprint(c);
                var admissible = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, state.Shape, candidate, fixedOrderBoundary);
                var required = HorizonDistance(c, actor, state.Shape, candidate, state.Minimum, false);
                var query = HorizonQuery(c, actor, state.Shape, candidate, required, fixedOrderBoundary, true);
                if (queryBefore != HorizonStateFingerprint(c))
                    throw new InvalidOperationException("Boundary106 query changed protected owner/maneuver/course state.");
                fixedOrderWriter.WriteLine("BOUNDARY106_QUERY " + key + " kind=" +
                    (option == 15 ? "actual-selected" : "fullfan-" + option) + " course=" + V(candidate) +
                    " edgeDots=" + string.Join(",", normals.Select(n => F(Vector3.Dot(candidate.normalized, n)))) +
                    " policyAdmissible=" + admissible + " strictPhysicalClear=" + query.Pass +
                    " " + query.Fields() + " queryStateUnchanged=True");
            }
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Boundary106 snapshot changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("BOUNDARY106_STATE_UNCHANGED " + key + " fanCount=15 selectedCount=1 allQueries=True");
        }

        private bool forward106SnapshotDone;

        private void Observe106ForwardGrid()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || forward106SnapshotDone ||
                Time.fixedTime - fixedOrderStartedAt + .000001f < .1f) return;
            forward106SnapshotDone = true;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-106-a8a6e2e2");
            if (actor == null) throw new InvalidOperationException("Forward grid requires actual 106.");
            var state = ReadFixedCourseState(actor);
            var before = HorizonStateFingerprint(c);
            var lookahead = Mathf.Max(state.Minimum, (float)Call(c, "VehicleTurnPlanningDistance", actor, state.Shape));
            var distances = new List<float>(6);
            foreach (var proposed in new[] { 3.5f, 7f, 10.5f, 14f, 17.5f, lookahead })
            {
                var distance = Mathf.Min(proposed, lookahead);
                if (!distances.Any(d => Mathf.Abs(d - distance) <= .001f)) distances.Add(distance);
            }
            var side = HorizonSide(c, actor);
            var key = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId +
                " counterfactual=True foundActualRoute=False noSearchOrAdmission=True";
            fixedOrderWriter.WriteLine("FORWARD106_GRID " + key + " " + state.Fields() +
                " legacyLookahead=" + F(lookahead) + " distanceCount=" + distances.Count);
            foreach (var distance in distances)
            {
                var distanceKey = key + " exitDistance=" + F(distance);
                var arc = HorizonQuery(c, actor, state.Shape, state.Forward, distance, fixedOrderBoundary, true);
                fixedOrderWriter.WriteLine("FORWARD106_ARC " + distanceKey + " strictPhysicalClear=" + arc.Pass +
                    " endpoint=" + V(Centre(arc.Pose)) + " " + arc.Fields());
                if (!arc.Pass) continue;
                var poses = new List<object>(16);
                var window = BuildHorizonWindow(c, actor, state.Shape, state.Forward, distance * 1.5f,
                    Centre(arc.Pose), fixedOrderBoundary, poses, out var stage, out var failure);
                fixedOrderWriter.WriteLine("FORWARD106_WINDOW " + distanceKey + " pass=" + window +
                    " count=" + poses.Count + " stage=" + stage + " " + (failure == null ? "failure=none" : failure.Fields()));
                if (!window) continue;
                for (var sample = 0; sample < poses.Count; sample++)
                    fixedOrderWriter.WriteLine("FORWARD106_POSE " + distanceKey + " sample=" + sample +
                        " centre=" + V(Centre(poses[sample])) + " rotation=" + Rotation(poses[sample]).ToString("F9") +
                        " forward=" + V(Forward(actor, poses[sample])));
                for (var option = 0; option < 15; option++)
                {
                    var candidate = HorizonCourse(c, Forward(actor, poses[0]), option, side, false);
                    var physicalCommon = true; var policyCommon = true;
                    var courseBefore = HorizonStateFingerprint(c);
                    for (var sample = 0; sample < poses.Count; sample++)
                    {
                        var admissible = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, poses[sample], candidate, fixedOrderBoundary);
                        var required = HorizonDistance(c, actor, poses[sample], candidate, HorizonMinimum(actor, true), false);
                        var query = HorizonQuery(c, actor, poses[sample], candidate, required, fixedOrderBoundary, true);
                        physicalCommon &= query.Pass; policyCommon &= admissible;
                        fixedOrderWriter.WriteLine("FORWARD106_CONTINUATION_POSE " + distanceKey +
                            " option=" + option + " sample=" + sample + " course=" + V(candidate) +
                            " policyAdmissible=" + admissible + " strictPhysicalClear=" + query.Pass + " " + query.Fields());
                    }
                    if (courseBefore != HorizonStateFingerprint(c))
                        throw new InvalidOperationException("Forward106 continuation queries changed protected owner/maneuver/course state.");
                    fixedOrderWriter.WriteLine("FORWARD106_CONTINUATION " + distanceKey + " option=" + option +
                        " course=" + V(candidate) + " windowCount=" + poses.Count + " policyCommon=" + policyCommon +
                        " strictPhysicalCommon=" + physicalCommon + " combinedCommon=" + (policyCommon && physicalCommon) +
                        " queryStateUnchanged=True");
                }
            }
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Forward106 grid changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("FORWARD106_STATE_UNCHANGED " + key + " allQueries=True arrivalScratch=bounded-query-expected");
        }

        private bool cancel138Done;
        private float cancel138BeforeTime = -1f;
        private object cancel138BeforePlan;
        private FixedCourseState cancel138BeforeState;
        private string cancel138BeforeFields;
        private Dictionary<string, string> cancel138BeforeGeometry;

        private string Cancel138PlanFields(LivingTrafficAgent actor, object plan)
        {
            return "plan={" + FingerprintValue(plan) + "} initialBlocker=" + ColliderId(ReadField<Collider>(plan, "InitialBlocker")) +
                " plannedReverseTravel=" + F(ActorProperty<float>(actor, "PlannedReverseTravel")) +
                " cooldownUntil=" + F(ActorProperty<float>(actor, "VehicleRecoveryCooldownUntil")) +
                " stuckRecovery=" + ActorProperty<bool>(actor, "IsInStuckRecovery") +
                " maxAttempts=" + ((int)typeof(LivingTrafficCoordinator).GetField("VehicleManeuverMaximumAttempts", DiagnosticFlags).GetRawConstantValue() * DiagnosticManeuverLimitMultiplier(fixedOrderCoordinator, plan)) +
                " maxSeconds=" + F(CoordinatorConstant("VehicleManeuverMaximumSeconds") * DiagnosticManeuverLimitMultiplier(fixedOrderCoordinator, plan)) +
                " minRemaining=0.12 progressSpeed=" + F(LivingTrafficProfile.VehicleStuckProgressSpeed) +
                " triggerSeconds=" + F(LivingTrafficProfile.VehicleStuckTriggerSeconds);
        }

        private void BeforeCancel138Decision()
        {
            cancel138BeforeTime = -1f;
            if (cancel138Done || fixedOrderWriter == null || fixedOrderCoordinator == null) return;
            var time = Time.fixedTime - fixedOrderStartedAt;
            if (time < 33f || time > 42f) return;
            var actor = fixedOrderCoordinator.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-138-993432d7");
            if (actor == null) return;
            var plan = ReadField<Array>(fixedOrderCoordinator, "vehicleManeuvers").GetValue(actor.CoordinatorOrder);
            if (!ReadField<bool>(plan, "Active") || ReadField<float>(plan, "StartedAt") - fixedOrderStartedAt < 33f) return;
            cancel138BeforeTime = Time.fixedTime;
            cancel138BeforePlan = plan;
            cancel138BeforeState = ReadFixedCourseState(actor);
            cancel138BeforeFields = Cancel138PlanFields(actor, plan);
            cancel138BeforeGeometry = FixedCourseGeometry();
        }

        private void AfterCancel138Decision()
        {
            if (cancel138Done || cancel138BeforeTime != Time.fixedTime) return;
            var c = fixedOrderCoordinator; var actor = cancel138BeforeState.Actor;
            var plan = ReadField<Array>(c, "vehicleManeuvers").GetValue(actor.CoordinatorOrder);
            if (ReadField<object>(plan, "Phase").ToString() != "Cancelled") return;
            cancel138Done = true;
            var key = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId + " sourceRevision=" +
                (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree");
            var state = ReadFixedCourseState(actor);
            fixedOrderWriter.WriteLine("CANCEL138_RAW " + key + " when=before " + cancel138BeforeFields + " " + cancel138BeforeState.Fields());
            fixedOrderWriter.WriteLine("CANCEL138_RAW " + key + " when=after " + Cancel138PlanFields(actor, plan) + " " + state.Fields());
            var geometry = FixedCourseGeometry();
            var changed = cancel138BeforeGeometry.Where(kv => !geometry.TryGetValue(kv.Key, out var value) || value != kv.Value)
                .Select(kv => kv.Key).ToArray();
            fixedOrderWriter.WriteLine("CANCEL138_BRACKET " + key + " allLivingGeometryEqual=" + (changed.Length == 0) +
                " changedLivingGeometry=" + (changed.Length == 0 ? "none" : string.Join(",", changed)) +
                " actorVelocityEqual=" + cancel138BeforeState.Velocity.Equals(state.Velocity) +
                " ownShapeEqual=" + Centre(cancel138BeforeState.Shape).Equals(Centre(state.Shape)) +
                " ownShapeRotationEqual=" + Rotation(cancel138BeforeState.Shape).Equals(Rotation(state.Shape)) +
                " productionReturnSite=not-instrumented probes=postFixed-reconstruction-no-claim-of-mid-decision-peer-state");
            foreach (var entry in DiagnosticFailureRecords(c, actor, false))
            {
                var slot = entry.Key;
                var failed = entry.Value;
                if (!ReadField<bool>(failed, "Active")) continue;
                var blocker = Resources.InstanceIDToObject(ReadField<int>(failed, "BlockerInstanceId")) as Collider;
                fixedOrderWriter.WriteLine("CANCEL138_MEMORY " + key + " slot=" + slot + " stored={" + FingerprintValue(failed) + "}" +
                    " blocker=" + ColliderId(blocker) + " blockerClass=" + HorizonBlockerClass(blocker, 2) +
                    " blockerCentre=" + V(blocker != null ? blocker.bounds.center : Vector3.zero) +
                    " blockerSize=" + V(blocker != null ? blocker.bounds.size : Vector3.zero) +
                    " blockerVelocity=" + V(blocker != null && blocker.attachedRigidbody != null ? blocker.attachedRigidbody.linearVelocity : Vector3.zero) +
                    " currentFailure=" + Call(c, "IsFailedVehicleManeuverCurrent", actor.CoordinatorOrder, failed) +
                    " initialBlockerFallback=False");
            }
            var before = HorizonStateFingerprint(c);
            Cancel138Certificate(key, "current", actor, state.Shape, plan);
            var remaining = Mathf.Max(0f, ReadField<float>(plan, "RearDistance") - ReadField<float>(plan, "ReverseTravel"));
            var attempts = ReadField<int>(plan, "ReverseAttempts");
            var maxAttempts = (int)typeof(LivingTrafficCoordinator).GetField("VehicleManeuverMaximumAttempts", DiagnosticFlags).GetRawConstantValue() * DiagnosticManeuverLimitMultiplier(c, plan);
            fixedOrderWriter.WriteLine("CANCEL138_CAPS " + key + " remaining=" + F(remaining) + " attempts=" + attempts +
                " attemptsCap=" + (attempts >= maxAttempts) + " remainingCap=" + (remaining < .12f) +
                " beforePhase=" + ReadField<object>(cancel138BeforePlan, "Phase") + " afterReason=" + ReadField<int>(plan, "FailureReason"));
            if (remaining >= .12f && attempts < maxAttempts)
            {
                var steer = ReadField<int>(plan, "ReverseSteerSign") * LivingTrafficProfile.VehicleRecoverySteerDegrees;
                var args = new object[] { actor, state.Shape, state.Forward, remaining, steer, fixedOrderBoundary,
                    new Collider[96], new RaycastHit[96], null, null, null, null };
                var clearance = (float)CallArgs(c, "ProbeVehicleReverseClearance", args);
                var rear = args[8]; var blocker = args[9] as Collider;
                var poseError = Mathf.Sqrt(PlanarSquared(Centre(rear) - ReadField<Vector3>(plan, "RearEndpoint")));
                var rotationError = Quaternion.Angle(Rotation(rear), ReadField<Quaternion>(plan, "RearRotation"));
                fixedOrderWriter.WriteLine("CANCEL138_REAR " + key + " remaining=" + F(remaining) + " clearance=" + F(clearance) +
                    " rear=" + V(Centre(rear)) + " rearRotation=" + Rotation(rear).ToString("F9") + " poseError=" + F(poseError) +
                    " rotationError=" + F(rotationError) + " blocker=" + ColliderId(blocker) + " reason=" + args[11] +
                    " pass=" + (clearance >= remaining - .001f) + " posePass=" + (poseError <= CoordinatorConstant("VehicleManeuverPoseTolerance")) +
                    " rotationPass=" + (rotationError <= CoordinatorConstant("VehicleManeuverRotationToleranceDegrees")));
                if (clearance >= remaining - .001f) Cancel138Certificate(key, "predictedRear", actor, rear, plan);
            }
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Cancel138 reconstruction changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("CANCEL138_STATE_UNCHANGED " + key + " allQueries=True includesOwnerManeuverCourseState=True excludesNamedQueryScratch=True physicsHitBuffers=query-scratch noAdmissionOrM16Mutation=True");
        }

        private void Cancel138Certificate(string key, string basis, LivingTrafficAgent actor, object pose, object plan)
        {
            var c = fixedOrderCoordinator; var poses = new List<object>();
            var window = BuildHorizonWindow(c, actor, pose, ReadField<Vector3>(plan, "ExitHeading"),
                ReadField<float>(plan, "ForwardHorizon"), ReadField<Vector3>(plan, "ExitEndpoint"), fixedOrderBoundary,
                poses, out var stage, out var failure);
            fixedOrderWriter.WriteLine("CANCEL138_WINDOW " + key + " basis=" + basis + " stage=" + stage + " pass=" + window +
                " samples=" + poses.Count + " start=" + V(Centre(pose)) + (failure == null ? "" : " " + failure.Fields()));
            if (!window) return;
            var frozen = ReadField<Vector3>(plan, "ContinuationHeading");
            if (Cancel138Course(key, basis, "frozen", actor, poses, frozen)) return;
            var side = ReadField<int>(plan, "Side");
            for (var option = 0; option < 15; option++)
            {
                var course = HorizonCourse(c, Forward(actor, poses[0]), option, side, false);
                if (Cancel138Course(key, basis, "alternative-" + option, actor, poses, course)) return;
            }
        }

        private bool Cancel138Course(string key, string basis, string kind, LivingTrafficAgent actor, List<object> poses, Vector3 course)
        {
            var c = fixedOrderCoordinator; HorizonProbe probe = null; var sample = 0; var policy = true;
            for (; sample < poses.Count; sample++)
            {
                policy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, poses[sample], course, fixedOrderBoundary);
                if (!policy) break;
                var required = HorizonDistance(c, actor, poses[sample], course, HorizonMinimum(actor, true), false);
                probe = HorizonQuery(c, actor, poses[sample], course, required, fixedOrderBoundary, true);
                if (!probe.Pass) break;
            }
            var pass = sample == poses.Count;
            fixedOrderWriter.WriteLine("CANCEL138_COURSE " + key + " basis=" + basis + " kind=" + kind + " course=" + V(course) +
                " pass=" + pass + " checkedSamples=" + (pass ? sample : sample + 1) + " sample=" + (pass ? sample - 1 : sample) +
                " boundaryAdmissible=" + policy + (probe == null || !policy ? "" : " " + probe.Fields()));
            return pass;
        }

        private static readonly float[] LateBlockedFanTimes = { 100f, 140f };
        private static readonly float[] LateInitialLegTimes = { 20f, 40f, 60f, 80f, 100f, 120f, 140f };
        private int lateBlockedFanSample;
        private readonly HashSet<string> diagnosticIds = ReadDiagnosticIds();
        private static bool LateOnly => Environment.GetEnvironmentVariable("PB_MOTION_LATE_ONLY") == "1";
        private static bool LateFullAdmission => Environment.GetEnvironmentVariable("PB_MOTION_LATE_FULL_ADMISSION") == "1";
        private static HashSet<string> ReadDiagnosticIds()
        {
            var ids = Environment.GetEnvironmentVariable("PB_MOTION_PROBE_IDS");
            return string.IsNullOrWhiteSpace(ids) ? null : new HashSet<string>(
                ids.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()), StringComparer.Ordinal);
        }
        private bool SelectedDiagnosticActor(LivingTrafficAgent actor) => diagnosticIds != null
            ? diagnosticIds.Contains(actor.StableInstanceId)
            : actor.StableInstanceId == "dapa-city-113-f0ffa104" || actor.StableInstanceId == "dapa-city-106-a8a6e2e2";
        private static int DiagnosticRearDistanceCount(LivingTrafficCoordinator c) =>
            (int)c.GetType().GetProperty("VehicleRearDistanceChoices", DiagnosticFlags).GetValue(c);
        private static float DiagnosticRearDistance(int option) => option == 0 ? .12f : option == 1 ? .2875f :
            option == 2 ? .575f : option == 3 ? .8f : LivingTrafficProfile.VehicleRearClearanceDistance * (option - 3);
        private static int DiagnosticManeuverLimitMultiplier(LivingTrafficCoordinator c, object plan) =>
            DiagnosticRearDistanceCount(c) == 8 && ReadField<float>(plan, "RearDistance") >
                LivingTrafficProfile.VehicleRearClearanceDistance * 2f ? 2 : 1;

        private void ObserveLateBlockedFans()
        {
            var initialLegs = Environment.GetEnvironmentVariable("PB_MOTION_LATE_INITIAL_LEGS") == "1";
            var snapshotTimes = initialLegs ? LateInitialLegTimes : LateBlockedFanTimes;
            if (Environment.GetEnvironmentVariable("PB_MOTION_LATE_BLOCKED_FANS") != "1" ||
                fixedOrderWriter == null || fixedOrderCoordinator == null ||
                lateBlockedFanSample >= snapshotTimes.Length) return;
            var time = Time.fixedTime - fixedOrderStartedAt;
            var requested = snapshotTimes[lateBlockedFanSample];
            if (time + .000001f < requested) return;
            lateBlockedFanSample++;
            var c = fixedOrderCoordinator;
            var before = HorizonStateFingerprint(c);
            var observed = 0;
            foreach (var actor in c.Agents)
            {
                if (actor.Role != LivingTrafficRole.Vehicle || !actor.IsMotorEligible ||
                    diagnosticIds != null && !diagnosticIds.Contains(actor.StableInstanceId)) continue;
                var state = ReadFixedCourseState(actor);
                if ((!state.Blocked && !state.CoordinatorBlocked) || state.Command > .001f ||
                    PlanarSquared(state.Velocity) > .0025f) continue;
                observed++;
                var key = "time=" + F(time) + " requested=" + F(requested) + " fixedTime=" + F(Time.fixedTime) +
                    " frame=" + Time.frameCount + " id=" + actor.StableInstanceId +
                    " sourceRevision=" + (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree") +
                    " poseSource=actual-current-run-afterFixed actualRuntimeAdmission=False";
                fixedOrderWriter.WriteLine("LATE_BLOCKED_STATE " + key + " " + state.Fields());
                var side = HorizonSide(c, actor);
                if (initialLegs) ObserveLateInitialLegs(key, state, side);
                var ordinaryCount = 0; var retainedCount = 0;
                // Include the actual steering and saved retained heading as well as
                // the bounded 15-heading fan; each uses its actual complete horizon.
                for (var option = -2; option < 15; option++)
                {
                    if (option == -1 && !state.Retained) continue;
                    var course = option == -2 ? state.Steering : option == -1 ? state.Course :
                        HorizonCourse(c, state.Forward, option, side, false);
                    if (PlanarSquared(course) < .000001f) continue;
                    var required = HorizonDistance(c, actor, state.Shape, course, state.Minimum, false);
                    var policy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, state.Shape, course, fixedOrderBoundary);
                    var ordinary = HorizonQuery(c, actor, state.Shape, course, required, fixedOrderBoundary, false);
                    var strict = HorizonQuery(c, actor, state.Shape, course, required, fixedOrderBoundary, true);
                    if (option >= 0 && policy && ordinary.Pass) ordinaryCount++;
                    if (option >= 0 && policy && strict.Pass) retainedCount++;
                    var kind = option == -2 ? "actual-steering" : option == -1 ? "actual-retained" : "fan";
                    fixedOrderWriter.WriteLine("LATE_BLOCKED_FAN " + key + " kind=" + kind + " option=" + option +
                        " preferredSide=" + side + " course=" + V(course) + " minimum=" + F(state.Minimum) +
                        " policyAdmissible=" + policy + " combined=" + (policy && strict.Pass) + " " + strict.Fields());
                    fixedOrderWriter.WriteLine("LATE_ORDINARY_COURSE " + key + " kind=" + kind + " option=" + option +
                        " course=" + V(course) + " policyAdmissible=" + policy + " combined=" + (policy && ordinary.Pass) + " " + ordinary.Fields());
                }
                fixedOrderWriter.WriteLine("LATE_BLOCKED_RESULT " + key + " completeOrdinaryCourses=" + ordinaryCount +
                    " completeRetainableCourses=" + retainedCount + " scope=15-current-complete-courses-plus-actual-steering-retained");
                // Full grid only at the final existing late snapshot (140s). The
                // legacy PB_ADMISSION_DIAGNOSTIC switch would shorten the run.
                if (LateFullAdmission && lateBlockedFanSample == snapshotTimes.Length)
                {
                    if (admissionWriter == null) admissionWriter = new StreamWriter(admissionPath) { AutoFlush = true };
                    ObserveAdmissionSnapshot(time, c, actor, fixedOrderBoundary, true);
                }
            }
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Late blocked queries changed protected owner/maneuver/course/body state.");
            fixedOrderWriter.WriteLine("LATE_BLOCKED_STATE_UNCHANGED time=" + F(time) + " requested=" + F(requested) +
                " observedVehicles=" + observed + " allQueries=True includesOwnerManeuverCourseState=True" +
                " excludesNamedQueryScratch=overlapHits-probeHits-arcBroadphaseHits-arcBroadphaseBounds-vehicleArrivalWindowPoses");
        }

        private void ObserveLateInitialLegs(string key, FixedCourseState state, int side)
        {
            var c = fixedOrderCoordinator; var actor = state.Actor; var index = actor.CoordinatorOrder;
            var lookahead = Mathf.Max(state.Minimum, (float)Call(c, "VehicleTurnPlanningDistance", actor, state.Shape));
            var distanceCount = (int)Call(c, "VehicleExitPlanningDistanceCount", actor, lookahead);
            var shortest = (float)Call(c, "VehicleExitPlanningDistance", actor, lookahead, 0);
            var plan = ReadField<Array>(c, "vehicleManeuvers").GetValue(index);
            var cursor = ReadField<int[]>(c, "vehicleManeuverSearchCursors")[index];
            var nextSearch = ReadField<float[]>(c, "nextVehicleManeuverSearchAt")[index];
            fixedOrderWriter.WriteLine("LATE_INITIAL_SEARCH " + key + " exploratoryLookahead=" + F(lookahead) +
                " exitDistanceCount=" + distanceCount + " shortestExitDistance=" + F(shortest) +
                " searchCursor=" + cursor + " searchRing=" + Call(c, "VehicleManeuverSearchCombinations", actor, lookahead) +
                " nextSearchAt=" + F(nextSearch) + " timerDue=" + (Time.fixedTime >= nextSearch) +
                " stuckDemand=" + F(ReadField<float>(actor, "stuckDemandSeconds")) +
                " pairTurnYield=" + ReadField<bool[]>(c, "pairTurnYield")[index] +
                " plan={" + FingerprintValue(plan) + "} initialBlocker=" + ColliderId(ReadField<Collider>(plan, "InitialBlocker")));
            foreach (var entry in DiagnosticFailureRecords(c, actor, false))
            {
                var localSlot = entry.Key;
                var failed = entry.Value;
                var blocker = Resources.InstanceIDToObject(ReadField<int>(failed, "BlockerInstanceId")) as Collider;
                var blockerActor = blocker != null ? blocker.GetComponentInParent<LivingTrafficAgent>() : null;
                // Stored and current values only: HasFailedVehicleManeuver would
                // invalidate slots and is deliberately not invoked by this observer.
                fixedOrderWriter.WriteLine("LATE_INITIAL_FAILED_SLOT " + key + " slot=" + localSlot +
                    " currentFailure=" + Call(c, "IsFailedVehicleManeuverCurrent", index, failed) +
                    " stored={" + FingerprintValue(failed) + "} blocker=" + ColliderId(blocker) +
                    " currentBlockerExists=" + (blocker != null) +
                    " currentBlockerEnabled=" + (blocker != null && blocker.enabled) +
                    " currentBlockerActive=" + (blocker != null && blocker.gameObject.activeInHierarchy) +
                    " currentBlockerPosition=" + V(blocker != null ? blocker.transform.position : Vector3.zero) +
                    " currentBlockerRotation=" + (blocker != null ? blocker.transform.rotation : Quaternion.identity).ToString("F9") +
                    " currentBlockerScale=" + V(blocker != null ? blocker.transform.lossyScale : Vector3.zero) +
                    " currentBlockerBoundsSize=" + V(blocker != null ? blocker.bounds.size : Vector3.zero) +
                    " currentBlockerGeneration=" + (blockerActor != null ? blockerActor.CollectibleBody.Generation : -1) +
                    " pocketPlanarDistance=" + F(Mathf.Sqrt(PlanarSquared(state.BodyPosition - ReadField<Vector3>(failed, "Pocket")))));
            }
            var forwardPasses = 0;
            for (var option = 0; option < 15; option++)
            {
                var course = HorizonCourse(c, state.Forward, option, side, false);
                // The first forward leg uses the exit-grid distance, not an entire
                // ordinary turn horizon. Arrival/continuation/admission are untested.
                var query = HorizonQuery(c, actor, state.Shape, course, shortest, fixedOrderBoundary, true);
                if (query.Pass) forwardPasses++;
                fixedOrderWriter.WriteLine("LATE_INITIAL_FORWARD " + key + " option=" + option +
                    " preferredSide=" + side + " course=" + V(course) + " endCentre=" + V(Centre(query.Pose)) +
                    " endRotation=" + Rotation(query.Pose).ToString("F9") + " " + query.Fields());
            }
            var reversePasses = 0;
            for (var distanceOption = 0; distanceOption < DiagnosticRearDistanceCount(c); distanceOption++)
            {
                var required = DiagnosticRearDistance(distanceOption);
                for (var option = 0; option < 3; option++)
                {
                    var sign = option == 2 ? 0 : option == 0 ? -side : side;
                    var steer = sign * LivingTrafficProfile.VehicleRecoverySteerDegrees;
                    var args = new object[] { actor, state.Shape, state.Forward, required, steer, fixedOrderBoundary,
                        ReadField<Collider[]>(c, "overlapHits"), ReadField<RaycastHit[]>(c, "probeHits"), null, null, null, null };
                    var clearance = (float)CallArgs(c, "ProbeVehicleReverseClearance", args);
                    var blocker = args[9] as Collider; var reason = (int)args[11];
                    var pass = clearance >= required - .001f;
                    if (pass) reversePasses++;
                    fixedOrderWriter.WriteLine("LATE_INITIAL_REVERSE " + key + " distanceOption=" + distanceOption +
                        " option=" + option + " preferredSide=" + side + " sign=" + sign + " steerDegrees=" + F(steer) +
                        " required=" + F(required) + " clearance=" + F(clearance) + " pass=" + pass +
                        " blocker=" + ColliderId(blocker) + " blockerClass=" + HorizonBlockerClass(blocker, reason) +
                        " point=" + V((Vector3)args[10]) + " reason=" + reason +
                        " endCentre=" + V(Centre(args[8])) + " endRotation=" + Rotation(args[8]).ToString("F9"));
                }
            }
            fixedOrderWriter.WriteLine("LATE_INITIAL_RESULT " + key + " forwardFirstLegPasses=" + forwardPasses +
                " reverseFirstLegPasses=" + reversePasses +
                " reverseChoices=" + (DiagnosticRearDistanceCount(c) * 3) +
                " scope=15-shortest-forward-and-current-reverse-initial-legs-only fullM16Admission=UNOBSERVED globalPathFeasibility=UNOBSERVED");
        }

        private static readonly float[] Early138Times = { 30.5f, 31.5f, 32.5f };
        private int early138Sample;

        private void ObserveEarly138Fan()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || early138Sample >= Early138Times.Length) return;
            var time = Time.fixedTime - fixedOrderStartedAt;
            var requested = Early138Times[early138Sample];
            if (time + .000001f < requested) return;
            early138Sample++;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-138-993432d7");
            if (actor == null) throw new InvalidOperationException("Early138 requires the actual saved actor.");
            var before = HorizonStateFingerprint(c);
            var state = ReadFixedCourseState(actor);
            var key = "time=" + F(time) + " requested=" + F(requested) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId + " scene=" + actor.gameObject.scene.path +
                " sourceRevision=" + (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree") +
                " poseSource=actual-current-run-afterFixed actualFullPeerContactPolicy=E3_NO_LIGHT_EXCEPTION" +
                " actualRuntimeAdmission=False";
            fixedOrderWriter.WriteLine("EARLY138_STATE " + key + " " + state.Fields());
            var perpendicular = Vector3.Cross(Vector3.up, state.Forward);
            var anticipatoryRequired = HorizonDistance(c, actor, state.Shape, perpendicular, state.Minimum, false);
            var side = HorizonSide(c, actor);
            var combinedCount = 0;
            var longCombinedCount = 0;
            var straightPolicy = false;
            HorizonProbe straightAnticipatory = null;
            for (var option = 0; option < 15; option++)
            {
                var course = HorizonCourse(c, state.Forward, option, side, false);
                var required = HorizonDistance(c, actor, state.Shape, course, state.Minimum, false);
                var policy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, state.Shape, course, fixedOrderBoundary);
                if (option == 0) straightPolicy = policy;
                var query = HorizonQuery(c, actor, state.Shape, course, required, fixedOrderBoundary, true);
                if (policy && query.Pass) combinedCount++;
                fixedOrderWriter.WriteLine("EARLY138_FAN " + key + " option=" + option + " preferredSide=" + side +
                    " course=" + V(course) + " minimum=" + F(state.Minimum) + " policyAdmissible=" + policy +
                    " combined=" + (policy && query.Pass) + " " + query.Fields());
                if (!query.Pass) continue;
                var longRequired = Mathf.Max(required, anticipatoryRequired);
                var longQuery = HorizonQuery(c, actor, state.Shape, course, longRequired, fixedOrderBoundary, true);
                if (option == 0) straightAnticipatory = longQuery;
                if (policy && longQuery.Pass) longCombinedCount++;
                fixedOrderWriter.WriteLine("EARLY138_FAN_ANTICIPATORY " + key + " option=" + option +
                    " course=" + V(course) + " currentFullH=" + F(required) + " anticipatoryH=" + F(anticipatoryRequired) +
                    " horizonBasis=" + V(perpendicular) + " policyAdmissible=" + policy +
                    " combined=" + (policy && longQuery.Pass) + " horizonCounterfactual=True " + longQuery.Fields());
            }
            if (straightAnticipatory == null)
                straightAnticipatory = HorizonQuery(c, actor, state.Shape, state.Forward, anticipatoryRequired, fixedOrderBoundary, true);
            var blocker = straightAnticipatory.Blocker;
            var nudgeEligible = blocker != null && (bool)Call(c, "IsNudgeableLightProp", blocker, actor.Body);
            var livingBlocker = blocker != null ? blocker.GetComponentInParent<LivingTrafficAgent>() : null;
            fixedOrderWriter.WriteLine("EARLY138_STRAIGHT_ANTICIPATORY " + key + " course=" + V(state.Forward) +
                " anticipatoryH=" + F(anticipatoryRequired) + " horizonBasis=" + V(perpendicular) +
                " policyAdmissible=" + straightPolicy + " combined=" + (straightPolicy && straightAnticipatory.Pass) +
                " blockerNudgeEligible=" + nudgeEligible + " blockerHasLivingAgent=" + (livingBlocker != null) +
                " blockerCentre=" + V(blocker != null ? blocker.bounds.center : Vector3.zero) +
                " blockerSize=" + V(blocker != null ? blocker.bounds.size : Vector3.zero) +
                " horizonCounterfactual=True " + straightAnticipatory.Fields());
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Early138 queries changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("EARLY138_STATE_UNCHANGED " + key + " actualFullPeerFanCombinedCount=" + combinedCount +
                " anticipatoryFanCombinedCount=" + longCombinedCount +
                " allQueries=True includesOwnerManeuverCourseState=True excludesNamedQueryScratch=True physicsHitBuffers=query-scratch" +
                " scope=15-current-courses-pass-only-long-crosschecks-and-straight-H90 noAdmissionOrM16Search=True");
        }

        private static readonly float[] Early126Times = { 12f, 14f, 15.75f, 20f };
        private int early126Sample;

        private void ObserveEarly126Fan()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || early126Sample >= Early126Times.Length) return;
            var time = Time.fixedTime - fixedOrderStartedAt;
            var requested = Early126Times[early126Sample];
            if (time + .000001f < requested) return;
            early126Sample++;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-126-6fa2aa0a");
            var actor118 = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-118-9b25e71f");
            if (actor == null || actor118 == null) throw new InvalidOperationException("Early126 requires the actual saved cohort.");
            var before = HorizonStateFingerprint(c);
            var state = ReadFixedCourseState(actor);
            var key = "time=" + F(time) + " requested=" + F(requested) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId + " scene=" + actor.gameObject.scene.path +
                " sourceRevision=" + (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree") +
                " actualWorld118=" + V(actor118.Body.position) + " poseSource=actual-current-run-afterFixed" +
                " actualFullPeerContactPolicy=E3_NO_LIGHT_EXCEPTION actualRuntimeAdmission=False";
            fixedOrderWriter.WriteLine("EARLY126_STATE " + key + " " + state.Fields());
            var perpendicular = Vector3.Cross(Vector3.up, state.Forward);
            var anticipatoryRequired = HorizonDistance(c, actor, state.Shape, perpendicular, state.Minimum, false);
            var side = HorizonSide(c, actor);
            var combinedCount = 0;
            var anticipatoryCombinedCount = 0;
            var noLightContactCombinedCount = 0;
            var noLightContactLongCombinedCount = 0;
            for (var option = 0; option < 15; option++)
            {
                var course = HorizonCourse(c, state.Forward, option, side, false);
                var required = HorizonDistance(c, actor, state.Shape, course, state.Minimum, false);
                var policy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, state.Shape, course, fixedOrderBoundary);
                var query = HorizonQuery(c, actor, state.Shape, course, required, fixedOrderBoundary, true);
                if (policy && query.Pass) combinedCount++;
                fixedOrderWriter.WriteLine("EARLY126_FAN " + key + " option=" + option + " preferredSide=" + side +
                    " course=" + V(course) + " minimum=" + F(state.Minimum) + " policyAdmissible=" + policy +
                    " strictPhysicalClear=" + query.Pass + " combined=" + (policy && query.Pass) + " " + query.Fields());
                if (query.Pass)
                {
                    var longRequired = Mathf.Max(required, anticipatoryRequired);
                    var longQuery = HorizonQuery(c, actor, state.Shape, course, longRequired, fixedOrderBoundary, true);
                    if (policy && longQuery.Pass) anticipatoryCombinedCount++;
                    fixedOrderWriter.WriteLine("EARLY126_FAN_ANTICIPATORY " + key + " option=" + option +
                        " course=" + V(course) + " currentFullH=" + F(required) +
                        " anticipatoryH=" + F(anticipatoryRequired) + " horizonBasis=" + V(perpendicular) +
                        " policyAdmissible=" + policy + " strictPhysicalClear=" + longQuery.Pass +
                        " combined=" + (policy && longQuery.Pass) + " horizonCounterfactual=True " + longQuery.Fields());
                }
                var noLightContact = Early126NoLightContactQuery(c, actor, state.Shape, course, required, fixedOrderBoundary);
                if (policy && noLightContact.Pass) noLightContactCombinedCount++;
                fixedOrderWriter.WriteLine("EARLY126_FAN_NO_LIGHT_CONTACT " + key + " option=" + option +
                    " course=" + V(course) + " policy=IDENTICAL_E3_STRICT_CROSSCHECK fullPhysical=True allowLightPropContact=False" +
                    " strictPeers=True policyAdmissible=" + policy + " combined=" + (policy && noLightContact.Pass) +
                    " " + noLightContact.Fields());
                if (noLightContact.Pass)
                {
                    var noLightLongRequired = Mathf.Max(required, anticipatoryRequired);
                    var noLightLong = Early126NoLightContactQuery(c, actor, state.Shape, course, noLightLongRequired, fixedOrderBoundary);
                    if (policy && noLightLong.Pass) noLightContactLongCombinedCount++;
                    fixedOrderWriter.WriteLine("EARLY126_FAN_NO_LIGHT_CONTACT_ANTICIPATORY " + key + " option=" + option +
                        " course=" + V(course) + " currentFullH=" + F(required) + " anticipatoryH=" + F(anticipatoryRequired) +
                        " policy=IDENTICAL_E3_STRICT_CROSSCHECK fullPhysical=True allowLightPropContact=False strictPeers=True" +
                        " policyAdmissible=" + policy + " combined=" + (policy && noLightLong.Pass) +
                        " horizonCounterfactual=True " + noLightLong.Fields());
                }
            }
            var straightPolicy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, state.Shape, state.Forward, fixedOrderBoundary);
            var ordinaryArgs = new object[] { actor, state.Shape, state.Forward, state.Forward, anticipatoryRequired,
                false, fixedOrderBoundary, false, null, true, false, null, null, null, null, null, null };
            var ordinaryClearance = (float)CallArgs(c, "ProbeFootprintArcClearanceWithSteeringCore", ordinaryArgs);
            var ordinary = new HorizonProbe { Required = anticipatoryRequired, Clearance = ordinaryClearance,
                Pose = ordinaryArgs[11], Reached = (bool)ordinaryArgs[12], Blocker = ordinaryArgs[13] as Collider,
                Point = (Vector3)ordinaryArgs[14], Reason = (int)ordinaryArgs[15], Travelled = (float)ordinaryArgs[16] };
            var strict = HorizonQuery(c, actor, state.Shape, state.Forward, anticipatoryRequired, fixedOrderBoundary, true);
            fixedOrderWriter.WriteLine("EARLY126_ANTICIPATORY_ORDINARY " + key + " course=" + V(state.Forward) +
                " horizonBasis=" + V(perpendicular) + " policyAdmissible=" + straightPolicy +
                " combined=" + (straightPolicy && ordinary.Pass) + " horizonCounterfactual=True " + ordinary.Fields());
            fixedOrderWriter.WriteLine("EARLY126_ANTICIPATORY_STRICT " + key + " course=" + V(state.Forward) +
                " horizonBasis=" + V(perpendicular) + " policyAdmissible=" + straightPolicy +
                " combined=" + (straightPolicy && strict.Pass) + " horizonCounterfactual=True " + strict.Fields());
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Early126 queries changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("EARLY126_STATE_UNCHANGED " + key + " strictFanCombinedCount=" + combinedCount +
                " anticipatoryFanCombinedCount=" + anticipatoryCombinedCount +
                " counterfactualNoLightContactCombinedCount=" + noLightContactCombinedCount +
                " counterfactualNoLightContactLongCombinedCount=" + noLightContactLongCombinedCount +
                " allQueries=True includesOwnerManeuverCourseState=True excludesNamedQueryScratch=True physicsHitBuffers=query-scratch" +
                " scope=15-actual-full-peer-and15-no-light-contact-courses-pass-only-long-crosschecks-and-two-straight-anticipatory-queries" +
                " noAdmissionOrM16Search=True");
        }

        private static HorizonProbe Early126NoLightContactQuery(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            object pose, Vector3 course, float distance, object boundary)
        {
            // Historical stronger counterfactual: every peer and light prop stays
            // physical. This is not the candidate's eligible-light-contact policy.
            var args = new object[] { actor, pose, Forward(actor, pose), course, distance,
                false, boundary, false, null, false, true, null, null, null, null, null, null };
            var clearance = (float)CallArgs(coordinator, "ProbeFootprintArcClearanceWithSteeringCore", args);
            return new HorizonProbe { ContactPolicy = "IDENTICAL_E3_STRICT_CROSSCHECK", Required = distance, Clearance = clearance, Pose = args[11],
                Reached = (bool)args[12], Blocker = args[13] as Collider, Point = (Vector3)args[14],
                Reason = (int)args[15], Travelled = (float)args[16] };
        }

        private bool authored118SnapshotDone;

        private void Observe118AuthoredPoses()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || authored118SnapshotDone ||
                Time.fixedTime - fixedOrderStartedAt + .000001f < .1f) return;
            authored118SnapshotDone = true;
            var c = fixedOrderCoordinator;
            var actor = c.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-118-9b25e71f");
            if (actor == null) throw new InvalidOperationException("Authored-pose observer requires actual 118.");
            var before = HorizonStateFingerprint(c);
            var state = ReadFixedCourseState(actor);
            var half = (Vector3)state.Shape.GetType().GetProperty("HalfExtents").GetValue(state.Shape);
            var names = new[] { "original-west", "A-same-centre-east", "B-mirrored-east", "C-mirrored-x8.5-east", "D-mirrored-x10.5-east",
                "E-same-lane-x-13.5-west", "F-same-lane-x-15-west", "G-same-lane-x-17-west" };
            var volumeHits = new Collider[128];
            var key = "time=" + F(Time.fixedTime - fixedOrderStartedAt) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " id=" + actor.StableInstanceId +
                " counterfactual=True foundActualRoute=False authoredChange=False";
            for (var variant = 0; variant < names.Length; variant++)
            {
                var bodyPosition = state.BodyPosition;
                if (variant >= 2 && variant <= 4) bodyPosition.z = 2f * 38f - state.BodyPosition.z;
                if (variant == 3) bodyPosition.x = 8.5f;
                if (variant == 4) bodyPosition.x = 10.5f;
                if (variant == 5) bodyPosition.x = -13.5f;
                if (variant == 6) bodyPosition.x = -15f;
                if (variant == 7) bodyPosition.x = -17f;
                var yaw = Quaternion.AngleAxis(variant >= 1 && variant <= 4 ? 180f : 0f, Vector3.up);
                var centre = bodyPosition + yaw * (Centre(state.Shape) - state.BodyPosition);
                var rotation = yaw * Rotation(state.Shape);
                var pose = Activator.CreateInstance(state.Shape.GetType(), new object[] { centre, half, rotation });
                var forward = Forward(actor, pose);
                var authoringType = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("PolarityBrawl.Editor.CityMaps.DowntownTrafficSpawnAuthoring"))
                    .FirstOrDefault(t => t != null);
                if (authoringType == null) throw new InvalidOperationException("Missing actual authoring geometry helper.");
                var expectedForward = Vector3.zero;
                var authoringError = "none";
                try
                {
                    expectedForward = (Vector3)authoringType.GetMethod("ExpectedForward", DiagnosticFlags)
                        .Invoke(null, new object[] { centre });
                }
                catch (TargetInvocationException e)
                {
                    authoringError = (e.InnerException ?? e).Message.Replace("\n", " ").Replace("\r", " ");
                }
                var authoringHeadingValid = expectedForward.sqrMagnitude > .0001f &&
                    Vector3.Dot(forward, expectedForward) > .9999f;
                var authoringValid = variant != 1 && authoringHeadingValid;
                var variantKey = key + " variant=" + names[variant] + " diagnosticOnly=" + (variant == 1) +
                    " authoringValid=" + authoringValid + " authoringHeadingValid=" + authoringHeadingValid +
                    " expectedForward=" + V(expectedForward) + " authoringError=" + authoringError;
                var padding = CoordinatorConstant("FootprintSafetyPadding");
                var count = Physics.OverlapBoxNonAlloc(centre, half + new Vector3(padding, 0f, padding), volumeHits,
                    rotation, c.ObstacleMask, QueryTriggerInteraction.Ignore);
                var blockers = new List<string>();
                var supportY = actor.CollectibleBody.WorldBounds.min.y + CoordinatorConstant("ProbeSupportTolerance");
                for (var hit = 0; hit < count; hit++)
                    if ((bool)Call(c, "IsBlockingCollider", volumeHits[hit], actor, supportY, forward, true))
                        blockers.Add(ColliderId(volumeHits[hit]) + ":" + HorizonBlockerClass(volumeHits[hit], 1));
                var boundaryClearance = (float)Call(c, "FootprintBoundaryClearance", fixedOrderBoundary, pose, Vector3.zero);
                var volumeClear = count < volumeHits.Length && blockers.Count == 0 && boundaryClearance >= 0f;
                fixedOrderWriter.WriteLine("AUTHORED118_VOLUME " + variantKey + " root=" + V(bodyPosition) +
                    " centre=" + V(centre) + " rotation=" + rotation.ToString("F9") + " half=" + V(half) +
                    " forward=" + V(forward) + " safetyPadding=" + F(padding) + " supportY=" + F(supportY) +
                    " boundaryClearance=" + F(boundaryClearance) + " strictVolumeClear=" + volumeClear +
                    " hitCount=" + count + " queryCapacity=" + volumeHits.Length + " blockers=" + string.Join(";", blockers));
                if (!volumeClear)
                {
                    fixedOrderWriter.WriteLine("AUTHORED118_RESULT " + variantKey +
                        " candidateFound=False scope=strict-initial-volume-failed testedDistances=0 testedCourses=0");
                    continue;
                }
                var ordinaryRequired = HorizonDistance(c, actor, pose, forward, state.Minimum, false);
                var ordinaryPolicy = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, pose, forward, fixedOrderBoundary);
                var ordinaryArgs = new object[] { actor, pose, forward, forward, ordinaryRequired,
                    false, fixedOrderBoundary, false, null, true, false, null, null, null, null, null, null };
                var ordinaryClearance = (float)CallArgs(c, "ProbeFootprintArcClearanceWithSteeringCore", ordinaryArgs);
                var ordinary = new HorizonProbe { Required = ordinaryRequired, Clearance = ordinaryClearance,
                    Pose = ordinaryArgs[11], Reached = (bool)ordinaryArgs[12], Blocker = ordinaryArgs[13] as Collider,
                    Point = (Vector3)ordinaryArgs[14], Reason = (int)ordinaryArgs[15], Travelled = (float)ordinaryArgs[16] };
                var ordinaryStrict = HorizonQuery(c, actor, pose, forward, ordinaryRequired, fixedOrderBoundary, true);
                fixedOrderWriter.WriteLine("AUTHORED118_ORDINARY " + variantKey + " course=" + V(forward) +
                    " minimum=" + F(state.Minimum) + " policyAdmissible=" + ordinaryPolicy +
                    " ordinaryCombined=" + (ordinaryPolicy && ordinary.Pass) + " scope=initial-complete-course-only" +
                    " arrivalWindowRequired=False actualRuntimeAdmission=False " + ordinary.Fields());
                fixedOrderWriter.WriteLine("AUTHORED118_ORDINARY_STRICT " + variantKey + " course=" + V(forward) +
                    " policyAdmissible=" + ordinaryPolicy + " strictCombined=" + (ordinaryPolicy && ordinaryStrict.Pass) +
                    " scope=same-initial-complete-course-full-physical-crosscheck " + ordinaryStrict.Fields());
                var legacy = Mathf.Max(state.Minimum, (float)Call(c, "VehicleTurnPlanningDistance", actor, pose));
                var distanceCount = (int)Call(c, "VehicleExitPlanningDistanceCount", actor, legacy);
                if (distanceCount < 1 || distanceCount > 6) throw new InvalidOperationException("Unexpected production distance count.");
                var candidateFound = false;
                var testedDistances = 0;
                var testedCourses = 0;
                for (var distanceOption = 0; distanceOption < distanceCount && !candidateFound; distanceOption++)
                {
                    var distance = (float)Call(c, "VehicleExitPlanningDistance", actor, legacy, distanceOption);
                    testedDistances++;
                    var distanceKey = variantKey + " distanceOption=" + distanceOption + " distanceCount=" + distanceCount +
                        " exitDistance=" + F(distance);
                    var arc = HorizonQuery(c, actor, pose, forward, distance, fixedOrderBoundary, true);
                    fixedOrderWriter.WriteLine("AUTHORED118_ARC " + distanceKey + " strictPhysicalClear=" + arc.Pass +
                        " endpoint=" + V(Centre(arc.Pose)) + " " + arc.Fields());
                    if (!arc.Pass) continue;
                    var poses = new List<object>(16);
                    var window = BuildHorizonWindow(c, actor, pose, forward, distance * 1.5f, Centre(arc.Pose),
                        fixedOrderBoundary, poses, out var stage, out var failure);
                    fixedOrderWriter.WriteLine("AUTHORED118_WINDOW " + distanceKey + " pass=" + window +
                        " count=" + poses.Count + " stage=" + stage + " " + (failure == null ? "failure=none" : failure.Fields()));
                    if (!window) continue;
                    var side = HorizonSide(c, actor);
                    for (var option = 0; option < 15; option++)
                    {
                        testedCourses++;
                        var candidate = HorizonCourse(c, Forward(actor, poses[0]), option, side, false);
                        var physicalCommon = true; var policyCommon = true;
                        var courseBefore = HorizonStateFingerprint(c);
                        for (var sample = 0; sample < poses.Count; sample++)
                        {
                            var admissible = (bool)Call(c, "IsVehicleBoundaryCourseAdmissible", actor, poses[sample], candidate, fixedOrderBoundary);
                            var required = HorizonDistance(c, actor, poses[sample], candidate, HorizonMinimum(actor, true), false);
                            var query = HorizonQuery(c, actor, poses[sample], candidate, required, fixedOrderBoundary, true);
                            physicalCommon &= query.Pass; policyCommon &= admissible;
                            fixedOrderWriter.WriteLine("AUTHORED118_CONTINUATION_POSE " + distanceKey + " option=" + option +
                                " sample=" + sample + " centre=" + V(Centre(poses[sample])) + " course=" + V(candidate) +
                                " policyAdmissible=" + admissible + " strictPhysicalClear=" + query.Pass + " " + query.Fields());
                        }
                        if (courseBefore != HorizonStateFingerprint(c))
                            throw new InvalidOperationException("Authored118 continuation queries changed protected state.");
                        fixedOrderWriter.WriteLine("AUTHORED118_CONTINUATION " + distanceKey + " option=" + option +
                            " course=" + V(candidate) + " windowCount=" + poses.Count + " policyCommon=" + policyCommon +
                            " strictPhysicalCommon=" + physicalCommon + " combinedCommon=" + (physicalCommon && policyCommon) +
                            " queryStateUnchanged=True");
                        if (physicalCommon && policyCommon)
                        {
                            candidateFound = true;
                            break;
                        }
                    }
                }
                fixedOrderWriter.WriteLine("AUTHORED118_RESULT " + variantKey + " candidateFound=" + candidateFound +
                    " scope=M16-production-distance-grid-and-15-course-fan-at-current-world-snapshot" +
                    " ordinaryCombined=" + (ordinaryPolicy && ordinary.Pass) + " M16FailureInvalidatesOrdinary=False" +
                    " distanceCount=" + distanceCount + " testedDistances=" + testedDistances +
                    " testedCourses=" + testedCourses + " stoppedAfterFirstCombinedPass=" + candidateFound +
                    " globalImpossibilityClaim=False actualRuntimeAdmission=False");
            }
            if (before != HorizonStateFingerprint(c))
                throw new InvalidOperationException("Authored118 snapshots changed protected owner/maneuver/course state.");
            fixedOrderWriter.WriteLine("AUTHORED118_STATE_UNCHANGED " + key + " allQueries=True arrivalScratch=bounded-query-expected");
        }

        private static readonly float[] Early113Times = { .1f, .5f, 1f, 1.5f, 2f };
        private int early113Sample;

        private void ObserveEarly113Fan()
        {
            if (fixedOrderWriter == null || fixedOrderCoordinator == null || early113Sample >= Early113Times.Length) return;
            var elapsed = Time.fixedTime - fixedOrderStartedAt;
            var requested = Early113Times[early113Sample];
            if (elapsed + .000001f < requested) return;
            var actor = fixedOrderCoordinator.Agents.FirstOrDefault(a => a.StableInstanceId == "dapa-city-113-f0ffa104");
            if (actor == null) throw new InvalidOperationException("Early fan observer requires the actual 113 actor.");
            early113Sample++;
            var key = "time=" + F(elapsed) + " requestedTime=" + F(requested) + " fixedTime=" + F(Time.fixedTime) +
                " frame=" + Time.frameCount + " sample=" + early113Sample + " id=" + actor.StableInstanceId;
            var beforeQuery = HorizonStateFingerprint(fixedOrderCoordinator);
            var state = ReadFixedCourseState(actor);
            fixedOrderWriter.WriteLine("EARLY113_STATE " + key + " when=after-fixed " + state.Fields());
            var side = HorizonSide(fixedOrderCoordinator, actor);
            for (var option = 0; option < 15; option++)
                WriteEarly113StrictQuery(key, "fullfan-" + option, state,
                    HorizonCourse(fixedOrderCoordinator, state.Forward, option, side, false));
            WriteEarly113StrictQuery(key, "actual-selected", state, state.Steering);
            // Reuse the verified pure copied-input helper; this emits strict and
            // forecast checks and labels the intended course as counterfactual.
            WriteCopiedBoundaryIntent(key, "early113-current-cruise", state);
            if (beforeQuery != HorizonStateFingerprint(fixedOrderCoordinator))
                throw new InvalidOperationException("Early113 fan snapshot changed protected runtime state.");
            fixedOrderWriter.WriteLine("EARLY113_STATE_UNCHANGED " + key +
                " allSnapshotQueries=True fanStrictCount=15 selectedStrictCount=1 copiedIntentQueryCount=2 no-admission-or-dynamics-proof=True");
        }

        private void WriteEarly113StrictQuery(string key, string kind, FixedCourseState state, Vector3 course)
        {
            var beforeQuery = HorizonStateFingerprint(fixedOrderCoordinator);
            var required = HorizonDistance(fixedOrderCoordinator, state.Actor, state.Shape, course, state.Minimum, false);
            var query = HorizonQuery(fixedOrderCoordinator, state.Actor, state.Shape, course, required, fixedOrderBoundary, true);
            if (beforeQuery != HorizonStateFingerprint(fixedOrderCoordinator))
                throw new InvalidOperationException("Early113 strict fan query changed protected runtime state.");
            fixedOrderWriter.WriteLine("EARLY113_QUERY " + key + " when=after-fixed kind=" + kind + " strict=True" +
                " course=" + V(course) + " " + query.Fields() + " queryStateUnchanged=True");
        }

        private LivingTrafficAgent frozenWaitActor;
        private object frozenWaitPose;
        private Vector3 frozenWaitCourse;
        private float frozenWaitRequired, frozenWaitStartedAt, frozenWaitNextAt, frozenWaitBodyY;
        private int frozenWaitGeneration, frozenWaitSamples;

        private void ObserveFrozenCourseWait()
        {
            if (frozenWaitActor == null || fixedOrderWriter == null || frozenWaitSamples >= 50 ||
                Time.fixedTime + .000001f < frozenWaitNextAt || Time.fixedTime > frozenWaitStartedAt + 5f + .000001f) return;
            frozenWaitSamples++;
            frozenWaitNextAt = Time.fixedTime + LivingTrafficCoordinator.DecisionIntervalSeconds;
            var key = "fixedTime=" + F(Time.fixedTime) + " elapsed=" + F(Time.fixedTime - frozenWaitStartedAt) +
                " sample=" + frozenWaitSamples + " id=" + frozenWaitActor.StableInstanceId +
                " pose=" + V(Centre(frozenWaitPose)) + " course=" + V(frozenWaitCourse) + " required=" + F(frozenWaitRequired);
            if (frozenWaitActor.CollectibleBody.Generation != frozenWaitGeneration ||
                frozenWaitActor.CollectibleBody.State.ToString() != "Grounded" ||
                Mathf.Abs(frozenWaitActor.Body.position.y - frozenWaitBodyY) > .001f)
            {
                fixedOrderWriter.WriteLine("FIXED_FROZEN_WAIT_INVALID " + key + " reason=owner-generation-state-or-support-height-changed");
                frozenWaitSamples = 50;
                return;
            }
            var beforeQuery = HorizonStateFingerprint(fixedOrderCoordinator);
            var query = HorizonQuery(fixedOrderCoordinator, frozenWaitActor, frozenWaitPose,
                frozenWaitCourse, frozenWaitRequired, fixedOrderBoundary, true);
            if (beforeQuery != HorizonStateFingerprint(fixedOrderCoordinator))
                throw new InvalidOperationException("Frozen-course wait query changed protected state.");
            fixedOrderWriter.WriteLine("FIXED_FROZEN_WAIT_QUERY " + key + " " + query.Fields() +
                " actualOwnerPosition=" + V(frozenWaitActor.Body.position) + " counterfactual=True queryStateUnchanged=True");
        }

        private void WriteCopiedBoundaryIntent(string key, string source, FixedCourseState state)
        {
            var heading = (Vector3)Call(fixedOrderCoordinator, "NormalizePlanar", state.Cruise, state.Forward);
            if (Vector3.Dot(heading, state.Forward) < 0f)
                heading = (Vector3)Call(fixedOrderCoordinator, "NormalizePlanar", heading + state.Forward * 1.1f, state.Forward);
            if (state.Pair.sqrMagnitude > CoordinatorConstant("MinimumPlanarMagnitudeSquared"))
                heading = (Vector3)Call(fixedOrderCoordinator, "NormalizePlanar",
                    heading + state.Pair.normalized * Mathf.Min(state.Pair.magnitude, 1.1f), heading);
            var speed = state.Actor.Profile.CruiseSpeed * state.PairScale;
            if (state.Queue) { heading = state.QueueHeading; speed = Mathf.Min(speed, CoordinatorConstant("QueueCrawlSpeed")); }
            var args = new object[] { state.Actor, fixedOrderBoundary, heading, speed };
            CallArgs(fixedOrderCoordinator, "ApplyBoundarySteering", args);
            var boundaryHeading = (Vector3)args[2];
            var clipped = Vector3.RotateTowards(state.Forward, boundaryHeading, CoordinatorConstant("MaximumProbeTurnDegrees") * Mathf.Deg2Rad, 0f).normalized;
            fixedOrderWriter.WriteLine("FIXED_COURSE_BOUNDARY " + key + " source=" + source + " counterfactual=True input=" + V(heading) +
                " inputSpeed=" + F(speed) + " output=" + V(boundaryHeading) + " outputSpeed=" + F((float)args[3]) +
                " clipped65=" + V(clipped) + " inputFleeing=" + state.Fleeing);
            WriteFixedHeadingQuery(key, source + "-boundary-clipped-counterfactual", state, clipped);
        }

        private void WriteFixedHeadingQuery(string key, string kind, FixedCourseState state, Vector3 course)
        {
            var required = HorizonDistance(fixedOrderCoordinator, state.Actor, state.Shape, course, state.Minimum, false);
            for (var strict = 0; strict < 2; strict++)
            {
                var query = HorizonQuery(fixedOrderCoordinator, state.Actor, state.Shape, course, required, fixedOrderBoundary, strict == 1);
                fixedOrderWriter.WriteLine("FIXED_COURSE_QUERY " + key + " when=after kind=" + kind + " strict=" + (strict == 1) +
                    " course=" + V(course) + " " + query.Fields());
            }
        }

        private Dictionary<string, string> FixedCourseGeometry()
        {
            var result = new Dictionary<string, string>();
            foreach (var actor in fixedOrderCoordinator.Agents)
            {
                var pieces = new List<string> { V(actor.Body.position), actor.Body.rotation.ToString("F9"), actor.IsMotorEligible.ToString(),
                    actor.CollectibleBody.State.ToString(), actor.CollectibleBody.Generation.ToString(), actor.Body.isKinematic.ToString(), actor.Body.constraints.ToString() };
                foreach (var box in actor.GetComponentsInChildren<BoxCollider>(true))
                    pieces.Add(box.GetInstanceID() + ":" + V(box.transform.position) + ":" + box.transform.rotation.ToString("F9") +
                        ":" + V(box.transform.lossyScale) + ":" + V(box.center) + ":" + V(box.size) + ":" + box.enabled + ":" + box.gameObject.activeInHierarchy);
                result.Add(actor.StableInstanceId, string.Join("|", pieces));
            }
            return result;
        }

        private bool horizonInitialDone, horizonStoppedDone;
        private void ObserveCourseHorizons(float time, LivingTrafficCoordinator coordinator)
        {
            if (Environment.GetEnvironmentVariable("PB_COURSE_HORIZON_DIAGNOSTIC") != "1") return;
            var snapshot = !horizonInitialDone ? "initial" : !horizonStoppedDone && time >= 2.25f ? "stopped" : null;
            if (snapshot == null) return;
            if (snapshot == "initial") horizonInitialDone = true; else horizonStoppedDone = true;
            if (admissionWriter == null)
            {
                admissionWriter = new StreamWriter(admissionPath) { AutoFlush = true };
                admissionWriter.WriteLine("HORIZON_SCOPE production=complete-turn+ordinary-stop-tail counterfactual=complete-turn+body-stop-tail cardinal=nonproduction ordinaryForecast=existing-filter strictSolids=all-solids no-decisions-or-Physics-simulation hitBuffers=only-existing-NonAlloc-query-scratch search=enumerated-not-executed");
            }
            AssertDiagnosticConstants();
            if ((int)typeof(LivingTrafficCoordinator).GetField("VehicleArrivalWindowCapacity", DiagnosticFlags).GetRawConstantValue() != 16 ||
                (float)typeof(LivingTrafficCoordinator).GetField("VehicleArrivalWindowStep", DiagnosticFlags).GetRawConstantValue() != .1f)
                throw new InvalidOperationException("Diagnostic requires the exact bounded arrival window.");
            var sessions = coordinator.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PolarityArenaSession>(true)).ToArray();
            if (sessions.Length != 1) throw new InvalidOperationException("Diagnostic requires one scene session.");
            var boundary = ReadField<object>(sessions[0], "boundary");
            var before = HorizonStateFingerprint(coordinator);
            foreach (var actor in coordinator.Agents)
            {
                if (!SelectedDiagnosticActor(actor)) continue;
                ObserveHorizonSnapshot(time, snapshot, coordinator, actor, boundary);
            }
            if (before != HorizonStateFingerprint(coordinator))
                throw new InvalidOperationException("Horizon diagnostic changed protected runtime state.");
            admissionWriter.WriteLine("HORIZON_STATE_UNCHANGED time=" + F(time) + " snapshot=" + snapshot + " includes=decision-body-owner-course excludes=overlapHits-probeHits-arcBroadphaseHits-arcBroadphaseBounds-vehicleArrivalWindowPoses");
        }

        private sealed class HorizonProbe
        {
            public float Required, Clearance, Travelled;
            public object Pose;
            public Collider Blocker;
            public Vector3 Point;
            public int Reason;
            public bool Reached;
            public string ContactPolicy = "wrapper-defined";
            public bool Pass => Clearance >= Required - .001f;
            public string Fields() => "pass=" + Pass + " clearance=" + F(Clearance) + " required=" + F(Required) +
                " reason=" + Reason + " blocker=" + ColliderId(Blocker) + " blockerClass=" + HorizonBlockerClass(Blocker, Reason) +
                " point=" + V(Point) + " travelled=" + F(Travelled) + " contactPolicy=" + ContactPolicy;
        }

        private static HorizonProbe HorizonQuery(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            object pose, Vector3 course, float distance, object boundary, bool strict, Vector3? target = null)
        {
            // Match the actual E3 core flags: no light-contact opt-in. Ordinary
            // queries retain the accepted forecast classifier; strict queries use
            // the exact full-physical classifier, including its support filtering.
            var args = new object[] { actor, pose, Forward(actor, pose), course, distance,
                false, boundary, false, target, false, strict,
                null, null, null, null, null, null };
            var clearance = (float)CallArgs(coordinator, "ProbeFootprintArcClearanceWithSteeringCore", args);
            return new HorizonProbe { ContactPolicy = strict && actor.Role == LivingTrafficRole.Vehicle
                    ? "ACTUAL_E3_FULL_PHYSICAL_NO_LIGHT_EXCEPTION" : "ACTUAL_ORDINARY", Required = distance, Clearance = clearance, Pose = args[11],
                Reached = (bool)args[12], Blocker = args[13] as Collider, Point = (Vector3)args[14],
                Reason = (int)args[15], Travelled = (float)args[16] };
        }

        private static float HorizonMinimum(LivingTrafficAgent actor, bool continuation)
        {
            var speed = continuation ? actor.Profile.FleeSpeed : Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity));
            var stopping = speed * speed / (2f * Mathf.Max(.01f, actor.Profile.MaximumAcceleration)) +
                speed * LivingTrafficCoordinator.DecisionIntervalSeconds + .15f;
            return Mathf.Max(actor.Profile.ObstacleLookahead, stopping + (continuation ? 0f : .7f)) +
                (continuation ? actor.Profile.ObstacleLookahead : 0f);
        }

        private static float HorizonDistance(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            object pose, Vector3 course, float minimum, bool bodyTail)
        {
            var actual = (float)Call(coordinator, "VehicleCoursePlanningDistance", actor, pose, course, minimum);
            if (!bodyTail) return actual;
            var body = (float)Call(pose, "Support", Forward(actor, pose)) * 2f;
            // Replace only E3's actual sensing/stopping tail in this labelled
            // counterfactual; the complete heading-alignment distance is unchanged.
            return actual - Mathf.Max(actor.Profile.ObstacleLookahead, minimum) + Mathf.Max(minimum, body);
        }

        private static string HorizonBlockerClass(Collider collider, int reason)
        {
            if (reason == 3) return "boundary";
            if (reason == 4) return "query-capacity";
            if (collider == null) return reason == 0 ? "clear" : "none";
            var actor = collider.GetComponentInParent<LivingTrafficAgent>();
            if (actor != null) return "live-" + actor.Role;
            var body = collider.GetComponentInParent<RuntimeCollectibleBody>();
            if (body != null && body.IsAnchoredWhileGrounded) return "collectible-anchored";
            if (body != null) return "collectible-" + (body.Body != null && !body.Body.isKinematic ? "dynamic" : "static");
            return collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic ? "other-dynamic" : "static-world";
        }

        private static int HorizonSide(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor)
        {
            var side = ReadField<int[]>(coordinator, "bypassSides")[actor.CoordinatorOrder];
            if (side != 0) return side;
            var seed = (uint)typeof(LivingTrafficAgent).GetProperty("StableSeed", DiagnosticFlags).GetValue(actor);
            var mix = (uint)typeof(LivingTrafficAgent).GetMethod("MixHash", DiagnosticFlags).Invoke(null,
                new object[] { seed, (uint)actor.CollectibleBody.Generation, 0x510e527fu, 0x1f83d9abu });
            return (mix & 1u) == 0u ? -1 : 1;
        }

        private static Vector3 HorizonCourse(LivingTrafficCoordinator coordinator, Vector3 forward, int option, int side, bool cardinal)
        {
            return cardinal ? option == 0 ? Vector3.forward : option == 1 ? Vector3.right :
                option == 2 ? Vector3.back : Vector3.left :
                (Vector3)Call(coordinator, "VehicleFanHeading", forward, option, side);
        }

        private void ObserveHorizonSnapshot(float time, string snapshot, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object boundary)
        {
            var index = actor.CoordinatorOrder;
            var shape = Call(coordinator, "ReadFootprint", index);
            var forward = Forward(actor, shape);
            var side = HorizonSide(coordinator, actor);
            var ordinaryMinimum = HorizonMinimum(actor, false);
            var lookahead = Mathf.Max(ordinaryMinimum, (float)Call(coordinator, "VehicleTurnPlanningDistance", actor, shape));
            var failures = EffectiveFailures(coordinator, actor);
            var queue = ReadField<Array>(coordinator, "queueApproaches").GetValue(index);
            var queueGuard = ReadField<bool>(queue, "Active") || ReadField<int[]>(coordinator, "queueReceiverOwners")[index] >= 0;
            var moving = Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity)) > LivingTrafficProfile.VehicleStuckProgressSpeed;
            var prefix = "time=" + F(time) + " snapshot=" + snapshot + " id=" + actor.StableInstanceId;
            admissionWriter.WriteLine("HORIZON_SNAPSHOT " + prefix + " centre=" + V(Centre(shape)) + " rotation=" + Rotation(shape).ToString("F7") +
                " forward=" + V(forward) + " minimum=" + F(ordinaryMinimum) + " exploratoryLookahead=" + F(lookahead) +
                " side=" + side + " queueGuard=" + queueGuard + " movingBrakeOnly=" + moving + " effectiveFailures=" + failures.Count +
                " searchCursor=" + ReadField<int[]>(coordinator, "vehicleManeuverSearchCursors")[index] +
                " nextSearchAt=" + F(ReadField<float[]>(coordinator, "nextVehicleManeuverSearchAt")[index]) +
                " eligible=" + actor.IsMotorEligible + " recovery=" + typeof(LivingTrafficAgent).GetProperty("VehicleRecoveryRequested", DiagnosticFlags).GetValue(actor) +
                " fleeing=" + ReadField<bool[]>(coordinator, "wasFleeing")[index]);
            for (var set = 0; set < 2; set++)
            for (var option = 0; option < (set == 0 ? 15 : 4); option++)
            for (var policy = 0; policy < 2; policy++)
            for (var strict = 0; strict < 2; strict++)
            {
                var course = HorizonCourse(coordinator, forward, option, side, set == 1);
                var required = HorizonDistance(coordinator, actor, shape, course, ordinaryMinimum, policy == 1);
                var probe = HorizonQuery(coordinator, actor, shape, course, required, boundary, strict == 1);
                admissionWriter.WriteLine("HORIZON_ORDINARY " + prefix + " set=" + (set == 0 ? "fan" : "cardinal-counterfactual") +
                    " option=" + option + " policy=" + (policy == 0 ? "full" : "body-tail-counterfactual") +
                    " query=" + (strict == 0 ? "ordinaryForecast" : "strictSolids") + " course=" + V(course) + " " + probe.Fields() +
                    " end=" + V(Centre(probe.Pose)) + " endCourseDot=" + F(Vector3.Dot(Forward(actor, probe.Pose), course)));
            }
            if (snapshot != "stopped") return;
            var overlaps = new Collider[96]; var casts = new RaycastHit[96];
            var rearCache = new Dictionary<int, (bool clear, object pose, float clearance, Collider blocker, int reason)>();
            var distances = Enumerable.Range(0, DiagnosticRearDistanceCount(coordinator)).Select(DiagnosticRearDistance).ToArray();
            var summaries = new Dictionary<string, int>();
            for (var family = 0; family < (int)Call(coordinator, "VehicleExitPlanningDistanceCount", actor, lookahead); family++)
            for (var rearOption = -1; rearOption < DiagnosticRearDistanceCount(coordinator) * 3; rearOption++)
            for (var option = 0; option < 15; option++)
            {
                var staged = shape; var stage = "PASS"; HorizonProbe failure = null;
                var reverseDistance = rearOption < 0 ? 0f : distances[rearOption / 3];
                var reverseSign = rearOption < 0 || rearOption % 3 == 2 ? 0 : rearOption % 3 == 0 ? -side : side;
                var kind = rearOption < 0 ? "forward-hypothetical" : "staged-existing";
                var key = prefix + " kind=" + kind + " family=" + family + " rearOption=" + rearOption + " option=" + option;
                if (rearOption >= 0)
                {
                    if (!rearCache.TryGetValue(rearOption, out var cached))
                    {
                        var args = new object[] { actor, shape, forward, reverseDistance, reverseSign * 28f,
                            boundary, overlaps, casts, null, null, null, null };
                        var clearance = (float)CallArgs(coordinator, "ProbeVehicleReverseClearance", args);
                        cached = (clearance >= reverseDistance - .001f, args[8], clearance, args[9] as Collider, (int)args[11]);
                        rearCache.Add(rearOption, cached);
                    }
                    staged = cached.pose;
                    if (!cached.clear)
                    {
                        stage = "rear";
                        failure = new HorizonProbe { Required = reverseDistance, Clearance = cached.clearance,
                            Blocker = cached.blocker, Reason = cached.reason, Point = Centre(staged) };
                    }
                }
                var candidate = HorizonCourse(coordinator, Forward(actor, staged), option, side, false);
                var endpoint = Vector3.zero; var poses = new List<object>(16);
                if (stage == "PASS")
                {
                    var exitDistance = (float)Call(coordinator, "VehicleExitPlanningDistance", actor, lookahead, family);
                    var probe = HorizonQuery(coordinator, actor, staged, candidate, exitDistance, boundary, true);
                    endpoint = Centre(probe.Pose);
                    if (!probe.Pass) { stage = "exitArc"; failure = probe; }
                    else if (!BuildHorizonWindow(coordinator, actor, staged, candidate, exitDistance * 1.5f,
                        endpoint, boundary, poses, out stage, out failure)) { }
                }
                admissionWriter.WriteLine("HORIZON_ROUTE_GEOMETRY " + key + " stage=" + stage +
                    " reverseDistance=" + F(reverseDistance) + " reverseSign=" + reverseSign + " staged=" + V(Centre(staged)) +
                    " stagedRotation=" + Rotation(staged).ToString("F7") + " heading=" + V(candidate) +
                    " endpoint=" + V(endpoint) + " samples=" + poses.Count + (failure == null ? "" : " " + failure.Fields()));
                for (var set = 0; set < 2; set++)
                for (var policy = 0; policy < 2; policy++)
                {
                    var course = Vector3.zero;
                    var selected = stage == "PASS" && SelectHorizonWindowCourse(key, coordinator, actor, poses, side,
                        boundary, set == 1, policy == 1, out course);
                    var memory = false; // Counterfactual route-key admission is unobserved.
                    var status = stage != "PASS" ? stage : !selected ? "no-common-course" : queueGuard ? "queueGuard" :
                        memory ? "failureMemory" : moving ? "brake-only" : "geometry-pass-memory-unobserved";
                    var summaryKey = kind + "/" + (set == 0 ? "fan" : "cardinal-counterfactual") + "/" +
                        (policy == 0 ? "full" : "body-tail-counterfactual") + "/" + status;
                    if (!summaries.ContainsKey(summaryKey)) summaries[summaryKey] = 0;
                    summaries[summaryKey]++;
                    admissionWriter.WriteLine("HORIZON_ROUTE_RESULT " + key + " set=" + (set == 0 ? "fan" : "cardinal-counterfactual") +
                        " policy=" + (policy == 0 ? "full" : "body-tail-counterfactual") + " geometryPass=" + selected +
                        " status=" + status + " course=" + V(course) + " memoryVeto=UNOBSERVED searchEnumeratedNotExecuted=True");
                }
            }
            admissionWriter.WriteLine("HORIZON_SUMMARY " + prefix + " stagedTotal=" + Call(coordinator, "VehicleManeuverSearchCombinations", actor, lookahead) + " forwardHypotheticalTotal=" + (15 * (int)Call(coordinator, "VehicleExitPlanningDistanceCount", actor, lookahead)) + " states=" +
                string.Join(";", summaries.Select(kv => kv.Key + ":" + kv.Value)));
        }

        private static bool BuildHorizonWindow(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            object footprint, Vector3 heading, float horizon, Vector3 endpoint, object boundary,
            List<object> poses, out string stage, out HorizonProbe failure)
        {
            stage = "arrival";
            failure = HorizonQuery(coordinator, actor, footprint, heading, horizon, boundary, true, endpoint);
            if (!failure.Reached || !failure.Pass) return false;
            var arrival = failure.Pose; var travelled = failure.Travelled;
            poses.Add(arrival);
            if (travelled > .001f)
            {
                var beforeDistance = Mathf.Max(0f, travelled - .1f);
                var before = footprint;
                if (beforeDistance > .001f)
                {
                    failure = HorizonQuery(coordinator, actor, footprint, heading, beforeDistance, boundary, true);
                    if (!failure.Pass) { stage = "window-before"; return false; }
                    before = failure.Pose;
                }
                poses.Add(before);
            }
            var pose = arrival; var distance = travelled;
            while (Vector3.Dot(new Vector3(endpoint.x - Centre(pose).x, 0f, endpoint.z - Centre(pose).z), Forward(actor, pose)) > 0f)
            {
                if (poses.Count >= 16) { stage = "window-capacity"; failure = null; return false; }
                distance += .1f;
                failure = HorizonQuery(coordinator, actor, footprint, heading, distance, boundary, true);
                if (!failure.Pass) { stage = "window-closest"; return false; }
                pose = failure.Pose; poses.Add(pose);
            }
            var speed = Mathf.Max(actor.Profile.CruiseSpeed, Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity)));
            var tail = Mathf.Max(0f, speed * LivingTrafficCoordinator.DecisionIntervalSeconds - .35f) + speed * Time.fixedDeltaTime;
            var endDistance = Mathf.Max(distance + tail, travelled + speed * (LivingTrafficCoordinator.DecisionIntervalSeconds + Time.fixedDeltaTime));
            while (distance < endDistance - .001f)
            {
                if (poses.Count >= 16) { stage = "window-capacity"; failure = null; return false; }
                distance = Mathf.Min(endDistance, distance + .1f);
                failure = HorizonQuery(coordinator, actor, footprint, heading, distance, boundary, true);
                if (!failure.Pass) { stage = "window-tail"; return false; }
                pose = failure.Pose; poses.Add(pose);
            }
            stage = "PASS"; failure = null; return true;
        }

        private bool SelectHorizonWindowCourse(string key, LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            List<object> poses, int side, object boundary, bool cardinal, bool bodyTail, out Vector3 course)
        {
            course = Vector3.zero;
            var minimum = HorizonMinimum(actor, true);
            for (var option = 0; option < (cardinal ? 4 : 15); option++)
            {
                var candidate = HorizonCourse(coordinator, Forward(actor, poses[0]), option, side, cardinal);
                HorizonProbe probe = null; var sample = 0;
                for (; sample < poses.Count; sample++)
                {
                    var required = HorizonDistance(coordinator, actor, poses[sample], candidate, minimum, bodyTail);
                    probe = HorizonQuery(coordinator, actor, poses[sample], candidate, required, boundary, true);
                    if (!probe.Pass) break;
                }
                var clear = sample == poses.Count;
                admissionWriter.WriteLine("HORIZON_WINDOW_COURSE " + key + " set=" + (cardinal ? "cardinal-counterfactual" : "fan") +
                    " policy=" + (bodyTail ? "body-tail-counterfactual" : "full") + " continuationOption=" + option +
                    " course=" + V(candidate) + " common=" + clear + " sample=" + (clear ? sample - 1 : sample) +
                    " pose=" + V(Centre(poses[clear ? sample - 1 : sample])) + " " + probe.Fields());
                if (!clear) continue;
                // At this unchanged snapshot the final pure exit recheck builds the
                // identical poses and tests this identical course; no decision is run.
                course = candidate; return true;
            }
            return false;
        }

        private static string HorizonStateFingerprint(LivingTrafficCoordinator coordinator)
        {
            var state = new List<string> { ReadOnlyStateFingerprint(coordinator) };
            foreach (var field in typeof(LivingTrafficCoordinator).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                // These buffers are overwritten inside synchronous, pure queries.
                // Counts/poses are consumed before returning; no owner, timer or
                // saved maneuver/course is stored in them between decisions.
                if (field.Name == "overlapHits" || field.Name == "probeHits" ||
                    field.Name == "arcBroadphaseHits" || field.Name == "arcBroadphaseBounds" ||
                    field.Name == "vehicleArrivalWindowPoses") continue;
                var value = field.GetValue(coordinator);
                if (!(value is Array values)) { state.Add(field.Name + "=" + FingerprintValue(value)); continue; }
                foreach (var item in values)
                    state.Add(field.Name + "=" + (item != null && item.GetType().Name == "Footprint"
                        ? V(Centre(item)) + Rotation(item).ToString("F9") + item.GetType().GetProperty("HalfExtents").GetValue(item)
                        : FingerprintValue(item)));
            }
            return string.Join("|", state);
        }

        private void ObserveAdmission(float time, LivingTrafficCoordinator coordinator)
        {
            if (Environment.GetEnvironmentVariable("PB_ADMISSION_DIAGNOSTIC") != "1") return;
            if (admissionWriter == null)
                admissionWriter = new StreamWriter(admissionPath) { AutoFlush = true };
            var sessions = coordinator.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<PolarityArenaSession>(true)).ToArray();
            if (sessions.Length != 1) throw new InvalidOperationException("Diagnostic requires one actual scene session.");
            var boundary = ReadField<object>(sessions[0], "boundary");
            foreach (var actor in coordinator.Agents)
            {
                if (!SelectedDiagnosticActor(actor)) continue;
                var plans = (Array)PlansField.GetValue(coordinator);
                var plan = plans.GetValue(actor.CoordinatorOrder);
                if (ReadField<bool>(plan, "Active"))
                {
                    var started = ReadField<float>(plan, "StartedAt");
                    if (!observedPlanStarts.TryGetValue(actor.StableInstanceId, out var previousStart) || started != previousStart)
                    {
                        observedPlanStarts[actor.StableInstanceId] = started;
                        var planBefore = ReadOnlyStateFingerprint(coordinator);
                        var actual = Call(coordinator, "ReadFootprint", actor.CoordinatorOrder);
                        var staged = Activator.CreateInstance(actual.GetType(), new object[] {
                            ReadField<Vector3>(plan, "RearEndpoint"),
                            actual.GetType().GetProperty("HalfExtents").GetValue(actual),
                            ReadField<Quaternion>(plan, "RearRotation") });
                        admissionWriter.WriteLine("NEW_PLAN_WINDOW time=" + F(time) + " id=" + actor.StableInstanceId +
                            " started=" + F(started) + " observerOffset=" + F(Time.fixedTime - started));
                        var window = EvaluateArrivalWindow(time, coordinator, actor, staged,
                            ReadField<Vector3>(plan, "ExitHeading"), ReadField<float>(plan, "ForwardHorizon"),
                            ReadField<Vector3>(plan, "ExitEndpoint"), ReadField<Vector3>(plan, "ContinuationHeading"),
                            ReadField<int>(plan, "Side"), boundary, true);
                        admissionWriter.WriteLine("NEW_PLAN_WINDOW_RESULT time=" + F(time) + " id=" + actor.StableInstanceId +
                            " started=" + F(started) + " " + window.Description());
                        if (observedFirstPlanSnapshots.Add(actor.StableInstanceId))
                        {
                            admissionWriter.WriteLine("FIRST_PLAN_ALTERNATIVES time=" + F(time) + " id=" + actor.StableInstanceId);
                            ObserveAdmissionSnapshot(time, coordinator, actor, boundary, true);
                        }
                        if (planBefore != ReadOnlyStateFingerprint(coordinator))
                            throw new InvalidOperationException("Passive arrival-window diagnostic changed protected runtime state.");
                        admissionWriter.WriteLine("WINDOW_STATE_UNCHANGED time=" + F(time) + " id=" + actor.StableInstanceId);
                    }
                }
                var finished = ReadField<float>(plan, "FinishedAt");
                var exitCancelled = ReadField<int>(plan, "FailureReason") == 8 &&
                    (!observedExitFailures.TryGetValue(actor.StableInstanceId, out var previousExitFailure) ||
                        finished != previousExitFailure);
                var nearExit = ReadField<bool>(plan, "Active") && ReadField<object>(plan, "Phase").ToString() == "Forward" &&
                    PlanarSquared(Centre(Call(coordinator, "ReadFootprint", actor.CoordinatorOrder)) -
                        ReadField<Vector3>(plan, "ExitEndpoint")) < 1f;
                if (exitCancelled || nearExit)
                {
                    if (exitCancelled) observedExitFailures[actor.StableInstanceId] = finished;
                    var exitBefore = ReadOnlyStateFingerprint(coordinator);
                    ObserveExitArrival(time, coordinator, actor, plan, boundary, exitCancelled);
                    if (exitBefore != ReadOnlyStateFingerprint(coordinator))
                        throw new InvalidOperationException("Passive exit diagnostic changed protected runtime state.");
                    admissionWriter.WriteLine("EXIT_STATE_UNCHANGED time=" + F(time) + " id=" + actor.StableInstanceId);
                }
                if (ReadField<int>(plan, "FailureReason") == 3 &&
                    (!observedFailures.TryGetValue(actor.StableInstanceId, out var prior) || finished != prior))
                {
                    observedFailures[actor.StableInstanceId] = finished;
                    ObserveFailedPlan(time, coordinator, actor, plan, boundary);
                }
            }
            if (admissionSnapshotDone || time < 20f) return;
            admissionSnapshotDone = true;
            var before = ReadOnlyStateFingerprint(coordinator);
            foreach (var actor in coordinator.Agents)
                if (SelectedDiagnosticActor(actor))
                    ObserveAdmissionSnapshot(time, coordinator, actor, boundary);
            if (before != ReadOnlyStateFingerprint(coordinator))
                throw new InvalidOperationException("Passive admission diagnostic changed protected runtime state.");
            admissionWriter.WriteLine("STATE_UNCHANGED time=" + F(time));
        }

        private void ObserveExitArrival(float time, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object plan, object boundary, bool cancelled)
        {
            AssertDiagnosticConstants();
            var prefix = cancelled ? "CANCEL8" : "EXIT_APPROACH";
            var shape = Call(coordinator, "ReadFootprint", actor.CoordinatorOrder);
            var endpoint = ReadField<Vector3>(plan, "ExitEndpoint");
            var heading = ReadField<Vector3>(plan, "ExitHeading");
            var continuation = ReadField<Vector3>(plan, "ContinuationHeading");
            var horizon = ReadField<float>(plan, "ForwardHorizon");
            var args = new object[] { actor, shape, Forward(actor, shape), heading, horizon, boundary,
                endpoint, null, null, null, null, null };
            var arrivalClearance = (float)CallArgs(coordinator, "ProbeFootprintArcClearanceToHeadingTarget", args);
            var arrival = args[7];
            var actualYaw = Vector3.SignedAngle(Vector3.forward, Forward(actor, shape), Vector3.up);
            var arrivalYaw = Vector3.SignedAngle(Vector3.forward, Forward(actor, arrival), Vector3.up);
            admissionWriter.WriteLine(prefix + "_POSE time=" + F(time) + " fixed=" + F(Time.fixedTime) +
                " id=" + actor.StableInstanceId + " finished=" + F(ReadField<float>(plan, "FinishedAt")) +
                " body=" + V(actor.Body.position) + " bodyRotation=" + actor.Body.rotation.ToString("F7") +
                " footprint=" + V(Centre(shape)) + " footprintRotation=" + Rotation(shape).ToString("F7") +
                " actualYaw=" + F(actualYaw) + " linearVelocity=" + V(actor.Body.linearVelocity) +
                " angularVelocity=" + V(actor.Body.angularVelocity) +
                " exitTarget=" + V(endpoint) + " actualExitDistance=" + F(Mathf.Sqrt(PlanarSquared(Centre(shape) - endpoint))) +
                " exitHeading=" + V(heading) + " continuation=" + V(continuation) + " forwardHorizon=" + F(horizon) +
                " arrivalReached=" + args[8] + " arrivalClearance=" + F(arrivalClearance) +
                " arrivalPose=" + V(Centre(arrival)) + " arrivalRotation=" + Rotation(arrival).ToString("F7") +
                " arrivalYaw=" + F(arrivalYaw) + " arrivalTargetGap=" + F(Mathf.Sqrt(PlanarSquared(Centre(arrival) - endpoint))) +
                " arrivalReason=" + args[11] + " arrivalBlocker=" + ColliderId(args[9] as Collider) +
                " arrivalPoint=" + V((Vector3)args[10]));
            WriteExitContinuationArc(prefix + "_ACTUAL_RETAINED", time, coordinator, actor, shape,
                continuation, boundary, -1);
            WriteExitContinuationArc(prefix + "_PREDICTED_RETAINED", time, coordinator, actor, arrival,
                continuation, boundary, -1);
            if (!cancelled) return;
            var side = ReadField<int>(plan, "Side");
            if (side != -1 && side != 1) throw new InvalidOperationException("Exit diagnostic requires declared side.");
            for (var option = 0; option < 15; option++)
            {
                var course = (Vector3)Call(coordinator, "VehicleFanHeading", Forward(actor, shape), option, side);
                WriteExitContinuationArc("CANCEL8_ACTUAL_FAN", time, coordinator, actor, shape, course, boundary, option);
            }
        }

        private void WriteExitContinuationArc(string kind, float time, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object footprint, Vector3 heading, object boundary, int option)
        {
            var required = ContinuationDistance(coordinator, actor, footprint, heading);
            // Same full-physical wrapper flags as ProbeVehicleManeuverArc; retain
            // the core query's reason and hit point instead of dropping those outputs.
            var args = new object[] { actor, footprint, Forward(actor, footprint), heading, required,
                false, boundary, false, null, false, true, null, null, null, null, null };
            var clearance = (float)CallArgs(coordinator, "ProbeFootprintArcClearanceWithSteering", args);
            var blocker = args[13] as Collider;
            var owner = blocker != null ? blocker.GetComponentInParent<LivingTrafficAgent>() : null;
            admissionWriter.WriteLine(kind + " time=" + F(time) + " id=" + actor.StableInstanceId +
                " contactPolicy=ACTUAL_E3_FULL_PHYSICAL_NO_LIGHT_EXCEPTION option=" + option + " start=" + V(Centre(footprint)) + " startRotation=" + Rotation(footprint).ToString("F7") +
                " course=" + V(heading) + " courseYaw=" + F(Vector3.SignedAngle(Vector3.forward, heading, Vector3.up)) +
                " clearance=" + F(clearance) + " required=" + F(required) + " pass=" + (clearance >= required - .001f) +
                " reason=" + args[15] + " blocker=" + ColliderId(blocker) + " point=" + V((Vector3)args[14]) +
                " blockerCentre=" + V(blocker != null ? blocker.bounds.center : Vector3.zero) +
                " blockerSize=" + V(blocker != null ? blocker.bounds.size : Vector3.zero) +
                " blockerVelocity=" + V(owner != null ? owner.Body.linearVelocity : Vector3.zero) +
                " end=" + V(Centre(args[11])) + " endRotation=" + Rotation(args[11]).ToString("F7"));
        }

        private void ObserveFailedPlan(float time, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object plan, object boundary)
        {
            var shape = Call(coordinator, "ReadFootprint", actor.CoordinatorOrder);
            var endpoint = ReadField<Vector3>(plan, "ExitEndpoint");
            var heading = ReadField<Vector3>(plan, "ExitHeading");
            var horizon = ReadField<float>(plan, "ForwardHorizon");
            var args = new object[] { actor, shape, Forward(actor, shape), heading, horizon, boundary,
                endpoint, null, null, null, null, null };
            var clearance = (float)CallArgs(coordinator, "ProbeFootprintArcClearanceToHeadingTarget", args);
            var reached = (bool)args[8];
            var arrival = args[7];
            var end = Centre(arrival);
            var continuation = ReadField<Vector3>(plan, "ContinuationHeading");
            var continuationDistance = ContinuationDistance(coordinator, actor, arrival, continuation);
            var continuationArgs = new object[] { actor, arrival, Forward(actor, arrival), continuation,
                continuationDistance, boundary, null, null, null };
            var continuationClearance = (float)CallArgs(coordinator, "ProbeVehicleManeuverArc", continuationArgs);
            var alternatePasses = 0;
            var bestAlternateClearance = -1f;
            var bestAlternateHeading = Vector3.zero;
            var bestAlternateBlocker = (Collider)null;
            var side = ReadField<int>(plan, "Side");
            if (side != -1 && side != 1)
                throw new InvalidOperationException("Cancelled plan has no declared continuation side.");
            if (reached && clearance >= horizon - .001f)
            {
                for (var option = 0; option < 15; option++)
                {
                    var candidate = (Vector3)Call(coordinator, "VehicleFanHeading", Forward(actor, arrival), option, side);
                    var candidateDistance = ContinuationDistance(coordinator, actor, arrival, candidate);
                    var candidateArgs = new object[] { actor, arrival, Forward(actor, arrival), candidate,
                        candidateDistance, boundary, null, null, null };
                    var candidateClearance = (float)CallArgs(coordinator, "ProbeVehicleManeuverArc", candidateArgs);
                    if (candidateClearance > bestAlternateClearance)
                    {
                        bestAlternateClearance = candidateClearance;
                        bestAlternateHeading = candidate;
                        bestAlternateBlocker = candidateArgs[7] as Collider;
                    }
                    if (candidateClearance < candidateDistance - .001f || !(bool)Call(coordinator, "IsVehicleBoundaryCourseAdmissible", actor, arrival, candidate, boundary)) continue;
                    alternatePasses++;
                    admissionWriter.WriteLine("CANCEL3_ALTERNATE_CLEAR time=" + F(time) + " id=" + actor.StableInstanceId +
                        " option=" + option + " arrival=" + V(Centre(arrival)) +
                        " arrivalRotation=" + Rotation(arrival).ToString("F7") +
                        " course=" + V(candidate) + " clearance=" + F(candidateClearance) +
                        " required=" + F(candidateDistance));
                }
            }
            admissionWriter.WriteLine("CANCEL3_ALTERNATE_SUMMARY time=" + F(time) + " id=" + actor.StableInstanceId +
                " reached=" + reached + " alternativesChecked=" + (reached && clearance >= horizon - .001f ? 15 : 0) +
                " alternatePasses=" + alternatePasses + " bestClearance=" + F(bestAlternateClearance) +
                " required=" + F(continuationDistance) + " bestCourse=" + V(bestAlternateHeading) +
                " blocker=" + ColliderId(bestAlternateBlocker));
            admissionWriter.WriteLine("CANCEL3_ACTUAL time=" + F(time) + " fixed=" + F(Time.fixedTime) +
                " id=" + actor.StableInstanceId + " planFinished=" + F(ReadField<float>(plan, "FinishedAt")) +
                " body=" + V(actor.Body.position) + " bodyRotation=" + actor.Body.rotation.ToString("F7") +
                " rearTarget=" + V(ReadField<Vector3>(plan, "RearEndpoint")) +
                " predictedRearRotation=" + ReadField<Quaternion>(plan, "RearRotation").ToString("F7") +
                " exitTarget=" + V(endpoint) + " exitHeading=" + V(heading) + " horizon=" + F(horizon) +
                " arrivalClearance=" + F(clearance) + " targetReached=" + reached +
                " arrivalEnd=" + V(end) + " remainingTarget=" + F(Vector3.Distance(end, endpoint)) +
                " arrivalBlocker=" + ColliderId(args[9] as Collider) + " arrivalReason=" + args[11] +
                " continuation=" + V(continuation) + " continuationClearance=" + F(continuationClearance) +
                " continuationRequired=" + F(continuationDistance) +
                " continuationBlocker=" + ColliderId(continuationArgs[7] as Collider));
        }

        private void ObserveAdmissionSnapshot(float time, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object boundary, bool checkArrivalWindow = true)
        {
            var before = HorizonStateFingerprint(coordinator);
            var index = actor.CoordinatorOrder;
            var shape = Call(coordinator, "ReadFootprint", index);
            var forward = Forward(actor, shape);
            var lookahead = Mathf.Max(HorizonMinimum(actor, false),
                (float)Call(coordinator, "VehicleTurnPlanningDistance", actor, shape));
            var side = HorizonSide(coordinator, actor);
            var queue = ReadField<Array>(coordinator, "queueApproaches").GetValue(index);
            var queueGuard = ReadField<bool>(queue, "Active") || ReadField<int[]>(coordinator, "queueReceiverOwners")[index] >= 0;
            var failures = DiagnosticFailureRecords(coordinator, actor, true);
            var primaryFrozen = failures.Count > 0;
            var primaryHeading = ReadField<Vector3[]>(coordinator, "failedVehiclePrimaryHeadings")[index];
            var brakeOnly = Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity)) > LivingTrafficProfile.VehicleStuckProgressSpeed;
            var rearCount = DiagnosticRearDistanceCount(coordinator);
            var familyCount = (int)Call(coordinator, "VehicleExitPlanningDistanceCount", actor, lookahead);
            var ring = (int)Call(coordinator, "VehicleManeuverSearchCombinations", actor, lookahead);
            if (ring != 15 * 3 * rearCount * familyCount || rearCount < 6 || rearCount > 8 || familyCount < 1 || familyCount > 6)
                throw new InvalidOperationException("Unexpected actual maneuver search ring.");
            var cursor = ReadField<int[]>(coordinator, "vehicleManeuverSearchCursors")[index] % ring;
            var nextSearch = ReadField<float[]>(coordinator, "nextVehicleManeuverSearchAt")[index];
            var actualState = ReadFixedCourseState(actor);
            admissionWriter.WriteLine("SNAPSHOT time=" + F(time) + " id=" + actor.StableInstanceId +
                " poseSource=actual-current-run-afterFixed actualRuntimeAdmission=False schedulerAdmission=UNOBSERVED" +
                " lookahead=" + F(lookahead) + " side=" + side + " rearDistanceChoices=" + rearCount +
                " forwardDistanceChoices=" + familyCount + " searchRing=" + ring + " searchCursor=" + cursor +
                " nextSearchAt=" + F(nextSearch) + " timerDue=" + (Time.fixedTime >= nextSearch) +
                " queueGuard=" + queueGuard + " activeFailureSlots=" + failures.Count +
                " failureKeyDomain=33840 primaryFrozen=" + primaryFrozen + " primaryHeading=" + V(primaryHeading) +
                " dynamicPrimaryAdmission=UNOBSERVED brakeOnly=" + brakeOnly + " " + actualState.Fields());
            foreach (var entry in failures)
                admissionWriter.WriteLine("EFFECTIVE_FAILURE id=" + actor.StableInstanceId + " routeKey=" + entry.Key +
                    " baseKey=" + (entry.Key / 15) + " continuationOption=" + (entry.Key % 15) +
                    " stored={" + FingerprintValue(entry.Value) + "}");
            var stages = new Dictionary<string, int>();
            var stagedGeometry = 0; var stagedChecks = 0; var forwardGeometry = 0; var forwardChecks = 0;
            var primaryGeometry = 0; var primaryChecks = 0;
            var rearCache = new Dictionary<int, (bool clear, float distance, object pose, Collider blocker, int reason)>();
            // Only the coordinator's named synchronous query buffers may change.
            var overlaps = ReadField<Collider[]>(coordinator, "overlapHits");
            var casts = ReadField<RaycastHit[]>(coordinator, "probeHits");
            // Exhaust the finite current grid, independently of its scheduler. No
            // owner/plan is stored and no search cursor or failure memory is changed.
            for (var family = 0; family < familyCount; family++)
            for (var rearOption = -1; rearOption < rearCount * 3; rearOption++)
            for (var option = -1; option < 15; option++)
            {
                if (option < 0 && (rearOption >= 0 || !primaryFrozen)) continue;
                var staged = shape;
                var reverseDistance = rearOption < 0 ? 0f : DiagnosticRearDistance(rearOption / 3);
                var reverseSign = rearOption < 0 || rearOption % 3 == 2 ? 0 : rearOption % 3 == 0 ? -side : side;
                var stage = "PASS"; var blocker = (Collider)null;
                var required = float.NaN; var clearance = float.NaN; var reason = -1;
                var endpoint = Vector3.zero; var candidate = forward; var continuation = Vector3.zero;
                var memoryVeto = false; var windowCount = 0; var selectedRouteKey = -1;
                var baseKey = rearOption >= 0
                    ? (int)Call(coordinator, "VehicleStagedFamilyKey", family, rearOption / 3, reverseSign,
                        (int)Call(coordinator, "CanonicalVehicleFanOption", option, side))
                    : option < 0 ? 2250 + family : 2160 + family * 15 +
                        (int)Call(coordinator, "CanonicalVehicleFanOption", option, side);
                var commonGeometryOptions = 0; var unfailedCommonOptions = 0;
                if (rearOption >= 0)
                {
                    if (!rearCache.TryGetValue(rearOption, out var cached))
                    {
                        var args = new object[] { actor, shape, forward, reverseDistance,
                            reverseSign * LivingTrafficProfile.VehicleRecoverySteerDegrees, boundary, overlaps, casts, null, null, null, null };
                        var distance = (float)CallArgs(coordinator, "ProbeVehicleReverseClearance", args);
                        cached = (distance >= reverseDistance - .001f, distance, args[8], args[9] as Collider, (int)args[11]);
                        rearCache.Add(rearOption, cached);
                    }
                    staged = cached.pose;
                    if (!cached.clear)
                    { stage = "rear"; clearance = cached.distance; required = reverseDistance; blocker = cached.blocker; reason = cached.reason; }
                }
                if (stage == "PASS")
                {
                    candidate = option < 0 ? primaryHeading :
                        (Vector3)Call(coordinator, "VehicleFanHeading", Forward(actor, staged), option, side);
                    required = (float)Call(coordinator, "VehicleExitPlanningDistance", actor, lookahead, family);
                    var args = new object[] { actor, staged, Forward(actor, staged), candidate, required, boundary, null, null, null };
                    clearance = (float)CallArgs(coordinator, "ProbeVehicleManeuverArc", args);
                    blocker = args[7] as Collider; endpoint = Centre(args[6]);
                    if (clearance < required - .001f) stage = "exitArc";
                    else
                    {
                        var horizon = required * 1.5f;
                        // Actual E3 producers certify all endpoint-tolerance and
                        // inter-decision arrival poses with one common continuation.
                        var arrivalArgs = new object[] { actor, staged, candidate, horizon, endpoint, boundary, null, null, null, null };
                        var windowClear = (bool)CallArgs(coordinator, "TryBuildVehicleArrivalWindow", arrivalArgs);
                        windowCount = (int)arrivalArgs[7]; blocker = arrivalArgs[8] as Collider;
                        required = float.NaN; clearance = float.NaN; reason = -1;
                        if (windowCount < 0 || windowCount > 16) throw new InvalidOperationException("Arrival buffer bound exceeded.");
                        if (!windowClear) stage = "arrivalWindow";
                        else
                        {
                            var firstGeometryCourse = Vector3.zero; var firstGeometryKey = -1;
                            var arrivalForward = Forward(actor, arrivalArgs[6]);
                            // Query all 15 existing continuation family members from
                            // this actual window. Runtime skips failed keys before
                            // geometry; diagnostic counterfactual geometry is labelled.
                            for (var continuationOption = 0; continuationOption < 15; continuationOption++)
                            {
                                var canonical = (int)Call(coordinator, "CanonicalVehicleFanOption", continuationOption, side);
                                var routeKey = (int)Call(coordinator, "VehicleManeuverRouteKey", baseKey, canonical);
                                var course = (Vector3)Call(coordinator, "VehicleFanHeading", arrivalForward, continuationOption, side);
                                var argsForCourse = new object[] { actor, windowCount, course, boundary, null, null };
                                var geometry = (bool)CallArgs(coordinator, "HasVehicleArrivalWindowContinuation", argsForCourse);
                                var exactFailure = failures.ContainsKey(routeKey);
                                var prefixFailureKey = DiagnosticPrefixFailureKey(coordinator, failures, routeKey);
                                var failed = exactFailure || prefixFailureKey >= 0;
                                admissionWriter.WriteLine("CONTINUATION_COMBINATION id=" + actor.StableInstanceId +
                                    " baseKey=" + baseKey + " routeKey=" + routeKey + " option=" + continuationOption +
                                    " canonicalOption=" + canonical + " course=" + V(course) + " commonWindowGeometry=" + geometry +
                                    " memoryVeto=" + failed + " exactMemoryVeto=" + exactFailure + " prefixFailureKey=" + prefixFailureKey +
                                    " runtimeWouldSkipRecordedKeyOrPrefix=" + failed +
                                    " counterfactualGeometryOnly=" + failed + " actualRuntimeAdmission=False");
                                if (!geometry) continue;
                                commonGeometryOptions++;
                                if (firstGeometryKey < 0) { firstGeometryKey = routeKey; firstGeometryCourse = course; }
                                if (failed) continue;
                                unfailedCommonOptions++;
                                if (selectedRouteKey < 0) { selectedRouteKey = routeKey; continuation = course; }
                            }
                            if (firstGeometryKey < 0) stage = "commonContinuation";
                            else
                            {
                                memoryVeto = selectedRouteKey < 0;
                                if (memoryVeto) { selectedRouteKey = firstGeometryKey; continuation = firstGeometryCourse; }
                                var proposed = Activator.CreateInstance(PlansField.FieldType.GetElementType());
                                WriteDiagnosticField(proposed, "ExitEndpoint", endpoint);
                                WriteDiagnosticField(proposed, "ExitHeading", candidate);
                                WriteDiagnosticField(proposed, "ForwardHorizon", horizon);
                                WriteDiagnosticField(proposed, "ContinuationHeading", continuation);
                                WriteDiagnosticField(proposed, "RouteBaseKey", baseKey);
                                WriteDiagnosticField(proposed, "RouteKey", selectedRouteKey);
                                var recheck = new object[] { actor, staged, proposed, boundary, null, null };
                                if (!(bool)CallArgs(coordinator, "TryProbeVehicleManeuverExit", recheck))
                                { stage = "finalRecheck"; blocker = recheck[4] as Collider; }
                            }
                        }
                    }
                }
                if (stage == "PASS")
                {
                    if (rearOption >= 0) stagedGeometry++; else if (option < 0) primaryGeometry++; else forwardGeometry++;
                    if (queueGuard) stage = "queueGuard";
                    else if (memoryVeto) stage = "failureMemory";
                    else if (brakeOnly) stage = "brakeOnly";
                    else if (rearOption >= 0) stagedChecks++; else if (option < 0) primaryChecks++; else forwardChecks++;
                }
                if (stage == "PASS" && rearOption >= 0)
                    LatchFamilyStreak(actor, baseKey, selectedRouteKey, family, rearOption / 3, reverseSign,
                        (int)Call(coordinator, "CanonicalVehicleFanOption", option, side));
                var kind = rearOption >= 0 ? "staged-grid" : option < 0 ? "frozen-primary" : "forward-grid";
                var stageKey = kind + "/" + stage;
                if (!stages.ContainsKey(stageKey)) stages[stageKey] = 0;
                stages[stageKey]++;
                var candidateCursor = rearOption < 0 ? -1 : family * rearCount * 3 * 15 + rearOption * 15 + option;
                admissionWriter.WriteLine("COMBINATION id=" + actor.StableInstanceId + " kind=" + kind +
                    " family=" + family + " baseKey=" + baseKey + " selectedRouteKey=" + selectedRouteKey +
                    " commonGeometryOptions=" + commonGeometryOptions + " unfailedCommonOptions=" + unfailedCommonOptions +
                    " rearOption=" + rearOption + " reverseDistance=" + F(reverseDistance) +
                    " reverseSign=" + reverseSign + " headingOption=" + option + " heading=" + V(candidate) +
                    " stage=" + stage + " clearance=" + F(clearance) + " required=" + F(required) +
                    " reason=" + reason + " blocker=" + ColliderId(blocker) + " endpoint=" + V(endpoint) +
                    " continuation=" + V(continuation) + " memoryVeto=" + memoryVeto + " windowCount=" + windowCount +
                    " stagedCentre=" + V(Centre(staged)) + " stagedRotation=" + Rotation(staged).ToString("F7") +
                    " candidateCursor=" + candidateCursor + " inNextStaged18IfInvoked=" +
                    (candidateCursor >= 0 && (candidateCursor - cursor + ring) % ring < 18) +
                    " actualRuntimeAdmission=False");
            }
            if (before != HorizonStateFingerprint(coordinator))
                throw new InvalidOperationException("Full admission queries changed protected owner/maneuver/course/body state.");
            admissionWriter.WriteLine("SUMMARY id=" + actor.StableInstanceId + " stagedTotal=" + ring +
                " stagedFullGeometry=" + stagedGeometry + " stagedWouldPassChecks=" + stagedChecks +
                " forwardTotal=" + (15 * familyCount) + " forwardFullGeometry=" + forwardGeometry +
                " forwardWouldPassChecks=" + forwardChecks + " frozenPrimaryTotal=" + (primaryFrozen ? familyCount : 0) +
                " frozenPrimaryFullGeometry=" + primaryGeometry + " frozenPrimaryWouldPassChecks=" + primaryChecks +
                " dynamicPrimaryAdmission=UNOBSERVED windowChecked=True actualRuntimeAdmission=False" +
                " schedulerAdmission=UNOBSERVED globalPathFeasibility=UNOBSERVED protectedStateUnchanged=True" +
                " excludesNamedQueryScratch=overlapHits-probeHits-arcBroadphaseHits-arcBroadphaseBounds-vehicleArrivalWindowPoses" +
                " stages=" + string.Join(";", stages.Select(kv => kv.Key + ":" + kv.Value)));
        }

        // Opt-in same-family observation only; all mutable state below belongs to this recorder.
        private static bool FamilyStreak => Environment.GetEnvironmentVariable("PB_MOTION_FAMILY_STREAK") == "1";
        private static readonly string[] FamilyStreakIds = {
            "dapa-city-105-025a3497", "dapa-city-106-a8a6e2e2", "dapa-city-116-f119644f",
            "dapa-city-123-81835658", "dapa-palmov-197-1f930a93" };
        private sealed class FamilyStreakRoute
        {
            public LivingTrafficAgent Actor;
            public int Generation, BaseKey, Continuation, Family, RearDistance, ReverseSign, Heading;
            public float ClearSince = -1f, AvailableSince = -1f;
            public int ClearSamples, AvailableSamples;
        }
        private readonly Dictionary<string, FamilyStreakRoute> familyStreakRoutes = new Dictionary<string, FamilyStreakRoute>();
        private bool familyStreakSeedDone, familyStreakSeeding;
        private float familyStreakBefore = -1f, familyStreakAccumulator;
        private readonly Dictionary<string, int> familyStreakBeforeCursors = new Dictionary<string, int>();

        private void SeedFamilyStreak()
        {
            if (!FamilyStreak || familyStreakSeedDone || fixedOrderCoordinator == null || fixedOrderWriter == null ||
                Time.fixedTime - fixedOrderStartedAt + .000001f < 100f) return;
            familyStreakSeedDone = true;
            if (admissionWriter == null) admissionWriter = new StreamWriter(admissionPath) { AutoFlush = true };
            fixedOrderWriter.WriteLine("FAMILY_STREAK_SCOPE seedTime=100 sameBaseAndCanonicalContinuation=True poseSource=actual-beforeFixed-decision" +
                " sampling=before-and-after-actual-decision seedSampling=afterFixed continuousBetweenSamples=UNOBSERVED runtimeAdmission=UNOBSERVED fullGridOnlyAtSeed=True" +
                " dynamicPrimaryAdmission=UNOBSERVED cursorChangeDoesNotProveCandidateVisited=True peerPosesDuringDecision=UNOBSERVED");
            familyStreakSeeding = true;
            try
            {
                foreach (var id in FamilyStreakIds)
                {
                    var actor = fixedOrderCoordinator.Agents.FirstOrDefault(a => a.StableInstanceId == id);
                    if (actor == null || !actor.IsMotorEligible || ReadFixedCourseState(actor).PlanActive)
                    {
                        fixedOrderWriter.WriteLine("FAMILY_STREAK_SEED id=" + id + " status=" +
                            (actor == null ? "missing" : !actor.IsMotorEligible ? "ineligible" : "active-owner"));
                        continue;
                    }
                    ObserveAdmissionSnapshot(Time.fixedTime - fixedOrderStartedAt, fixedOrderCoordinator, actor, fixedOrderBoundary, true);
                    fixedOrderWriter.WriteLine("FAMILY_STREAK_SEED id=" + id + " status=" +
                        (familyStreakRoutes.ContainsKey(id) ? "latched-first-staged-PASS" : "no-staged-PASS"));
                }
            }
            finally { familyStreakSeeding = false; }
        }

        private void LatchFamilyStreak(LivingTrafficAgent actor, int baseKey, int routeKey,
            int family, int rearDistance, int reverseSign, int heading)
        {
            if (!familyStreakSeeding || familyStreakRoutes.ContainsKey(actor.StableInstanceId)) return;
            var time = Time.fixedTime - fixedOrderStartedAt;
            familyStreakRoutes.Add(actor.StableInstanceId, new FamilyStreakRoute { Actor = actor,
                Generation = actor.CollectibleBody.Generation, BaseKey = baseKey, Continuation = routeKey % 15,
                Family = family, RearDistance = rearDistance, ReverseSign = reverseSign, Heading = heading,
                ClearSince = time, AvailableSince = time });
            fixedOrderWriter.WriteLine("FAMILY_STREAK_LATCH time=" + F(time) + " id=" + actor.StableInstanceId +
                " baseKey=" + baseKey + " routeKey=" + routeKey + " generation=" + actor.CollectibleBody.Generation +
                " family=" + family + " rearDistanceOption=" + rearDistance + " reverseSign=" + reverseSign +
                " canonicalHeading=" + heading + " canonicalContinuation=" + (routeKey % 15));
        }

        private void BeforeFamilyStreakDecision()
        {
            familyStreakBefore = -1f;
            if (!FamilyStreak || familyStreakRoutes.Count == 0 || fixedOrderCoordinator == null ||
                !ReadField<bool>(fixedOrderCoordinator, "wasSimulationEnabled")) return;
            var c = fixedOrderCoordinator;
            familyStreakAccumulator = ReadField<float>(c, "decisionAccumulator");
            if (familyStreakAccumulator + Time.fixedDeltaTime + .000001f < LivingTrafficCoordinator.DecisionIntervalSeconds) return;
            familyStreakBefore = Time.fixedTime;
            familyStreakBeforeCursors.Clear();
            var before = HorizonStateFingerprint(c);
            foreach (var route in familyStreakRoutes.Values)
            {
                var actor = route.Actor;
                familyStreakBeforeCursors[actor.StableInstanceId] = ReadField<int[]>(c, "vehicleManeuverSearchCursors")[actor.CoordinatorOrder];
                ObserveFamilyStreakRoute(route);
            }
            if (before != HorizonStateFingerprint(c)) throw new InvalidOperationException("Same-family queries changed protected state.");
            fixedOrderWriter.WriteLine("FAMILY_STREAK_PURITY fixedTime=" + F(Time.fixedTime) + " protectedStateUnchanged=True");
        }

        private void AfterFamilyStreakDecision()
        {
            if (!FamilyStreak || familyStreakBefore != Time.fixedTime) return;
            var c = fixedOrderCoordinator;
            var accumulatorAfter = ReadField<float>(c, "decisionAccumulator");
            var expected = (familyStreakAccumulator + Time.fixedDeltaTime) % LivingTrafficCoordinator.DecisionIntervalSeconds;
            var decisionConfirmed = ReadField<bool>(c, "wasSimulationEnabled") && Mathf.Abs(accumulatorAfter - expected) < .00001f;
            foreach (var route in familyStreakRoutes.Values)
            {
                var actor = route.Actor; var state = ReadFixedCourseState(actor);
                fixedOrderWriter.WriteLine("FAMILY_STREAK_AFTER samplingPoint=after-actual-decision fixedTime=" + F(Time.fixedTime) + " id=" + actor.StableInstanceId +
                    " decisionAccumulatorTransitionConfirmed=" + decisionConfirmed + " accumulatorBefore=" + F(familyStreakAccumulator) +
                    " accumulatorAfter=" + F(accumulatorAfter) + " cursorBefore=" + familyStreakBeforeCursors[actor.StableInstanceId] +
                    " cursorAfter=" + ReadField<int[]>(c, "vehicleManeuverSearchCursors")[actor.CoordinatorOrder] +
                    " planActive=" + state.PlanActive + " phase=" + state.Phase + " actualPlanRouteKey=" + state.PlanRouteKey +
                    " actualPlanBaseKey=" + state.PlanRouteBaseKey + " runtimeAdmission=UNOBSERVED");
            }
            if (!decisionConfirmed) throw new InvalidOperationException("Same-family query did not bracket an actual decision accumulator transition.");
        }

        private void ObserveFamilyStreakRoute(FamilyStreakRoute route)
        {
            var c = fixedOrderCoordinator; var actor = route.Actor; var index = actor.CoordinatorOrder;
            var time = Time.fixedTime - fixedOrderStartedAt; var state = ReadFixedCourseState(actor);
            var shape = state.Shape; var staged = shape; var forward = Forward(actor, shape);
            var side = HorizonSide(c, actor); var rearCount = DiagnosticRearDistanceCount(c);
            var lookahead = Mathf.Max(HorizonMinimum(actor, false), (float)Call(c, "VehicleTurnPlanningDistance", actor, shape));
            var familyCount = (int)Call(c, "VehicleExitPlanningDistanceCount", actor, lookahead);
            var ring = (int)Call(c, "VehicleManeuverSearchCombinations", actor, lookahead);
            var cursor = ReadField<int[]>(c, "vehicleManeuverSearchCursors")[index] % ring;
            var headingOption = Enumerable.Range(0, 15).Single(o => (int)Call(c, "CanonicalVehicleFanOption", o, side) == route.Heading);
            var reverseOption = route.ReverseSign == 0 ? 2 : route.ReverseSign == -side ? 0 : 1;
            var candidateCursor = route.Family * rearCount * 45 + (route.RearDistance * 3 + reverseOption) * 15 + headingOption;
            var stage = actor.CollectibleBody.Generation != route.Generation ? "generation-changed" :
                !actor.IsMotorEligible ? "ineligible" : route.Family >= familyCount || route.RearDistance >= rearCount ? "family-unavailable" : "PASS";
            var routeKey = route.BaseKey * 15 + route.Continuation;
            var failures = DiagnosticFailureRecords(c, actor, true);
            var memory = failures.ContainsKey(routeKey) || DiagnosticPrefixFailureKey(c, failures, routeKey) >= 0;
            var queue = ReadField<Array>(c, "queueApproaches").GetValue(index);
            var queueGuard = ReadField<bool>(queue, "Active") || ReadField<int[]>(c, "queueReceiverOwners")[index] >= 0;
            var brakeOnly = Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity)) > LivingTrafficProfile.VehicleStuckProgressSpeed;
            var blocker = (Collider)null; var required = float.NaN; var clearance = float.NaN;
            var endpoint = Vector3.zero; var candidate = Vector3.zero; var continuation = Vector3.zero; var windowCount = 0;
            if (stage == "PASS")
            {
                required = DiagnosticRearDistance(route.RearDistance);
                var rearArgs = new object[] { actor, shape, forward, required, route.ReverseSign * LivingTrafficProfile.VehicleRecoverySteerDegrees,
                    fixedOrderBoundary, ReadField<Collider[]>(c, "overlapHits"), ReadField<RaycastHit[]>(c, "probeHits"), null, null, null, null };
                clearance = (float)CallArgs(c, "ProbeVehicleReverseClearance", rearArgs); staged = rearArgs[8]; blocker = rearArgs[9] as Collider;
                if (clearance < required - .001f) stage = "rear";
            }
            if (stage == "PASS")
            {
                candidate = (Vector3)Call(c, "VehicleFanHeading", Forward(actor, staged), route.Heading, -1);
                required = (float)Call(c, "VehicleExitPlanningDistance", actor, lookahead, route.Family);
                var arcArgs = new object[] { actor, staged, Forward(actor, staged), candidate, required, fixedOrderBoundary, null, null, null };
                clearance = (float)CallArgs(c, "ProbeVehicleManeuverArc", arcArgs); endpoint = Centre(arcArgs[6]); blocker = arcArgs[7] as Collider;
                if (clearance < required - .001f) stage = "exitArc";
                else
                {
                    var horizon = required * 1.5f;
                    var arrivalArgs = new object[] { actor, staged, candidate, horizon, endpoint, fixedOrderBoundary, null, null, null, null };
                    var windowClear = (bool)CallArgs(c, "TryBuildVehicleArrivalWindow", arrivalArgs);
                    windowCount = (int)arrivalArgs[7]; blocker = arrivalArgs[8] as Collider;
                    if (windowCount < 0 || windowCount > 16) throw new InvalidOperationException("Arrival buffer bound exceeded.");
                    required = float.NaN; clearance = float.NaN;
                    if (!windowClear) stage = "arrivalWindow";
                    else
                    {
                        continuation = (Vector3)Call(c, "VehicleFanHeading", Forward(actor, arrivalArgs[6]), route.Continuation, -1);
                        var courseArgs = new object[] { actor, windowCount, continuation, fixedOrderBoundary, null, null };
                        if (!(bool)CallArgs(c, "HasVehicleArrivalWindowContinuation", courseArgs))
                        { stage = "commonContinuation"; blocker = courseArgs[4] as Collider; }
                        else
                        {
                            var proposed = Activator.CreateInstance(PlansField.FieldType.GetElementType());
                            WriteDiagnosticField(proposed, "ExitEndpoint", endpoint); WriteDiagnosticField(proposed, "ExitHeading", candidate);
                            WriteDiagnosticField(proposed, "ForwardHorizon", horizon); WriteDiagnosticField(proposed, "ContinuationHeading", continuation);
                            WriteDiagnosticField(proposed, "RouteBaseKey", route.BaseKey); WriteDiagnosticField(proposed, "RouteKey", routeKey);
                            var recheck = new object[] { actor, staged, proposed, fixedOrderBoundary, null, null };
                            if (!(bool)CallArgs(c, "TryProbeVehicleManeuverExit", recheck)) { stage = "finalRecheck"; blocker = recheck[4] as Collider; }
                        }
                    }
                }
            }
            var geometry = stage == "PASS";
            var available = geometry && !memory && !queueGuard && !brakeOnly && !state.PlanActive;
            if (geometry) { if (route.ClearSince < 0f) route.ClearSince = time; route.ClearSamples++; }
            else { route.ClearSince = -1f; route.ClearSamples = 0; }
            if (available) { if (route.AvailableSince < 0f) route.AvailableSince = time; route.AvailableSamples++; }
            else { route.AvailableSince = -1f; route.AvailableSamples = 0; }
            fixedOrderWriter.WriteLine("FAMILY_STREAK_BEFORE samplingPoint=before-actual-decision time=" + F(time) + " fixedTime=" + F(Time.fixedTime) +
                " id=" + actor.StableInstanceId + " generation=" + actor.CollectibleBody.Generation + " seedGeneration=" + route.Generation +
                " baseKey=" + route.BaseKey + " routeKey=" + routeKey + " stage=" + stage + " geometryPass=" + geometry +
                " inactiveAvailableChecks=" + available + " memoryVeto=" + memory + " queueGuard=" + queueGuard + " brakeOnly=" + brakeOnly +
                " clearSince=" + F(route.ClearSince) + " clearSamples=" + route.ClearSamples + " availableSince=" + F(route.AvailableSince) +
                " availableSamples=" + route.AvailableSamples + " cursor=" + cursor + " candidateCursor=" + candidateCursor +
                " ring=" + ring + " side=" + side + " familyCount=" + familyCount + " rearCount=" + rearCount +
                " inNextStaged18IfInvoked=" + (stage != "family-unavailable" && (candidateCursor - cursor + ring) % ring < 18) +
                " nextSearchAt=" + F(ReadField<float[]>(c, "nextVehicleManeuverSearchAt")[index]) +
                " timerDue=" + (Time.fixedTime >= ReadField<float[]>(c, "nextVehicleManeuverSearchAt")[index]) +
                " required=" + F(required) + " clearance=" + F(clearance) + " blocker=" + ColliderId(blocker) +
                " heading=" + V(candidate) + " endpoint=" + V(endpoint) + " continuation=" + V(continuation) + " windowCount=" + windowCount +
                " protectedState=checked-after-cohort runtimeAdmission=UNOBSERVED " + state.Fields());
        }

        private sealed class ArrivalWindowResult
        {
            public bool PathClear, RetainedSafe, CommonFound;
            public int Samples;
            public Vector3 CommonCourse;
            public string Failure = "none";
            public float Tail;
            public string Description() => "windowPathClear=" + PathClear + " windowRetainedSafe=" + RetainedSafe +
                " windowCommonFound=" + CommonFound + " windowCommonCourse=" + V(CommonCourse) +
                " windowSamples=" + Samples + " windowTail=" + F(Tail) + " windowFailure=" + Failure;
        }

        private ArrivalWindowResult EvaluateArrivalWindow(float time, LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, object staged, Vector3 exitHeading, float horizon, Vector3 endpoint,
            Vector3 retained, int side, object boundary, bool verbose)
        {
            var result = new ArrivalWindowResult();
            var args = new object[] { actor, staged, exitHeading, horizon, endpoint, boundary, null, null, null, null };
            result.PathClear = (bool)CallArgs(coordinator, "TryBuildVehicleArrivalWindow", args);
            result.Samples = (int)args[7];
            if (result.Samples < 0 || result.Samples > 16) throw new InvalidOperationException("Arrival query exceeded its bounded scratch.");
            if (!result.PathClear) { result.Failure = "actual-window:" + ColliderId(args[8] as Collider); return result; }
            var arrival = args[6];
            var retainedArgs = new object[] { actor, result.Samples, retained, boundary, null, null };
            result.RetainedSafe = (bool)CallArgs(coordinator, "HasVehicleArrivalWindowContinuation", retainedArgs);
            var selectArgs = new object[] { actor, arrival, result.Samples, side, boundary, null };
            result.CommonFound = (bool)CallArgs(coordinator, "TrySelectVehicleArrivalWindowContinuation", selectArgs);
            result.CommonCourse = (Vector3)selectArgs[5];
            var speed = Mathf.Max(actor.Profile.CruiseSpeed, Mathf.Sqrt(PlanarSquared(actor.Body.linearVelocity)));
            result.Tail = Mathf.Max(0f, speed * LivingTrafficCoordinator.DecisionIntervalSeconds - .35f) + speed * Time.fixedDeltaTime;
            if (verbose)
            {
                admissionWriter.WriteLine("WINDOW_GEOMETRY time=" + F(time) + " id=" + actor.StableInstanceId +
                    " source=ACTUAL_E3_WINDOW_AND_COMMON_CONTINUATION actualRuntimeAdmission=False " + result.Description());
                var poses = ReadField<Array>(coordinator, "vehicleArrivalWindowPoses");
                for (var sample = 0; sample < result.Samples; sample++)
                    admissionWriter.WriteLine("WINDOW_POSE time=" + F(time) + " id=" + actor.StableInstanceId +
                        " sample=" + sample + " centre=" + V(Centre(poses.GetValue(sample))) +
                        " rotation=" + Rotation(poses.GetValue(sample)).ToString("F9"));
            }
            if (!result.CommonFound) result.Failure = "no-common-course";
            return result;
        }

        private static void AssertDiagnosticConstants()
        {
            var coordinator = typeof(LivingTrafficCoordinator);
            var memoryType = coordinator.GetNestedType("FailedVehicleManeuver", BindingFlags.NonPublic);
            foreach (var signature in new[] { ("ProbeFootprintArcClearanceWithSteeringCore", 17),
                ("TryBuildVehicleArrivalWindow", 10), ("TrySelectVehicleArrivalWindowContinuation", 6),
                ("HasVehicleArrivalWindowContinuation", 6), ("TryProbeVehicleManeuverExit", 6),
                ("VehicleManeuverSearchCombinations", 2), ("VehicleExitPlanningDistanceCount", 2),
                ("IsFailedVehicleManeuverCurrent", 2), ("IsVehicleManeuverPrefixFailure", 1), ("CanonicalVehicleFanOption", 2),
                ("VehicleStagedFamilyKey", 4), ("VehicleManeuverRouteKey", 2) })
                if (coordinator.GetMethod(signature.Item1, DiagnosticFlags)?.GetParameters().Length != signature.Item2)
                    throw new InvalidOperationException("E3 diagnostic signature differs: " + signature.Item1);
            if (coordinator.GetProperty("VehicleRearDistanceChoices", DiagnosticFlags) == null)
                throw new InvalidOperationException("E3 diagnostic requires actual rear distance count.");
            if (coordinator.GetField("failedVehicleManeuvers", DiagnosticFlags).FieldType.GetElementType().GetGenericTypeDefinition().FullName != "Unity.Collections.NativeHashMap`2" ||
                memoryType.GetField("Generation") == null || memoryType.GetField("FailureReason") == null ||
                memoryType.GetField("RearEndpoint") == null || memoryType.GetField("RearRotation") == null ||
                memoryType.GetField("ContinuationHeading") == null ||
                coordinator.GetField("VehicleManeuverRotationToleranceDegrees", DiagnosticFlags) == null)
                throw new InvalidOperationException("Diagnostic requires the complete-route failure memory revision.");
            if (LivingTrafficCoordinator.DecisionRateHz != 10 ||
                (float)coordinator.GetField("VehicleManeuverArrivalDistance", DiagnosticFlags).GetRawConstantValue() != .35f ||
                (float)coordinator.GetField("VehicleManeuverPoseTolerance", DiagnosticFlags).GetRawConstantValue() != .35f ||
                (float)coordinator.GetField("VehicleManeuverRotationToleranceDegrees", DiagnosticFlags).GetRawConstantValue() != 7f ||(int)coordinator.GetField("ProbeHitCapacity", DiagnosticFlags).GetRawConstantValue() != 96 ||
                (int)coordinator.GetField("VehicleManeuverHeadingCount", DiagnosticFlags).GetRawConstantValue() != 15 ||
                (int)coordinator.GetField("VehicleManeuverFamilyCount", DiagnosticFlags).GetRawConstantValue() != 2256 ||
                (int)coordinator.GetField("VehicleManeuverFailureKeyCount", DiagnosticFlags).GetRawConstantValue() != 33840 ||
                (int)coordinator.GetField("VehicleManeuverMaximumAttempts", DiagnosticFlags).GetRawConstantValue() != 4 ||
                LivingTrafficProfile.VehicleRecoverySteerDegrees != 28f ||
                LivingTrafficProfile.VehicleRearClearanceDistance != 1.15f)
                throw new InvalidOperationException("Diagnostic mirror differs from the actual runtime constants.");
        }
        private static float ContinuationDistance(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor,
            object shape, Vector3 heading) => HorizonDistance(coordinator, actor, shape, heading,
                HorizonMinimum(actor, true), false);
        private static List<object> EffectiveFailures(LivingTrafficCoordinator coordinator, LivingTrafficAgent actor) =>
            DiagnosticFailureRecords(coordinator, actor, true).Values.ToList();

        private static Dictionary<int, object> DiagnosticFailureRecords(LivingTrafficCoordinator coordinator,
            LivingTrafficAgent actor, bool effectiveOnly)
        {
            var result = new Dictionary<int, object>();
            var records = coordinator.DiagnosticFailureSnapshot(actor.CoordinatorOrder);
            foreach (var key in records.Keys)
            {
                if (key < 0 || key >= 33840) throw new InvalidOperationException("Failure key outside the finite E5 domain.");
                var record = records[key];
                // This predicate reads exact current witness/generation/pocket facts;
                // unlike HasFailedVehicleManeuver it never prunes the dictionary.
                if (!effectiveOnly || (bool)Call(coordinator, "IsFailedVehicleManeuverCurrent", actor.CoordinatorOrder, record))
                    result.Add(key, record);
            }
            return result;
        }

        private static int DiagnosticPrefixFailureKey(LivingTrafficCoordinator coordinator,
            Dictionary<int, object> failures, int routeKey)
        {
            var first = routeKey / 15 * 15;
            for (var option = 0; option < 15; option++)
                if (failures.TryGetValue(first + option, out var failure) &&
                    (bool)Call(coordinator, "IsVehicleManeuverPrefixFailure", ReadField<int>(failure, "FailureReason")))
                    return first + option;
            return -1;
        }
        private static string ReadOnlyStateFingerprint(LivingTrafficCoordinator coordinator)
        {
            var state = new List<string>();
            foreach (var field in new[] { "vehicleManeuvers", "failedVehicleManeuvers", "vehicleManeuverSearchCursors",
                "nextVehicleManeuverSearchAt", "queueApproaches", "queueReceiverOwners", "vehicleBypassCourseActive", "vehicleBypassCourseHeadings" })
            {
                if (field == "failedVehicleManeuvers")
                {
                    for (var index = 0; index < coordinator.AgentCount; index++)
                        state.Add(coordinator.DiagnosticFailureCapacity(index) + ":" +
                            FingerprintValue(coordinator.DiagnosticFailureSnapshot(index)));
                    continue;
                }
                var values = ReadField<Array>(coordinator, field);
                foreach (var value in values) state.Add(FingerprintValue(value));
            }
            foreach (var actor in coordinator.Agents)
            {
                foreach (var field in typeof(LivingTrafficAgent).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                    state.Add(actor.StableInstanceId + ":" + field.Name + "=" + FingerprintValue(field.GetValue(actor)));
                state.Add(actor.Body.constraints + ":" + actor.Body.isKinematic);
                state.Add(actor.StableInstanceId + V(actor.Body.position) + actor.Body.rotation.ToString("F9") +
                    V(actor.Body.linearVelocity) + V(actor.Body.angularVelocity) + actor.CollectibleBody.State + actor.CollectibleBody.Generation);
                foreach (var collider in actor.GetComponentsInChildren<BoxCollider>(true))
                    state.Add(collider.GetInstanceID() + V(collider.center) + V(collider.size) + collider.enabled);
            }
            return string.Join("|", state);
        }
        private static string FingerprintValue(object value)
        {
            if (value == null) return "null";
            if (value is UnityEngine.Object unityObject) return unityObject.GetInstanceID().ToString();
            if (value is Array array) return "[" + string.Join(";", array.Cast<object>().Select(FingerprintValue)) + "]";
            if (value is System.Collections.IList list) return "[" + string.Join(";", list.Cast<object>().Select(FingerprintValue)) + "]";
            if (value is System.Collections.IDictionary dictionary)
                return "{" + string.Join(";", dictionary.Keys.Cast<object>().Select(key =>
                    FingerprintValue(key) + ":" + FingerprintValue(dictionary[key]))) + "}";
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string) return Convert.ToString(value, Inv);
            return string.Join(",", type.GetFields(BindingFlags.Instance | BindingFlags.Public)
                .Select(field => field.Name + "=" + FingerprintValue(field.GetValue(value))));
        }
        private const BindingFlags DiagnosticFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static object Call(object owner, string name, params object[] args) => CallArgs(owner, name, args);
        private static object CallArgs(object owner, string name, object[] args) => owner.GetType().GetMethod(name, DiagnosticFlags).Invoke(owner, args);
        private static T ReadField<T>(object owner, string name)
        {
            var type = owner.GetType();
            var field = type.GetField(name, DiagnosticFlags);
            return (T)(field != null ? field.GetValue(owner) : type.GetProperty(name, DiagnosticFlags).GetValue(owner));
        }
        // This writes only a newly allocated local diagnostic value, never a coordinator field.
        private static void WriteDiagnosticField(object value, string name, object field) => value.GetType().GetField(name, DiagnosticFlags).SetValue(value, field);
        private static Vector3 Centre(object shape) => (Vector3)shape.GetType().GetProperty("Centre").GetValue(shape);
        private static Quaternion Rotation(object shape) => (Quaternion)shape.GetType().GetProperty("Rotation").GetValue(shape);
        private static Vector3 Forward(LivingTrafficAgent actor, object shape) => actor.MotionRig.WorldPlanarForward(Rotation(shape));
        private static float PlanarSquared(Vector3 value) => value.x * value.x + value.z * value.z;
        private static string ColliderId(Collider collider) => collider == null ? "none" :
            (collider.GetComponentInParent<RuntimeCollectibleBody>()?.StableInstanceId ?? collider.name).Replace(" ", "_");

        private static string F(float value) => value.ToString("R", Inv);
        private static string V(Vector3 value) => F(value.x) + "," + F(value.y) + "," + F(value.z);
        public void Dispose()
        {
            if (fixedOrderHost != null) UnityEngine.Object.DestroyImmediate(fixedOrderHost);
            fixedOrderWriter?.Dispose();
            fixedOrderWriter = null;
            admissionWriter?.Dispose();
            writer.Dispose();
        }
    }
    [DefaultExecutionOrder(-10000)]
    public sealed class MotionRepairCourseFixedBefore : MonoBehaviour
    {
        internal MotionRepairManeuverObservations Owner;
        private void FixedUpdate() => Owner?.BeforeFixedCourseDecision();
    }
    [DefaultExecutionOrder(10000)]
    public sealed class MotionRepairCourseFixedAfter : MonoBehaviour
    {
        internal MotionRepairManeuverObservations Owner;
        private void FixedUpdate() => Owner?.AfterFixedCourseDecision();
    }
}
