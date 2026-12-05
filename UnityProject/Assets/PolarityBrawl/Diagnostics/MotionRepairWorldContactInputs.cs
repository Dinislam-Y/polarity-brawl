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
    // Explicit contact input on original saved world objects; observations never imply PASS.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private bool IsProductionWorldContact => Scenario.StartsWith("production-world-",StringComparison.Ordinal);
        private RuntimeCollectibleBody worldContactTarget;
        private StreamWriter worldContactTrace;
        private void PrepareProductionWorldContact(LivingTrafficAgent[] source)
        {
            ObservedActors=source;
            var directory=Path.GetDirectoryName(((FileStream)trace.BaseStream).Name);
            using(var roster=new StreamWriter(Path.Combine(directory,"original-world-roster.csv")))
            {
                roster.WriteLine("id,mobility,capturePolicy,mass,state,sizeX,sizeY,sizeZ,ownedColliders,living");
                foreach(var b in session.CollectibleBodies)
                    roster.WriteLine(string.Join(",",new[]{b.StableInstanceId,b.Mobility.ToString(),b.CapturePolicy.ToString(),F(b.Body.mass),b.State.ToString(),V(b.WorldBounds.size),b.GetComponentsInChildren<Collider>(true).Count(c=>c.attachedRigidbody==b.Body).ToString(),B(b.GetComponent<LivingTrafficAgent>()!=null)}));
            }
            var targets=Scenario=="production-world-ferris" ?
                session.CollectibleBodies.Where(b=>b.StableInstanceId=="hub-ferris-wheel-centre").ToArray() :
                session.CollectibleBodies.Where(b=>b.State==CaptureLifecycleState.Grounded && !b.IsAnchoredWhileGrounded &&
                    !b.Body.isKinematic && b.GetComponent<LivingTrafficAgent>()==null && b.WorldBounds.size.y<=.5f &&
                    b.WorldBounds.size.x<=1f && b.WorldBounds.size.z<=1f).OrderBy(b=>b.StableInstanceId).ToArray();
            foreach(var target in targets)
            {
                if(Scenario!="production-world-ferris" && Vector3.Distance(target.Body.position,session.AperturePosition)<8f)continue;
                foreach(var car in source.Where(a=>a.Role==LivingTrafficRole.Vehicle && a.isActiveAndEnabled && a.CollectibleBody.State==CaptureLifecycleState.Grounded && !a.Body.isKinematic).OrderBy(LongHalf))
                {
                    if(Scenario!="production-world-ferris" && target.Body.mass>car.Body.mass*.30f)continue;
                    var targetShapes=target.GetComponentsInChildren<Collider>(true).Where(c=>c.attachedRigidbody==target.Body&&c.enabled).OrderBy(c=>c.bounds.min.y).ToArray();
                    if(targetShapes.Length==0)continue;
                    var targetBounds=targetShapes[0].bounds;
                    foreach(var part in targetShapes.Skip(1))targetBounds.Encapsulate(part.bounds);
                    var carBox=car.GetComponent<BoxCollider>();var carHalf=Vector3.Scale(carBox.size,carBox.transform.lossyScale)*.5f;
                    var floorY=carBox.bounds.min.y;
                    foreach(var yaw in new[]{0f,90f,180f,270f,45f,135f,225f,315f})
                    {
                        var heading=Quaternion.AngleAxis(yaw,Vector3.up)*Vector3.forward;
                        var rotation=Quaternion.AngleAxis(yaw+Vector3.SignedAngle(car.MotionRig.WorldPlanarForward(Quaternion.identity),Vector3.forward,Vector3.up),Vector3.up);
                        // Begin outside the complete compound target, not one support
                        // leg whose sibling collider can already overlap the input car.
                        var centre=targetBounds.center;
                        var targetSupport=Mathf.Abs(heading.x)*targetBounds.extents.x+
                            Mathf.Abs(heading.y)*targetBounds.extents.y+Mathf.Abs(heading.z)*targetBounds.extents.z;
                        var carSupport=Mathf.Abs(Vector3.Dot(heading,rotation*Vector3.right)*carHalf.x)+Mathf.Abs(Vector3.Dot(heading,rotation*Vector3.forward)*carHalf.z);
                        var desiredCentre=centre-heading*(targetSupport+carSupport+.025f);
                        desiredCentre.y=floorY+carHalf.y+.005f;
                        // Find the first true full-body hit from that conservative
                        // outside pose. A compound AABB is setup only, never proof of
                        // contact with the real Ferris geometry.
                        var first=Physics.BoxCastAll(desiredCentre,carHalf,heading,rotation,
                            targetBounds.size.magnitude+carSupport,~0,QueryTriggerInteraction.Ignore)
                            .Where(h=>h.collider.attachedRigidbody!=car.Body && h.collider.bounds.max.y>floorY+.025f)
                            .OrderBy(h=>h.distance).FirstOrDefault();
                        if(first.collider==null || first.collider.attachedRigidbody!=target.Body)continue;
                        desiredCentre+=heading*Mathf.Max(0f,first.distance-.025f);
                        var position=desiredCentre-rotation*Vector3.Scale(carBox.center,carBox.transform.lossyScale);
                        var valid=true;
                        foreach(var other in Physics.OverlapBox(desiredCentre,carHalf,rotation,~0,QueryTriggerInteraction.Ignore))
                        {
                            if(other.attachedRigidbody==car.Body || other.bounds.max.y<=floorY+.025f)continue;
                            if(Physics.ComputePenetration(carBox,position,rotation,other,other.transform.position,other.transform.rotation,out _,out var depth)&&depth>.005f){valid=false;break;}
                        }
                        if(!valid)continue;
                        car.ResetRuntimeState();car.Body.position=position;car.Body.rotation=rotation;
                        car.transform.SetPositionAndRotation(position,rotation);car.Body.linearVelocity=heading*3f;car.Body.angularVelocity=Vector3.zero;
                        contactPrimaryCar=car;worldContactTarget=target;break;
                    }
                    if(worldContactTarget!=null)break;
                }
                if(worldContactTarget!=null)break;
            }
            if(worldContactTarget==null)throw new InvalidOperationException("No original world target and measured non-overlapping car input fits; required runtime contact is blocked, not passed.");
            participants=new[]{contactPrimaryCar};
            session.Resume();session.SetMoveIntentOverride(Vector2.zero);session.ResetTurboForValidation();session.SetTurboRequestForValidation(false);
            session.ScoreCommitted+=OnScore;Duration=8f;
            BeginContactObservations();
            foreach(var a in participants){var recorder=a.gameObject.AddComponent<MotionRepairIndependentContacts>();recorder.Driver=this;recorder.Actor=a;}
            var observer=worldContactTarget.gameObject.AddComponent<MotionRepairWorldTargetContacts>();observer.Driver=this;
            worldContactTrace=new StreamWriter(Path.Combine(directory,"world-contact-target.csv"));
            worldContactTrace.WriteLine("time,tick,id,generation,state,mobility,mass,kinematic,constraints,x,y,z,qx,qy,qz,qw,vx,vy,vz,wx,wy,wz,sizeX,sizeY,sizeZ,centerX,centerY,centerZ,visibleX,visibleY,visibleZ,holeX,holeY,holeZ,radius,turbo,score");
            Physics.SyncTransforms();LogSpawnOverlap(contactPrimaryCar.GetComponent<BoxCollider>());
            Event("SCOPE=I+P original saved world target and active session; one-time original car pose/velocity input; all further motion uses ordinary physics/coordinator. No target pose/constraints changes.");
            Event("ORIGINAL_TARGET id="+worldContactTarget.StableInstanceId+" mobility="+worldContactTarget.Mobility+" targetMass="+F(worldContactTarget.Body.mass)+" carMass="+F(contactPrimaryCar.Body.mass)+" velocity="+V(contactPrimaryCar.Body.linearVelocity));
        }
        private void TickProductionWorldContact()
        {
            var c=worldContactTarget;var b=c.Body;var q=b.rotation;var box=c.WorldBounds;
            worldContactTrace.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),c.StableInstanceId,c.Generation.ToString(),c.State.ToString(),c.Mobility.ToString(),F(b.mass),B(b.isKinematic),((int)b.constraints).ToString(),V(b.position),F(q.x),F(q.y),F(q.z),F(q.w),V(b.linearVelocity),V(b.angularVelocity),V(box.size),V(box.center),V(c.transform.position),V(session.AperturePosition),F(session.VisibleOpeningDiameter*.5f),B(session.BoostActive),session.ScoreHalfUnits.ToString()}));
        }
        public void WorldTargetContact(Collision c)
        {
            if(Complete)return;
            Event("WORLD_TARGET_RAW_CONTACT target="+worldContactTarget.StableInstanceId+" other="+c.collider.name+" impulse="+V(c.impulse)+" relative="+V(c.relativeVelocity));
            for(int i=0;i<c.contactCount;i++){var p=c.GetContact(i);Event("WORLD_TARGET_POINT p="+V(p.point)+" normal="+V(p.normal)+" separation="+F(p.separation));}
        }
        private void CloseWorldContactObservations(){worldContactTrace?.Flush();worldContactTrace?.Dispose();worldContactTrace=null;}
    }
    public sealed class MotionRepairWorldTargetContacts:MonoBehaviour
    {
        public MotionRepairIndependentScenarios Driver;
        private void OnCollisionEnter(Collision c)=>Driver?.WorldTargetContact(c);
        private void OnCollisionStay(Collision c)=>Driver?.WorldTargetContact(c);
    }
}
#endif
