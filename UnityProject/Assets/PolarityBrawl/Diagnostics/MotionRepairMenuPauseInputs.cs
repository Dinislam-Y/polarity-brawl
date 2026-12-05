#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Input/observation helper for master 088/089. No body, collider, timer or score writes.
    // Keep outside Assets until the Development Lead integrates and compiles it.
    public sealed class MotionRepairMenuPauseInputs : MonoBehaviour
    {
        public bool Complete { get; private set; }
        public string Failure { get; private set; }
        private PolarityArenaSession session;
        private LivingTrafficAgent[] actors;
        private LivingTrafficAgent target;
        private FrontendFlowController flow;
        private StreamWriter raw;
        private string mode;
        private int stage, originalRun, reverseSamples;
        private float installedWall, stageWall, lastReverseFixed = -1f;
        private Action<string> companionObservation;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const BindingFlags Flags = BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;

        public static MotionRepairMenuPauseInputs Install(GameObject host, PolarityArenaSession session,
            LivingTrafficAgent[] actors, string directory, string mode, LivingTrafficAgent target,
            Action<string> companionObservation)
        {
            if (!Application.isPlaying || !MotionRepairIndependentScenarios.MatchesSavedRoster(session, actors))
                throw new InvalidOperationException("P input requires the exact initialized saved 57/9 or 75/18 production roster.");
            if (mode != "pause-reverse" && mode != "home-impact" && mode != "home-down" && mode != "home-gettingup" && mode != "pause-impact" && mode != "pause-down" && mode != "pause-gettingup")
                throw new ArgumentOutOfRangeException(nameof(mode));
            var flow = FrontendFlowController.Active;
            if (mode.StartsWith("home-",StringComparison.Ordinal) &&
                (flow == null || flow.Route != FrontendRoute.Match || flow.CurrentRunId <= 0 || target == null))
                throw new InvalidOperationException("089 needs a real frontend-started Match and the physically hit target; direct session bootstrap is insufficient.");
            var h = host.AddComponent<MotionRepairMenuPauseInputs>();
            h.session=session;h.actors=actors;h.target=target;h.flow=flow;h.mode=mode;
            h.companionObservation=companionObservation;h.installedWall=Time.realtimeSinceStartup;
            h.originalRun=flow != null ? flow.CurrentRunId : -1;
            Directory.CreateDirectory(directory);
            h.raw=new StreamWriter(Path.Combine(directory,"independent-"+mode+"-unscaled.csv"));
            h.raw.WriteLine("sampleKind,frame,wall,fixedTime,timeScale,stage,route,run,sessionState,sessionEnabled,score,id,active,agentEnabled,generation,captureState,reactionState,reactionPhase,reactionElapsed,reactionActiveSeconds,reactionPartner,temporaryShape,bodyX,bodyY,bodyZ,qx,qy,qz,qw,vx,vy,vz,wx,wy,wz,transformX,transformY,transformZ,tqx,tqy,tqz,tqw,boxSizeX,boxSizeY,boxSizeZ,boxCenterX,boxCenterY,boxCenterZ,constraints,recovery,stuckSeconds,recoveryEnds,cooldown,motorX,motorY,motorZ,pairScale,bypassSide");
            session.ScoreCommitted+=h.OnScore;
            h.Observe("INSTALLED_P_EXPLICIT_FRONTEND_INPUT");
            return h;
        }

        private void Update()
        {
            if (Complete || raw == null) return;
            try
            {
                Observe("UNSCALED_UPDATE");
                if (mode == "pause-reverse") TickReverse(); else if(mode.StartsWith("pause-",StringComparison.Ordinal))TickReactionPause();else TickHome();
                if (!Complete && Time.realtimeSinceStartup-installedWall > 180f)
                    Fail("INPUT_NOT_REACHED_WITHIN_180_WALL_SECONDS; no runtime result inferred");
            }
            catch(Exception ex) { Fail(ex.ToString()); }
        }
        private void TickHome()
        {
            var wall=Time.realtimeSinceStartup;
            var wanted=mode.Substring("home-".Length);
            if(stage==0 && string.Equals(target.PersonReaction?.State.ToString(),wanted,StringComparison.OrdinalIgnoreCase))
            {
                Observe("BEFORE_REQUEST_HOME");flow.RequestHomeFromMatch();Observe("AFTER_REQUEST_HOME");
                if(flow.Route!=FrontendRoute.ExitConfirmation)throw new InvalidOperationException("Home request did not reach real confirmation route.");
                stage=1;stageWall=wall;
            }
            else if(stage==1 && wall-stageWall>=.25f)
            {
                Observe("BEFORE_CONFIRM_HOME");flow.ConfirmExitToHome();Observe("AFTER_CONFIRM_HOME");
                if(flow.Route!=FrontendRoute.Home)throw new InvalidOperationException("Confirm did not reach Home.");
                stage=2;stageWall=wall;
            }
            else if(stage==2 && wall-stageWall>=1f)
            {
                Observe("HOME_HELD_ONE_WALL_SECOND");flow.SetSelectedMode(FrontendMatchMode.Solo);
                Observe("BEFORE_BEGIN_SOLO");flow.BeginStartRequest();Observe("AFTER_BEGIN_SOLO");
                stage=3;stageWall=wall;
            }
            else if(stage==3 && flow.Route==FrontendRoute.Match && flow.CurrentRunId!=originalRun)
            { Observe("NEW_MATCH_OBSERVED");stage=4;stageWall=wall; }
            // Observe post-reset traffic long enough for ordinary initial queues and turns.
            else if(stage==4 && wall-stageWall>=30f)Finish();
        }
        private void TickReactionPause()
        {
            var wall=Time.realtimeSinceStartup;
            if(stage==0 && target!=null && string.Equals(target.PersonReaction?.State.ToString(),mode.Substring(6),StringComparison.OrdinalIgnoreCase))
            {
                Observe("BEFORE_REAL_SESSION_PAUSE_REACTION");session.Pause();Observe("AFTER_REAL_SESSION_PAUSE_REACTION");stage=1;stageWall=wall;
            }
            else if(stage==1 && wall-stageWall>=1f)
            {
                Observe("BEFORE_REAL_SESSION_RESUME_REACTION");session.Resume();Observe("AFTER_REAL_SESSION_RESUME_REACTION");stage=2;stageWall=wall;
            }
            else if(stage==2 && wall-stageWall>=5f)Finish();
        }
        private void TickReverse()
        {
            var wall=Time.realtimeSinceStartup;
            if(stage==0 && Time.fixedTime!=lastReverseFixed)
            {
                lastReverseFixed=Time.fixedTime;
                var a=actors.FirstOrDefault(x=>x.Role==LivingTrafficRole.Vehicle && x.isActiveAndEnabled &&
                    Convert.ToBoolean(Read(x,"IsInStuckRecovery"),Inv) &&
                    Vector3.Dot(x.Body.linearVelocity,x.MotionRig.WorldPlanarForward(x.Body.rotation))<-.08f);
                reverseSamples=a!=null && a==target ? reverseSamples+1 : a!=null ? 1 : 0;
                target=a;
                if(reverseSamples>=2)
                {
                    Observe("BEFORE_REAL_SESSION_PAUSE_REVERSE");session.Pause();Observe("AFTER_REAL_SESSION_PAUSE_REVERSE");
                    stage=1;stageWall=wall;
                }
            }
            else if(stage==1 && wall-stageWall>=1f)
            {
                Observe("BEFORE_REAL_SESSION_RESUME");session.Resume();Observe("AFTER_REAL_SESSION_RESUME");
                stage=2;stageWall=wall;
            }
            else if(stage==2 && wall-stageWall>=3f)Finish();
        }
        private void OnScore(RuntimeCollectibleBody b,int halfUnits)
        { Observe("SCORE_EVENT_"+b.StableInstanceId+"_GEN_"+b.Generation+"_HALF_"+halfUnits); }
        private void Observe(string kind)
        {
            if(raw==null)return;
            companionObservation?.Invoke(kind);
            foreach(var a in actors)
            {
                var b=a.Body;var c=a.CollectibleBody;var p=a.PersonReaction;var box=a.GetComponent<BoxCollider>();
                var q=b.rotation;var t=a.transform;var tq=t.rotation;
                raw.WriteLine(string.Join(",",new[]{kind,Time.frameCount.ToString(),F(Time.realtimeSinceStartup),F(Time.fixedTime),F(Time.timeScale),stage.ToString(),
                    flow!=null?flow.Route.ToString():"NONE",flow!=null?flow.CurrentRunId.ToString():"NONE",session.PresentationState.ToString(),B(session.enabled),session.ScoreHalfUnits.ToString(),
                    a.StableInstanceId,B(a.gameObject.activeInHierarchy),B(a.enabled),c.Generation.ToString(),c.State.ToString(),p!=null?p.State.ToString():"NONE",
                    p!=null?F(p.Phase):"NONE",p!=null?F(p.StateElapsedSeconds):"NONE",p!=null?F(p.ActiveSeconds):"NONE",p!=null?p.PartnerId.ToString():"NONE",B(c.HasTemporaryLocomotionShape),
                    V(b.position),Q(q),V(b.linearVelocity),V(b.angularVelocity),V(t.position),Q(tq),V(box.size),V(box.center),((int)b.constraints).ToString(),
                    R(a,"IsInStuckRecovery"),R(a,"stuckDemandSeconds"),R(a,"recoveryEndsAt"),R(a,"recoveryCooldownUntil"),RV(a,"targetPlanarVelocity"),CoordinatorEntry("pairSpeedScale",a.CoordinatorOrder),CoordinatorEntry("bypassSides",a.CoordinatorOrder)}));
            }
        }
        private string CoordinatorEntry(string name,int index)
        {
            var values=Read(session.LivingTrafficCoordinator,name) as Array;
            return values!=null && index>=0 && index<values.Length ? Convert.ToString(values.GetValue(index),Inv) : "MISSING";
        }
        private static object Read(object o,string name)=>o.GetType().GetProperty(name,Flags)?.GetValue(o) ?? o.GetType().GetField(name,Flags)?.GetValue(o);
        private static string R(object o,string name){var v=Read(o,name);return v is IFormattable f?f.ToString(null,Inv):v?.ToString()??"MISSING";}
        private static string RV(object o,string name)=>Read(o,name) is Vector3 v?V(v):"MISSING,MISSING,MISSING";
        private static string F(float v)=>v.ToString("R",Inv);
        private static string V(Vector3 v)=>F(v.x)+","+F(v.y)+","+F(v.z);
        private static string Q(Quaternion q)=>F(q.x)+","+F(q.y)+","+F(q.z)+","+F(q.w);
        private static string B(bool v)=>v?"1":"0";
        private void Finish(){Observe("INPUT_SEQUENCE_COMPLETE_REQUIRES_QA_INTERPRETATION");Complete=true;Close();}
        private void Fail(string message){Failure=message;companionObservation?.Invoke("INPUT_FAILURE "+message);Complete=true;Close();}
        private void Close(){if(session!=null)session.ScoreCommitted-=OnScore;raw?.Flush();raw?.Dispose();raw=null;}
        private void OnDestroy(){Close();}
    }
}
#endif
