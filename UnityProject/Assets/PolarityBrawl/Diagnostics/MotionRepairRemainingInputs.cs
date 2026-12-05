#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Independent INPUTS for existing matrix rows. Never force reaction/recovery/queue state.
    // Positions/velocities are assigned only in initial fixture preparation. Later actor
    // pose changes are exclusively the explicitly labelled production Pool/Reveal API.
    public sealed partial class MotionRepairIndependentScenarios
    {
        public static readonly string[] RemainingInputNames = {
            "person-near-miss", "person-low-weak", "person-low-side",
            "car-plus30", "car-minus30", "car-side-contact", "queue-oncoming",
            "generation-after-push", "generation-after-reverse", "repeat-recovery", "dense-nine-contact", "maneuver-capture", "maneuver-reset", "maneuver-disable", "unchanged-dead-end"
        };
        private bool IsRemainingInput => RemainingInputNames.Contains(Scenario);
        private bool remainingManualMotorTick;
        private bool IsStagedManeuver => Scenario.StartsWith("maneuver-",StringComparison.Ordinal);
        private int RemainingManeuverPhase() { coordinator.TryGetVehicleManeuver(participants[0].CoordinatorOrder,out var phase,out _,out _,out _,out _,out _,out _,out _,out _);return phase; }
        private StreamWriter remainingTrace;
        private GameObject remainingFrontWall;
        private Vector3 remainingProgressOrigin, remainingProgressForward;
        private float remainingRevealAt, remainingFirstContactAt=-1f, remainingReverseEndedAt=-1f;
        private int remainingGenerationStage, remainingRecoveryCount;
        private bool remainingPairContact, remainingWasReverse, remainingSecondWall, remainingNearMissPassed;
        private bool remainingPhysicalReverse, remainingLowContact;
        private int remainingInitialGeneration;

        private float RemainingDuration => Scenario=="unchanged-dead-end" ? 45f : IsStagedManeuver ? 18f : Scenario=="dense-nine-contact" ? 22f : Scenario=="repeat-recovery" ? 30f : Scenario.StartsWith("generation-",StringComparison.Ordinal) ? 18f : 10f;

        private void PrepareRemainingInput(LivingTrafficAgent person, LivingTrafficAgent[] cars)
        {
            directHuman=false;directRecovery=false;
            if(Scenario=="dense-nine-contact") PrepareDenseNineContact(cars);
            else if(Scenario.StartsWith("person-",StringComparison.Ordinal))
            {
                participants=Scenario=="person-near-miss"?new[]{person,cars[0]}:new[]{person};
                Place(person,Vector3.zero,0f);
                if(Scenario=="person-near-miss")
                {
                    var car=participants[1];Place(car,Vector3.zero,0f);
                    var c=RemainingCentre(person);
                    var offset=Vector3.right*(RemainingHalf(person,Vector3.right)+RemainingHalf(car,Vector3.right)+.20f)
                        -Vector3.forward*(RemainingHalf(person,Vector3.forward)+RemainingHalf(car,Vector3.forward)+2f);
                    CentreSpawnedCar(car,c+offset);
                    car.Body.linearVelocity=Vector3.forward*car.Profile.CruiseSpeed;
                    Event("REMAINING_NEAR_MISS_INPUT lateralSurfaceGap=0.20 parkedPerson=true oneTimeCarVelocity="+V(car.Body.linearVelocity));
                }
                else
                {
                    var side=Scenario=="person-low-side";
                    var direction=side?Vector3.right:Vector3.forward;
                    var dimensions=side?new Vector3(.20f,.25f,.90f):new Vector3(.90f,.25f,.20f);
                    var centre=RemainingCentre(person)+direction*(RemainingHalf(person,direction)+.10f+.015f);
                    centre.y=origin.y+.125f;
                    Cube("QA_REMAINING_LOW_OBSTACLE",centre,dimensions);
                    person.Body.linearVelocity=direction*(side?2f:.6f);
                    Event("REMAINING_LOW_INPUT kind="+(side?"side":"weak")+" initialVelocity="+V(person.Body.linearVelocity)+
                        " positiveSurfaceGap=0.015 dimensions="+V(dimensions)+" targetContactMustBeMeasured=true");
                }
            }
            else if(Scenario=="car-plus30" || Scenario=="car-minus30")
            {
                participants=new[]{cars.First(a=>a.MotionRig.Kind==LivingTrafficMotionRigKind.VehicleNativeWheels),
                    cars.First(a=>a.MotionRig.Kind==LivingTrafficMotionRigKind.VehicleProxyWheels)};
                Place(participants[0],new Vector3(-25,0,0),0f);
                Place(participants[1],new Vector3(25,0,0),0f);
                Event("REMAINING_TURN_INPUT native+proxy initialHeading=0 cruise2Seconds_then_absolute="+(Scenario=="car-plus30"?"30":"-30"));
            }
            else if(Scenario=="car-side-contact")
            {
                // Focus is the struck car, travelling +Z. The other car hits its side along +X.
                participants=new[]{cars[0],cars[1]};
                Place(participants[0],Vector3.zero,0f);Place(participants[1],Vector3.zero,90f);
                var incoming=Vector3.right;
                CentreSpawnedCar(participants[1],RemainingCentre(participants[0])-incoming*
                    (RemainingHalf(participants[0],incoming)+RemainingHalf(participants[1],incoming)+.025f));
                participants[0].Body.linearVelocity=Vector3.forward*2f;
                participants[1].Body.linearVelocity=incoming*3f;
                Event("REMAINING_SIDE_CONTACT_INPUT struckVelocity="+V(participants[0].Body.linearVelocity)+
                    " incomingVelocity="+V(participants[1].Body.linearVelocity)+" surfaceGap=0.025 actualCoordinatorAfterSetup=true");
            }
            else if(Scenario=="queue-oncoming" || Scenario=="generation-after-push")
            {
                participants=new[]{cars[0],cars[1]};
                Place(participants[0],Vector3.zero,0f);
                Place(participants[1],Vector3.zero,Scenario=="queue-oncoming"?180f:0f);
                // Both components are active and in their FINAL orientation before support reads.
                CentreSpawnedCar(participants[1],RemainingCentre(participants[0])+Vector3.forward*
                    (RemainingHalf(participants[0],Vector3.forward)+RemainingHalf(participants[1],Vector3.forward)+.25f));
                RemainingLane(cars[0],Mathf.Max(RemainingHalf(participants[0],Vector3.right),RemainingHalf(participants[1],Vector3.right))+.20f,true);
                Event("REMAINING_QUEUE_INPUT initialSurfaceGap=0.25 receiverHeading="+(Scenario=="queue-oncoming"?"180":"0")+
                    " receiverDriverStop=true; actualDecideAll/AdvanceQueueApproach/ApplyMotor; noQueueStateWrites");
            }
            else
            {
                participants=new[]{cars.Last()};Place(participants[0],Vector3.zero,0f);
                var bus=participants[0];
                if(Scenario=="unchanged-dead-end")
                {
                    remainingFrontWall=Cube("QA_UNCHANGED_BUS_CORNER",origin+new Vector3(SideHalf(bus)+.3f,1f,LongHalf(bus)+3f),new Vector3(2.4f,2f,2.4f));
                }
                else remainingFrontWall=Cube("QA_BUS_CORNER",origin+new Vector3(SideHalf(bus)+.3f,1f,LongHalf(bus)+3f),new Vector3(2.4f,2f,2.4f));
                Event("REMAINING_M16_INPUT realStaticGeometry=true actualCoordinator=true noPlanPhaseTimerOrControlWrites=true");
            }
            contactPerson=participants.FirstOrDefault(a=>a.Role==LivingTrafficRole.Person);
            contactPrimaryCar=participants.FirstOrDefault(a=>a.Role==LivingTrafficRole.Vehicle);
            remainingInitialGeneration=participants[0].CollectibleBody.Generation;
            Physics.SyncTransforms();
            foreach(var a in participants)RemainingAssertNoPenetration(a.GetComponent<BoxCollider>(),"INITIAL");
            remainingTrace=new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name),"independent-"+Scenario+"-inputs.csv"));
            remainingTrace.WriteLine("time,tick,kind,id,generation,captureState,reactionState,active,eligible,x,y,z,vx,vy,vz,fx,fz,commandX,commandZ,recovery,stuckSeconds,recoveryEnds,cooldown,contactYield,pushActive,pushPartner,pushElapsed,nudgeJ,nudgePartner,nudgeAt,physicalPairContact,physicalLowContact,recoveryStarts,secondWallInstalled,generationStage,score");
            SampleRemainingInput("PREPARED_BEFORE_REAL_PHYSICS");
        }

        private void RemainingLane(LivingTrafficAgent a,float halfWidth,bool rearWall)
        {
            var c=RemainingCentre(a);
            foreach(var side in new[]{-1f,1f})
                Cube("QA_REMAINING_LANE_"+side,c+new Vector3(side*(halfWidth+.2f),1f-c.y+origin.y,2f),new Vector3(.4f,2f,30f));
            if(rearWall)Cube("QA_REMAINING_REAR_STOP",new Vector3(c.x,origin.y+1f,c.z-RemainingHalf(a,Vector3.forward)-.10f-.2f),new Vector3(halfWidth*2+.4f,2f,.4f));
        }
        private GameObject RemainingNoseWall(LivingTrafficAgent a,string name,float gap)
        {
            var direction=a.MotionRig.WorldPlanarForward(a.Body.rotation).normalized;
            var centre=RemainingCentre(a)+direction*(RemainingHalf(a,direction)+gap+.2f);centre.y=origin.y+1f;
            var wall=Cube(name,centre,new Vector3(RemainingHalf(a,Vector3.Cross(Vector3.up,direction))*2f+1f,2f,.4f));
            wall.transform.rotation=Quaternion.LookRotation(direction,Vector3.up);
            Physics.SyncTransforms();RemainingAssertNoPenetration(wall.GetComponent<BoxCollider>(),"NEW_STATIC_WALL_INPUT");
            Event("REMAINING_NOSE_WALL name="+name+" centre="+V(centre)+" direction="+V(direction)+" physicalGap="+F(gap));
            return wall;
        }
        private static Vector3 RemainingCentre(LivingTrafficAgent a)
        { var b=a.GetComponent<BoxCollider>();return b.transform.TransformPoint(b.center); }
        private static float RemainingHalf(LivingTrafficAgent a,Vector3 axis)
        {
            var b=a.GetComponent<BoxCollider>();axis.Normalize();
            return Mathf.Abs(Vector3.Dot(axis,b.transform.TransformVector(Vector3.right*b.size.x*.5f)))+
                Mathf.Abs(Vector3.Dot(axis,b.transform.TransformVector(Vector3.up*b.size.y*.5f)))+
                Mathf.Abs(Vector3.Dot(axis,b.transform.TransformVector(Vector3.forward*b.size.z*.5f)));
        }
        private void RemainingAssertNoPenetration(BoxCollider box,string kind)
        {
            foreach(var other in Physics.OverlapBox(box.bounds.center,box.bounds.extents,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
            {
                if(other==box)continue;
                // Joining two static fixture wall pieces is intentional; reject
                // overlaps with real bodies, not the static wall construction joint.
                if(box.attachedRigidbody==null && other.attachedRigidbody==null)continue;
                if(Physics.ComputePenetration(box,box.transform.position,box.transform.rotation,other,other.transform.position,other.transform.rotation,out var direction,out var depth) && depth>.005f)
                    throw new InvalidOperationException("INVALID_REMAINING_INPUT "+kind+" "+box.name+" versus "+other.name+" depth="+F(depth)+" direction="+V(direction));
            }
        }

        // Return true only when the scenario supplied the real motor tick itself.
        // False means the base fixture must tick its actual Coordinator normally.
        private bool TickRemainingInput(float t)
        {
            remainingManualMotorTick=false;
            if(!IsRemainingInput)return false;
            if(Scenario=="dense-nine-contact"){TickDenseNineContact(t);return false;}
            ObserveRemainingRecovery();
            if(Scenario.StartsWith("generation-",StringComparison.Ordinal))TickRemainingGeneration(t);
            if(Scenario=="repeat-recovery")TickRemainingRepeatedBlock(t);
            if(IsStagedManeuver)TickStagedManeuver(t);
            if(Scenario=="queue-oncoming" || Scenario=="generation-after-push")
            { TickRemainingQueueDriver();return remainingManualMotorTick=true; }
            if(Scenario=="car-plus30" || Scenario=="car-minus30")
            {
                var heading=Quaternion.AngleAxis(t<2f?0f:Scenario=="car-plus30"?30f:-30f,Vector3.up)*Vector3.forward;
                foreach(var a in participants)RemainingMotor(a,heading,a.Profile.CruiseSpeed);
                return remainingManualMotorTick=true;
            }
            if(Scenario=="person-near-miss")
            {
                RemainingMotor(participants[0],Vector3.forward,0f);
                RemainingMotor(participants[1],Vector3.forward,participants[1].Profile.CruiseSpeed);
                var car=participants[1];var person=participants[0];
                if(Vector3.Dot(RemainingCentre(car)-RemainingCentre(person),Vector3.forward)>
                    RemainingHalf(car,Vector3.forward)+RemainingHalf(person,Vector3.forward))remainingNearMissPassed=true;
                return remainingManualMotorTick=true;
            }
            if(Scenario=="person-low-weak")
            { RemainingMotor(participants[0],Vector3.forward,.6f);return remainingManualMotorTick=true; }
            if(Scenario=="person-low-side" && t<.30f)
            { RemainingMotor(participants[0],Vector3.forward,0f);return remainingManualMotorTick=true; }
            return false;
        }
        private void RemainingMotor(LivingTrafficAgent a,Vector3 heading,float speed)
        {
            if(!(bool)Prepare.Invoke(a,new object[]{Time.fixedTime}))
            { Motor.Invoke(a,new object[]{Time.fixedDeltaTime,true});return; }
            // No synthetic blocked flag to manufacture recovery: forward demand and
            // actual physical non-progress against the wall drive the production timer.
            Blocked.Invoke(a,new object[]{false});
            Decision.Invoke(a,new object[]{heading,speed,Time.fixedDeltaTime});
            Motor.Invoke(a,new object[]{Time.fixedDeltaTime,true});
        }
        private void TickRemainingQueueDriver()
        {
            var dt=Time.fixedDeltaTime;var now=Time.fixedTime;
            if(!queueInputClockStarted){queueInputClockStarted=true;queueInputDecisionAccumulator=LivingTrafficCoordinator.DecisionIntervalSeconds;}
            else queueInputDecisionAccumulator+=dt;
            if(queueInputDecisionAccumulator+.000001f>=LivingTrafficCoordinator.DecisionIntervalSeconds)
            {
                queueInputDecisionAccumulator%=LivingTrafficCoordinator.DecisionIntervalSeconds;
                QueueInputDecide.Invoke(coordinator,new object[]{now,boundary,threats,threatCount});
            }
            foreach(var a in ObservedActors)
            {
                if(a==participants[1] && a.IsMotorEligible)
                {
                    Blocked.Invoke(a,new object[]{false});
                    Decision.Invoke(a,new object[]{a.MotionRig.WorldPlanarForward(a.Body.rotation),0f,dt});
                }
                QueueInputAdvance.Invoke(coordinator,new object[]{a.CoordinatorOrder,now,dt});
                Motor.Invoke(a,new object[]{dt,true});
                if(a.IsMotorEligible)QueueInputBoundary.Invoke(null,new object[]{a,boundary,dt});
            }
        }
        private void ObserveRemainingRecovery()
        {
            var a=participants[0];var reverse=RemainingManeuverPhase()==2;
            if(reverse && !remainingWasReverse){remainingRecoveryCount++;Event("ACTUAL_RECOVERY_STARTED count="+remainingRecoveryCount);}
            if(reverse && Vector3.Dot(a.Body.linearVelocity,a.MotionRig.WorldPlanarForward(a.Body.rotation))<-.08f)remainingPhysicalReverse=true;
            if(!reverse && remainingWasReverse)
            {
                remainingReverseEndedAt=Elapsed;remainingProgressOrigin=a.Body.position;
                remainingProgressForward=a.MotionRig.WorldPlanarForward(a.Body.rotation);
                Event("ACTUAL_RECOVERY_ENDED count="+remainingRecoveryCount);
            }
            remainingWasReverse=reverse;
        }
        private void TickRemainingRepeatedBlock(float t)
        {
            if(!remainingSecondWall && remainingRecoveryCount==1 && remainingReverseEndedAt>=0 && remainingFrontWall!=null && remainingFrontWall.activeSelf)
            { remainingFrontWall.SetActive(false);Event("FIRST_STATIC_WALL_REMOVED_AFTER_REAL_REVERSE; car not moved"); }
            if(!remainingSecondWall && remainingRecoveryCount==1 && remainingReverseEndedAt>=0 &&
                Vector3.Dot(participants[0].Body.position-remainingProgressOrigin,remainingProgressForward)>=1f)
            {
                remainingSecondWall=true;
                var bus=participants[0];var forward=bus.MotionRig.WorldPlanarForward(bus.Body.rotation);var right=Vector3.Cross(Vector3.up,forward);
                remainingFrontWall=Cube("QA_SECOND_BUS_CORNER",bus.Body.position-right*(SideHalf(bus)+.3f)+forward*(LongHalf(bus)+3f)+Vector3.up,new Vector3(2.4f,2f,2.4f));
                // Complete the new obstacle's authored setup before its first physics
                // query, just like RemainingNoseWall: obtain the managed collider and
                // validate real clearance. Do not defer native-wrapper construction
                // into the measured production overlap query.
                var secondCollider=remainingFrontWall.GetComponent<BoxCollider>();
                Physics.SyncTransforms();RemainingAssertNoPenetration(secondCollider,"SECOND_STATIC_CORNER_INPUT");
                Event("SECOND_COLLIDER_INITIALIZED id="+secondCollider.GetInstanceID()+" enabled="+secondCollider.enabled+" trigger="+secondCollider.isTrigger);
                Event("SECOND_REAL_BLOCK_INPUT after>=1m_forward_progress; no body position/velocity or recovery timer changed");
            }
        }
        private void TickStagedManeuver(float t)
        {
            var a=participants[0];
            if(remainingGenerationStage==0 && RemainingManeuverPhase()==2 && remainingPhysicalReverse)
            {
                SampleRemainingInput("BEFORE_STAGED_INPUT");
                Event("STAGED_INPUT actualM16PhysicalReverse=true action="+Scenario);
                if(Scenario=="maneuver-capture")
                { a.CollectibleBody.TransitionTo(CaptureLifecycleState.RimContact,Time.fixedTime);a.CollectibleBody.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime); }
                else if(Scenario=="maneuver-reset")a.ResetRuntimeState();
                else a.enabled=false;
                remainingGenerationStage=1;remainingRevealAt=t;
                SampleRemainingInput("IMMEDIATE_AFTER_STAGED_INPUT");
                Event("STAGED_PHASE_AFTER_INPUT phase="+RemainingManeuverPhase());
            }
            if(remainingGenerationStage==1 && t>=remainingRevealAt+1f)
            {
                if(Scenario=="maneuver-disable")a.enabled=true;
                remainingGenerationStage=2;Event("STAGED_POST_INPUT_OBSERVATION phase="+RemainingManeuverPhase());
            }
        }
        private void TickRemainingGeneration(float t)
        {
            var a=participants[0];var b=a.CollectibleBody;
            var activePush=coordinator.TryGetQueueApproach(a.CoordinatorOrder,out _,out _,out _,out _);
            var reached=Scenario=="generation-after-push" ? remainingPairContact && (activePush || a.ContactYieldRemaining>0f) :
                remainingPhysicalReverse && RemainingManeuverPhase()==2;
            if(remainingGenerationStage==0 && reached)
            {
                SampleRemainingInput("BEFORE_LEGAL_POOL_CHAIN");SampleShapeObservations("BEFORE_GENERATION_INPUT");
                Event("EXPLICIT_I_LIFECYCLE_INPUT after="+(Scenario=="generation-after-push"?"ACTUAL_PAIR_CONTACT_AND_PUSH_YIELD":"ACTUAL_PHYSICAL_REVERSE")+
                    "; not physical aperture capture or score evidence");
                b.TransitionTo(CaptureLifecycleState.RimContact,Time.fixedTime);
                b.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime);
                b.TransitionTo(CaptureLifecycleState.CaptureCommitted,Time.fixedTime);b.Pool(Time.fixedTime);
                SampleRemainingInput("IMMEDIATE_AFTER_POOL");SampleShapeObservations("IMMEDIATE_AFTER_POOL");
                b.BeginReveal(b.Generation+1,Time.fixedTime,.5f);remainingGenerationStage=1;remainingRevealAt=t;
                SampleRemainingInput("IMMEDIATE_AFTER_BEGIN_REVEAL");SampleShapeObservations("IMMEDIATE_AFTER_BEGIN_REVEAL");
            }
            if(remainingGenerationStage==1)
            {
                b.UpdateRevealVisual(Time.fixedTime);
                if(t>=remainingRevealAt+.65f)
                {
                    SampleRemainingInput("BEFORE_COMPLETE_REVEAL");b.CompleteReveal(Time.fixedTime);remainingGenerationStage=2;
                    SampleRemainingInput("IMMEDIATE_AFTER_COMPLETE_REVEAL");SampleShapeObservations("IMMEDIATE_AFTER_COMPLETE_REVEAL");
                }
            }
        }
        private void ObserveRemainingContact(LivingTrafficAgent a,Collision c)
        {
            if(!IsRemainingInput || Complete)return;
            ObserveDenseNineContact(a,c);
            if(c.collider.name=="QA_REMAINING_LOW_OBSTACLE")remainingLowContact=true;
            if(participants.Length==2 && ((a==participants[0] && c.rigidbody==participants[1].Body) ||
                (a==participants[1] && c.rigidbody==participants[0].Body)))
            {
                remainingPairContact=true;if(remainingFirstContactAt<0)remainingFirstContactAt=Elapsed;
                Event("REMAINING_ACTUAL_PAIR_CONTACT relative="+V(c.relativeVelocity)+" impulse="+V(c.impulse));
            }
        }
        private void SampleRemainingInput(string kind="TICK")
        {
            if(remainingTrace==null)return;
            if(kind=="TICK")SampleDenseNineContact();
            foreach(var a in participants)
            {
                var b=a.CollectibleBody;var f=a.MotionRig.WorldPlanarForward(a.Body.rotation);var command=(Vector3)Get(a,"targetPlanarVelocity");
                var push=false;var partner=-1;var pushTime=0f;
                if(coordinator!=null)push=coordinator.TryGetQueueApproach(a.CoordinatorOrder,out partner,out pushTime,out _,out _);
                remainingTrace.WriteLine(string.Join(",",new[]{F(kind=="PREPARED_BEFORE_REAL_PHYSICS"?0f:Elapsed),tick.ToString(),kind,a.StableInstanceId,b.Generation.ToString(),b.State.ToString(),ReactionState(a),
                    B(a.gameObject.activeInHierarchy),B(a.IsMotorEligible),V(a.Body.position),V(a.Body.linearVelocity),F(f.x),F(f.z),F(command.x),F(command.z),
                    B((float)Get(a,"recoveryEndsAt")>Time.fixedTime),F((float)Get(a,"stuckDemandSeconds")),F((float)Get(a,"recoveryEndsAt")),F((float)Get(a,"recoveryCooldownUntil")),
                    F(a.ContactYieldRemaining),B(push),partner.ToString(),F(pushTime),F(a.LastNudgeImpulse),a.LastNudgePartner.ToString(),F(a.LastNudgeAt),
                    B(remainingPairContact),B(remainingLowContact),remainingRecoveryCount.ToString(),B(remainingSecondWall),remainingGenerationStage.ToString(),session.ScoreHalfUnits.ToString()}));
            }
        }
        private void CompleteRemainingInputObservations()
        {
            if(!IsRemainingInput)return;
            if(Scenario=="person-near-miss" && !remainingNearMissPassed)Event("INPUT_NOT_REACHED full_car_pass");
            if((Scenario=="person-low-side" || Scenario=="person-low-weak") && !remainingLowContact)Event("INPUT_NOT_REACHED actual_low_obstacle_contact");
            if(Scenario=="car-side-contact" && !remainingPairContact)Event("INPUT_NOT_REACHED actual_side_contact");
            if(Scenario.StartsWith("generation-",StringComparison.Ordinal) && (remainingGenerationStage!=2 || participants[0].CollectibleBody.Generation!=remainingInitialGeneration+1))Event("INPUT_NOT_REACHED actual_source_state_then_complete_next_generation");
            if(IsStagedManeuver && remainingGenerationStage!=2)Event("INPUT_NOT_REACHED real_reverse_then_staged_lifecycle");
            if(Scenario=="unchanged-dead-end" && remainingRecoveryCount<1)Event("INPUT_NOT_REACHED actual_maneuver_in_unchanged_dead_end");
            if(Scenario=="repeat-recovery" && (!remainingSecondWall || remainingRecoveryCount<2))Event("INPUT_NOT_REACHED second_block_and_recovery");
            CompleteDenseNineContact();
            SampleRemainingInput("END_INPUT_SEQUENCE_NO_QA_PASS");CloseRemainingInputObservations();
        }
        private void CloseRemainingInputObservations(){CloseDenseNineContact();remainingTrace?.Flush();remainingTrace?.Dispose();remainingTrace=null;}
    }
}
#endif
