using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [InitializeOnLoad] public static class WorkshopReplayAcceptance
    {
        const string Key="Workshop.ReplayAcceptance.Phase",Data="Workshop.ReplayAcceptance.Data";
        static WorkshopRuntimeReport report;static double deadline;static bool busy;
        static WorkshopReplayAcceptance(){EditorApplication.update+=Tick;deadline=EditorApplication.timeSinceStartup+240;}
        static void Check(string name,bool value,string detail)
        {report.checks.Add(new WorkshopAcceptanceCheck{name=name,status=value?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP REPLAY "+(value?"PASS ":"FAIL ")+name+" · "+detail);}
        public static void Run()
        {
            WorkshopJournal.Clear();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            string folder="Assets/PolarityBrawl/Editor/Workshop/ReplayAcceptance_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            string path=folder+"/Batch.unity";WorkshopWorld.CreateFromCurrent(path,true);var scene=SceneManager.GetActiveScene();
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
            var a=WorkshopWorld.Place(prefab,new Vector3(0,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);a.name="BatchA";
            var b=WorkshopWorld.Place(prefab,new Vector3(6,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);b.name="BatchB";
            WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(path);
            report=new WorkshopRuntimeReport{unity=Application.unityVersion,scene=path,utc=DateTime.UtcNow.ToString("O")};
            SessionState.SetString("Workshop.ReplayAcceptance.Scene",path);SessionState.SetString(Data,JsonUtility.ToJson(report));
            SessionState.SetInt(Key,1);WorkshopTrials.StartMany(new[]{a,b},true,true);
        }
        static void Option(string name,object value)
        {
            var field=typeof(WorkshopTrials).GetField(name,BindingFlags.Static|BindingFlags.NonPublic);
            if(field==null)throw new MissingFieldException(name);field.SetValue(null,value);
        }
        static RuntimeCollectibleBody Target()=>WorkshopWorld.InScene<RuntimeCollectibleBody>(SceneManager.GetActiveScene()).First(b=>b.name=="BatchA");
        static bool Complete=>EditorApplication.isPlaying&&!WorkshopTrials.Running&&WorkshopTrials.Results.Count>0;
        static void ExitTo(int state)
        {
            SessionState.SetString(Data,JsonUtility.ToJson(report));SessionState.SetInt(Key,state);WorkshopJournal.Clear();EditorApplication.ExitPlaymode();
        }
        static void Tick()
        {
            int phase=SessionState.GetInt(Key,0);if(phase==0||busy)return;
            busy=true;
            try
            {
                report??=JsonUtility.FromJson<WorkshopRuntimeReport>(SessionState.GetString(Data,"{}"));
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("Replay acceptance did not complete within 240 seconds.");
                if(phase==1&&Complete)
                {
                    var results=WorkshopTrials.Results.ToArray();
                    Check("Selected-object batch executes every selected scenario",results.Length==12&&results.All(r=>r.status=="PASS")&&results.Select(r=>r.bodyId).Distinct().Count()==2,
                        string.Join(";",results.Select(r=>r.bodyId+" / "+r.scenario+" / "+r.status+" / "+r.ticks)));
                    Check("Isolation never replaces the real fixed-step simulation",results.All(r=>r.ticks>0&&r.isolated),"All results contain actual ticks and the isolation flag");
                    SessionState.SetString("Workshop.ReplayAcceptance.First",JsonUtility.ToJson(results.First(r=>r.expected=="CAPTURE_ONCE")));
                    ExitTo(2);return;
                }
                if(phase==2&&!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetInt(Key,3);var target=Target();WorkshopObjects.SetScale(target.gameObject,target.transform.localScale*1.2f);
                    WorkshopDocument.SaveSceneSnapshot(SceneManager.GetActiveScene());
                    var previous=JsonUtility.FromJson<WorkshopTrialResult>(SessionState.GetString("Workshop.ReplayAcceptance.First","{}"));
                    Check("Editing the tested map invalidates an old PASS",WorkshopTrials.IsStale(previous),"Changed saved authoring scale before replay");
                    WorkshopTrials.Replay(previous);return;
                }
                if(phase==3&&Complete)
                {
                    var before=JsonUtility.FromJson<WorkshopTrialResult>(SessionState.GetString("Workshop.ReplayAcceptance.First","{}"));var after=WorkshopTrials.Results.Last();
                    Check("Saved replay restores old inputs rather than using changed map",after.status==before.status&&Mathf.Abs(after.openingDiameter-before.openingDiameter)<.0001f&&
                        Vector3.Distance(after.initialBodyPosition,before.initialBodyPosition)<.0001f&&Vector3.Distance(after.initialHolePosition,before.initialHolePosition)<.0001f&&after.seed==before.seed,
                        $"{before.status}->{after.status};diameter={before.openingDiameter:R}/{after.openingDiameter:R};ticks={before.ticks}/{after.ticks}");
                    Check("Replay timing remains within two real physics ticks",Mathf.Abs(after.ticks-before.ticks)<=2,$"tick difference={Mathf.Abs(after.ticks-before.ticks)}");
                    ExitTo(4);return;
                }
                if(phase==4&&!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetInt(Key,5);WorkshopWorld.Open(SessionState.GetString("Workshop.ReplayAcceptance.Scene",""));
                    Option("customOpening",false);Option("limit",8f);WorkshopTrials.StartMany(new[]{Target().gameObject},true,true);return;
                }
                if(phase==5&&EditorApplication.isPlaying&&WorkshopTrials.Running)
                {
                    var field=typeof(WorkshopTrials).GetField("active",BindingFlags.NonPublic|BindingFlags.Static);
                    var current=field.GetValue(null) as WorkshopTrialResult;if(current==null||current.ticks<2)return;
                    WorkshopTrials.Cancel();var last=WorkshopTrials.Results.LastOrDefault();
                    Check("Cancel produces CANCELLED and releases the active batch",!WorkshopTrials.Running&&last!=null&&last.status=="CANCELLED"&&EditorApplication.isPaused,last?.status??"No result");
                    Check("Cancelled result keeps real failure evidence",last!=null&&File.Exists(last.screenshot)&&new FileInfo(last.screenshot).Length>1000,last?.screenshot??"No screenshot");
                    ExitTo(6);return;
                }
                if(phase==6&&!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetInt(Key,7);Option("preset",0);Option("customOpening",true);Option("opening",.1f);Option("limit",.5f);
                    WorkshopTrials.Start(Target().gameObject,false,true);return;
                }
                if(phase==7&&Complete)
                {
                    var failed=WorkshopTrials.Results.Last();
                    Check("Unsatisfied positive expectation is FAIL, not PASS",failed.status=="FAIL"&&failed.expected=="CAPTURE_ONCE"&&failed.scoreEvents==0,failed.reason);
                    Check("Failure stores screenshot and exact replay conditions",File.Exists(failed.screenshot)&&File.Exists(failed.snapshotPath)&&File.Exists(failed.conditionsPath),failed.screenshot);
                    SessionState.SetString("Workshop.ReplayAcceptance.Failed",JsonUtility.ToJson(failed));ExitTo(8);return;
                }
                if(phase==8&&!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetInt(Key,9);WorkshopTrials.Replay(JsonUtility.FromJson<WorkshopTrialResult>(SessionState.GetString("Workshop.ReplayAcceptance.Failed","{}")));return;
                }
                if(phase==9&&Complete)
                {
                    var before=JsonUtility.FromJson<WorkshopTrialResult>(SessionState.GetString("Workshop.ReplayAcceptance.Failed","{}"));var after=WorkshopTrials.Results.Last();
                    Check("Failed-case replay reproduces the same expectation and outcome",after.status=="FAIL"&&after.expected==before.expected&&Mathf.Abs(after.openingDiameter-before.openingDiameter)<.0001f,
                        $"{before.status}->{after.status}; events={after.scoreEvents}; ticks={after.ticks}");
                    ExitTo(10);return;
                }
                if(phase==10&&!EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    var failed=JsonUtility.FromJson<WorkshopTrialResult>(SessionState.GetString("Workshop.ReplayAcceptance.Failed","{}"));
                    byte[] original=File.ReadAllBytes(failed.snapshotPath);bool refused=false;
                    try{File.AppendAllText(failed.snapshotPath,"corrupt");WorkshopTrials.Replay(failed);}catch(InvalidOperationException){refused=true;}
                    finally{WorkshopPaths.AtomicBytes(failed.snapshotPath,original);}
                    Check("Corrupt saved input is rejected before starting a replay",refused&&!EditorApplication.isPlayingOrWillChangePlaymode,"Checksum guard exercised against owned test snapshot");
                    Finish();
                }
            }
            catch(Exception e){Check("Replay acceptance driver",false,e.ToString());Finish();}
            finally{busy=false;}
        }
        static void Finish()
        {
            SessionState.EraseInt(Key);WorkshopJournal.Clear();
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/replay-checks.json"),JsonUtility.ToJson(report,true));
            int failures=report.checks.Count(c=>c.status!="PASS");Debug.Log($"WORKSHOP_REPLAY_ACCEPTANCE total={report.checks.Count} failed={failures}");
            if(Application.isBatchMode)EditorApplication.Exit(failures==0?0:1);else if(EditorApplication.isPlaying)EditorApplication.ExitPlaymode();
        }
    }
}
