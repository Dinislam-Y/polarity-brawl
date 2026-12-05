#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Globalization;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Read-only replays of the real spatial query at the observed live pose.
    // Does not call DecideAll, assign intent, apply forces or change any body.
    internal sealed class MotionRepairProductionObstacleObservations : IDisposable
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly StreamWriter writer;
        private readonly StreamWriter rearOverlapWriter;
        private readonly StreamWriter personColliderWriter;
        private readonly StreamWriter personFailureWriter;
        private readonly LivingTrafficCoordinator coordinator;
        private readonly LivingTrafficAgent[] actors;
        private readonly ConvexArenaBoundary boundary;
        private readonly MethodInfo footprint = typeof(LivingTrafficCoordinator).GetMethod("ReadFootprint", Flags);
        private readonly MethodInfo arc = typeof(LivingTrafficCoordinator).GetMethod("ProbeArcClearanceDetailed", Flags);
        private readonly MethodInfo rear = typeof(LivingTrafficAgent).GetMethod("HasClearRearFootprintDetailed", Flags);
        private readonly MethodInfo rearPath = typeof(LivingTrafficAgent).GetMethod("MeasureRearPath", Flags);
        private readonly PropertyInfo wheelbase = typeof(LivingTrafficMotionRig).GetProperty("WheelbaseMetres", Flags);
        private float nextSampleAt;
        private readonly HashSet<string> selectedIds;
        private static readonly float[] Angles = { 0f, -10f, 10f, -20f, 20f, -30f, 30f, -38f, 38f, -65f, 65f };

        internal MotionRepairProductionObstacleObservations(string path, PolarityArenaSession session, LivingTrafficAgent[] observed)
        {
            var replayPath = Environment.GetEnvironmentVariable("PB_MOTION_REAR_REPLAY");
            if (!string.IsNullOrWhiteSpace(replayPath)) ReplayCapturedBoxGeometry(replayPath);
            var selection=Environment.GetEnvironmentVariable("PB_MOTION_OBSTACLE_IDS") ?? Environment.GetEnvironmentVariable("PB_MOTION_PROBE_IDS");
            if(!string.IsNullOrWhiteSpace(selection))
                selectedIds=new HashSet<string>(selection.Split(new[]{',',';'},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
            if(float.TryParse(Environment.GetEnvironmentVariable("PB_MOTION_OBSTACLES_FROM"),NumberStyles.Float,Invariant,out var firstSample))
                nextSampleAt=Mathf.Max(0f,firstSample);
            coordinator = session.LivingTrafficCoordinator;
            actors = observed;
            boundary = (ConvexArenaBoundary)typeof(PolarityArenaSession).GetField("boundary", Flags).GetValue(session);
            if (footprint == null || arc == null || rear == null || rearPath == null || wheelbase == null)
                throw new InvalidOperationException("Detailed real obstacle queries are required before attaching obstacle telemetry.");
            writer = new StreamWriter(path) { AutoFlush = true };
            rearOverlapWriter = new StreamWriter(Path.Combine(Path.GetDirectoryName(path), "rear-overlap-pairs.jsonl")) { AutoFlush = true };
            personColliderWriter = new StreamWriter(Path.Combine(Path.GetDirectoryName(path), "person-collider-witness.jsonl")) { AutoFlush = true };
            personFailureWriter = new StreamWriter(Path.Combine(Path.GetDirectoryName(path), "person-failed-courses.csv")) { AutoFlush = true };
            personFailureWriter.WriteLine("time,fixedTime,id,slot,ox,oz,hx,hz,extent,px,pz,hadBlocker,blockerInstance,blockerName,blockerX,blockerY,blockerZ,blockerQx,blockerQy,blockerQz,blockerQw,blockerSizeX,blockerSizeY,blockerSizeZ");
            writer.WriteLine("time,fixedTime,id,x,y,z,fx,fz,steerx,steerz,speed,command,blocked,recovery,query,requestedDistance,clearance,reason,blockerId,blockerName,blockerInstance,pointx,pointy,pointz,blockerX,blockerY,blockerZ,sizeX,sizeY,sizeZ,mass,kinematic,anchored,pairScale,bypassSide,stuckDemand,cooldownUntil,recoverySteerSign");
        }

        internal void Sample(float time)
        {
            if (time < nextSampleAt) return;
            nextSampleAt = time + 0.5f;
            foreach (var actor in actors)
            {
                if (!actor.IsMotorEligible || selectedIds!=null && !selectedIds.Contains(actor.StableInstanceId)) continue;
                if (actor.Role == LivingTrafficRole.Person)
                {
                    SamplePerson(time, actor);
                    continue;
                }
                if (actor.Role != LivingTrafficRole.Vehicle) continue;
                var blocked = (bool)typeof(LivingTrafficAgent).GetField("obstacleBlocked", Flags).GetValue(actor);
                var watched = actor.StableInstanceId.Contains("city-119-") || actor.StableInstanceId.Contains("cars-002-") ||
                    actor.StableInstanceId.Contains("city-102-") || actor.StableInstanceId.Contains("city-103-");
                if (!blocked && !watched) continue;
                var shape = footprint.Invoke(coordinator, new object[] { actor.CoordinatorOrder });
                var forward = actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
                var steer = (Vector3)typeof(LivingTrafficAgent).GetField("steeringHeading", Flags).GetValue(actor);
                var lookahead = actor.Profile.ObstacleLookahead;
                var speed = new Vector2(actor.Body.linearVelocity.x, actor.Body.linearVelocity.z).magnitude;
                var braking = speed * speed / (2f * Mathf.Max(0.01f, actor.Profile.MaximumAcceleration)) +
                    speed * LivingTrafficCoordinator.DecisionIntervalSeconds + 0.15f;
                lookahead = Mathf.Max(lookahead, braking + 0.7f);
                var planningDistance = typeof(LivingTrafficCoordinator).GetMethod("VehicleTurnPlanningDistance",
                    BindingFlags.Static | BindingFlags.NonPublic);
                lookahead = Mathf.Max(lookahead, (float)planningDistance.Invoke(null, new object[] { actor, shape }));
                InspectArc(time, actor, shape, forward, steer, blocked, "selected-steering", steer, lookahead, false, false);
                foreach (var angle in Angles)
                    InspectArc(time, actor, shape, forward, steer, blocked, "front-" + F(angle),
                        Quaternion.AngleAxis(angle, Vector3.up) * forward, lookahead, false, false);
                // The actual recovery sensor and the planner's complete backward sweep
                // are recorded separately; a discrepancy is visible instead of guessed.
                foreach (var distance in new[] { LivingTrafficProfile.VehicleRearClearanceDistance, 0.14375f })
                {
                    var args = new object[] { distance, null };
                    var clear = (bool)rear.Invoke(actor, args);
                    var blocker = args[1] as Collider;
                    var point = blocker != null ? blocker.bounds.ClosestPoint(actor.Body.position) : actor.Body.position;
                    Write(time, actor, forward, steer, blocked, "rear-motor", distance, clear ? distance : 0f,
                        clear ? "clear" : blocker != null ? "rear-volume" : "missing-shape-or-capacity", blocker, point);
                }
                foreach (var distance in new[] { LivingTrafficProfile.VehicleRearClearanceDistance, 0.14375f })
                    foreach (var sign in new[] { -1, 0, 1 })
                    {
                        var args = new object[] { distance, sign, null, Vector3.zero, 0 };
                        var clearance = (float)rearPath.Invoke(actor, args);
                        var reasons = new[] { "clear", "initial-overlap", "cast", "boundary", "capacity" };
                        Write(time, actor, forward, steer, blocked, "rear-turn-" + sign,
                            distance, clearance, reasons[(int)args[4]], args[2] as Collider, (Vector3)args[3]);
                        if (distance < 0.15f && (int)args[4] == 1 && args[2] is BoxCollider overlap)
                            WriteRearOverlap(time, actor, shape, overlap, sign, distance);
                    }
            }
        }

        private void SamplePerson(float time, LivingTrafficAgent actor)
        {
            // These are counterfactual queries at the actual observed pose, not a
            // second decision tick. Never invoke retention, memory expiry or motors.
            var blocked = (bool)typeof(LivingTrafficAgent).GetField("obstacleBlocked", Flags).GetValue(actor);
            var reaction = (bool)typeof(LivingTrafficAgent).GetProperty("IsInPersonReaction", Flags).GetValue(actor);
            var speed = new Vector2(actor.Body.linearVelocity.x, actor.Body.linearVelocity.z).magnitude;
            if (reaction || !blocked && speed > 0.15f) return;
            var shape = footprint.Invoke(coordinator, new object[] { actor.CoordinatorOrder });
            var forward = actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
            var steer = (Vector3)typeof(LivingTrafficAgent).GetField("steeringHeading", Flags).GetValue(actor);
            var braking = speed * speed / (2f * Mathf.Max(0.01f, actor.Profile.MaximumAcceleration)) +
                          speed * LivingTrafficCoordinator.DecisionIntervalSeconds + 0.15f;
            var distance = Mathf.Max(actor.Profile.ObstacleLookahead, braking + 0.7f);
            InspectArc(time, actor, shape, forward, steer, blocked, "person-selected-steering", steer, distance, false, false);
            for (var angle = -180; angle < 180; angle += 5)
                InspectArc(time, actor, shape, forward, steer, blocked, "person-forward-" + angle,
                    Quaternion.AngleAxis(angle, Vector3.up) * forward, distance, false, false);
            foreach (var angle in new[] { -1f, -.1f, .1f, 1f })
                InspectArc(time, actor, shape, forward, steer, blocked, "person-forward-" + F(angle),
                    Quaternion.AngleAxis(angle, Vector3.up) * forward, distance, false, false);
            var memory = (Array)typeof(LivingTrafficCoordinator).GetField("failedPersonCourses", Flags).GetValue(coordinator);
            var capacity = (int)typeof(LivingTrafficCoordinator).GetField("PersonFailedCourseCapacity",
                BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();
            for (var slot = 0; slot < capacity; slot++)
            {
                var record = memory.GetValue(actor.CoordinatorOrder * capacity + slot);
                var type = record.GetType();
                if (!(bool)type.GetField("Active").GetValue(record)) continue;
                var origin = (Vector3)type.GetField("Origin").GetValue(record);
                var heading = (Vector3)type.GetField("Heading").GetValue(record);
                var extent = (float)type.GetField("Extent").GetValue(record);
                var failureBlocker = type.GetField("Blocker").GetValue(record) as Collider;
                var hadBlocker = (bool)type.GetField("HadBlocker").GetValue(record);
                var failurePosition = (Vector3)type.GetField("BlockerPosition").GetValue(record);
                var failureRotation = (Quaternion)type.GetField("BlockerRotation").GetValue(record);
                var failureSize = (Vector3)type.GetField("BlockerBoundsSize").GetValue(record);
                personFailureWriter.WriteLine(string.Join(",", new[] { F(time), F(Time.fixedTime), actor.StableInstanceId,
                    slot.ToString(), F(origin.x), F(origin.z), F(heading.x), F(heading.z), F(extent),
                    F(actor.Body.position.x), F(actor.Body.position.z), hadBlocker ? "1" : "0",
                    failureBlocker != null ? failureBlocker.GetInstanceID().ToString() : "0",
                    Q(failureBlocker != null ? failureBlocker.name : ""),
                    F(failurePosition.x), F(failurePosition.y), F(failurePosition.z),
                    F(failureRotation.x), F(failureRotation.y), F(failureRotation.z), F(failureRotation.w),
                    F(failureSize.x), F(failureSize.y), F(failureSize.z) }));
            }
        }

        [Serializable] private struct PersonBoxWitness
        {
            public int instanceId;
            public string name;
            public bool isBox, sameBody, enabled, isTrigger;
            public Vector3 transformPosition, localCentre, localSize, scale;
            public Quaternion transformRotation;
        }
        [Serializable] private sealed class PersonQueryWitness
        {
            public string kind, id, query;
            public float now, elapsed, clearance, distance;
            public Vector3 heading;
            public PersonBoxWitness ownCollider, blocker;
        }
        private static PersonBoxWitness ReadPersonBoxWitness(Collider collider, Rigidbody ownBody)
        {
            if (!(collider is BoxCollider box)) return default;
            return new PersonBoxWitness
            {
                instanceId = box.GetInstanceID(), name = box.name, isBox = true,
                sameBody = box.attachedRigidbody == ownBody, enabled = box.enabled, isTrigger = box.isTrigger,
                transformPosition = box.transform.position, transformRotation = box.transform.rotation,
                localCentre = box.center, localSize = box.size, scale = box.transform.lossyScale
            };
        }

        private void InspectArc(float time, LivingTrafficAgent actor, object shape, Vector3 forward,
            Vector3 steer, bool blocked, string query, Vector3 heading, float distance, bool empty, bool allowLight)
        {
            var args = new object[] { actor, shape, heading, distance, empty, boundary,
                allowLight, null, Vector3.zero, 0 };
            var clearance = (float)arc.Invoke(coordinator, args);
            var reasons = new[] { "clear", "initial-overlap", "cast", "boundary", "capacity" };
            Write(time, actor, forward, steer, blocked, query, distance, clearance, reasons[(int)args[9]],
                args[7] as Collider, (Vector3)args[8]);
            if (actor.Role == LivingTrafficRole.Person)
            {
                var own = (Collider)typeof(LivingTrafficAgent).GetProperty("FootprintCollider", Flags).GetValue(actor);
                personColliderWriter.WriteLine(JsonUtility.ToJson(new PersonQueryWitness
                {
                    kind = "read-only-person-query", id = actor.StableInstanceId, query = query,
                    now = Time.fixedTime, elapsed = time, clearance = clearance, distance = distance, heading = heading,
                    ownCollider = ReadPersonBoxWitness(own, actor.Body),
                    blocker = ReadPersonBoxWitness(args[7] as Collider, actor.Body)
                }));
            }
        }

        private void Write(float time, LivingTrafficAgent actor, Vector3 forward, Vector3 steer, bool blocked,
            string query, float distance, float clearance, string reason, Collider blocker, Vector3 point)
        {
            var rigidbody = blocker != null ? blocker.attachedRigidbody : null;
            var collectible = rigidbody != null ? rigidbody.GetComponent<RuntimeCollectibleBody>() : null;
            var bounds = blocker != null ? blocker.bounds : new Bounds();
            var command = (Vector3)typeof(LivingTrafficAgent).GetField("targetPlanarVelocity", Flags).GetValue(actor);
            var recoveryEnd = (float)typeof(LivingTrafficAgent).GetField("recoveryEndsAt", Flags).GetValue(actor);
            var pairScale = (float[])typeof(LivingTrafficCoordinator).GetField("pairSpeedScale", Flags).GetValue(coordinator);
            var bypass = (int[])typeof(LivingTrafficCoordinator).GetField("bypassSides", Flags).GetValue(coordinator);
            writer.WriteLine(string.Join(",", new[] { F(time), F(Time.fixedTime), actor.StableInstanceId,
                V(actor.Body.position), F(forward.x), F(forward.z), F(steer.x), F(steer.z),
                F(new Vector2(actor.Body.linearVelocity.x, actor.Body.linearVelocity.z).magnitude), F(command.magnitude),
                blocked ? "1" : "0", recoveryEnd > Time.fixedTime ? "1" : "0", query, F(distance), F(clearance), reason,
                collectible != null ? collectible.StableInstanceId : "", Q(blocker != null ? blocker.name : ""),
                blocker != null ? blocker.GetInstanceID().ToString() : "", V(point), V(bounds.center), V(bounds.size),
                rigidbody != null ? F(rigidbody.mass) : "", rigidbody != null && rigidbody.isKinematic ? "1" : "0",
                collectible != null && collectible.IsAnchoredWhileGrounded ? "1" : "0",
                F(pairScale[actor.CoordinatorOrder]), bypass[actor.CoordinatorOrder].ToString(),
                F((float)typeof(LivingTrafficAgent).GetField("stuckDemandSeconds", Flags).GetValue(actor)),
                F((float)typeof(LivingTrafficAgent).GetField("recoveryCooldownUntil", Flags).GetValue(actor)),
                typeof(LivingTrafficAgent).GetField("recoverySteerSign", Flags).GetValue(actor).ToString() }));
        }
        private static void ReplayCapturedBoxGeometry(string evidencePath)
        {
            var shapeType = typeof(LivingTrafficCoordinator).GetNestedType("Footprint", BindingFlags.NonPublic);
            var method = typeof(LivingTrafficCoordinator).GetMethod("HasNonWorseningBoxSeparation",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (shapeType == null || method == null) throw new InvalidOperationException("Current pure box separation method is missing.");
            var count = 0;
            foreach (var line in File.ReadLines(evidencePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var row = JsonUtility.FromJson<RearOverlapRecord>(line);
                if (!row.expectedFixedPlaneAssigned) throw new InvalidOperationException("Replay input has no declared expectation.");
                var physicalHalf = Vector3.Scale(row.actualLocalSize * 0.5f, Abs(row.actualScale));
                var physicalCentre = row.samples[0].physicalCentre;
                var obstacleCentre = row.otherTransformPosition + row.otherRotation * Vector3.Scale(row.otherLocalCentre, row.otherScale);
                var obstacleHalf = Vector3.Scale(row.otherLocalSize * 0.5f, Abs(row.otherScale));
                var physical = Activator.CreateInstance(shapeType, new object[] { physicalCentre, physicalHalf, row.actualRotation });
                var padded = Activator.CreateInstance(shapeType, new object[] { row.plannerCentre,
                    row.plannerHalf + new Vector3(0.04f, 0f, 0.04f), row.actualRotation });
                var obstacle = Activator.CreateInstance(shapeType, new object[] { obstacleCentre, obstacleHalf, row.otherRotation });
                var step = row.samples[row.samples.Length - 1].physicalCentre - physicalCentre;
                var allows = (bool)method.Invoke(null, new object[] { physical, padded, obstacle, step, row.firstStepYaw });
                if (allows != row.expectedFixedPlaneAllows)
                    throw new InvalidOperationException($"Captured box replay failed: {row.id}/{row.otherId}, sign={row.steerSign}, expected={row.expectedFixedPlaneAllows}, actual={allows}: {row.expectedReason}");
                count++;
            }
            if (count == 0) throw new InvalidOperationException("Captured box replay has no cases.");
            File.WriteAllText(evidencePath + ".unity-replay.txt", "Current production pure geometry replay passed " + count + " captured cases. This is developer arithmetic, not independent runtime acceptance.\n");
        }

        private void WriteRearOverlap(float time, LivingTrafficAgent actor, object plannerShape,
            BoxCollider other, int steerSign, float requestedDistance)
        {
            var box = actor.GetComponent<BoxCollider>();
            if (box == null || other == null) return;
            var shapeType = plannerShape.GetType();
            var centre = (Vector3)shapeType.GetProperty("Centre").GetValue(plannerShape);
            var half = (Vector3)shapeType.GetProperty("HalfExtents").GetValue(plannerShape);
            var rotation = (Quaternion)shapeType.GetProperty("Rotation").GetValue(plannerShape);
            var otherBody = other.attachedRigidbody;
            var otherCollectible = otherBody != null ? otherBody.GetComponent<RuntimeCollectibleBody>() : null;
            var actualCentre = box.transform.TransformPoint(box.center);
            var actualHalf = Vector3.Scale(box.size * 0.5f, Abs(box.transform.lossyScale));
            var otherCentre = other.transform.TransformPoint(other.center);
            var otherHalf = Vector3.Scale(other.size * 0.5f, Abs(other.transform.lossyScale));
            var firstDistance = requestedDistance / Mathf.Max(1, Mathf.CeilToInt(requestedDistance / 0.1f));
            var curvature = -Mathf.Tan(steerSign * LivingTrafficProfile.VehicleRecoverySteerDegrees * Mathf.Deg2Rad) /
                Mathf.Max(0.3f, (float)wheelbase.GetValue(actor.MotionRig));
            var yaw = curvature * firstDistance * Mathf.Rad2Deg;
            var reverse = -actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
            var point = other.ClosestPoint(centre);
            var normal = centre - point; normal.y = 0f;
            var hasNormal = normal.sqrMagnitude > 0.000001f;
            if (hasNormal) normal.Normalize();
            var oldCurrentGap = hasNormal ? Vector3.Dot(centre - point, normal) - BoxSupport(half, rotation, normal) : 0f;
            var row = new RearOverlapRecord
            {
                time = time, fixedTime = Time.fixedTime, id = actor.StableInstanceId,
                otherId = otherCollectible != null ? otherCollectible.StableInstanceId : other.name,
                steerSign = steerSign, requestedDistance = requestedDistance, firstStepDistance = firstDistance,
                firstStepYaw = yaw, closestPoint = point, oldPlanarNormal = normal, oldCurrentGap = oldCurrentGap,
                actualTransformPosition = box.transform.position, actualRotation = box.transform.rotation,
                actualLocalCentre = box.center, actualLocalSize = box.size, actualScale = box.transform.lossyScale,
                otherTransformPosition = other.transform.position, otherRotation = other.transform.rotation,
                otherLocalCentre = other.center, otherLocalSize = other.size, otherScale = other.transform.lossyScale,
                otherVelocity = otherBody != null ? otherBody.linearVelocity : Vector3.zero,
                actualBodyPosition = actor.Body.position, actualBodyRotation = actor.Body.rotation,
                otherBodyPosition = otherBody != null ? otherBody.position : other.transform.position,
                otherBodyRotation = otherBody != null ? otherBody.rotation : other.transform.rotation,
                plannerCentre = centre, plannerHalf = half, samples = new RearOverlapSample[3]
            };
            for (var index = 0; index < row.samples.Length; index++)
            {
                var fraction = index * 0.5f;
                var step = Quaternion.AngleAxis(yaw * fraction * 0.5f, Vector3.up) * reverse * firstDistance * fraction;
                var poseRotation = Quaternion.AngleAxis(yaw * fraction, Vector3.up) * rotation;
                var poseCentre = actualCentre + step;
                var poseTransformPosition = poseCentre - poseRotation * Vector3.Scale(box.center, box.transform.lossyScale);
                var physicalGap = BoxSatGap(poseCentre, actualHalf, poseRotation,
                    otherCentre, otherHalf, other.transform.rotation, out var physicalAxis);
                var paddedGap = BoxSatGap(centre + step, half + new Vector3(0.04f, 0f, 0.04f), poseRotation,
                    otherCentre, otherHalf, other.transform.rotation, out var paddedAxis);
                var penetration = Physics.ComputePenetration(box, poseTransformPosition, poseRotation,
                    other, other.transform.position, other.transform.rotation, out var penetrationDirection, out var penetrationDepth);
                var oldGap = hasNormal ? Vector3.Dot(centre + step - point, normal) - BoxSupport(half, poseRotation, normal) : 0f;
                row.samples[index] = new RearOverlapSample
                {
                    fraction = fraction, physicalCentre = poseCentre, rotation = poseRotation,
                    physicalSatGap = physicalGap, physicalSatAxis = physicalAxis,
                    paddedSatGap = paddedGap, paddedSatAxis = paddedAxis,
                    computePenetration = penetration, penetrationDepth = penetrationDepth,
                    penetrationDirection = penetrationDirection, oldPlanarGap = oldGap,
                    oldSeparatingPass = hasNormal && oldGap > oldCurrentGap + 0.0001f && oldGap >= -0.005f
                };
            }
            rearOverlapWriter.WriteLine(JsonUtility.ToJson(row));
        }

        private static float BoxSatGap(Vector3 a, Vector3 ah, Quaternion ar,
            Vector3 b, Vector3 bh, Quaternion br, out Vector3 separatingAxis)
        {
            var best = float.NegativeInfinity;
            separatingAxis = Vector3.zero;
            for (var index = 0; index < 15; index++)
            {
                var axis = index < 3 ? ar * BoxAxis(index) : index < 6 ? br * BoxAxis(index - 3) :
                    Vector3.Cross(ar * BoxAxis((index - 6) / 3), br * BoxAxis((index - 6) % 3));
                if (axis.sqrMagnitude <= 0.00000001f) continue;
                axis.Normalize();
                var gap = Mathf.Abs(Vector3.Dot(b - a, axis)) - BoxSupport(ah, ar, axis) - BoxSupport(bh, br, axis);
                if (gap <= best) continue;
                best = gap; separatingAxis = axis;
            }
            return best;
        }
        private static Vector3 BoxAxis(int index) => index == 0 ? Vector3.right : index == 1 ? Vector3.up : Vector3.forward;
        private static Vector3 Abs(Vector3 value) => new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
        private static float BoxSupport(Vector3 half, Quaternion rotation, Vector3 axis) =>
            Mathf.Abs(Vector3.Dot(rotation * Vector3.right, axis)) * half.x +
            Mathf.Abs(Vector3.Dot(rotation * Vector3.up, axis)) * half.y +
            Mathf.Abs(Vector3.Dot(rotation * Vector3.forward, axis)) * half.z;

        [Serializable] private sealed class RearOverlapRecord
        {
            public bool expectedFixedPlaneAssigned, expectedFixedPlaneAllows;
            public string expectedReason;
            public float time, fixedTime, requestedDistance, firstStepDistance, firstStepYaw, oldCurrentGap;
            public string id, otherId;
            public int steerSign;
            public Vector3 closestPoint, oldPlanarNormal, actualTransformPosition, actualLocalCentre,
                actualLocalSize, actualScale, otherTransformPosition, otherLocalCentre, otherLocalSize,
                otherScale, otherVelocity, plannerCentre, plannerHalf, actualBodyPosition, otherBodyPosition;
            public Quaternion actualRotation, otherRotation, actualBodyRotation, otherBodyRotation;
            public RearOverlapSample[] samples;
        }
        [Serializable] private sealed class RearOverlapSample
        {
            public float fraction, physicalSatGap, paddedSatGap, penetrationDepth, oldPlanarGap;
            public Vector3 physicalCentre, physicalSatAxis, paddedSatAxis, penetrationDirection;
            public Quaternion rotation;
            public bool computePenetration, oldSeparatingPass;
        }

        private static string F(float value) => value.ToString("R", Invariant);
        private static string V(Vector3 value) => F(value.x) + "," + F(value.y) + "," + F(value.z);
        private static string Q(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
        public void Dispose() { writer.Dispose(); rearOverlapWriter.Dispose(); personColliderWriter.Dispose(); personFailureWriter.Dispose(); }
    }
}
#endif
