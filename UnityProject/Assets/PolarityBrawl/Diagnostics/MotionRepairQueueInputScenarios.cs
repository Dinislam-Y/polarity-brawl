#if UNITY_EDITOR
using System;
using System.Reflection;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // DEVELOPMENT INPUT FIXTURE, not production code or an independent QA verdict.
    // Integrate only through queue-nudge-input.proposed.patch. Rigidbody collision,
    // Coordinator route/queue decisions, motor force and contact yield remain real.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private bool IsQueueInputScenario => Scenario == "queue-nudge-lane" ||
            Scenario == "queue-nudge-wall" || Scenario == "queue-nudge-chain";
        private float queueInputDecisionAccumulator;
        private bool queueInputClockStarted;
        private GameObject queueLeftWall, queueRightWall, queueRearWall;
        private bool queueSideOpened;
        private static readonly MethodInfo QueueInputDecide = typeof(LivingTrafficCoordinator).GetMethod(
            "DecideAll", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo QueueInputAdvance = typeof(LivingTrafficCoordinator).GetMethod(
            "AdvanceQueueApproach", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo QueueInputBoundary = typeof(LivingTrafficCoordinator).GetMethod(
            "ConstrainBoundaryMomentum", BindingFlags.Static | BindingFlags.NonPublic);

        private float queueObservationNextAt;
        private string queueObservationLastKey;
        private int queueObservedDecisions, queueCursorChangedDecisions, queueOpenedCursorChangedDecisions;

        private sealed class QueueInputObservation
        {
            public int Cursor;
            public string Key, Fields;
        }

        private QueueInputObservation ReadQueueInputObservation()
        {
            var actor = participants[0]; var index = actor.CoordinatorOrder;
            var queue = ((Array)Get(coordinator, "queueApproaches")).GetValue(index);
            var plan = ((Array)Get(coordinator, "vehicleManeuvers")).GetValue(index);
            var receiver = ((int[])Get(coordinator, "queueReceiverOwners"))[index];
            var cursor = ((int[])Get(coordinator, "vehicleManeuverSearchCursors"))[index];
            var next = ((float[])Get(coordinator, "nextVehicleManeuverSearchAt"))[index];
            var memory = "";
            var records = coordinator.DiagnosticFailureSnapshot(index);
            var failureCount = 0;
            if (records != null)
            foreach (var record in records)
            {
                var failed = record.Value;
                if (!(bool)Get(failed, "Active")) continue;
                failureCount++;
                var blocker = Resources.InstanceIDToObject((int)Get(failed, "BlockerInstanceId")) as Collider;
                memory += "[routeKey=" + record.Key + " pocket=" + V((Vector3)Get(failed, "Pocket")) +
                    " rear=" + V((Vector3)Get(failed, "RearEndpoint")) + " exit=" + V((Vector3)Get(failed, "ExitEndpoint")) +
                    " exitHeading=" + V((Vector3)Get(failed, "ExitHeading")) + " continuation=" + V((Vector3)Get(failed, "ContinuationHeading")) +
                    " blocker=" + (blocker != null ? blocker.name + ":" + blocker.GetInstanceID() : "null") +
                    " blockerGeneration=" + ReadValue(failed, "BlockerGeneration") + "]";
            }
            var key = "queueActive=" + ReadValue(queue, "Active") + " partner=" + ReadValue(queue, "PartnerIndex") +
                " receiverOwner=" + receiver + " recoveryRequested=" + ReadValue(actor, "VehicleRecoveryRequested") +
                " stuckRecovery=" + ReadValue(actor, "IsInStuckRecovery") + " planActive=" + ReadValue(plan, "Active") +
                " phase=" + ReadValue(plan, "Phase") + " failureReason=" + ReadValue(plan, "FailureReason") +
                " failureCount=" + failureCount + " failureMemory=" + (memory.Length == 0 ? "none" : memory);
            var state = "id=" + actor.StableInstanceId + " order=" + index + " " + key +
                " searchCursor=" + cursor + " nextSearchAt=" + F(next) + " searchTimerReady=" + (Time.fixedTime >= next) +
                " queueHasAttempt=" + ReadValue(queue, "HasAttempt") + " queueElapsed=" + ReadValue(queue, "Elapsed") +
                " queueProgress=" + ReadValue(queue, "Progress") + " queueHeading=" + V((Vector3)Get(queue, "Heading")) +
                " recoveryCooldownUntil=" + ReadValue(actor, "VehicleRecoveryCooldownUntil") +
                " planStartedAt=" + ReadValue(plan, "StartedAt") + " reverseAttempts=" + ReadValue(plan, "ReverseAttempts") +
                " retained=" + ((bool[])Get(coordinator, "vehicleBypassCourseActive"))[index] +
                " retainedHeading=" + V(((Vector3[])Get(coordinator, "vehicleBypassCourseHeadings"))[index]) +
                " cruise=" + V(((Vector3[])Get(coordinator, "cruiseHeadings"))[index]) +
                " steering=" + V((Vector3)actor.GetType().GetProperty("SteeringHeading", Fields).GetValue(actor)) +
                " command=" + ReadValue(actor, "CommandedSpeed") + " blocked=" + ReadValue(actor, "IsObstacleBlocked") +
                " coordinatorBlocked=" + ((bool[])Get(coordinator, "obstacleBlocked"))[index] +
                " eligible=" + actor.IsMotorEligible + " body=" + V(actor.Body.position) +
                " rotation=" + actor.Body.rotation.ToString("F9") + " velocity=" + V(actor.Body.linearVelocity);
            return new QueueInputObservation { Cursor = cursor, Key = key, Fields = state };
        }

        private void ObserveQueueInputDecision(QueueInputObservation before, QueueInputObservation after, float now)
        {
            queueObservedDecisions++;
            var cursorChanged = before.Cursor != after.Cursor;
            if (cursorChanged)
            {
                queueCursorChangedDecisions++;
                if (queueSideOpened) queueOpenedCursorChangedDecisions++;
            }
            var changed = before.Key != after.Key || queueObservationLastKey != after.Key;
            queueObservationLastKey = after.Key;
            if (!changed && now < queueObservationNextAt) return;
            queueObservationNextAt = now + 1f;
            var key = "fixedTime=" + F(now) + " sideOpened=" + queueSideOpened + " changedState=" + changed +
                " decisions=" + queueObservedDecisions + " cursorChanged=" + cursorChanged +
                " cursorChangedDecisions=" + queueCursorChangedDecisions +
                " afterOpenCursorChangedDecisions=" + queueOpenedCursorChangedDecisions +
                " observation=read-fields-only actualReturnSite=not-instrumented";
            Event("QUEUE_SEARCH_STATE " + key + " when=before " + before.Fields);
            Event("QUEUE_SEARCH_STATE " + key + " when=after " + after.Fields);
        }

        private bool downPersonProbeValidated;
        private float downPersonObservationNextAt;
        private string downPersonObservationLastKey;

        private static float DownPersonProbeConstant(string name) =>
            (float)typeof(LivingTrafficCoordinator).GetField(name, Fields | BindingFlags.Static).GetRawConstantValue();

        private string DownPersonProbeFingerprint(LivingTrafficAgent person)
        {
            var state = new System.Text.StringBuilder(QueueProbeFingerprint());
            if (person.PersonReaction != null)
                foreach (var field in person.PersonReaction.GetType().GetFields(Fields))
                    state.Append(field.Name).Append('=').Append(QueueProbeFingerprintValue(field.GetValue(person.PersonReaction))).Append('|');
            return state.ToString();
        }

        private QueueInputObservation ReadDownPersonCourseObservation()
        {
            if (Scenario != "person-blocked-car") return null;
            if (!downPersonProbeValidated)
            {
                var names = new[] { "ReadFootprint", "PairPredictionVelocity", "PredictFootprintConflict",
                    "HasSeparatedVehicleCoursePastDownPerson", "NormalizePlanar" };
                var counts = new[] { 1, 2, 6, 2, 2 };
                for (var i = 0; i < names.Length; i++)
                {
                    var method = typeof(LivingTrafficCoordinator).GetMethod(names[i], Fields | BindingFlags.Static);
                    if (method == null || method.GetParameters().Length != counts[i])
                        throw new MissingMethodException("Down-person observer contract: " + names[i]);
                }
                downPersonProbeValidated = true;
            }
            LivingTrafficAgent vehicle = null, person = null;
            foreach (var participant in participants)
                if (participant.Role == LivingTrafficRole.Vehicle) vehicle = participant;
                else if (participant.Role == LivingTrafficRole.Person) person = participant;
            if (vehicle == null || person == null)
                throw new InvalidOperationException("Down-person observer requires one actual vehicle/person pair.");
            var before = DownPersonProbeFingerprint(person);
            var vehicleIndex = vehicle.CoordinatorOrder;
            var personIndex = person.CoordinatorOrder;
            var first = vehicleIndex < personIndex ? vehicle : person;
            var second = vehicleIndex < personIndex ? person : vehicle;
            var firstShape = QueueProbeCall(coordinator, "ReadFootprint", new object[] { first.CoordinatorOrder });
            var secondShape = QueueProbeCall(coordinator, "ReadFootprint", new object[] { second.CoordinatorOrder });
            var firstPrediction = first.IsMotorEligible ? (Vector3)QueueProbeCall(coordinator,
                "PairPredictionVelocity", new object[] { first, first.CoordinatorOrder }) : Vector3.zero;
            var secondPrediction = second.IsMotorEligible ? (Vector3)QueueProbeCall(coordinator,
                "PairPredictionVelocity", new object[] { second, second.CoordinatorOrder }) : Vector3.zero;
            var relativeVelocity = secondPrediction - firstPrediction;
            var bodyDelta = second.Body.position - first.Body.position; bodyDelta.y = 0f;
            var relativeCentre = (Vector3)QueueProbeValue(secondShape, "Centre") -
                (Vector3)QueueProbeValue(firstShape, "Centre"); relativeCentre.y = 0f;
            var horizon = DownPersonProbeConstant("PairPredictionSeconds");
            var broadphaseDistance = (float)first.GetType().GetProperty("PlacementClearanceRadius", Fields).GetValue(first) +
                (float)second.GetType().GetProperty("PlacementClearanceRadius", Fields).GetValue(second) +
                DownPersonProbeConstant("PairBroadphasePadding") + relativeVelocity.magnitude * horizon;
            var broadphase = bodyDelta.sqrMagnitude <= broadphaseDistance * broadphaseDistance;
            var touchQuery = new object[] { firstShape, secondShape, relativeCentre, Vector3.zero, .01f, 0f };
            var touching = (bool)QueueProbeCall(coordinator, "PredictFootprintConflict", touchQuery);
            var conflictQuery = new object[] { firstShape, secondShape, relativeCentre, relativeVelocity,
                DownPersonProbeConstant("PairSafetyPadding"), 0f };
            var conflict = (bool)QueueProbeCall(coordinator, "PredictFootprintConflict", conflictQuery);
            var collisionAt = (float)conflictQuery[5];
            var separating = !touching && collisionAt <= .0001f && Vector3.Dot(relativeCentre, relativeVelocity) >= 0f;
            var urgency = touching ? 1f : 1f - Mathf.Clamp01(collisionAt / horizon);
            var inReaction = (bool)person.GetType().GetProperty("IsInPersonReaction", Fields).GetValue(person);
            var upright = !inReaction && Vector3.Dot(person.Body.rotation * Vector3.up, Vector3.up) > .95f;
            var branchGates = first.IsMotorEligible && second.IsMotorEligible && broadphase && conflict &&
                !separating && urgency > .001f && !upright && touching;
            var reaction = person.PersonReaction;
            var down = reaction != null && reaction.State == LivingTrafficPersonReactionState.Down;
            var support = reaction != null && reaction.HasGroundSupport;
            var boxes = (BoxCollider[])Get(coordinator, "footprintColliders");
            var hasBoxes = boxes[vehicleIndex] != null && boxes[personIndex] != null;
            var forward = (Vector3)vehicle.GetType().GetProperty("MotorForward", Fields).GetValue(vehicle);
            var heading = (Vector3)vehicle.GetType().GetProperty("SteeringHeading", Fields).GetValue(vehicle);
            heading = (Vector3)QueueProbeCall(coordinator, "NormalizePlanar", new object[] { heading, forward });
            var headingError = Vector3.SignedAngle(forward, heading, Vector3.up);
            var velocity = vehicle.Body.linearVelocity;
            var planarVelocity = new Vector3(velocity.x, 0f, velocity.z);
            var lateral = planarVelocity - forward * Vector3.Dot(planarVelocity, forward);
            var lateralGate = lateral.sqrMagnitude <= .0225f;
            var verticalGate = Mathf.Abs(velocity.y) <= .05f;
            var helper = (bool)QueueProbeCall(coordinator, "HasSeparatedVehicleCoursePastDownPerson",
                new object[] { vehicleIndex, personIndex });
            var currentGainRelevant = Mathf.Abs(headingError) > .0001f &&
                Mathf.Abs(headingError) < LivingTrafficProfile.VehicleMaximumFrontSteerDegrees;
            var key = "eligible=" + first.IsMotorEligible + "," + second.IsMotorEligible + " broadphase=" + broadphase +
                " touching=" + touching + " predictedConflict=" + conflict + " separating=" + separating +
                " upright=" + upright + " branchGates=" + branchGates + " down=" + down + " support=" + support +
                " colliders=" + hasBoxes + " lateralGate=" + lateralGate + " verticalGate=" + verticalGate +
                " helperReturn=" + helper + " currentGainRelevant=" + currentGainRelevant;
            var fields = "vehicle=" + vehicle.StableInstanceId + " vehicleOrder=" + vehicleIndex +
                " person=" + person.StableInstanceId + " personOrder=" + personIndex + " " + key +
                " personState=" + (reaction == null ? "none" : reaction.State.ToString()) +
                " collisionAt=" + F(collisionAt) + " urgency=" + F(urgency) + " broadphaseDistance=" + F(broadphaseDistance) +
                " headingError=" + F(headingError) + " heading=" + V(heading) + " forward=" + V(forward) +
                " gain=" + (typeof(LivingTrafficProfile).GetField("VehicleForwardCourseSteeringGain", Fields | BindingFlags.Static)?.GetRawConstantValue()?.ToString() ?? "1") +
                " laterCourseGainRelevance=not-instrumented lateralSpeed=" + F(lateral.magnitude) +
                " verticalSpeed=" + F(velocity.y) + " personVelocity=" + V(person.Body.linearVelocity) +
                " personAngularVelocity=" + V(person.Body.angularVelocity) +
                " command=" + ReadValue(vehicle, "CommandedSpeed") +
                " pairScale=" + F(((float[])Get(coordinator, "pairSpeedScale"))[vehicleIndex]) +
                " actualPredictedVehicleVelocity=" + V(((Vector3[])Get(coordinator, "predictedPairVelocities"))[vehicleIndex]) +
                " vehicleShape=" + QueueProbeShape(vehicleIndex < personIndex ? firstShape : secondShape) +
                " personShape=" + QueueProbeShape(vehicleIndex < personIndex ? secondShape : firstShape);
            if (before != DownPersonProbeFingerprint(person))
                throw new InvalidOperationException("Down-person reconstruction changed coordinator, actor, reaction or physical state.");
            return new QueueInputObservation { Key = key, Fields = fields };
        }

        private void ObserveDownPersonCourseDecision(QueueInputObservation before, QueueInputObservation after, float now)
        {
            if (before == null || after == null) return;
            var changed = before.Key != after.Key || downPersonObservationLastKey != after.Key;
            downPersonObservationLastKey = after.Key;
            if (!changed && now < downPersonObservationNextAt) return;
            downPersonObservationNextAt = now + .5f;
            var key = "fixedTime=" + F(now) + " observation=readonly-reconstruction-bracketing-actual-DecideAll" +
                " actualReturnSite=not-instrumented stateUnchanged=True additionalDecisionOrMotorCalls=0" +
                " beforeMayDifferFromInternalPrepare=True afterUsesUpdatedCourse=True changed=" + changed;
            Event("DOWN_PERSON_COURSE_STATE " + key + " when=before " + before.Fields);
            Event("DOWN_PERSON_COURSE_STATE " + key + " when=after " + after.Fields);
        }

        private bool queueRearGeometryObserved;

        private static object QueueProbeValue(object owner, string name) =>
            owner.GetType().GetProperty(name, Fields).GetValue(owner);

        private static object QueueProbeCall(LivingTrafficCoordinator owner, string name, object[] args) =>
            typeof(LivingTrafficCoordinator).GetMethod(name, Fields | BindingFlags.Static).Invoke(owner, args);

        private static string QueueProbeShape(object shape) =>
            "centre=" + V((Vector3)QueueProbeValue(shape, "Centre")) +
            " half=" + V((Vector3)QueueProbeValue(shape, "HalfExtents")) +
            " rotation=" + ((Quaternion)QueueProbeValue(shape, "Rotation")).ToString("F9");

        private static string QueueProbeBlocker(Collider blocker) => blocker == null ? "none" :
            blocker.name + ":" + blocker.GetInstanceID() + " blockerCentre=" + V(blocker.bounds.center) +
            " blockerSize=" + V(blocker.bounds.size) +
            " blockerLiving=" + (blocker.GetComponentInParent<LivingTrafficAgent>() != null);

        private static string QueueProbeFingerprintValue(object value)
        {
            if (value == null) return "null";
            if (value is UnityEngine.Object unity) return unity.GetInstanceID().ToString();
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string)
                return Convert.ToString(value, Inv);
            var text = new System.Text.StringBuilder();
            if (value is Array array)
            {
                foreach (var entry in array) text.Append('[').Append(QueueProbeFingerprintValue(entry)).Append(']');
            }
            else if (value is System.Collections.IDictionary dictionary)
            {
                foreach (System.Collections.DictionaryEntry entry in dictionary)
                    text.Append('[').Append(QueueProbeFingerprintValue(entry.Key)).Append('=')
                        .Append(QueueProbeFingerprintValue(entry.Value)).Append(']');
            }
            else if (type.IsValueType)
            {
                foreach (var field in type.GetFields(Fields))
                    text.Append(field.Name).Append('=').Append(QueueProbeFingerprintValue(field.GetValue(value))).Append(';');
            }
            else text.Append(type.FullName);
            return text.ToString();
        }

        private string QueueProbeFingerprint()
        {
            var state = new System.Text.StringBuilder();
            foreach (var field in typeof(LivingTrafficCoordinator).GetFields(Fields))
            {
                // NonAlloc physics queries reuse these result buffers; they are
                // not actor, route, arrival, or failed-execution state.
                if (field.Name == "probeHits" || field.Name == "overlapHits" ||
                    field.Name == "arcBroadphaseHits" || field.Name == "arcBroadphaseBounds") continue;
                if (field.Name == "failedVehicleManeuvers")
                {
                    for (var index = 0; index < coordinator.AgentCount; index++)
                        state.Append(field.Name).Append(index).Append(':').Append(coordinator.DiagnosticFailureCapacity(index))
                            .Append('=').Append(QueueProbeFingerprintValue(coordinator.DiagnosticFailureSnapshot(index))).Append('|');
                    continue;
                }
                state.Append(field.Name).Append('=').Append(QueueProbeFingerprintValue(field.GetValue(coordinator))).Append('|');
            }
            foreach (var actor in coordinator.Agents)
            {
                foreach (var field in typeof(LivingTrafficAgent).GetFields(Fields))
                    state.Append(actor.StableInstanceId).Append(field.Name).Append('=').Append(QueueProbeFingerprintValue(field.GetValue(actor))).Append('|');
                state.Append(V(actor.Body.position)).Append(actor.Body.rotation.ToString("F9"))
                    .Append(V(actor.Body.linearVelocity)).Append(V(actor.Body.angularVelocity));
                foreach (var box in actor.GetComponentsInChildren<BoxCollider>(true))
                    state.Append(box.GetInstanceID()).Append(V(box.transform.position)).Append(box.transform.rotation.ToString("F9"))
                        .Append(V(box.transform.lossyScale)).Append(V(box.center)).Append(V(box.size)).Append(box.enabled);
            }
            return state.ToString();
        }

        private static void ValidateQueueRearProbeContract()
        {
            var methods = new[] { "ReadFootprint", "ProbeVehicleReverseClearance", "VehicleFanHeading",
                "VehicleCoursePlanningDistance", "IsVehicleBoundaryCourseAdmissible", "ProbeVehicleManeuverArc" };
            var parameters = new[] { 1, 12, 3, 4, 4, 9 };
            for (var i = 0; i < methods.Length; i++)
            {
                var method = typeof(LivingTrafficCoordinator).GetMethod(methods[i], Fields | BindingFlags.Static);
                if (method == null || method.GetParameters().Length != parameters[i])
                    throw new MissingMethodException("Queue rear observer contract: " + methods[i]);
            }
            var capacity = typeof(LivingTrafficCoordinator).GetField("ProbeHitCapacity", Fields | BindingFlags.Static);
            if (capacity == null || (int)capacity.GetRawConstantValue() != 96)
                throw new MissingFieldException("Queue rear observer requires the existing 96-slot hit capacity.");
        }

        private void ObserveQueueRearGeometry()
        {
            if (queueRearGeometryObserved || Scenario != "queue-nudge-lane" || Elapsed < 59.5f) return;
            queueRearGeometryObserved = true;
            var actor = participants[0];
            var shape = QueueProbeCall(coordinator, "ReadFootprint", new object[] { actor.CoordinatorOrder });
            var forward = actor.MotionRig.WorldPlanarForward((Quaternion)QueueProbeValue(shape, "Rotation"));
            var speed = new Vector2(actor.Body.linearVelocity.x, actor.Body.linearVelocity.z).magnitude;
            var stopping = speed * speed / (2f * Mathf.Max(.01f, actor.Profile.MaximumAcceleration)) +
                speed * LivingTrafficCoordinator.DecisionIntervalSeconds + .15f;
            var minimum = Mathf.Max(actor.Profile.ObstacleLookahead, stopping + .7f);
            var key = "id=" + actor.StableInstanceId + " revision=" +
                (Environment.GetEnvironmentVariable("PB_MOTION_REVISION") ?? "working-tree") +
                " fixedTime=" + F(Time.fixedTime) + " snapshot=actual-current-run-post-Decide-pre-motors";
            Event("QUEUE_REAR_GEOMETRY " + key + " sourcePose=" + QueueProbeShape(shape) + " forward=" + V(forward) +
                " speed=" + F(speed) + " minimum=" + F(minimum) + " sideOpened=" + queueSideOpened +
                " scope=max-rear-three-signs-left-full-course-only noArrivalOrAdmission=True comparisonToOtherRevision=False");
            var before = QueueProbeFingerprint();
            var rearDistance = LivingTrafficProfile.VehicleRearClearanceDistance * 2f;
            for (var sign = -1; sign <= 1; sign++)
            {
                var reverse = new object[] { actor, shape, forward, rearDistance,
                    sign * LivingTrafficProfile.VehicleRecoverySteerDegrees, boundary, new Collider[96], new RaycastHit[96],
                    null, null, null, null };
                var rearClearance = (float)QueueProbeCall(coordinator, "ProbeVehicleReverseClearance", reverse);
                var rear = reverse[8]; var rearBlocker = reverse[9] as Collider;
                var rearPass = rearClearance >= rearDistance - .001f;
                Event("QUEUE_REAR_PROBE " + key + " sign=" + sign + " required=" + F(rearDistance) +
                    " clearance=" + F(rearClearance) + " pass=" + rearPass + " pose=" + QueueProbeShape(rear) +
                    " reason=" + reverse[11] + " blocker=" + QueueProbeBlocker(rearBlocker) + " point=" + V((Vector3)reverse[10]));
                if (!rearPass) continue;
                var rearForward = actor.MotionRig.WorldPlanarForward((Quaternion)QueueProbeValue(rear, "Rotation"));
                for (var option = 1; option < 15; option += 2)
                {
                    var course = (Vector3)QueueProbeCall(coordinator, "VehicleFanHeading", new object[] { rearForward, option, -1 });
                    var admissible = (bool)QueueProbeCall(coordinator, "IsVehicleBoundaryCourseAdmissible", new object[] { actor, rear, course, boundary });
                    var required = (float)QueueProbeCall(coordinator, "VehicleCoursePlanningDistance", new object[] { actor, rear, course, minimum });
                    var query = new object[] { actor, rear, rearForward, course, required, boundary, null, null, null };
                    var clearance = (float)QueueProbeCall(coordinator, "ProbeVehicleManeuverArc", query);
                    Event("QUEUE_LEFT_FULL_COURSE " + key + " sign=" + sign + " option=" + option + " course=" + V(course) +
                        " required=" + F(required) + " clearance=" + F(clearance) + " boundaryAdmissible=" + admissible +
                        " physicalPass=" + (clearance >= required - .001f) + " combined=" + (admissible && clearance >= required - .001f) +
                        " end=" + QueueProbeShape(query[6]) + " blocker=" + QueueProbeBlocker(query[7] as Collider) +
                        " point=" + V((Vector3)query[8]) + " policy=ACTUAL_FULL_PEERS_ELIGIBLE_LIGHT_CONTACT fullM16RouteNotChecked=True");
                }
            }
            if (before != QueueProbeFingerprint())
                throw new InvalidOperationException("Queue rear probes changed coordinator/actor state or planning/arrival arrays.");
            Event("QUEUE_REAR_STATE_UNCHANGED " + key + " coordinatorArraysAndActorFields=True rigidbodiesAndColliderGeometry=True physicsHitBuffers=query-scratch");
        }

        private void PrepareQueueInputFixture(LivingTrafficAgent[] cars)
        {
            ValidateQueueRearProbeContract();
            if (QueueInputDecide == null || QueueInputAdvance == null || QueueInputBoundary == null)
                throw new InvalidOperationException("Queue input fixture no longer matches the real Coordinator entry points.");
            participants = Scenario == "queue-nudge-chain"
                ? new[] { cars[0], cars[1], cars[2] } : new[] { cars[0], cars[1] };
            Place(participants[0], Vector3.zero, 0f);
            var pusherBox = participants[0].GetComponent<BoxCollider>();
            var pusherCentre = pusherBox.transform.TransformPoint(pusherBox.center);
            var nextCentre = pusherCentre;
            for (var index = 1; index < participants.Length; index++)
            {
                // 0.25 m permits the initial ordinary decision to learn the stopped
                // receiver before any contact. A chained third body leaves only 0.10 m.
                var gap = index == 1 ? 0.25f : 0.10f;
                nextCentre += Vector3.forward * (LongHalf(participants[index - 1]) +
                    LongHalf(participants[index]) + gap);
                var relative = nextCentre - origin;
                relative.y = 0f;
                Place(participants[index], relative, 0f);
                CentreSpawnedCar(participants[index], nextCentre);
            }
            var maximumHalfWidth = 0f;
            foreach (var actor in participants) maximumHalfWidth = Mathf.Max(maximumHalfWidth, SideHalf(actor));
            var laneHalfWidth = maximumHalfWidth + 0.20f;
            const float wallThickness = 0.40f;
            for (var side = -1; side <= 1; side += 2)
            {
                var wall = Cube(side < 0 ? "QA_QUEUE_LEFT_SIDE" : "QA_QUEUE_RIGHT_SIDE",
                    origin + new Vector3(side * (laneHalfWidth + wallThickness * 0.5f), 1f, 3f),
                    new Vector3(wallThickness, 2f, 20f));
                if (side < 0) queueLeftWall = wall;
                else queueRightWall = wall;
            }
            queueRearWall = Cube("QA_QUEUE_REAR_STOP", origin + new Vector3(0f, 1f,
                -LongHalf(participants[0]) - 0.10f - wallThickness * 0.5f),
                new Vector3(laneHalfWidth * 2f + wallThickness, 2f, wallThickness));
            if (Scenario != "queue-nudge-lane")
            {
                var endActor = participants[participants.Length - 1];
                var endBox = endActor.GetComponent<BoxCollider>();
                var endCentre = endBox.transform.TransformPoint(endBox.center);
                var endPosition = new Vector3(endCentre.x, 1f,
                    endCentre.z + LongHalf(endActor) + 0.10f + wallThickness * 0.5f);
                Cube(Scenario == "queue-nudge-wall" ? "QA_QUEUE_RECEIVER_WALL" : "QA_QUEUE_CHAIN_END_WALL",
                    endPosition, new Vector3(laneHalfWidth * 2f + wallThickness, 2f, wallThickness));
            }
            Physics.SyncTransforms();
            foreach (var actor in participants) LogSpawnOverlap(actor.GetComponent<BoxCollider>());
            Event("QUEUE_DRIVER_INPUT laneInnerWidth=" + F(laneHalfWidth * 2f) +
                " initialBumperGap=0.25 sideWallsLength=20 rearGap=0.10 noVelocityInput=true" +
                "; positive receiver has >0.30 m empty forward volume; wall/chain negatives do not");
            Event("QUEUE_DRIVER_SCOPE true DecideAll@10Hz, AdvanceQueueApproach/ApplyMotor/boundary@physics; " +
                "receiver(s) get explicit driver stop only; no participant position/velocity assignment after setup; " +
                "no forcing queue partner, push state, reaction, cooldown or collision; reflection overhead is not allocation evidence");
            for (var index = 1; index < participants.Length; index++)
                Event("HELD_DRIVER_STOP id=" + participants[index].StableInstanceId + " eligible remains governed by Grounded lifecycle");
        }

        private void TickQueueInputMotors()
        {
            if (Scenario == "queue-nudge-lane" && !queueSideOpened && Elapsed >= 6f)
            {
                queueSideOpened = true;
                // Open the opposite wall as well: the previous 0.20 m side gap
                // still blocked the rear-corner sweep during a left turn.
                queueLeftWall.SetActive(false);
                queueRightWall.SetActive(false);
                queueRearWall.SetActive(false);
                Physics.SyncTransforms();
                Event("QUEUE_SIDE_INPUT_OPENED sides=both walls=QA_QUEUE_LEFT_SIDE+QA_QUEUE_RIGHT_SIDE+QA_QUEUE_REAR_STOP; enclosing fixture walls removed; actual Coordinator must still certify and execute an exit; receiver driver stop retained");
            }
            var now = Time.fixedTime;
            var dt = Time.fixedDeltaTime;
            if (!queueInputClockStarted)
            {
                queueInputClockStarted = true;
                queueInputDecisionAccumulator = LivingTrafficCoordinator.DecisionIntervalSeconds;
            }
            else queueInputDecisionAccumulator += dt;
            if (queueInputDecisionAccumulator + 0.000001f >= LivingTrafficCoordinator.DecisionIntervalSeconds)
            {
                queueInputDecisionAccumulator %= LivingTrafficCoordinator.DecisionIntervalSeconds;
                var observationBefore = ReadQueueInputObservation();
                var downPersonBefore = ReadDownPersonCourseObservation();
                QueueInputDecide.Invoke(coordinator, new object[] { now, boundary, threats, threatCount });
                var downPersonAfter = ReadDownPersonCourseObservation();
                ObserveDownPersonCourseDecision(downPersonBefore, downPersonAfter, now);
                ObserveQueueInputDecision(observationBefore, ReadQueueInputObservation(), now);
                ObserveQueueRearGeometry();
            }
            for (var order = 0; order < ObservedActors.Length; order++)
            {
                var actor = ObservedActors[order];
                for (var stopped = 1; stopped < participants.Length; stopped++)
                {
                    if (actor != participants[stopped]) continue;
                    if(Scenario=="person-blocked-car" && actionAt>=0 && Elapsed>=actionAt+3f)continue;
                    // A zero driver request includes no demand to recover from a road
                    // obstruction. The receiver remains dynamic, eligible and movable;
                    // actual contact yield still decides how much braking is omitted.
                    Blocked.Invoke(actor, new object[] { false });
                    Decision.Invoke(actor, new object[] { Vector3.forward, 0f, dt });
                    break;
                }
                QueueInputAdvance.Invoke(coordinator, new object[] { order, now, dt });
                Motor.Invoke(actor, new object[] { dt, true });
                if (actor.IsMotorEligible)
                    QueueInputBoundary.Invoke(null, new object[] { actor, boundary, dt });
            }
        }
    }
}
#endif
