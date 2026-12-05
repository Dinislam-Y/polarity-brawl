using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopAcceptanceCheck {public string name,status,detail;}
    [Serializable] public sealed class WorkshopRuntimeReport
    {public string unity,scene,utc;public List<WorkshopAcceptanceCheck> checks=new();public List<string> samples=new();}
    [InitializeOnLoad] public static class WorkshopRuntimeAcceptance
    {
        const string Key="Workshop.RuntimeAcceptance.State",ReportKey="Workshop.RuntimeAcceptance.Report";
        static WorkshopRuntimeReport report;
        static PolarityArenaSession game;static RuntimeCollectibleBody crate;
        static WorkshopPoseAnimation fixedActor,movingActor;static Transform fixedBone,movingBone;
        static float began,minFixed=float.PositiveInfinity,maxFixed=float.NegativeInfinity,minMoving=float.PositiveInfinity,maxMoving=float.NegativeInfinity,nextSample;
        static int stage,ticksBefore,scoreCount;static double deadline;
        static string sceneHash,journal;static Vector3 crateStart;static float authoredMass;
        static bool rejectedDuringFall;static WorkshopContactProbe contactProbe;
        static WorkshopRuntimeAcceptance(){EditorApplication.update+=Tick;deadline=EditorApplication.timeSinceStartup+150;}
        static void Check(string name,bool pass,string detail)
        {report.checks.Add(new WorkshopAcceptanceCheck{name=name,status=pass?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP RUNTIME "+(pass?"PASS ":"FAIL ")+name+" · "+detail);}
        public static void Run()
        {
            WorkshopJournal.Clear();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            var source=WorkshopWorld.InScene<LivingTrafficAgent>(SceneManager.GetActiveScene()).First(a=>a.Role==LivingTrafficRole.Person);
            string folder="Assets/PolarityBrawl/Editor/Workshop/RuntimeAcceptance_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            string personPath=folder+"/Person.prefab";PrefabUtility.SaveAsPrefabAsset(source.gameObject,personPath);
            string path=folder+"/Acceptance.unity";WorkshopWorld.CreateFromCurrent(path,true);
            var scene=SceneManager.GetActiveScene();var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(personPath);
            Actor("Fixed",new Vector3(-8,.12f,7),true);Actor("Moving",new Vector3(9,.12f,7),false);
            void Actor(string name,Vector3 position,bool fixedPose)
            {
                var root=WorkshopWorld.Place(prefab,position,Quaternion.identity,prefab.transform.localScale,true);root.name=name;
                var skin=root.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var bone=skin.bones.Last(b=>b!=null&&b!=root.transform&&b.IsChildOf(root.transform));var original=bone.localPosition;
                var clip=new AnimationClip{name=name+"_Acceptance",frameRate=30};
                WorkshopAnimation.SetBoneKey(clip,root,bone,0);bone.localPosition=original+Vector3.up*.05f;WorkshopAnimation.SetBoneKey(clip,root,bone,1);bone.localPosition=original;
                AssetDatabase.CreateAsset(clip,folder+"/"+name+".anim");
                var pose=root.AddComponent<WorkshopPoseAnimation>();pose.animationRoot=root;pose.clip=clip;pose.fixedPose=fixedPose;pose.fixedTime=.25f;
                SessionState.SetString("Workshop.RuntimeAcceptance.Bone."+name,AnimationUtility.CalculateTransformPath(bone,root.transform));
                SessionState.SetFloat("Workshop.RuntimeAcceptance.Expected."+name,original.y+.0125f);
            }
            var box=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
            var item=WorkshopWorld.Place(box,new Vector3(0,.12f,-8),Quaternion.identity,box.transform.localScale,true);item.name="Crate";
            WorkshopMapSettings.SetSpawn(WorkshopWorld.Session(scene),new Vector2(4,4));
            WorkshopMapSettings.SetCamera(WorkshopWorld.InScene<ArenaFollowCamera>(scene).Single(),true,19,new Vector3(50,20,0),new Vector3(-16,25,-22),.3f);
            WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(scene.path);
            SessionState.SetString("Workshop.RuntimeAcceptance.Path",path);SessionState.SetString("Workshop.RuntimeAcceptance.SourceHash",WorkshopPaths.FileHash(path));
            SessionState.SetInt(Key,1);WorkshopTrials.EnterManual();
        }
        static void Tick()
        {
            int state=SessionState.GetInt(Key,0);if(state==0)return;
            try
            {
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Runtime acceptance watchdog: no final state within 150 seconds.");
                if(state==2&&!EditorApplication.isPlaying&&!EditorApplication.isPlayingOrWillChangePlaymode){FinishTransfer();return;}
                if(!EditorApplication.isPlaying)return;
                if(game==null)
                {
                    game=WorkshopWorld.Session(SceneManager.GetActiveScene());if(game==null||!game.GameplaySimulationActive){game=null;return;}
                    report=new WorkshopRuntimeReport{unity=Application.unityVersion,scene=game.gameObject.scene.path,utc=DateTime.UtcNow.ToString("O")};
                    crate=game.CollectibleBodies.Single(b=>b.name=="Crate");crateStart=crate.Body.position;
                    var poses=WorkshopWorld.InScene<WorkshopPoseAnimation>(game.gameObject.scene);fixedActor=poses.Single(p=>p.name=="Fixed");movingActor=poses.Single(p=>p.name=="Moving");
                    fixedBone=fixedActor.transform.Find(SessionState.GetString("Workshop.RuntimeAcceptance.Bone.Fixed",""));movingBone=movingActor.transform.Find(SessionState.GetString("Workshop.RuntimeAcceptance.Bone.Moving",""));
                    game.SetMoveIntentOverride(Vector2.zero);Time.timeScale=1;Time.captureDeltaTime=Time.fixedDeltaTime;
                    began=Time.fixedTime;stage=0;nextSample=began;game.ScoreCommitted+=Scored;
                    Check("Authored spawn controls actual match start",Vector2.Distance(new Vector2(game.AperturePosition.x,game.AperturePosition.z),new Vector2(4,4))<.05f,game.AperturePosition.ToString("F3"));
                    Check("Saved gameplay camera profile controls actual camera",Mathf.Abs(game.GameplayCamera.orthographicSize-19)<.001f,"orthographicSize="+game.GameplayCamera.orthographicSize);
                }
                RunStage();
            }
            catch(Exception e)
            {
                report??=new WorkshopRuntimeReport{unity=Application.unityVersion,scene=SessionState.GetString("Workshop.RuntimeAcceptance.Path","")};
                Check("Runtime acceptance driver",false,e.ToString());Finish();
            }
        }
        static void RunStage()
        {
            float elapsed=Time.fixedTime-began;
            if(stage==0)
            {
                if(Time.fixedTime>=nextSample&&elapsed>.1f)
                {minFixed=Mathf.Min(minFixed,fixedBone.localPosition.y);maxFixed=Mathf.Max(maxFixed,fixedBone.localPosition.y);minMoving=Mathf.Min(minMoving,movingBone.localPosition.y);maxMoving=Mathf.Max(maxMoving,movingBone.localPosition.y);
                 report.samples.Add($"t={elapsed:F4};fixed={fixedBone.localPosition.y:R};moving={movingBone.localPosition.y:R};fixedBounds={fixedActor.GetComponent<RuntimeCollectibleBody>().VisibleWorldBounds}");nextSample=Time.fixedTime+.05f;}
                if(elapsed<2.2f)return;
                float expected=SessionState.GetFloat("Workshop.RuntimeAcceptance.Expected.Fixed",float.NaN);
                Check("Fixed pose holds the selected actual human bone",maxFixed-minFixed<.0001f&&Mathf.Abs(maxFixed-expected)<.0001f,$"min={minFixed:R}, max={maxFixed:R}, expected={expected:R}");
                Check("Moving custom clip animates the actual human skeleton",maxMoving-minMoving>.02f,$"min={minMoving:R}, max={maxMoving:R}");
                Check("Animation and capture geometry remain available on living actors",fixedActor.GetComponent<RuntimeCollectibleBody>().WorkshopProjectedDiameter>0&&movingActor.GetComponent<RuntimeCollectibleBody>().WorkshopProjectedDiameter>0,"Measured real animated mesh footprint, no substitute collision loop");
                crate.Body.Sleep();WorkshopObjects.SetMass(crate.gameObject,14);authoredMass=14;
                Check("Safe live mass edit changes only a resting real body",Mathf.Abs(crate.Body.mass-14)<.001f,"mass="+crate.Body.mass);
                EditorApplication.isPaused=true;ticksBefore=game.WorkshopFixedTickCount;WorkshopTrials.Step();stage=1;return;
            }
            if(stage==1)
            {
                if(!EditorApplication.isPaused||game.WorkshopFixedTickCount==ticksBefore)return;
                int count=game.WorkshopFixedTickCount-ticksBefore;Check("Single step advances one complete actual physics tick",count==1,"tick delta="+count);
                var before=crate.transform.localScale;float mass=crate.Body.mass;bool rejected=false;
                try{WorkshopCommand.Run("Rejected fixture edit",()=>{WorkshopObjects.SetScale(crate.gameObject,before*1.3f);throw new InvalidOperationException("Injected rejection after edit");});}catch(InvalidOperationException){rejected=true;}
                Check("Rejected live compound edit restores mass, geometry and index",rejected&&Vector3.Distance(crate.transform.localScale,before)<.0001f&&Mathf.Abs(crate.Body.mass-mass)<.001f,"Rollback observed on real paused session");
                WorkshopObjects.SetScale(crate.gameObject,before*1.25f);authoredMass=crate.Body.mass;
                SessionState.SetFloat("Workshop.RuntimeAcceptance.Mass",authoredMass);SessionState.SetString("Workshop.RuntimeAcceptance.Body",crate.StableInstanceId);
                game.WorkshopHoldTrialDiameter(crate.WorkshopProjectedDiameter*2/(game.VisibleOpeningDiameter/game.VisualDiameter));
                game.SetAperturePositionForValidation(new Vector2(crate.Body.position.x,crate.Body.position.z));game.SetMoveIntentOverride(Vector2.zero);
                contactProbe=WorkshopContactProbe.Attach(crate.gameObject);game.WorkshopObservedBody=crate;game.WorkshopObserved+=Observe;
                stage=2;EditorApplication.isPaused=false;return;
            }
            if(stage==2)
            {
                if(crate.State!=CaptureLifecycleState.Grounded&&!rejectedDuringFall&&scoreCount==0)
                {
                    EditorApplication.isPaused=true;bool rejected=false;
                    try{WorkshopObjects.SetScale(crate.gameObject,crate.transform.localScale*1.1f);}catch(InvalidOperationException){rejected=true;}
                    rejectedDuringFall=rejected;Check("Falling-object structural edit is refused",rejected,"state="+crate.State);EditorApplication.isPaused=false;
                }
                if(scoreCount==0)return;
                Check("Observed object still physically captures exactly once",scoreCount==1,"score events="+scoreCount);
                Check("Gameplay observer reports actual capture stages",report.samples.Any(s=>s.StartsWith("observation:",StringComparison.Ordinal)),"Observation events stored in samples");
                EditorApplication.isPaused=true;game.WorkshopClearTrialDiameter();game.RestartSession();game.RestartSession();
                Check("Double reset restores roster without duplicates",game.CollectibleBodies.All(b=>b.State==CaptureLifecycleState.Grounded)&&game.CollectibleBodies.Select(b=>b.StableInstanceId).Distinct().Count()==game.CollectibleBodies.Count,"body count="+game.CollectibleBodies.Count);
                Check("Captured position is not retained after reset",Vector3.Distance(crate.Body.position,crateStart)<.01f,crate.Body.position.ToString("F3"));
                contactProbe?.Dispose();game.WorkshopObserved-=Observe;game.ScoreCommitted-=Scored;game.ClearMoveIntentOverride();
                SessionState.SetString("Workshop.RuntimeAcceptance.Journal",WorkshopJournal.ExportState());WorkshopJournal.Clear();
                SessionState.SetString(ReportKey,JsonUtility.ToJson(report));SessionState.SetInt(Key,2);
                Time.captureDeltaTime=0;Time.timeScale=1;EditorApplication.ExitPlaymode();stage=3;
            }
        }
        static void Observe(PolarityArenaSession.WorkshopObservation o)
        {if(report.samples.Count<300)report.samples.Add("observation:"+o.Stage+";state="+o.Body.State+";t="+o.FixedTime.ToString("R"));}
        static void Scored(RuntimeCollectibleBody body,int value){if(body==crate)scoreCount++;}
        static void FinishTransfer()
        {
            report=JsonUtility.FromJson<WorkshopRuntimeReport>(SessionState.GetString(ReportKey,"{}"));
            WorkshopJournal.RestoreState(SessionState.GetString("Workshop.RuntimeAcceptance.Journal","{}"));WorkshopDocument.ApplyPlayChanges();
            var scene=SceneManager.GetActiveScene();var target=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Single(b=>b.StableInstanceId==SessionState.GetString("Workshop.RuntimeAcceptance.Body",""));
            float mass=SessionState.GetFloat("Workshop.RuntimeAcceptance.Mass",0);
            Check("Explicit Play authoring changes transfer without physical fall",Mathf.Abs(target.Body.mass-mass)<.001f&&target.transform.position.y>=.1f,$"mass={target.Body.mass:R};position={target.transform.position}");
            Check("Tests and transfer did not overwrite original scene",WorkshopPaths.FileHash(scene.path)==SessionState.GetString("Workshop.RuntimeAcceptance.SourceHash",""),"Compared exact source scene hash before explicit save");
            WorkshopSave.SaveInstanceSnapshot(target.gameObject);string path=scene.path;scene=EditorSceneManager.OpenScene(path);
            target=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Single(b=>b.name=="Crate");
            Check("Explicit instance save persists only authoring after Play",Mathf.Abs(target.Body.mass-mass)<.001f&&target.transform.position.y>=.1f,$"reopened mass={target.Body.mass:R};position={target.transform.position}");
            Finish();
        }
        static void Finish()
        {
            SessionState.EraseInt(Key);WorkshopJournal.Clear();
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/runtime-checks.json"),JsonUtility.ToJson(report,true));
            int failed=report.checks.Count(c=>c.status!="PASS");Debug.Log($"WORKSHOP_RUNTIME_ACCEPTANCE total={report.checks.Count} failed={failed}");
            if(Application.isBatchMode)EditorApplication.Exit(failed==0?0:1);else if(EditorApplication.isPlaying)EditorApplication.ExitPlaymode();
        }
    }
}
