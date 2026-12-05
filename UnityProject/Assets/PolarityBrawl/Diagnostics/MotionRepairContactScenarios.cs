#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Independent input/observation extension, NOT production implementation.
    // Integrate with the exact hooks in CONTACT_FIXTURE_INTEGRATION.md.
    public sealed partial class MotionRepairIndependentScenarios
    {
        public static readonly string[] ContactScenarioNames = {
            "contact-human-roof", "contact-human-roof-move", "contact-human-roof-capture", "contact-human-roof-generation", "contact-human-roof-disable", "car-person-walking", "car-person-strong", "car-person-weak", "car-person-front", "car-person-side", "person-floor", "person-low-obstacle",
            "car-person-strong-2", "car-person-strong-3", "car-person-strong-4", "car-person-strong-5",
            "car-person-strong-6", "car-person-strong-7", "car-person-strong-8", "car-person-strong-9",
            "car-person-strong-10", "car-person-strong-11", "car-person-strong-12", "car-person-strong-13",
            "car-person-strong-14", "car-person-strong-15", "car-person-strong-16", "car-person-strong-17", "car-person-strong-18",
            "person-blocked-rise", "person-blocked-car", "person-repeat-hit", "person-repeat-hit-impact", "person-repeat-hit-gettingup", "car-car-free", "car-car-wall", "car-car-chain",
            "queue-nudge-lane", "queue-nudge-wall", "queue-nudge-chain",
            "bus-clear-corridor", "prop-envelope-light", "prop-envelope-light-half",
            "prop-envelope-heavy", "prop-envelope-tall", "prop-envelope-wide",
            "reaction-pause-impact", "reaction-pause-down", "reaction-pause-gettingup",
            "reaction-lifecycle-cancel-impact", "reaction-lifecycle-cancel-down", "reaction-lifecycle-cancel-gettingup",
            "reaction-reset-impact", "reaction-reset-down", "reaction-reset-gettingup"
            , "reaction-pool-reveal-impact", "reaction-pool-reveal-down", "reaction-pool-reveal-gettingup",
            "reaction-disable-impact", "reaction-disable-down", "reaction-disable-gettingup",
            "production-reaction-capture-impact", "production-reaction-capture-down", "production-reaction-capture-gettingup",
            "production-reaction-home-impact", "production-reaction-home-down", "production-reaction-home-gettingup",
            "production-reaction-score", "production-reaction-capture-undersize",
            "production-reaction-pause-impact", "production-reaction-pause-down", "production-reaction-pause-gettingup", "production-pause-reverse", "production-world-ferris", "production-world-light-prop",
            "reaction-component-disable-impact", "reaction-component-disable-down", "reaction-component-disable-gettingup"
        };
        private bool IsContactScenario => ContactScenarioNames.Contains(Scenario) || IsRemainingInput;
        private StreamWriter contactTrace;
        private LivingTrafficAgent contactPerson, contactPrimaryCar, contactRepeatCar;
        private GameObject standingCover;
        private bool contactInterventionSent, repeatSent, coverReleased, fixturePaused, walkingCarSpawned;
        private float pausedUntilUnscaled, reactionSeenAt = -1f, actionAt = -1f;
        private string priorReaction;
        private float repeatSpawnRetryAt;

        private Texture2D fixtureGrid;
        private Material fixtureFloorMaterial;
        private void AddFixtureSurfaceEvidence()
        {
            fixtureGrid = new Texture2D(64,64,TextureFormat.RGBA32,true) { wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Trilinear, anisoLevel=8 };
            for(var y=0;y<64;y++) for(var x=0;x<64;x++)
                fixtureGrid.SetPixel(x,y,x<2||y<2 ? new Color(.19f,.23f,.26f) : new Color(.42f,.46f,.49f));
            fixtureGrid.Apply();
            fixtureFloorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            fixtureFloorMaterial.SetTexture("_BaseMap",fixtureGrid);
            fixtureFloorMaterial.SetTextureScale("_BaseMap",new Vector2(170f,170f));
            floor.GetComponent<Renderer>().sharedMaterial=fixtureFloorMaterial;
            var lightObject=new GameObject("QA_SURFACE_LIGHT"); ownedObjects.Add(lightObject);
            var light=lightObject.AddComponent<Light>();light.type=LightType.Directional;light.intensity=1.2f;
            light.shadows=LightShadows.Soft;lightObject.transform.rotation=Quaternion.Euler(55,-30,0);
        }

        private void PrepareContactFixture(LivingTrafficAgent person, LivingTrafficAgent[] cars)
        {
            // Main fixture first creates the unmodified saved roster. Select participants here,
            // before the real coordinator is configured, and remove the default small-car input.
            foreach (var a in ObservedActors) a.gameObject.SetActive(false);
            if(Scenario.StartsWith("car-person-strong-",StringComparison.Ordinal))
            {
                var ordinal=int.Parse(Scenario.Substring("car-person-strong-".Length),Inv)-1;
                person=ObservedActors.Where(a=>a.Role==LivingTrafficRole.Person).OrderBy(a=>a.CoordinatorOrder).ElementAt(ordinal);
            }
            contactPrimaryCar = cars[0]; contactRepeatCar = cars[1]; contactPerson = person;
            var carPair = Scenario.StartsWith("car-car-", StringComparison.Ordinal);
            if (IsHumanRoofScenario) PrepareHumanRoofFixture(person,cars);
            else if (IsRemainingInput) PrepareRemainingInput(person,cars);
            else if (IsVolumeInputScenario) PrepareVolumeInputFixture(cars);
            else if (IsQueueInputScenario) PrepareQueueInputFixture(cars);
            else if (carPair)
            {
                participants = Scenario == "car-car-chain" ? cars.Take(3).ToArray() : cars.Take(2).ToArray();
                Place(participants[0], Vector3.zero, 0f);
                Place(participants[1], new Vector3(0,0,LongHalf(participants[0])+LongHalf(participants[1])+.025f), 0f);
                participants[0].Body.linearVelocity=Vector3.forward*3f;
                if (Scenario == "car-car-wall")
                    Cube("QA_RECEIVER_WALL", participants[1].Body.position+Vector3.forward*(LongHalf(participants[1])+.24f)+Vector3.up,
                        new Vector3(3f,2f,.4f));
                if (Scenario == "car-car-chain")
                {
                    var gap=LongHalf(participants[1])+LongHalf(participants[2])+.025f;
                    var thirdPosition=participants[1].Body.position-origin+Vector3.forward*gap;thirdPosition.y=0;
                    Place(participants[2],thirdPosition,0f);
                    Cube("QA_UNCHECKED_CHAIN_END_WALL",participants[2].Body.position+Vector3.forward*(LongHalf(participants[2])+.24f)+Vector3.up,
                        new Vector3(3f,2f,.4f));
                }
            }
            else
            {
                participants = Scenario == "person-floor" || Scenario == "person-low-obstacle"
                    ? new[]{person} : Scenario.StartsWith("person-repeat-hit",StringComparison.Ordinal) ? new[]{person,contactPrimaryCar,contactRepeatCar} : new[]{person,contactPrimaryCar};
                Place(person,Vector3.zero,0f);
                if (Scenario == "person-low-obstacle")
                {
                    person.Body.linearVelocity=Vector3.forward*2f;
                    Cube("QA_REAL_LOW_OBSTACLE",origin+new Vector3(0,.125f,LongHalf(person)+.12f),new Vector3(.9f,.25f,.2f));
                }
                else if (Scenario != "person-floor" && Scenario != "car-person-walking")
                {
                    var gap=LongHalf(contactPrimaryCar)+LongHalf(person)+.025f;
                    Place(contactPrimaryCar,new Vector3(0,0,-gap),0f);
                    var incoming=Vector3.forward;
                    if(Scenario=="car-person-front") { Place(contactPrimaryCar,new Vector3(0,0,gap),180f); incoming=Vector3.back; }
                    if(Scenario=="car-person-side")
                    {
                        var sideGap=LongHalf(contactPrimaryCar)+SideHalf(person)+.025f;
                        Place(contactPrimaryCar,new Vector3(-sideGap,0,0),90f);incoming=Vector3.right;
                    }
                    var initialPersonBox=person.GetComponent<BoxCollider>();
                    CentreSpawnedCar(contactPrimaryCar,initialPersonBox.transform.TransformPoint(initialPersonBox.center)-incoming*(Support(person,incoming)+LongHalf(contactPrimaryCar)+.025f));
                    contactPrimaryCar.Body.linearVelocity=incoming*(Scenario=="car-person-weak"?1f:4f);
                    // Repeat car starts inactive. It is spawned once in a measured clear side gap
                    // during a real reaction, then ordinary physics/coordinator owns it.
                }
            }
            Duration=Scenario.StartsWith("person-repeat-hit",StringComparison.Ordinal) ? 30f : IsVolumeInputScenario ? (Scenario=="bus-clear-corridor" ? 5f : 8f) : IsQueueInputScenario ? (Scenario=="queue-nudge-lane" ? 60f : 12f) : Scenario=="person-blocked-rise" || Scenario.StartsWith("person-repeat-hit",StringComparison.Ordinal) || Scenario=="person-blocked-car" ? 12f : Scenario=="car-person-walking" ? 10f : 8f;
            if(IsRemainingInput)Duration=RemainingDuration;
            // Keep observing ordinary walking after a physically interrupted rise
            // settles and completes; do not end at the first recovery frame.
            if(Scenario=="car-person-strong" || Scenario.StartsWith("car-person-strong-",StringComparison.Ordinal))Duration=16f;
            Physics.SyncTransforms();
            foreach(var actor in participants)if(actor.gameObject.activeInHierarchy)LogSpawnOverlap(actor.GetComponent<BoxCollider>());
            BeginContactObservations();
            Event("CONTACT_FIXTURE initial velocities are one-time physical inputs; no RequestImpact call, no repeated pose or velocity assignment; real Coordinator remains enabled");
            if (Scenario.StartsWith("reaction-lifecycle-cancel-",StringComparison.Ordinal))
                Event("COVERAGE_LIMIT: direct valid lifecycle transition checks cancellation only; NOT physical hole capture, score, or P-session priority proof");
            foreach (var a in participants)
                if(a.gameObject.activeInHierarchy)Event("INITIAL_CONTACT_BODY id="+a.StableInstanceId+" position="+V(a.Body.position)+" velocity="+V(a.Body.linearVelocity)+" mass="+F(a.Body.mass));
        }

        private void BeginContactObservations()
        {
            InitializeShapeObservations();
            StartCoroutine(ObserveAfterPhysics());
            contactTrace=new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name),
                "independent-"+Scenario+"-reaction.csv"));
            contactTrace.WriteLine("time,tick,id,role,generation,captureState,reactionState,reactionPhase,reactionElapsed,activeElapsed,partner,closingSpeed,standingBlocked,contactYieldRemaining,bodyX,bodyY,bodyZ,vx,vy,vz,upDot,angularX,angularY,angularZ,boxMinX,boxMinY,boxMinZ,boxMaxX,boxMaxY,boxMaxZ,colliderEnabled,kinematic,constraints,score,pushActive,pushPartner,pushElapsed,pushRecipientProgress,pushMadeProgress,nudgeImpulse,nudgePartner,nudgeAt,tilt,physicalSettlingExceeded,impactDidNotReachDown,completedReactions,lastReactionDuration,supportReachError");
        }

        private void TickContactInputs(float t)
        {
            if (!IsContactScenario || contactPerson==null) return;
            TickExtendedReactionInputs(t);
            if(Scenario=="car-person-walking" && !walkingCarSpawned && t>=0.8f)
            {
                var heading=contactPerson.MotionRig.WorldPlanarForward(contactPerson.Body.rotation);
                var personBox=contactPerson.GetComponent<BoxCollider>();
                var centre=personBox.transform.TransformPoint(personBox.center)-heading*(Support(contactPerson,heading)+LongHalf(contactPrimaryCar)+.025f);
                var relative=centre-origin;relative.y=0;
                Place(contactPrimaryCar,relative,Vector3.SignedAngle(Vector3.forward,heading,Vector3.up));
                CentreSpawnedCar(contactPrimaryCar,centre);
                contactPrimaryCar.Body.linearVelocity=heading*contactPrimaryCar.Profile.FleeSpeed;
                walkingCarSpawned=true;
                Event("WALK_THEN_REAL_CAR_INPUT personVelocity="+V(contactPerson.Body.linearVelocity)+" carVelocity="+V(contactPrimaryCar.Body.linearVelocity));
                LogSpawnOverlap(contactPrimaryCar.GetComponent<BoxCollider>());
            }
            var state=ReactionState(contactPerson);
            if (state!=priorReaction)
            {
                Event("REACTION_OBSERVED id="+contactPerson.StableInstanceId+" state="+state);
                priorReaction=state;
                if(state!="None"&&state!="MISSING"&&reactionSeenAt<0)reactionSeenAt=t;
            }
            if(Scenario.StartsWith("person-repeat-hit",StringComparison.Ordinal)&&!repeatSent&&t>=repeatSpawnRetryAt&&
                (Scenario.EndsWith("-impact",StringComparison.Ordinal)?state=="Impact":Scenario.EndsWith("-gettingup",StringComparison.Ordinal)?state=="GettingUp":state=="Down"))
            {
                repeatSpawnRetryAt=t+.10f;
                if(TrySpawnRepeatContactCar())
                {
                    repeatSent=true;
                    Event("SECOND_PHYSICAL_CAR_SPAWN personState="+state+" id="+contactRepeatCar.StableInstanceId+
                        " position="+V(contactRepeatCar.Body.position)+" velocity="+V(contactRepeatCar.Body.linearVelocity));
                    LogSpawnOverlap(contactRepeatCar.GetComponent<BoxCollider>());
                }
                else Event("SECOND_CAR_INPUT_DEFERRED no clear spawn with person as first physical contact");
            }
            if(Scenario=="person-blocked-car" && actionAt<0 && state=="Down")
            { actionAt=t; Event("HOLD_REAL_CAR_FOR_THREE_SECONDS while person Down; driver stop only"); }
            if(Scenario=="person-blocked-rise")
            {
                if(standingCover==null&&!coverReleased&&state=="Down")
                {
                    var bounds=contactPerson.GetComponent<BoxCollider>().bounds;
                    // Obstacle appears only in empty space above the down collider. Its actual
                    // volume is recorded; whether it blocks the complete future standing body is measured.
                    var highest=bounds.max.y;
                    foreach(var actor in participants)
                        if(actor.Role==LivingTrafficRole.Vehicle && actor.gameObject.activeInHierarchy)
                            highest=Mathf.Max(highest,actor.GetComponent<BoxCollider>().bounds.max.y);
                    var centre=new Vector3(bounds.center.x,highest+.22f,bounds.center.z);
                    standingCover=Cube("QA_TEMPORARY_STANDING_COVER",centre,new Vector3(3.2f,.2f,3.2f));
                    LogSpawnOverlap(standingCover.GetComponent<BoxCollider>());
                    actionAt=t; Event("STANDING_COVER_INSTALLED personState="+state);
                }
                if(standingCover!=null&&!coverReleased&&t-actionAt>=3f)
                {
                    standingCover.SetActive(false); coverReleased=true;
                    Event("STANDING_COVER_REMOVED");
                }
            }
            if(!contactInterventionSent&&MatchesReactionStage(state) &&
                !Scenario.StartsWith("reaction-pool-reveal-",StringComparison.Ordinal) &&
                !Scenario.StartsWith("reaction-disable-",StringComparison.Ordinal))
            {
                contactInterventionSent=true; actionAt=t;
                if(Scenario.StartsWith("reaction-pause-",StringComparison.Ordinal))
                {
                    SampleContactObservations();
                    foreach(var a in participants)Call(a,"PauseMotor");
                    session.Pause();Time.timeScale=0;
                    fixturePaused=true;pausedUntilUnscaled=Time.realtimeSinceStartup+1f;
                    Event("PAUSE_INPUT reaction="+state+" realtime="+F(Time.realtimeSinceStartup));
                }
                else if(Scenario.StartsWith("reaction-lifecycle-cancel-",StringComparison.Ordinal))
                {
                    SampleShapeObservations("BEFORE_INPUT");
                    var b=contactPerson.CollectibleBody;
                    b.TransitionTo(CaptureLifecycleState.RimContact,Time.fixedTime);
                    b.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime);
                    SampleShapeObservations("AFTER_INPUT");
                    Event("DIRECT_LIFECYCLE_CANCEL_INPUT reaction="+state+" captureState="+b.State);
                }
                else if(Scenario.StartsWith("reaction-reset-",StringComparison.Ordinal))
                {
                    SampleShapeObservations("BEFORE_INPUT");
                    contactPerson.CollectibleBody.ResetToSpawn(Time.fixedTime);
                    SampleShapeObservations("AFTER_INPUT");
                    Event("EXPLICIT_FIXTURE_RESET_INPUT reaction="+state+"; allowed reset pose change is outside ordinary motion measurement");
                }
            }
        }

        private bool MatchesReactionStage(string state)
        {
            if(!Scenario.StartsWith("reaction-",StringComparison.Ordinal))return false;
            return Scenario.EndsWith("-impact",StringComparison.Ordinal)&&state=="Impact" ||
                Scenario.EndsWith("-down",StringComparison.Ordinal)&&state=="Down" ||
                Scenario.EndsWith("-gettingup",StringComparison.Ordinal)&&state=="GettingUp";
        }
        // FixedUpdate cannot resume a paused clock. This is test input only, not an actor Update loop.
        private void Update()
        {
            if(Complete)return;
            if(menuInputs!=null)
            {
                if(menuInputs.Complete)
                {
                    if(menuInputs.Failure!=null)Fail(new InvalidOperationException(menuInputs.Failure));
                    else Finish();
                }
                return;
            }
            if(!fixturePaused)return;
            SampleShapeObservations("PAUSED_UNSCALED_UPDATE");
            if(Time.realtimeSinceStartup>=pausedUntilUnscaled)
            {
                SampleContactObservations();
                Event("RESUME_INPUT realtime="+F(Time.realtimeSinceStartup));
                fixturePaused=false;session.Resume();Time.timeScale=1f;
            }
        }

        private void SampleContactObservations()
        {
            SampleVolumeInputObservations();
            SampleStandingClearanceWitness();
            if(contactTrace==null)return;
            SampleShapeObservations();
            foreach(var a in participants)
            {
                var reaction=ReactionObject(a);var body=a.Body;var box=a.GetComponent<BoxCollider>();var bb=box.bounds;
                var observedCoordinator = coordinator != null ? coordinator : session.LivingTrafficCoordinator;
                var pushActive = observedCoordinator.TryGetQueueApproach(a.CoordinatorOrder, out var pushPartner, out var pushElapsed, out var pushProgress, out var pushMadeProgress);
                contactTrace.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),a.StableInstanceId,a.Role.ToString(),
                    a.CollectibleBody.Generation.ToString(),a.CollectibleBody.State.ToString(),ReadValue(reaction,"State"),
                    ReadValue(reaction,"Phase"),ReadValue(reaction,"StateElapsedSeconds"),ReadValue(reaction,"ActiveSeconds"),
                    ReadValue(reaction,"PartnerId"),ReadValue(reaction,"ClosingSpeed"),ReadValue(reaction,"StandingBlocked"),
                    ReadValue(a,"ContactYieldRemaining"),V(body.position),V(body.linearVelocity),F(Vector3.Dot(body.rotation*Vector3.up,Vector3.up)),
                    V(body.angularVelocity),V(bb.min),V(bb.max),B(box.enabled),B(body.isKinematic),((int)body.constraints).ToString(),
                    session.ScoreHalfUnits.ToString(),B(pushActive),pushPartner.ToString(),F(pushElapsed),F(pushProgress),B(pushMadeProgress),ReadValue(a,"LastNudgeImpulse"),ReadValue(a,"LastNudgePartner"),ReadValue(a,"LastNudgeAt"),ReadValue(reaction,"ActualTiltDegrees"),ReadValue(reaction,"PhysicalSettlingExceededTarget"),ReadValue(reaction,"ImpactDidNotReachDownPose"),ReadValue(reaction,"CompletedReactionCount"),ReadValue(reaction,"LastCompletedDurationSeconds"),ReadValue(a.MotionRig,"ReactionSupportReachErrorMetres")}));
            }
        }
        private void ContactDetails(LivingTrafficAgent a,Collision c)
        {
            if(!IsContactScenario||Complete)return;
            ObserveRemainingContact(a,c);
            var other=c.rigidbody;
            Event("RAW_CONTACT id="+a.StableInstanceId+" other="+c.collider.name+" partnerInstance="+c.collider.GetInstanceID()+
                " mass="+F(a.Body.mass)+" otherMass="+(other!=null?F(other.mass):"STATIC")+
                " relative="+V(c.relativeVelocity)+" impulse="+V(c.impulse)+" contactCount="+c.contactCount+
                " reactionAtCallback="+ReactionState(a));
            for(var i=0;i<c.contactCount;i++)
            {
                var contact=c.GetContact(i);
                Event("RAW_CONTACT_POINT index="+i+" position="+V(contact.point)+" normal="+V(contact.normal)+" separation="+F(contact.separation));
            }
        }
        private bool TrySpawnRepeatContactCar()
        {
            Physics.SyncTransforms();
            var personBox=contactPerson.GetComponent<BoxCollider>();
            var carBox=contactRepeatCar.GetComponent<BoxCollider>();
            var scale=carBox.transform.lossyScale;
            var half=Vector3.Scale(carBox.size,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)))*.5f;
            var localFront=contactRepeatCar.MotionRig.WorldPlanarForward(Quaternion.identity);
            var yawOffset=Vector3.SignedAngle(localFront,Vector3.forward,Vector3.up);
            var personCentre=personBox.transform.TransformPoint(personBox.center);
            var aimRange=Mathf.Min(.60f,Support(contactPerson,Vector3.forward)*.60f);
            var floorCollider=floor.GetComponent<Collider>();
            // Compute the incoming footprint at its FUTURE rotation. An inactive
            // clone's Rigidbody.rotation and Transform rotation need not coincide.
            // Test both sides and three points inside the person's longitudinal
            // span so the first car cannot invalidate the second spawn.
            for(var sideIndex=0;sideIndex<2;sideIndex++)
            {
                var side=sideIndex==0?1f:-1f;
                var incoming=Vector3.left*side;
                var yaw=side>0f?270f:90f;
                var rotation=Quaternion.AngleAxis(yaw+yawOffset,Vector3.up);
                var axis=Vector3.right*side;
                var carSupport=Mathf.Abs(Vector3.Dot(axis,rotation*Vector3.right))*half.x+
                    Mathf.Abs(Vector3.Dot(axis,rotation*Vector3.up))*half.y+
                    Mathf.Abs(Vector3.Dot(axis,rotation*Vector3.forward))*half.z;
                var gap=carSupport+Support(contactPerson,axis)+.06f;
                for(var aimIndex=0;aimIndex<3;aimIndex++)
                {
                    var centre=personCentre+axis*gap+Vector3.forward*(aimIndex==0?0f:aimIndex==1?aimRange:-aimRange);
                    centre.y=floorCollider.bounds.max.y+half.y+.005f;
                    var clear=true;
                    foreach(var other in Physics.OverlapBox(centre,half,rotation,~0,QueryTriggerInteraction.Ignore))
                        if(other!=carBox){clear=false;break;}
                    if(!clear)continue;
                    var hits=Physics.BoxCastAll(centre,half,incoming,rotation,.40f,~0,QueryTriggerInteraction.Ignore);
                    var personDistance=float.PositiveInfinity;
                    var otherDistance=float.PositiveInfinity;
                    foreach(var hit in hits)
                    {
                        if(hit.collider==carBox||hit.collider==floorCollider)continue;
                        if(hit.collider.attachedRigidbody==contactPerson.Body)personDistance=Mathf.Min(personDistance,hit.distance);
                        else otherDistance=Mathf.Min(otherDistance,hit.distance);
                    }
                    if(!float.IsFinite(personDistance)||otherDistance<=personDistance+.001f)continue;
                    var relative=centre-origin-rotation*Vector3.Scale(carBox.center,scale);relative.y=0f;
                    Place(contactRepeatCar,relative,yaw);
                    CentreSpawnedCar(contactRepeatCar,centre);
                    contactRepeatCar.Body.linearVelocity=incoming*4f;
                    Event("SECOND_CAR_CLEAR_SPAWN side="+F(side)+" longitudinalAim="+aimIndex+
                        " measuredPersonSweepGap="+F(personDistance));
                    return true;
                }
            }
            return false;
        }

        private void CentreSpawnedCar(LivingTrafficAgent car, Vector3 desiredCentre)
        {
            var box=car.GetComponent<BoxCollider>();
            var correction=desiredCentre-box.transform.TransformPoint(box.center);correction.y=0;
            var position=car.Body.position+correction;
            car.Body.position=position;car.transform.position=position;
            Set(car.CollectibleBody,"spawnPosition",position);
        }

        private void LogSpawnOverlap(BoxCollider box)
        {
            Physics.SyncTransforms();
            foreach(var other in Physics.OverlapBox(box.bounds.center,box.bounds.extents,Quaternion.identity,~0,QueryTriggerInteraction.Ignore))
            {
                if(other==box)continue;
                if(Physics.ComputePenetration(box,box.transform.position,box.transform.rotation,other,other.transform.position,other.transform.rotation,out var direction,out var depth)&&depth>.005f)
                    Event("INPUT_OVERLAP_REQUIRES_REVIEW spawned="+box.name+" other="+other.name+" depth="+F(depth));
            }
        }
        private static object ReactionObject(LivingTrafficAgent agent)
        {
            foreach(var p in agent.GetType().GetProperties(Fields))
                if(p.PropertyType.Name=="LivingTrafficPersonReaction"&&p.GetIndexParameters().Length==0)return p.GetValue(agent);
            foreach(var f in agent.GetType().GetFields(Fields))
                if(f.FieldType.Name=="LivingTrafficPersonReaction")return f.GetValue(agent);
            return null;
        }
        private static string ReactionState(LivingTrafficAgent agent)=>ReadValue(ReactionObject(agent),"State");
        private static string ReadValue(object obj,string name)
        {
            if(obj==null)return "MISSING";
            var p=obj.GetType().GetProperty(name,Fields);
            var value=p!=null?p.GetValue(obj):obj.GetType().GetField(name,Fields)?.GetValue(obj);
            return value is IFormattable f?f.ToString(null,Inv):value?.ToString()??"MISSING";
        }
        private System.Collections.IEnumerator ObserveAfterPhysics()
        {
            while(!Complete)
            {
                yield return new WaitForFixedUpdate();
                if(!Complete)SampleShapeObservations("AFTER_FIXED_YIELD");
                if(!Complete && IsHumanRoofScenario)SampleHumanRoofSupport("AFTER_FIXED_YIELD");
            }
        }
        private void LateUpdate()
        {
            // These input fixtures deliberately invoke motor/coordinator decisions
            // separately. Preserve the SAME central production visual callback,
            // once per render frame, without advancing physics/state/gait here.
            if(!Complete && !fixturePaused && !production &&
                (directHuman || directRecovery || IsQueueInputScenario || (IsRemainingInput && remainingManualMotorTick) || Scenario=="person-blocked-car" || IsHumanRoofScenario))
                foreach(var a in participants)if(a.PersonReaction != null && a.PersonReaction.IsActive)RefreshReactionVisual.Invoke(a,null);
            if(!Complete && shapeTrace!=null)SampleShapeObservations("LATE_UPDATE_INTERPOLATED");
            if(!Complete)SampleLocalPoses("LATE_UPDATE");
            if(!Complete && IsHumanRoofScenario)SampleHumanRoofSupport("LATE_UPDATE");
        }
        private void CloseContactObservations()
        {
            CloseLocalPoseObservations();
            CloseHumanRoofObservation();
            CloseVolumeInputObservations();
            CloseWorldContactObservations();
            CloseShapeObservations();
            if(contactTrace!=null){contactTrace.Flush();contactTrace.Dispose();contactTrace=null;}
            if(fixturePaused){fixturePaused=false;Time.timeScale=1f;}
        }
    }
}
#endif
