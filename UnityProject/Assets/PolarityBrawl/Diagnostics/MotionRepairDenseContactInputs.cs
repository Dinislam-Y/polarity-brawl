#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // One I scenario: nine REAL humans and nine saved cars share ordinary PhysX and
    // the actual Coordinator. No request/assignment of reaction state or timers.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private LivingTrafficAgent[] densePeople,denseCars;
        private readonly bool[] denseContactSeen=new bool[9];
        private bool denseCarsIntroduced;
        private int denseMaximumActive,denseActiveFixedTicks;
        private StreamWriter denseInputTrace;

        private void PrepareDenseNineContact(LivingTrafficAgent[] cars)
        {
            densePeople=ObservedActors.Where(a=>a.Role==LivingTrafficRole.Person).OrderBy(a=>a.CoordinatorOrder).Take(9).ToArray();
            denseCars=cars.Take(9).ToArray();
            if(densePeople.Length!=9 || denseCars.Length!=9)throw new InvalidOperationException("Dense input requires all nine saved people and nine unique saved cars.");
            participants=densePeople.Concat(denseCars).ToArray();
            for(var i=0;i<9;i++)
            {
                Place(densePeople[i],new Vector3(-40+(i%3)*40,0,-40+(i/3)*40),0f);
                // Cars have not entered the physical fixture yet. Their first active
                // pose/velocity input is delayed to 1.5 s, after ordinary warmup ticks.
                denseCars[i].gameObject.SetActive(false);
            }
            denseInputTrace=new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name),"dense-nine-contact-input.csv"));
            denseInputTrace.WriteLine("time,tick,activePeople,maximumActive,activeReactionTicks,id,reactionState,phase,expectedCarId,actualExpectedPairContact,closingSpeed,x,y,z,vx,vy,vz");
            Event("DENSE_INPUT warmup1.5s_then_nine_oneTime_realCar_spawns; all9people_have_realCoordinator_from_start; initial_spacing40m");
        }
        private void TickDenseNineContact(float t)
        {
            if(denseCarsIntroduced || t<1.5f)return;
            denseCarsIntroduced=true;
            for(var i=0;i<9;i++)
            {
                var person=densePeople[i];var car=denseCars[i];
                var direction=person.MotionRig.WorldPlanarForward(person.Body.rotation).normalized;
                var yaw=Vector3.SignedAngle(Vector3.forward,direction,Vector3.up);
                // First and only active actor setup. Final orientation precedes
                // support calculation, and all current neighbours are checked.
                var relative=person.Body.position-origin;relative.y=0f;
                Place(car,relative,yaw);
                CentreSpawnedCar(car,RemainingCentre(person)-direction*
                    (RemainingHalf(person,direction)+RemainingHalf(car,direction)+.025f));
                Physics.SyncTransforms();RemainingAssertNoPenetration(car.GetComponent<BoxCollider>(),"DENSE_FIRST_CAR_SPAWN");
                car.Body.linearVelocity=direction*5f;
                Event("DENSE_ACTUAL_CAR_INPUT human="+person.StableInstanceId+" car="+car.StableInstanceId+
                    " position="+V(car.Body.position)+" initialVelocity="+V(car.Body.linearVelocity)+" surfaceGap=0.025; noBodyWritesAfterThisInput");
            }
        }
        private void ObserveDenseNineContact(LivingTrafficAgent a,Collision c)
        {
            if(densePeople==null)return;
            for(var i=0;i<9;i++)
                if(a==densePeople[i] && c.rigidbody==denseCars[i].Body)
                {denseContactSeen[i]=true;Event("DENSE_REAL_EXPECTED_PAIR_CONTACT human="+a.StableInstanceId+" car="+denseCars[i].StableInstanceId+" relative="+V(c.relativeVelocity));}
        }
        private void SampleDenseNineContact()
        {
            if(denseInputTrace==null)return;
            var active=0;
            for(var i=0;i<9;i++)if(densePeople[i].PersonReaction?.IsActive==true)active++;
            denseMaximumActive=Mathf.Max(denseMaximumActive,active);if(active>0)denseActiveFixedTicks++;
            for(var i=0;i<9;i++)
            {
                var a=densePeople[i];var r=a.PersonReaction;
                denseInputTrace.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),active.ToString(),denseMaximumActive.ToString(),denseActiveFixedTicks.ToString(),
                    a.StableInstanceId,r.State.ToString(),F(r.Phase),denseCars[i].StableInstanceId,B(denseContactSeen[i]),F(r.ClosingSpeed),V(a.Body.position),V(a.Body.linearVelocity)}));
            }
        }
        private void CompleteDenseNineContact()
        {
            if(denseInputTrace==null)return;
            var contactCount=denseContactSeen.Count(x=>x);
            Event("DENSE_INPUT_COUNTS actualExpectedPairs="+contactCount+" maxSimultaneousActive="+denseMaximumActive+" ticksWithAnyActiveReaction="+denseActiveFixedTicks);
            if(contactCount!=9 || denseMaximumActive!=9)Event("INPUT_NOT_REACHED all_nine_actual_contacts_and_simultaneous_active_reactions");
            CloseDenseNineContact();
        }
        private void CloseDenseNineContact(){denseInputTrace?.Flush();denseInputTrace?.Dispose();denseInputTrace=null;}
    }
}
#endif
