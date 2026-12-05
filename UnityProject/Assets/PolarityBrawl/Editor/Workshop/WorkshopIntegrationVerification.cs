using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    [InitializeOnLoad]
    public static class WorkshopIntegrationVerification
    {
        const string ActiveKey="Workshop.Integration.Phase";
        static double began;
        static bool finished;
        static readonly Dictionary<string,Vector3> firstVehiclePositions=new();
        static float maximumVehicleTravel;
        [Serializable] sealed class Entry {public string name,status,detail;}
        [Serializable] sealed class Report {public string unity,utc,scene;public List<Entry> checks=new();}
        static Report report;
        static string ReportPath=>Path.Combine(WorkshopPaths.EvidenceRoot,"integration-checks.json");
        static WorkshopIntegrationVerification()
        {
            EditorApplication.update+=Tick;
            EditorApplication.playModeStateChanged+=s=>{
                if(s==PlayModeStateChange.EnteredEditMode&&SessionState.GetInt(ActiveKey,0)==2)EditorApplication.delayCall+=Complete;
            };
            began=EditorApplication.timeSinceStartup;
        }
        public static void Run()
        {
            report=new Report{unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O")};finished=false;
            try
            {
                WorkshopJournal.Clear();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
                string hash=WorkshopPaths.FileHash(WorkshopWorld.BaseScene);
                var vehicle=WorkshopWorld.InScene<PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent>(SceneManager.GetActiveScene())
                    .FirstOrDefault(a=>a.Role==PolarityBrawl.Runtime.LivingTraffic.LivingTrafficRole.Vehicle&&a.GetComponent<PolarityBrawl.Runtime.LivingTraffic.CargoTruck>()==null);
                string vehiclePath=null;
                if(vehicle!=null)
                {
                    vehiclePath=WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Examples","Workshop_Vehicle",".prefab");
                    PrefabUtility.SaveAsPrefabAsset(vehicle.gameObject,vehiclePath);
                }

                var path=WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Maps","Workshop_Demo",".unity");
                WorkshopWorld.CreateFromCurrent(path,true);report.scene=path;
                Record("Create separate map",WorkshopWorld.Session(SceneManager.GetActiveScene())!=null,"Uses the real gameplay scene infrastructure");
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
                if(prefab==null)throw new InvalidOperationException("Gameplay crate prefab missing.");
                var crate=WorkshopWorld.Place(prefab,new Vector3(0,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);
                var extra=WorkshopWorld.Place(prefab,new Vector3(6,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);
                Record("Place real gameplay prefabs",crate!=null&&extra!=null,"Two independent semantic objects");
                WorkshopObjects.SetScale(extra,extra.transform.localScale*1.25f);
                var road=WorkshopRoadEditor.Create(new[]{new Vector3(-12,.12f,-4),new Vector3(12,.12f,-4)},6,true,true);
                var crossing=WorkshopRoadEditor.Create(new[]{new Vector3(0,.12f,-14),new Vector3(0,.12f,6)},6,true,false);
                var plan=WorkshopRoadEditor.BuildPlan(new[]{road,crossing});WorkshopRoadEditor.ApplyPlan(SceneManager.GetActiveScene(),plan);
                Record("Save connected road authoring",plan.Junctions==1,"Crossing with main/minor priorities");
                if(vehiclePath!=null)
                {
                    var carPrefab=AssetDatabase.LoadAssetAtPath<GameObject>(vehiclePath);
                    var car=WorkshopWorld.Place(carPrefab,new Vector3(-10,.12f,-5.5f),Quaternion.Euler(0,90,0),carPrefab.transform.localScale,true);
                    WorkshopRoadEditor.AssignVehicle(car);
                    var follower=car.GetComponent<WorkshopRoadFollower>();
                    follower.startEdgeId=follower.network.edges.First(e=>e.roadId==road.roadId&&follower.network.Node(e.from).position.x<follower.network.Node(e.to).position.x).id;
                    Record("Vehicle uses existing motor",car.GetComponent<PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent>()!=null,"Road follower supplies intent; no second motor component");
                }
                var scene=SceneManager.GetActiveScene();WorkshopWorld.PrepareSave(scene);
                if(!EditorSceneManager.SaveScene(scene))throw new IOException("Map save failed.");
                WorkshopDocument.AcceptSavedSource(scene.path);
                Record("Original map remains unchanged",WorkshopPaths.FileHash(WorkshopWorld.BaseScene)==hash,"SHA-256 compared after creation and save");
                string selectedId=crate.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
                EditorSceneManager.OpenScene(path);
                var game=WorkshopWorld.Session(SceneManager.GetActiveScene());
                game.ValidateOrThrow();Record("Reopened map validates",true,"Actual PolarityArenaSession.ValidateOrThrow");
                crate=game.CollectibleBodies.Single(b=>b.StableInstanceId==selectedId).gameObject;
                Selection.activeGameObject=crate;WorldWorkshopWindow.Open();
                SessionState.SetString("Workshop.Integration.Scene",path);
                SessionState.SetString("Workshop.Integration.Report",JsonUtility.ToJson(report));
                SessionState.SetInt(ActiveKey,1);began=EditorApplication.timeSinceStartup;
                WorkshopTrials.Start(crate,true,false);
            }
            catch(Exception e)
            {
                Record("Integration setup",false,e.ToString());Save();SessionState.SetInt(ActiveKey,0);
                if(Application.isBatchMode)EditorApplication.Exit(1);else Debug.LogError(e);
            }
        }
        static void Tick()
        {
            int phase=SessionState.GetInt(ActiveKey,0);if(phase!=1||finished)return;
            if(report==null)report=JsonUtility.FromJson<Report>(SessionState.GetString("Workshop.Integration.Report","{}"));
            if(EditorApplication.isPlaying)
                foreach(var car in UnityEngine.Object.FindObjectsByType<WorkshopRoadFollower>(FindObjectsSortMode.None))
                {
                    if(!firstVehiclePositions.TryGetValue(car.Identity,out var first)){first=car.transform.position;firstVehiclePositions[car.Identity]=first;}
                    maximumVehicleTravel=Mathf.Max(maximumVehicleTravel,Vector3.Distance(first,car.transform.position));
                }
            if(EditorApplication.isPlaying&&!WorkshopTrials.Running&&WorkshopTrials.Results.Count>0)
            {
                if(firstVehiclePositions.Count>0)Record("Runtime: vehicle moves on the road",maximumVehicleTravel>.25f,"Measured travel: "+maximumVehicleTravel.ToString("F3")+" m");
                foreach(var result in WorkshopTrials.Results)
                    Record("Runtime: "+result.scenario,result.status=="PASS",result.status+" · "+result.reason+" · ticks="+result.ticks);
                Save();SessionState.SetString("Workshop.Integration.Report",JsonUtility.ToJson(report));
                SessionState.SetInt(ActiveKey,2);finished=true;EditorApplication.ExitPlaymode();
            }
            else if(EditorApplication.timeSinceStartup-began>150)
            {
                Record("Runtime timeout",false,"No completed runtime evidence within watchdog window");Save();SessionState.SetInt(ActiveKey,0);
                if(Application.isBatchMode)EditorApplication.Exit(1);else {EditorApplication.isPaused=true;Debug.LogError("Workshop integration watchdog stopped test.");}
            }
        }
        static void Complete()
        {
            report=JsonUtility.FromJson<Report>(SessionState.GetString("Workshop.Integration.Report","{}"));
            SessionState.SetInt(ActiveKey,0);Save();
            int failed=report.checks.Count(c=>c.status!="PASS");
            Debug.Log($"WORKSHOP_INTEGRATION total={report.checks.Count} failed={failed}");
            if(Application.isBatchMode)EditorApplication.Exit(failed==0?0:1);
        }
        static void Record(string name,bool pass,string detail)
        {report.checks.Add(new Entry{name=name,status=pass?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP INTEGRATION "+(pass?"PASS ":"FAIL ")+name+" "+detail);}
        static void Save()=>WorkshopPaths.AtomicText(ReportPath,JsonUtility.ToJson(report,true));
    }
}
