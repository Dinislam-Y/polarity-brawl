#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Independent test inputs. Integrate only at the hooks in ADDITIONAL_HUMAN_INPUTS.md.
    // No production implementation, scene save, automatic PASS, or Player build.
    public sealed partial class MotionRepairIndependentScenarios
    {
        public static readonly string[] AdditionalHumanNames = {
            "human-box", "human-head-on", "human-threat-flip", "human-plus90", "human-minus90",
            "human-moving180", "human-standing180", "decision-replay"
        };
        private bool IsAdditionalHumanScenario => AdditionalHumanNames.Contains(Scenario);
        private bool AdditionalDirectTurn => Scenario == "human-plus90" || Scenario == "human-minus90" ||
            Scenario == "human-moving180" || Scenario == "human-standing180";
        private StreamWriter additionalHumanTrace;
        private bool additionalThreatFlipped, decisionReplayFinished;
        private Vector3 additionalThreatPosition;
        private GameObject additionalThreatMarker;
        private Material additionalThreatMaterial;
        private int additionalInputStage = -1;
        private static readonly MethodInfo DecideOnly = typeof(LivingTrafficCoordinator).GetMethod("DecideAll", Fields);

        private void PrepareAdditionalHumanFixture()
        {
            if (!IsAdditionalHumanScenario) return;
            // Base setup may have selected actors from its default cases. Remove those before
            // selecting this fixture; every subsequent position assignment is initial input only.
            foreach (var a in ObservedActors) a.gameObject.SetActive(false);
            var humans = ObservedActors.Where(a => a.Role == LivingTrafficRole.Person)
                .OrderBy(a => a.CoordinatorOrder).ToArray();
            var cars = ObservedActors.Where(a => a.Role == LivingTrafficRole.Vehicle)
                .OrderBy(a => a.CoordinatorOrder).ToArray();
            directHuman = false;
            directRecovery = false;
            threatCount = 0;
            participants = AdditionalDirectTurn ? humans : Scenario == "human-head-on" ? humans.Take(2).ToArray() :
                Scenario == "decision-replay" ? new[] {humans[0], humans[1], cars[0], cars[1]} : new[] {humans[0]};
            Duration = AdditionalDirectTurn ? 12f : Scenario == "decision-replay" ? .1f : 14f;
            if (AdditionalDirectTurn)
                for (var i = 0; i < participants.Length; i++)
                    Place(participants[i], (participants.Length > 9 ? new Vector3(-40 + i % 5 * 20, 0, -30 + i / 5 * 20) : new Vector3(-24 + i % 3 * 24, 0, -24 + i / 3 * 24)), 0f);
            else if (Scenario == "human-head-on")
            {
                Place(participants[0], new Vector3(0, 0, -3f), 0f);
                Place(participants[1], new Vector3(0, 0, 3f), 180f);
                // Genuine approach before first avoidance; real coordinator controls all later motion.
                participants[0].Body.linearVelocity = Vector3.forward * participants[0].Profile.CruiseSpeed;
                participants[1].Body.linearVelocity = Vector3.back * participants[1].Profile.CruiseSpeed;
            }
            else if (Scenario == "decision-replay")
            {
                Place(participants[0], new Vector3(-3, 0, -2), 0f);
                Place(participants[1], new Vector3(3, 0, 2), 180f);
                Place(participants[2], new Vector3(-7, 0, 4), 90f);
                Place(participants[3], new Vector3(7, 0, -4), -90f);
                Cube("QA_REPLAY_STATIC_BOX", origin + new Vector3(0, 1, 0), new Vector3(1.2f, 2, 1.2f));
                Event("QA093_DECISION_ONLY: two identical 100-snapshot sequences through actual DecideAll; no motor or Physics step between samples; not motion evidence");
            }
            else
            {
                Place(participants[0], Vector3.zero, 0f);
                if (Scenario == "human-box")
                    Cube("QA_HUMAN_HIGH_BOX", origin + new Vector3(0, 1, 3.2f), new Vector3(1.2f, 2f, 1.2f));
                if (Scenario == "human-threat-flip")
                {
                    additionalThreatPosition = origin + Vector3.back * 5f;
                    threatCount = 1;
                    additionalThreatMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    additionalThreatMarker.name = "QA_HUMAN_THREAT_INPUT_NO_COLLIDER";
                    Object.DestroyImmediate(additionalThreatMarker.GetComponent<Collider>());
                    additionalThreatMarker.transform.localScale = new Vector3(1.5f, .01f, 1.5f);
                    additionalThreatMaterial = additionalThreatMarker.GetComponent<Renderer>().material;
                    additionalThreatMaterial.color = Color.black;
                    ownedObjects.Add(additionalThreatMarker);
                }
            }
            additionalHumanTrace = new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name),
                "independent-" + Scenario + "-inputs.csv"));
            additionalHumanTrace.WriteLine("sampleKind,pass,sequence,inputTime,fixedDt,id,order,seed,generation,lifecycle,active,eligible,bodyX,bodyY,bodyZ,qx,qy,qz,qw,vx,vy,vz,ax,ay,az,bodyForwardX,bodyForwardY,bodyForwardZ,commandX,commandY,commandZ,steeringX,steeringY,steeringZ,pairScale,bypassSide,blocked,threatCount,t0x,t0y,t0z,t0vx,t0vy,t0vz,t0radius,t1x,t1y,t1z,t1vx,t1vy,t1vz,t1radius");
            Event("ADDITIONAL_INPUT scenario=" + Scenario + " participants=" + string.Join(";", participants.Select(a => a.StableInstanceId)));
            Physics.SyncTransforms();
        }

        // Invoke immediately before the base directHuman/directRecovery/coordinator branch.
        // true means this method already delivered the motor input (or decision-only replay).
        // false leaves ordinary real-coordinator motion untouched.
        private bool TickAdditionalHumanInputs(float t)
        {
            if (!IsAdditionalHumanScenario) return false;
            if (Scenario == "decision-replay")
            {
                if (!decisionReplayFinished) RunIndependentDecisionReplay();
                return true;
            }
            if (Scenario == "human-threat-flip")
            {
                var a = FocusAgent;
                Vector3 velocity;
                if (t < 3f)
                {
                    additionalThreatPosition = a.Body.position + Vector3.back * 5f;
                    velocity = a.Body.linearVelocity;
                }
                else
                {
                    if (!additionalThreatFlipped)
                    {
                        additionalThreatFlipped = true;
                        additionalThreatPosition = a.Body.position + Vector3.forward * 5f;
                        Event("THREAT_FLIP_INPUT before=behind after=fixed_world_front position=" + V(additionalThreatPosition));
                    }
                    velocity = Vector3.zero;
                }
                threats[0] = new LivingTrafficThreatSnapshot(additionalThreatPosition, velocity, .75f);
                additionalThreatMarker.transform.position = additionalThreatPosition + Vector3.up * .012f;
            }
            RecordAdditionalHumanInput("INPUT", 0, tick, t);
            if (!AdditionalDirectTurn) return false;
            var inputStage = t < 2f ? 0 : 1;
            var angle = inputStage == 0 ? 0f : Scenario == "human-plus90" ? 90f : Scenario == "human-minus90" ? -90f : 180f;
            if (inputStage != additionalInputStage)
            {
                additionalInputStage = inputStage;
                Event("EXPLICIT_COURSE_INPUT angle=" + F(angle) + " source=" +
                    (Scenario == "human-standing180" ? "two_seconds_standing" : "two_seconds_forward_cruise") + " participantCount="+participants.Length);
            }
            var heading = Quaternion.AngleAxis(angle, Vector3.up) * Vector3.forward;
            foreach (var a in participants)
            {
                Prepare.Invoke(a, new object[] {Time.fixedTime});
                Blocked.Invoke(a, new object[] {false});
                var speed = Scenario == "human-standing180" && inputStage == 0 ? 0f : a.Profile.CruiseSpeed;
                Decision.Invoke(a, new object[] {heading, speed, Time.fixedDeltaTime});
                Motor.Invoke(a, new object[] {Time.fixedDeltaTime, true});
            }
            return true;
        }

        private void RunIndependentDecisionReplay()
        {
            if (DecideOnly == null) throw new MissingMethodException("Actual coordinator DecideAll is required for QA093.");
            var positions = participants.Select(a => a.Body.position).ToArray();
            var rotations = participants.Select(a => a.Body.rotation).ToArray();
            var velocities = participants.Select(a => a.Body.linearVelocity).ToArray();
            var angular = participants.Select(a => a.Body.angularVelocity).ToArray();
            var replayBaseNow = Time.fixedTime;
            Event("REPLAY_WORLD_INPUT nowBase=" + F(replayBaseNow) + " fixedTime=" + F(Time.fixedTime) +
                " sequenceInterval=0.1 same_actors_same_geometry_same_velocity same_thread_no_physics_step=true");
            for (var pass = 0; pass < 2; pass++)
            {
                coordinator.ResetAllRuntimeState();
                for (var sequence = 0; sequence < 100; sequence++)
                {
                    var now = replayBaseNow + sequence * .1f;
                    threatCount = sequence < 20 ? 0 : sequence < 60 ? 1 : 2;
                    threats[0] = new LivingTrafficThreatSnapshot(origin + new Vector3(sequence < 40 ? -5 : 5, 0, 0), Vector3.zero, .75f);
                    threats[1] = new LivingTrafficThreatSnapshot(origin + new Vector3(-5, 0, 0), Vector3.zero, .75f);
                    RecordAdditionalHumanInput("REPLAY_INPUT", pass, sequence, sequence * .1f);
                    DecideOnly.Invoke(coordinator, new object[] {now, boundary, threats, threatCount});
                    RecordAdditionalHumanInput("REPLAY_OUTPUT", pass, sequence, sequence * .1f);
                    for (var i = 0; i < participants.Length; i++)
                        if (!positions[i].Equals(participants[i].Body.position) || !rotations[i].Equals(participants[i].Body.rotation) ||
                            !velocities[i].Equals(participants[i].Body.linearVelocity) || !angular[i].Equals(participants[i].Body.angularVelocity))
                            throw new InvalidOperationException("Decision replay physical snapshot changed; comparison is invalid.");
                }
            }
            Event("DECISION_REPLAY_RECORDED passes=2 snapshotsPerPass=100 actors=4; independently compare complete input/output sequences; no automatic PASS");
            decisionReplayFinished = true;
        }

        private void SampleAdditionalHumanObservations()
        {
            if (IsAdditionalHumanScenario && Scenario != "decision-replay") RecordAdditionalHumanInput("OUTPUT", 0, tick, Elapsed);
        }

        private void RecordAdditionalHumanInput(string kind, int pass, int sequence, float inputTime)
        {
            if (additionalHumanTrace == null) return;
            foreach (var a in participants)
            {
                var q = a.Body.rotation;
                var f = a.MotionRig.WorldPlanarForward(q);
                var cmd = (Vector3)Get(a, "targetPlanarVelocity");
                var steering = (Vector3)Get(a, "steeringHeading");
                var pair = ((float[])Get(coordinator, "pairSpeedScale"))[a.CoordinatorOrder];
                var side = ((int[])Get(coordinator, "bypassSides"))[a.CoordinatorOrder];
                var first = threatCount > 0 ? threats[0] : default;
                var second = threatCount > 1 ? threats[1] : default;
                additionalHumanTrace.WriteLine(string.Join(",", new[] {kind, pass.ToString(), sequence.ToString(), F(inputTime), F(Time.fixedDeltaTime),
                    a.StableInstanceId, a.CoordinatorOrder.ToString(), Get(a, "stableSeed").ToString(), a.CollectibleBody.Generation.ToString(),
                    a.CollectibleBody.State.ToString(), B(a.gameObject.activeInHierarchy), B(a.IsMotorEligible), V(a.Body.position), F(q.x), F(q.y), F(q.z), F(q.w),
                    V(a.Body.linearVelocity), V(a.Body.angularVelocity), V(f), V(cmd), V(steering), F(pair), side.ToString(), B((bool)Get(a, "obstacleBlocked")),
                    threatCount.ToString(), V(first.Position), V(first.Velocity), F(first.Radius), V(second.Position), V(second.Velocity), F(second.Radius)}));
            }
        }

        private void CloseAdditionalHumanObservations()
        {
            additionalHumanTrace?.Flush(); additionalHumanTrace?.Dispose(); additionalHumanTrace = null;
            if (additionalThreatMaterial != null) {Object.Destroy(additionalThreatMaterial); additionalThreatMaterial = null;}
        }
    }
}
#endif
