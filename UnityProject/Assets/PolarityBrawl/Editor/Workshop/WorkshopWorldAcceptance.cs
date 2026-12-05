using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopMeasuredPhase
    {public string mode;public int bodies,colliders,ticks,score,contactCapacity;public long managedAllocationBytes,unityAllocatedBytes;public double wallSeconds,diagnosticCpuMilliseconds;}
    [Serializable] public sealed class WorkshopWorldReport
    {public string unity,scene;public List<WorkshopAcceptanceCheck> checks=new();public List<WorkshopMeasuredPhase> measurements=new();}
    [InitializeOnLoad] public static class WorkshopWorldAcceptance
    {
        const string Key="Workshop.WorldAcceptance.Scene";
        static WorkshopWorldReport report;static PolarityArenaSession game;static RuntimeCollectibleBody item;
        static CargoTruck truck;static WorkshopContactProbe probe;static int phase,tickStart,colliderCount;
        static float start;static double beganWall,deadline,diagnosticCpu;static long allocationStart;
        static bool finished;static int itemScores,truckScores;static readonly Dictionary<string,int> cargoScores=new();
        static readonly List<Vector3> vertices=new(),sections=new();static readonly List<(int ticks,int score)> parity=new();
        static WorkshopWorldAcceptance(){EditorApplication.update+=Tick;deadline=EditorApplication.timeSinceStartup+180;}
        public static void Run()
        {
            WorkshopJournal.Clear();EditorSceneManager.OpenScene(PolarityBrawl.Runtime.CityMaps.CityMapSceneCatalog.DowntownScenePath);
            string folder="Assets/PolarityBrawl/Editor/Workshop/WorldAcceptance_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            string path=folder+"/WholeArena.unity";WorkshopWorld.CreateFromCurrent(path,false);
            SessionState.SetString(Key,path);WorkshopTrials.EnterManual();
        }
        static void Check(string name,bool pass,string detail)
        {report.checks.Add(new WorkshopAcceptanceCheck{name=name,status=pass?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP WORLD "+(pass?"PASS ":"FAIL ")+name+" · "+detail);}
        static void Tick()
        {
            if(finished||string.IsNullOrEmpty(SessionState.GetString(Key,"")))return;
            try
            {
                if(EditorApplication.timeSinceStartup>deadline)throw new TimeoutException("World acceptance exceeded 180 seconds.");
                if(!EditorApplication.isPlaying||EditorApplication.isPaused)return;
                if(game==null)
                {
                    game=WorkshopWorld.Session(SceneManager.GetActiveScene());if(game==null||!game.GameplaySimulationActive){game=null;return;}
                    report=new WorkshopWorldReport{unity=Application.unityVersion,scene=game.gameObject.scene.path};
                    item=game.CollectibleBodies.Where(b=>!b.IsTransportCarried&&b.GetComponent<LivingTrafficAgent>()==null).OrderBy(b=>b.WorkshopProjectedDiameter).First(b=>b.WorkshopProjectedDiameter>.3f);
                    truck=WorkshopWorld.InScene<CargoTruck>(game.gameObject.scene).OrderBy(t=>t.LoadCapacity).First();
                    colliderCount=WorkshopWorld.InScene<Collider>(game.gameObject.scene).Length;
                    game.ScoreCommitted+=Score;Time.timeScale=1;Time.captureDeltaTime=Time.fixedDeltaTime;
                    Begin(0);
                }
                int elapsed=game.WorkshopFixedTickCount-tickStart;
                if(phase==1||phase==3)
                {
                    long clock=System.Diagnostics.Stopwatch.GetTimestamp();
                    item.WorkshopCopyCaptureVertices(vertices);item.WorkshopCopySection(game.WorkshopSupportY,sections);
                    diagnosticCpu+=(System.Diagnostics.Stopwatch.GetTimestamp()-clock)*1000d/System.Diagnostics.Stopwatch.Frequency;
                }
                if(phase<2&&elapsed>=240)
                {
                    report.measurements.Add(new WorkshopMeasuredPhase{mode=phase==0?"diagnostics off":"diagnostics on",bodies=game.CollectibleBodies.Count,
                        colliders=WorkshopWorld.InScene<Collider>(game.gameObject.scene).Length,ticks=elapsed,score=game.ScoreHalfUnits,contactCapacity=probe?.points.Length??0,
                        wallSeconds=EditorApplication.timeSinceStartup-beganWall,managedAllocationBytes=GC.GetAllocatedBytesForCurrentThread()-allocationStart,
                        unityAllocatedBytes=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),diagnosticCpuMilliseconds=diagnosticCpu});
                    if(phase==0){Begin(1);return;}
                    Check("Large-map measurement uses the complete saved roster and actual physics ticks",report.measurements.All(m=>m.bodies>=400&&m.ticks>=240),string.Join(";",report.measurements.Select(m=>$"{m.mode}: bodies={m.bodies},ticks={m.ticks},wall={m.wallSeconds:F3}s,managed={m.managedAllocationBytes}B,diagnosticCPU={m.diagnosticCpuMilliseconds:F3}ms")));
                    Check("Diagnostic subscriptions add no physics shapes or scene bodies",report.measurements.All(m=>m.colliders==colliderCount)&&probe!=null&&probe.Count<=probe.points.Length,$"colliders={colliderCount}; bounded contacts={probe?.Count}/{probe?.points.Length}");
                    Begin(2);return;
                }
                if(phase==2||phase==3)
                {
                    if(itemScores>0||Time.fixedTime-start>=10)
                    {
                        parity.Add((elapsed,itemScores));
                        if(phase==2){Begin(3);return;}
                        Check("Same capture inputs with diagnostics off and on preserve the actual outcome",parity.All(p=>p.score==1)&&Math.Abs(parity[0].ticks-parity[1].ticks)<=2,$"off={parity[0]};on={parity[1]};same session reset, pose and opening");
                        Begin(4);return;
                    }
                }
                if(phase==4)
                {
                    if(truckScores>0||Time.fixedTime-start>=12)
                    {
                        Check("Actual truck capture commits carried cargo without duplicate events",truckScores==1&&cargoScores.Count>0&&cargoScores.Values.All(n=>n==1),$"truck={truckScores};cargoIdentities={cargoScores.Count};bundled={truck.LastBundledCargoCount}");
                        game.WorkshopClearTrialDiameter();game.RestartSession();game.RestartSession();
                        var trucks=WorkshopWorld.InScene<CargoTruck>(game.gameObject.scene);
                        Check("Double reset restores all real truck loads, reserves and unique ownership",trucks.All(t=>t.LoadedCargoCount==t.LoadCapacity&&t.Cargo.Take(t.LoadCapacity).All(c=>t.IsCarrying(c)&&c.IsTransportCarried)&&t.Cargo.Distinct().Count()==t.Cargo.Count),"trucks="+trucks.Length+";cargo="+trucks.Sum(t=>t.Cargo.Count));
                        Check("Reset clears capture accounting without duplicate roster identities",game.ScoreHalfUnits==0&&game.ScoreEventCount==0&&game.CollectibleBodies.Select(b=>b.StableInstanceId).Distinct().Count()==game.CollectibleBodies.Count,"score="+game.ScoreHalfUnits+";bodies="+game.CollectibleBodies.Count);
                        Finish();
                    }
                    else
                    {var p=truck.Carrier.Body.position;game.SetAperturePositionForValidation(new Vector2(p.x,p.z));}
                }
            }
            catch(Exception e){report??=new WorkshopWorldReport{unity=Application.unityVersion};Check("Whole-arena acceptance driver",false,e.ToString());Finish();}
        }
        static void Begin(int next)
        {
            phase=next;probe?.Dispose();probe=null;game.WorkshopClearTrialDiameter();game.RestartSession();
            game.SetTutorialBlocked(false);game.SetPlatformSuspended(false);game.SetMoveIntentOverride(Vector2.zero);UnityEngine.Random.InitState(1729);
            itemScores=truckScores=0;cargoScores.Clear();diagnosticCpu=0;
            if(phase==1||phase==3){probe=WorkshopContactProbe.Attach(item.gameObject);game.WorkshopObservedBody=item;}
            else game.WorkshopObservedBody=null;
            if(phase==2||phase==3)
            {
                game.WorkshopHoldTrialDiameter(item.WorkshopProjectedDiameter*2/(game.VisibleOpeningDiameter/game.VisualDiameter));
                var p=item.Body.position;game.SetAperturePositionForValidation(new Vector2(p.x,p.z));
            }
            if(phase==4)
            {
                var body=truck.Carrier.CollectibleBody;game.WorkshopHoldTrialDiameter(body.WorkshopProjectedDiameter*2/(game.VisibleOpeningDiameter/game.VisualDiameter));
                var p=truck.Carrier.Body.position;game.SetAperturePositionForValidation(new Vector2(p.x,p.z));
            }
            tickStart=game.WorkshopFixedTickCount;start=Time.fixedTime;beganWall=EditorApplication.timeSinceStartup;allocationStart=GC.GetAllocatedBytesForCurrentThread();
        }
        static void Score(RuntimeCollectibleBody body,int value)
        {
            if(body==item)itemScores++;
            if(body==truck.Carrier.CollectibleBody)truckScores++;
            if(body.CargoCarrier==truck){cargoScores.TryGetValue(body.StableInstanceId,out int count);cargoScores[body.StableInstanceId]=count+1;}
        }
        static void Finish()
        {
            finished=true;SessionState.EraseString(Key);probe?.Dispose();
            if(game!=null){game.ScoreCommitted-=Score;game.WorkshopObservedBody=null;game.WorkshopClearTrialDiameter();game.ClearMoveIntentOverride();}
            Time.timeScale=1;Time.captureDeltaTime=0;WorkshopJournal.Clear();
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"closure/world-checks.json"),JsonUtility.ToJson(report,true));
            int failed=report.checks.Count(c=>c.status!="PASS");Debug.Log($"WORKSHOP_WORLD_ACCEPTANCE total={report.checks.Count} failed={failed}");
            if(Application.isBatchMode)EditorApplication.Exit(failed==0?0:1);else EditorApplication.ExitPlaymode();
        }
    }
}
