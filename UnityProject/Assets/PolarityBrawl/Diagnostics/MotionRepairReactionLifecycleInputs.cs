#if UNITY_EDITOR
using System;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Explicit test inputs, not production state logic. Every body transition below is
    // labelled; only the production-reaction cases claim physical aperture capture.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private int extendedLifecycleStage;
        private float extendedLifecycleAt;
        private bool IsProductionReaction => Scenario.StartsWith("production-reaction-", StringComparison.Ordinal);
        private int productionReactionCaptureCount;
        private bool productionReactionStarted, productionReactionRevealing;
        private float productionReactionRevealAt;
        private string observedProductionCapture;
        private Vector2 parkedHole;
        private float compactUndersizeStarted=-1f;
        private bool compactUndersizeComplete;

        private void TickExtendedReactionInputs(float t)
        {
            var poolReveal=Scenario.StartsWith("reaction-pool-reveal-",StringComparison.Ordinal);
            var componentDisable=Scenario.StartsWith("reaction-component-disable-",StringComparison.Ordinal);
            var disable=Scenario.StartsWith("reaction-disable-",StringComparison.Ordinal)||componentDisable;
            if(!poolReveal&&!disable)return;
            var b=contactPerson.CollectibleBody;
            if(extendedLifecycleStage==0 && MatchesReactionStage(ReactionState(contactPerson)))
            {
                extendedLifecycleStage=1; extendedLifecycleAt=t;
                SampleShapeObservations("BEFORE_INPUT");
                Event("REACTION_LIFECYCLE_INPUT phase="+ReactionState(contactPerson)+" input="+(poolReveal?"Pool":componentDisable?"LivingTrafficAgent.enabled=false":"GameObject.SetActive(false)"));
                if(poolReveal)
                {
                    b.TransitionTo(CaptureLifecycleState.RimContact,Time.fixedTime);
                    b.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime);
                    b.TransitionTo(CaptureLifecycleState.CaptureCommitted,Time.fixedTime);
                    b.Pool(Time.fixedTime);
                }
                else if(componentDisable)contactPerson.enabled=false;
                else contactPerson.gameObject.SetActive(false);
                // No extra Agent reset: this observes the real ownership event immediately.
                SampleShapeObservations("AFTER_INPUT");
            }
            if(extendedLifecycleStage==1 && t>=extendedLifecycleAt+.5f)
            {
                extendedLifecycleStage=2;
                SampleShapeObservations("BEFORE_REENABLE");
                if(disable)LogSpawnOverlap(contactPerson.GetComponent<BoxCollider>());
                if(poolReveal) b.BeginReveal(b.Generation+1,Time.fixedTime,.5f);
                else if(componentDisable)contactPerson.enabled=true;
                else contactPerson.gameObject.SetActive(true);
                SampleShapeObservations("AFTER_REENABLE");
                Event(poolReveal?"BEGIN_REVEAL_NEXT_GENERATION":componentDisable?"COMPONENT_REENABLED":"GAMEOBJECT_REENABLED");
            }
            if(poolReveal && extendedLifecycleStage==2)
            {
                b.UpdateRevealVisual(Time.fixedTime);
                if(t>=extendedLifecycleAt+1.1f)
                {
                    SampleShapeObservations("BEFORE_COMPLETE_REVEAL");
                    b.CompleteReveal(Time.fixedTime);
                    extendedLifecycleStage=3;
                    SampleShapeObservations("AFTER_COMPLETE_REVEAL");
                    Event("COMPLETE_REVEAL_NEXT_GENERATION");
                }
            }
        }

        private void PrepareProductionReaction(LivingTrafficAgent[] source)
        {
            ObservedActors=source;
            var requestedPerson=Environment.GetEnvironmentVariable("PB_MOTION_REACTION_PERSON");
            contactPerson=string.IsNullOrEmpty(requestedPerson)
                ? source.First(a=>a.Role==LivingTrafficRole.Person)
                : source.Single(a=>a.Role==LivingTrafficRole.Person && a.StableInstanceId==requestedPerson);
            var contactCandidates=Scenario.EndsWith("-gettingup",StringComparison.Ordinal) && string.IsNullOrEmpty(requestedPerson)
                ? source.Where(a=>a.Role==LivingTrafficRole.Person)
                : new[]{contactPerson};
            foreach(var candidatePerson in contactCandidates)
            {
                contactPerson=candidatePerson;
                var personBox=contactPerson.GetComponent<BoxCollider>();
                var centre=personBox.transform.TransformPoint(personBox.center);
                var floorY=personBox.bounds.min.y;
                // One-time real-car contact setup inside the real arena. This is explicitly
                // an I+P integration input, not the unmodified-placement P smoke match.
                foreach(var car in source.Where(a=>a.Role==LivingTrafficRole.Vehicle).OrderBy(LongHalf))
                {
                    var box=car.GetComponent<BoxCollider>();
                    var half=Vector3.Scale(box.size,box.transform.lossyScale)*.5f;
                    foreach(var yaw in new[]{0f,90f,180f,270f,45f,135f,225f,315f})
                    {
                        var heading=Quaternion.AngleAxis(yaw,Vector3.up)*Vector3.forward;
                        var localFront=car.MotionRig.WorldPlanarForward(Quaternion.identity);
                        var rotation=Quaternion.AngleAxis(yaw+Vector3.SignedAngle(localFront,Vector3.forward,Vector3.up),Vector3.up);
                        var localCentre=Vector3.Scale(box.center,box.transform.lossyScale);
                        var forwardHalf=Mathf.Abs(Vector3.Dot(heading,rotation*Vector3.right)*half.x)+Mathf.Abs(Vector3.Dot(heading,rotation*Vector3.forward)*half.z);
                        var desiredCentre=centre-heading*(Support(contactPerson,heading)+forwardHalf+.025f);
                        desiredCentre.y=floorY+half.y+.005f;
                        var position=desiredCentre-rotation*localCentre;
                        var obstructed=false;
                        foreach(var other in Physics.OverlapBox(desiredCentre,half,rotation,~0,QueryTriggerInteraction.Ignore))
                        {
                            if(other.attachedRigidbody==car.Body || other.attachedRigidbody==contactPerson.Body || other.bounds.max.y<=floorY+.02f)continue;
                            if(Physics.ComputePenetration(box,position,rotation,other,other.transform.position,other.transform.rotation,out _,out var depth)&&depth>.005f)
                            {obstructed=true;break;}
                        }
                        if(obstructed)continue;
                        if(Scenario.EndsWith("-gettingup",StringComparison.Ordinal) &&
                            !HasClearReactionInputSpace(contactPerson,car,heading,floorY)) continue;
                        car.ResetRuntimeState();
                        car.Body.position=position; car.Body.rotation=rotation;
                        car.transform.SetPositionAndRotation(position,rotation);
                        car.Body.linearVelocity=heading*4f; car.Body.angularVelocity=Vector3.zero;
                        contactPrimaryCar=car;
                        break;
                    }
                    if(contactPrimaryCar!=null)break;
                }
                if(contactPrimaryCar!=null)break;
            }
            if(contactPrimaryCar==null)throw new InvalidOperationException("No non-overlapping real car input fits beside the original person in P.");
            participants=new[]{contactPerson,contactPrimaryCar};
            originalGeneration=contactPerson.CollectibleBody.Generation;
            session.Resume(); session.SetMoveIntentOverride(Vector2.zero);
            session.ResetTurboForValidation(); session.SetTurboRequestForValidation(false);
            parkedHole=new Vector2(session.AperturePosition.x,session.AperturePosition.z);
            session.ScoreCommitted+=OnScore;
            Duration=Scenario.EndsWith("-undersize",StringComparison.Ordinal)?30f:18f;
            BeginContactObservations();
            foreach(var a in participants)
            {
                var recorder=a.gameObject.AddComponent<MotionRepairIndependentContacts>(); recorder.Driver=this;recorder.Actor=a;
                a.CollectibleBody.LocomotionOwnershipRevoked+=ObserveProductionOwnershipRevoked;
            }
            Physics.SyncTransforms();
            LogSpawnOverlap(contactPrimaryCar.GetComponent<BoxCollider>());
            Event("SCOPE=I+P real saved arena/session/hole/score with one-time collision input; person stays at original placement; car setup is NOT ordinary P smoke input");
            Event("REAL_CAR_INPUT id="+contactPrimaryCar.StableInstanceId+" velocity="+V(contactPrimaryCar.Body.linearVelocity));
            if(Scenario.EndsWith("-gettingup",StringComparison.Ordinal))
                Event("GETUP_INPUT_SELECTION person="+contactPerson.StableInstanceId+
                    " originalPersonPlacement=True preflight=discrete-original-envelope-0..1.25m-and-0..90deg;actual-rise-requires-runtime-observation");
            if(Scenario.StartsWith("production-reaction-home-",StringComparison.Ordinal)||Scenario.StartsWith("production-reaction-pause-",StringComparison.Ordinal))
                menuInputs=MotionRepairMenuPauseInputs.Install(gameObject,session,source,
                    System.IO.Path.GetDirectoryName(((System.IO.FileStream)trace.BaseStream).Name),
                    Scenario.Substring("production-reaction-".Length),contactPerson,
                    label=>{Event(label);SampleShapeObservations(label);});
            if(Scenario=="production-reaction-score")Duration=8f;
        }

        private bool HasClearReactionInputSpace(LivingTrafficAgent person, LivingTrafficAgent inputCar, Vector3 heading, float floorY)
        {
            // Discrete fixture preflight only, not a continuous path certificate.
            // The real contact, complete physical rise and subsequent capture are
            // still observed independently; no body/guard is changed by this query.
            var box=person.GetComponent<BoxCollider>();
            var scale=box.transform.lossyScale;
            var half=Vector3.Scale(box.size*.5f,new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
            var origin=box.transform.TransformPoint(box.center);
            var axis=Vector3.Cross(Vector3.up,heading).normalized;
            for(var distanceStep=0;distanceStep<=5;distanceStep++)
                for(var angleStep=0;angleStep<=4;angleStep++)
                {
                    var rotation=Quaternion.AngleAxis(angleStep*22.5f,axis)*person.Body.rotation;
                    var extent=Mathf.Abs((rotation*Vector3.right).y)*half.x+
                        Mathf.Abs((rotation*Vector3.up).y)*half.y+Mathf.Abs((rotation*Vector3.forward).y)*half.z;
                    var centre=origin+heading*(distanceStep*.25f);
                    centre.y=floorY+extent+.012f;
                    foreach(var hit in Physics.OverlapBox(centre,half,rotation,~0,QueryTriggerInteraction.Ignore))
                        if(hit.attachedRigidbody!=person.Body && hit.attachedRigidbody!=inputCar.Body && hit.bounds.max.y>floorY+.02f)
                        {
                            Event("GETUP_INPUT_SPACE_REJECT person="+person.StableInstanceId+" car="+inputCar.StableInstanceId+
                                " heading="+V(heading)+" distance="+F(distanceStep*.25f)+" tilt="+(angleStep*22.5f)+
                                " blocker="+hit.name+" floorY="+F(floorY)+" boundsMin="+V(hit.bounds.min)+" boundsMax="+V(hit.bounds.max));
                            return false;
                        }
                }
            return true;
        }

        private float nextStandingWitness;
        private void SampleStandingClearanceWitness()
        {
            if (Environment.GetEnvironmentVariable("PB_MOTION_STANDING_WITNESS") != "1" ||
                contactPerson == null || ReactionState(contactPerson) != "Down" || Elapsed < nextStandingWitness) return;
            nextStandingWitness = Elapsed + 1f;
            var reaction = ReactionObject(contactPerson);
            var box = contactPerson.GetComponent<BoxCollider>();
            var body = contactPerson.Body;
            var scale = box.transform.lossyScale;
            var half = Vector3.Scale((Vector3)Get(reaction,"originalBoxSize") * .5f,
                new Vector3(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
            var upright = (Quaternion)Get(reaction,"uprightRotation");
            var supportY = (float)Get(reaction,"supportY");
            var support = Get(reaction,"support") as Collider;
            Event("STANDING_WITNESS source=readonly-current-five-volume-query position="+V(body.position)+
                " support="+support?.name+" supportY="+F(supportY)+" hasGround="+ReadValue(reaction,"HasGroundSupport"));
            for(var step=0;step<=4;step++)
            {
                var rotation=Quaternion.Slerp(body.rotation,upright,step*.25f);
                var extent=Mathf.Abs((rotation*Vector3.right).y)*half.x+
                    Mathf.Abs((rotation*Vector3.up).y)*half.y+Mathf.Abs((rotation*Vector3.forward).y)*half.z;
                var centre=new Vector3(body.worldCenterOfMass.x,supportY+extent+.012f,body.worldCenterOfMass.z);
                var hits=Physics.OverlapBox(centre,Vector3.Max(Vector3.one*.01f,half-Vector3.one*.006f),rotation,~0,QueryTriggerInteraction.Ignore);
                foreach(var hit in hits)
                {
                    var own=(bool)Call(reaction,"Own",hit);
                    var low=(bool)Call(reaction,"IsConfirmedLowSupport",hit);
                    var staticSupport=hit==support && hit.attachedRigidbody==null;
                    var vehicleSupport=hit==support && ReadValue(reaction,"HasVehicleSupport")=="True" && centre.y-extent>=hit.bounds.max.y+.003f;
                    Event("STANDING_WITNESS_HIT step="+step+" centre="+V(centre)+" collider="+hit.name+
                        " instance="+hit.GetInstanceID()+" position="+V(hit.transform.position)+
                        " boundsMin="+V(hit.bounds.min)+" boundsMax="+V(hit.bounds.max)+
                        " own="+own+" low="+low+" staticSupport="+staticSupport+" vehicleSupport="+vehicleSupport+
                        " blocks="+(!own&&!low&&!staticSupport&&!vehicleSupport));
                }
            }
        }

        private void PrepareProductionMenuOnly(LivingTrafficAgent[] source)
        {
            ObservedActors=source;participants=new[]{source.First(a=>a.Role==LivingTrafficRole.Vehicle)};
            session.Resume();session.SetMoveIntentOverride(Vector2.zero);
            session.ResetTurboForValidation();session.SetTurboRequestForValidation(false);
            menuInputs=MotionRepairMenuPauseInputs.Install(gameObject,session,source,
                System.IO.Path.GetDirectoryName(((System.IO.FileStream)trace.BaseStream).Name),
                "pause-reverse",null,label=>Event(label));
            Event("SCOPE=P actual saved production scene, normal motors and frontend pause input; no actor placement or velocity inputs");
        }

        private void ObserveProductionOwnershipRevoked(CaptureLifecycleState next)
        {
            if(!Complete)SampleShapeObservations("OWNERSHIP_REVOKED_CALLBACK");
        }

        private void TickProductionReaction(float t)
        {
            var b=contactPerson.CollectibleBody;
            var state=ReactionState(contactPerson);
            if(state!=priorReaction){Event("REACTION_OBSERVED id="+contactPerson.StableInstanceId+" state="+state);priorReaction=state;}
            if(Scenario=="production-reaction-score")return;
            var wanted=Scenario.EndsWith("-impact",StringComparison.Ordinal)?"Impact":Scenario.EndsWith("-down",StringComparison.Ordinal)||Scenario.EndsWith("-undersize",StringComparison.Ordinal)?"Down":"GettingUp";
            if(Scenario.EndsWith("-undersize",StringComparison.Ordinal) && !compactUndersizeComplete && !productionReactionStarted && (state==wanted || compactUndersizeStarted>=0f))
            {
                if(compactUndersizeStarted<0f){compactUndersizeStarted=t;Event("COMPACT_UNDERSIZE_BEGIN reaction="+state+" originalFit="+b.IsFullyInsideAperture(b.Body.position,.30f));}
                if(t-compactUndersizeStarted<10f)
                {
                    var undersized = t-compactUndersizeStarted<5f;
                    if(t-compactUndersizeStarted>=1f && contactPrimaryCar.gameObject.activeSelf)
                    {
                        contactPrimaryCar.gameObject.SetActive(false);
                        Physics.SyncTransforms();
                        Event("FIXTURE_INPUT impact-car-removed-after-supported-down; standing-volume-must-still-pass-real-obstacles");
                    }
                    session.SetMoveIntentOverride(Vector2.up);
                    session.SetTurboRequestForValidation(undersized);
                    session.SetApertureDiameterForValidation(undersized ? .6f : 8f);
                    session.SetAperturePositionForValidation(new Vector2(b.Body.position.x,b.Body.position.z));
                    Event("PRONE_GATE_HOLD fixture=true phase="+(undersized?"undersized-turbo":"large-no-turbo")+
                        " state="+b.State+" reaction="+state+" shape="+b.HasTemporaryLocomotionShape+
                        " turbo="+session.BoostActive+" radius="+F(session.VisibleOpeningDiameter*.5f)+
                        " captureConstraint="+contactPerson.PersonReaction.CaptureConstraintBlocked+
                        " standingBlocked="+contactPerson.PersonReaction.StandingBlocked+
                        " upDot="+F(Vector3.Dot(b.Body.rotation*Vector3.up,Vector3.up))+" score="+session.ScoreHalfUnits);
                    return;
                }
                wanted=state;
                compactUndersizeComplete=true;
                Event("COMPACT_UNDERSIZE_END state="+b.State+" reaction="+state+" score="+session.ScoreHalfUnits);
            }
            if(!productionReactionStarted && state==wanted)
            {
                productionReactionStarted=true;
                SampleShapeObservations("BEFORE_REAL_APERTURE_INPUT");
                session.SetMoveIntentOverride(Vector2.up);
                session.ResetTurboForValidation(); session.SetTurboRequestForValidation(true);
                session.SetApertureDiameterForValidation(Mathf.Max(8f,b.PlacementClearanceRadius*5f));
                Event("REAL_APERTURE_CAPTURE_REQUEST reaction="+state+" generation="+b.Generation);
            }
            if(productionReactionStarted && !productionReactionRevealing && b.State!=CaptureLifecycleState.Pooled)
            {
                if(b.State==CaptureLifecycleState.Grounded||b.State==CaptureLifecycleState.RimContact)
                {
                    session.SetApertureDiameterForValidation(Mathf.Max(8f,b.PlacementClearanceRadius*5f));
                    session.SetAperturePositionForValidation(new Vector2(b.Body.position.x,b.Body.position.z));
                    session.SetMoveIntentOverride(Vector2.up);
                    session.SetTurboRequestForValidation(true);
                    if(tick%6==0)Event("PHYSICAL_CAPTURE_INPUT activeTurbo="+session.BoostActive+" aperture="+V(session.AperturePosition)+" radius="+F(session.VisibleOpeningDiameter*.5f)+" currentOriginalFit="+b.IsFullyInsideAperture(session.AperturePosition,session.VisibleOpeningDiameter*.5f));
                }
                if(b.State==CaptureLifecycleState.Falling)
                {
                    session.SetMoveIntentOverride(Vector2.zero);
                    session.SetTurboRequestForValidation(false); expirySent=true;
                }
            }
            var captureLabel=b.State+":"+b.Generation;
            if(captureLabel!=observedProductionCapture)
            {
                observedProductionCapture=captureLabel;
                Event("ACTUAL_P_CAPTURE_STATE "+captureLabel+" score="+session.ScoreHalfUnits);
                SampleShapeObservations("OBSERVED_P_CAPTURE_TRANSITION");
            }
            if(b.State==CaptureLifecycleState.Pooled && productionReactionStarted && !productionReactionRevealing)
            {
                productionReactionCaptureCount++;
                var before=session.ScoreHalfUnits;
                try{Call(session,"CommitCollectible",b,Time.fixedTime);Event("DUPLICATE_RETURNED");}
                catch(System.Reflection.TargetInvocationException ex){Event("DUPLICATE_REJECTED "+ex.InnerException?.GetType().Name);}
                Event("DUPLICATE_SCORE_DELTA="+(session.ScoreHalfUnits-before)+" generation="+b.Generation);
                session.SetTurboRequestForValidation(false);
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetAperturePositionForValidation(parkedHole);
                if(productionReactionCaptureCount==1)
                {
                    SampleShapeObservations("BEFORE_NEXT_GENERATION_REVEAL");
                    b.BeginReveal(b.Generation+1,Time.fixedTime,.5f);
                    productionReactionRevealing=true;productionReactionRevealAt=t;
                    SampleShapeObservations("AFTER_NEXT_GENERATION_REVEAL");
                    Event("EXPLICIT_REVEAL_INPUT after first REAL physical capture");
                }
                else productionReactionStarted=false;
            }
            if(productionReactionRevealing)
            {
                b.UpdateRevealVisual(Time.fixedTime);
                if(t>=productionReactionRevealAt+.65f)
                {
                    b.CompleteReveal(Time.fixedTime); productionReactionRevealing=false;
                    SampleShapeObservations("NEXT_GENERATION_GROUNDED");
                    session.SetMoveIntentOverride(Vector2.up);
                    session.ResetTurboForValidation(); session.SetTurboRequestForValidation(true);
                    Event("SECOND_REAL_CAPTURE_REQUEST generation="+b.Generation);
                }
            }
        }
    }
}
#endif
