using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public enum WorkshopTrafficStartupState
    {
        WaitingForPlayMode,
        WaitingForSession,
        WaitingForGameplay,
        Ready,
        TimedOut
    }

    public static class WorkshopTrafficStartupPolicy
    {
        public static WorkshopTrafficStartupState Evaluate(bool isPlaying,bool hasSession,
            bool simulationActive,double elapsed,double timeout)
        {
            if(isPlaying&&hasSession&&simulationActive)return WorkshopTrafficStartupState.Ready;
            if(elapsed>=timeout)return WorkshopTrafficStartupState.TimedOut;
            if(!isPlaying)return WorkshopTrafficStartupState.WaitingForPlayMode;
            if(!hasSession)return WorkshopTrafficStartupState.WaitingForSession;
            return WorkshopTrafficStartupState.WaitingForGameplay;
        }

        public static string PersistStartTime(double value)=>
            value.ToString("R",CultureInfo.InvariantCulture);

        public static double RestoreStartTime(string persisted,double fallback)
        {
            return double.TryParse(persisted,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)&&
                   value>=0&&value<=fallback
                ? value
                : fallback;
        }
    }
    [InitializeOnLoad]
    public static class WorkshopTrafficVerification
    {
        const string Key="Workshop.TrafficVerification";
        const string WallKey="Workshop.TrafficVerification.Wall";
        [Serializable] sealed class Sample{public float t;public string actor,status,reservation;public Vector3 position;}
        [Serializable] sealed class Check{public string name,status,detail;}
        [Serializable] sealed class Report{public string unity,scene;public List<Check> checks=new();public List<Sample> samples=new();}
        const double StartupTimeoutSeconds=30;
        const double RuntimeTimeoutSeconds=150;
        static Report report;static PolarityArenaSession game;static WorkshopRoadFollower major,minor,queue;
        static float began=-1,nextSample,majorCross=-1,minorCross=-1,queueCross=-1;
        static double wall,lastStartupAttempt;
        static bool yielded,captureStarted,wasDriving,finished,moduleTraversed;
        static int captures,startupAttempts;static string junction,startupLastError;
        static string ReportPath=>Path.Combine(WorkshopPaths.EvidenceRoot,SessionState.GetBool("Workshop.TrafficVerification.Mixed",false)?"closure/mixed-traffic-checks.json":"final/traffic-checks.json");
        static WorkshopTrafficVerification()
        {
            wall=WorkshopTrafficStartupPolicy.RestoreStartTime(
                SessionState.GetString(WallKey,""),EditorApplication.timeSinceStartup);
            EditorApplication.update+=Tick;
        }
        public static void Run()=>RunCore(false);
        public static void RunMixed()=>RunCore(true);
        static void ResetRun()
        {
            report=null;game=null;major=null;minor=null;queue=null;junction=null;
            began=-1;nextSample=0;majorCross=-1;minorCross=-1;queueCross=-1;
            yielded=false;captureStarted=false;wasDriving=false;finished=false;moduleTraversed=false;
            captures=0;startupAttempts=0;startupLastError=null;
            ResetWallClock();lastStartupAttempt=double.NegativeInfinity;
            SessionState.EraseBool("Workshop.ManualStart");
            SessionState.EraseString("Workshop.TrafficVerification.Module");
            SessionState.EraseString("Workshop.TrafficVerification.ModuleRoad");
            SessionState.SetBool("Workshop.TrafficVerification.ModulePrefabVerified",false);
        }

        static void RunCore(bool mixed)
        {
            ResetRun();
            SessionState.SetBool("Workshop.TrafficVerification.Mixed",mixed);
            WorkshopJournal.Clear();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            string folder="Assets/PolarityBrawl/Editor/Workshop/Traffic_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            var vehicle=WorkshopWorld.InScene<LivingTrafficAgent>(SceneManager.GetActiveScene()).First(a=>a.Role==LivingTrafficRole.Vehicle&&a.GetComponent<CargoTruck>()==null);
            string prefabPath=folder+"/Vehicle.prefab";PrefabUtility.SaveAsPrefabAsset(vehicle.gameObject,prefabPath);
            string path=folder+"/Traffic.unity";WorkshopWorld.CreateFromCurrent(path,true);var scene=SceneManager.GetActiveScene();
            var main=WorkshopRoadEditor.Create(new[]{new Vector3(-20,.12f,0),new Vector3(mixed?0:20,.12f,0)},6,true,true);
            string extensionId=null;
            if(mixed)
            {
                var source=WorkshopRoadEditor.Create(new[]{new Vector3(0,.12f,0),new Vector3(20,.12f,0)},6,true,true);
                source.modular=true;
                string module=folder+"/RoadModule.prefab";WorkshopTemplate.Save(source.gameObject,module);
                WorkshopWorld.DeleteObjects(new[]{source.gameObject},true);
                var asset=AssetDatabase.LoadAssetAtPath<GameObject>(module);
                var instance=WorkshopWorld.Place(asset,new Vector3(0,.124f,0),Quaternion.identity,Vector3.one,true);
                extensionId=instance.GetComponent<WorkshopRoadSegment>().roadId;
                SessionState.SetString("Workshop.TrafficVerification.Module",module);
                SessionState.SetString("Workshop.TrafficVerification.ModuleRoad",extensionId);
                SessionState.SetBool("Workshop.TrafficVerification.ModulePrefabVerified",PrefabUtility.GetCorrespondingObjectFromSource(instance)==asset&&instance.GetComponent<WorkshopRoadSegment>().modular);
            }
            var side=WorkshopRoadEditor.Create(new[]{new Vector3(0,.12f,-20),new Vector3(0,.12f,20)},6,true,false);
            var network=WorkshopRoadEditor.Network(scene);
            void Car(string name,Vector3 at,float yaw,WorkshopRoadSegment road,bool x)
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                var root=WorkshopWorld.Place(prefab,at,Quaternion.Euler(0,yaw,0),prefab.transform.localScale,true);root.name=name;
                WorkshopRoadEditor.AssignVehicle(root);var follower=root.GetComponent<WorkshopRoadFollower>();follower.speedLimit=3;
                var route=network.edges.Where(e=>(e.roadId==road.roadId||x&&e.roadId==extensionId)&&(x?network.Node(e.from).position.x<network.Node(e.to).position.x:network.Node(e.from).position.z<network.Node(e.to).position.z))
                    .OrderBy(e=>x?network.Node(e.from).position.x:network.Node(e.from).position.z).Select(e=>e.id).ToArray();
                WorkshopRoadEditor.SetRoute(follower,route,false);
            }
            Car("Major",new Vector3(-8,.12f,-1.5f),90,main,true);
            Car("Minor",new Vector3(1.5f,.12f,-8),0,side,false);
            Car("Queue",new Vector3(-15,.12f,-1.5f),90,main,true);
            WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(scene.path);
            report=new Report{unity=Application.unityVersion,scene=path};SessionState.SetString(Key,path);
            ResetWallClock();
            WorkshopTrials.EnterManual();
        }

        static void Tick()
        {
            string path=SessionState.GetString(Key,"");if(string.IsNullOrEmpty(path)||finished)return;
            if(wall<=0)wall=WorkshopTrafficStartupPolicy.RestoreStartTime(
                SessionState.GetString(WallKey,""),EditorApplication.timeSinceStartup);
            double elapsed=EditorApplication.timeSinceStartup-wall;
            if(EditorApplication.isPlaying&&game==null)game=WorkshopWorld.Session(SceneManager.GetActiveScene());
            var startup=WorkshopTrafficStartupPolicy.Evaluate(EditorApplication.isPlaying,game!=null,
                game!=null&&game.GameplaySimulationActive,elapsed,StartupTimeoutSeconds);
            if(startup!=WorkshopTrafficStartupState.Ready)
            {
                if(EditorApplication.isPlaying&&game!=null&&!game.GameplaySimulationActive)TryStartGameplay();
                startup=WorkshopTrafficStartupPolicy.Evaluate(EditorApplication.isPlaying,game!=null,
                    game!=null&&game.GameplaySimulationActive,elapsed,StartupTimeoutSeconds);
                if(startup==WorkshopTrafficStartupState.TimedOut)
                    Complete("Traffic startup timed out after "+elapsed.ToString("F1")+" s. "+StartupDiagnostic());
                return;
            }
            if(major==null)
            {
                try{InitializeRuntime(path);}
                catch(Exception e){Complete("Traffic runtime initialization failed: "+e.GetType().Name+": "+e.Message);}
                return;
            }
            float t=began>=0?Time.fixedTime-began:-1;
            if(elapsed>RuntimeTimeoutSeconds)
            {
                Complete("Traffic observation timed out after "+elapsed.ToString("F1")+" s. "+StartupDiagnostic(),t);
                return;
            }
            if(EditorApplication.isPaused)return;
            if(major.transform.position.x>3&&majorCross<0)majorCross=t;
            if(minor.transform.position.z>3&&minorCross<0)minorCross=t;
            if(queue.transform.position.x>3&&queueCross<0)queueCross=t;
            yielded|=minor.Status.Contains("Уступает");
            string moduleRoad=SessionState.GetString("Workshop.TrafficVerification.ModuleRoad","");
            if(SessionState.GetBool("Workshop.TrafficVerification.Mixed",false)&&!string.IsNullOrEmpty(moduleRoad))
                moduleTraversed|=major.network.Edge(major.CurrentEdgeId)?.roadId==moduleRoad;
            if(t>=3&&majorCross>=0&&!captureStarted){wasDriving=major.CanDrive;captureStarted=true;}
            if(captureStarted&&captures==0)
            {
                var body=major.GetComponent<RuntimeCollectibleBody>();
                game.WorkshopHoldTrialDiameter(Mathf.Max(2,body.WorkshopProjectedDiameter*1.8f)/(game.VisibleOpeningDiameter/game.VisualDiameter));
                var p=body.Body.position;game.SetAperturePositionForValidation(new Vector2(p.x,p.z));
            }
            if(captures>0){game.WorkshopClearTrialDiameter();game.SetAperturePositionForValidation(new Vector2(14,-14));}
            if(t>=nextSample)
            {
                foreach(var f in new[]{major,minor,queue})report.samples.Add(new Sample{t=t,actor=f.name,status=f.Status,position=f.transform.position,reservation=f.network.ReservationOwner(junction)});
                nextSample=t+.1f;
            }
            if(t>=18)Complete(null,t);
        }

        static void TryStartGameplay()
        {
            double now=EditorApplication.timeSinceStartup;
            if(now-lastStartupAttempt<.5)return;
            lastStartupAttempt=now;startupAttempts++;
            try
            {
                var scene=SceneManager.GetActiveScene();
                var frontend=WorkshopWorld.InScene<FrontendFlowController>(scene).FirstOrDefault();
                if(frontend!=null)frontend.WorkshopStartCurrentScene();
                else
                {
                    game.enabled=true;game.RestartSession();
                    game.SetTutorialBlocked(false);game.SetPlatformSuspended(false);
                }
                SessionState.EraseBool("Workshop.ManualStart");startupLastError=null;
            }
            catch(Exception e){startupLastError=e.GetType().Name+": "+e.Message;}
        }

        static void InitializeRuntime(string path)
        {
            report=new Report{unity=Application.unityVersion,scene=path};
            var followers=WorkshopWorld.InScene<WorkshopRoadFollower>(game.gameObject.scene);
            major=followers.Single(f=>f.name=="Major");minor=followers.Single(f=>f.name=="Minor");queue=followers.Single(f=>f.name=="Queue");
            junction=major.network.nodes.Single(n=>n.junction).id;
            game.SetAperturePositionForValidation(new Vector2(14,-14));game.SetMoveIntentOverride(Vector2.zero);
            Time.timeScale=1;Time.captureDeltaTime=Time.fixedDeltaTime;began=Time.fixedTime;nextSample=0;
            game.ScoreCommitted+=Scored;
            ResetWallClock();
        }

        static void ResetWallClock()
        {
            wall=EditorApplication.timeSinceStartup;
            SessionState.SetString(WallKey,WorkshopTrafficStartupPolicy.PersistStartTime(wall));
        }

        static string StartupDiagnostic()
        {
            var scene=SceneManager.GetActiveScene();
            var frontend=WorkshopWorld.InScene<FrontendFlowController>(scene).FirstOrDefault();
            return "scene="+scene.path+
                "; session="+(game!=null)+
                "; enabled="+(game!=null&&game.isActiveAndEnabled)+
                "; presentation="+(game!=null?game.PresentationState.ToString():"missing")+
                "; platformSuspended="+(game!=null&&game.PlatformSuspended)+
                "; tutorialBlocked="+(game!=null&&game.TutorialBlocked)+
                "; frontend="+(frontend!=null)+
                "; route="+(frontend!=null?frontend.Route.ToString():"missing")+
                "; manualStart="+SessionState.GetBool("Workshop.ManualStart",false)+
                "; attempts="+startupAttempts+
                "; lastError="+(startupLastError??"none");
        }

        static void Scored(RuntimeCollectibleBody body,int value){if(major!=null&&body.gameObject==major.gameObject)captures++;}
        static void Complete(string error,float observedElapsed=-1)
        {
            finished=true;SessionState.EraseString(Key);SessionState.EraseString(WallKey);
            SessionState.EraseBool("Workshop.ManualStart");
            report??=new Report{unity=Application.unityVersion,scene=SceneManager.GetActiveScene().path};
            void Check(string name,bool pass,string detail){report.checks.Add(new Check{name=name,status=pass?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP TRAFFIC "+(pass?"PASS ":"FAIL ")+name+" · "+detail);}
            Check("Main-road vehicle crosses first",majorCross>=0&&minorCross>majorCross,$"major={majorCross:F3}, minor={minorCross:F3}");
            Check("Secondary road visibly enters yielding state",yielded,"Observed motor status: "+yielded);
            Check("Secondary vehicle eventually proceeds",minorCross>=0,"crossing time="+minorCross);
            Check("Following vehicle does not deadlock",queueCross>=0,"crossing time="+queueCross);
            Check("Moving vehicle is captured by real gameplay exactly once",wasDriving&&captures==1,$"drivingBefore={wasDriving}, scoreEvents={captures}");
            Check("Captured vehicle releases reservation and motor",major!=null&&!major.CanDrive&&major.network.ReservationOwner(junction)!=major.Identity,"reservation="+(major!=null?major.network.ReservationOwner(junction):"unknown"));
            Check("Runtime reaches observation window",error==null&&observedElapsed>=18,error??("Observed fixed-step elapsed="+observedElapsed.ToString("R")));
            if(SessionState.GetBool("Workshop.TrafficVerification.Mixed",false))
                Check("Vehicle traverses painted approach and instantiated prefab road module",majorCross>=0&&
                    SessionState.GetBool("Workshop.TrafficVerification.ModulePrefabVerified",false)&&moduleTraversed,
                    "Prefab source verified before Play; runtime motor entered its road ID="+moduleTraversed+"; x>3 crossing; "+SessionState.GetString("Workshop.TrafficVerification.Module",""));
            WorkshopPaths.AtomicText(ReportPath,JsonUtility.ToJson(report,true));
            if(game!=null){game.ScoreCommitted-=Scored;game.ClearMoveIntentOverride();game.WorkshopClearTrialDiameter();}
            Time.captureDeltaTime=0;Time.timeScale=1;
            int code=report.checks.Any(c=>c.status!="PASS")?1:0;
            if(Application.isBatchMode)EditorApplication.Exit(code);else EditorApplication.ExitPlaymode();
        }
    }
}
