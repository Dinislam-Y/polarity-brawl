using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopTrialResult
    {
        public string scenario,status,reason,scenePath,sceneHash,bodyId,bodyHash,screenshot,createdUtc;
        public int scoreEvents,ticks,editorRevision;
        public bool isolated;public int seed;public string snapshotPath,snapshotHash,conditionsPath;
        public float elapsed,openingDiameter,fixedDeltaTime,timeLimit;
        public string expected;
        public Vector3 initialBodyPosition,initialHolePosition;
    }
    [Serializable] sealed class WorkshopTrialReport {public List<WorkshopTrialResult> results=new();}
    [Serializable] sealed class WorkshopTrialRequest {public string bodyId,scenePath,sceneHash,bodyHash;public bool isolated;public string[] scenarios;public string[] bodyIds,bodyHashes;public int seed=1729;public string snapshotPath,snapshotHash,conditionsPath;public float openingOverride,timeLimit=8,fixedStep=1f/60f;}
    [InitializeOnLoad]
    public static partial class WorkshopTrials
    {
        const string RequestKey="PolarityBrawl.Workshop.TrialRequest";
        static WorkshopTrialRequest request;
        static readonly List<WorkshopTrialResult> results=new();
        static readonly string[] Scenarios={"Спереди · большое отверстие","Справа · большое отверстие","Слева · большое отверстие","Центр · малое отверстие","Сзади · большое отверстие","Центр · большое отверстие"};
        static int preset,index=-1,scoreEvents,startTicks;
        static float began,originalCaptureDelta;
        static double waitingSince,caseReadySince;
        static bool running,isolated,stepPending,waitingForCaseReady;
        static int stepStart;
        static double stepRequestedAt;
        static float stepOldCapture,stepOldScale;
        static string message;
        static PolarityArenaSession session;
        static RuntimeCollectibleBody target;
        static WorkshopTrialResult active;
        static Vector3 destination;
        static float nextAt;
        static WorkshopTrials()
        {
            EditorApplication.playModeStateChanged+=State;
            EditorApplication.update+=Tick;
            InitializePersistence();
            AssemblyReloadEvents.beforeAssemblyReload+=BeforeReload;
        }
        public static IReadOnlyList<WorkshopTrialResult> Results=>results;
        public static bool Running=>running;
        public static void EnterManual()
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Испытание заблокировано активной операцией M6B.");
            WorkshopWorld.RequireEdit();WorkshopAnimation.StopPreview();
            var current=SceneManager.GetActiveScene();var game=WorkshopWorld.Session(current);
            if(game==null)throw new InvalidOperationException("Откройте игровую карту прежде чем запускать испытание.");
            // Prepare only the chosen authoring targets. Adding a new component to every
            // unrelated legacy object would defeat subsequent single-instance saving.
            foreach(var body in WorkshopWorld.SelectedRoots().SelectMany(g=>g.GetComponentsInChildren<RuntimeCollectibleBody>(true)).Distinct())
                if(body.gameObject.scene==current&&body.GetComponent<PolarityBrawl.Authoring.WorkshopObjectAuthoring>()==null)WorkshopObjects.Author(body.gameObject);
            WorkshopGeometry.EnsureCaptureLibrary(WorkshopWorld.InScene<RuntimeCollectibleBody>(current));
            WorkshopDocument.SaveDraft();
            SessionState.SetBool("Workshop.ManualStart",true);
            EditorApplication.EnterPlaymode();
        }
        public static void Start(GameObject root,bool batch,bool isolate)
        {
            StartMany(new[]{root},batch,isolate);
        }
        public static string Fingerprint(GameObject go)=>WorkshopFingerprint.ForObject(go);
        static void State(PlayModeStateChange state)
        {
            if(WorkshopWriteGuard.IsHandoffActive)return;
            if(state==PlayModeStateChange.EnteredPlayMode)
            {
                var json=SessionState.GetString(RequestKey,"");if(string.IsNullOrEmpty(json))return;
                request=JsonUtility.FromJson<WorkshopTrialRequest>(json);SessionState.EraseString(RequestKey);
                index=-1;running=true;waitingForCaseReady=false;waitingSince=EditorApplication.timeSinceStartup;session=null;target=null;CaptureTrialSettings();
            }
            if(state==PlayModeStateChange.ExitingPlayMode)
            {
                if(running&&active!=null)Finish("CANCELLED","Испытание остановлено пользователем.",false);
                if(session!=null)session.ScoreCommitted-=Scored;
                if(stepPending){Time.captureDeltaTime=stepOldCapture;Time.timeScale=stepOldScale;}
                running=false;stepPending=false;waitingForCaseReady=false;RestoreTrialSettings();
            }
        }
        static void Tick()
        {
            if(WorkshopWriteGuard.IsHandoffActive)return;
            if(stepPending&&EditorApplication.timeSinceStartup-stepRequestedAt>5)
            {Time.captureDeltaTime=stepOldCapture;Time.timeScale=stepOldScale;stepPending=false;message="Шаг не подтвердился за 5 с. Проверка не пройдена; настройки времени восстановлены.";}
            if(stepPending&&EditorApplication.isPaused)
            {
                int tickDelta=session!=null?session.WorkshopFixedTickCount-stepStart:0;
                if(tickDelta>0)
                {
                    message=tickDelta==1?"Выполнен ровно один игровой физический тик.":"Шаг содержал "+tickDelta+" тиков — проверка одного тика НЕ пройдена.";
                    Time.captureDeltaTime=stepOldCapture;Time.timeScale=stepOldScale;stepPending=false;
                }
            }
            if(EditorApplication.isPlaying&&SessionState.GetBool("Workshop.ManualStart",false))
            {
                var frontend=WorkshopWorld.InScene<FrontendFlowController>(SceneManager.GetActiveScene()).FirstOrDefault();
                if(frontend!=null&&frontend.Route==FrontendRoute.Home)
                {frontend.WorkshopStartCurrentScene();SessionState.EraseBool("Workshop.ManualStart");}
            }
            if(!running||!EditorApplication.isPlaying||EditorApplication.isPaused)return;
            if(session==null)
            {
                session=WorkshopWorld.Session(SceneManager.GetActiveScene());
                if(session==null){if(EditorApplication.timeSinceStartup-waitingSince>30)Abort("BLOCKED","Игровая сессия не создана.");return;}
                target=session.CollectibleBodies.FirstOrDefault(b=>b!=null&&b.StableInstanceId==request.bodyId);
                if(target==null){Abort("BLOCKED","Предмет отсутствует в реестре сессии.");return;}
                session.ScoreCommitted+=Scored;index=-1;nextAt=Time.unscaledTime+.2f;
            }
            if(active==null)
            {
                if(Time.unscaledTime<nextAt)return;
                try{BeginNext();}catch(Exception e){Abort("ERROR",e.Message);}return;
            }
            if(!session.isActiveAndEnabled||!session.GameplaySimulationActive)
            {
                if(CaseReadinessExpired(caseReadySince,EditorApplication.timeSinceStartup))
                    Abort("BLOCKED","Игра не активировала симуляцию за 5 с: меню, туториал или внешняя пауза.");
                return;
            }
            if(waitingForCaseReady)
            {
                waitingForCaseReady=false;
                began=Time.fixedTime;
                startTicks=session.WorkshopFixedTickCount;
                active.initialBodyPosition=target.Body.position;
                active.initialHolePosition=session.AperturePosition;
            }
            var delta=destination-session.AperturePosition;var planar=new Vector2(delta.x,delta.z);
            session.SetMoveIntentOverride(planar.magnitude>.1f?Vector2.ClampMagnitude(planar,1):Vector2.zero);
            active.elapsed=Time.fixedTime-began;active.ticks=session.WorkshopFixedTickCount-startTicks;
            bool negative=active.expected=="NO_CAPTURE";
            if(scoreEvents>1){Finish("FAIL","Награда начислена повторно.");return;}
            if(!negative&&scoreEvents==1&&scoreAt>=0&&Time.fixedTime-scoreAt>=.2f){Finish("PASS","Зафиксирован реальный переход поглощения и одно начисление.");return;}
            if(negative&&scoreEvents>0){Finish("FAIL","Предмет поглощён в отрицательном сценарии.");return;}
            if(active.elapsed>=active.timeLimit)
            {
                if(negative&&active.ticks>10)Finish("PASS","Отрицательный сценарий выдержал заданный лимит без начисления.");
                else Finish("FAIL","За заданный лимит не получено ожидаемое поглощение.");
            }
        }
        static void BeginNext()
        {
            if(++index>=request.scenarios.Length)
            {running=false;waitingForCaseReady=false;RestoreTrialSettings();session.ClearMoveIntentOverride();EditorApplication.isPaused=true;SaveReport();message="Проверки завершены: "+results.Count;return;}
            string currentId=request.bodyIds!=null&&index<request.bodyIds.Length?request.bodyIds[index]:request.bodyId;
            target=session.CollectibleBodies.FirstOrDefault(b=>b!=null&&b.StableInstanceId==currentId);
            if(target==null)throw new InvalidOperationException("Отсутствует предмет сценария: "+currentId);
            UnityEngine.Random.InitState(request.seed);scoreAt=-1;
            var frontend=WorkshopWorld.InScene<FrontendFlowController>(SceneManager.GetActiveScene()).FirstOrDefault();
            if(frontend!=null)frontend.WorkshopStartCurrentScene();
            else {session.enabled=true;session.RestartSession();}
            session.SetTutorialBlocked(false);session.SetPlatformSuspended(false);
            if(request.isolated)
            {
                foreach(var micro in session.MicroScenes)micro.ConfigureReplenishment(false);
                foreach(var body in session.CollectibleBodies)if(!KeepInIsolation(body))body.gameObject.SetActive(false);
            }
            Time.fixedDeltaTime=request.fixedStep;Time.timeScale=1;Time.captureDeltaTime=Time.fixedDeltaTime;
            var bounds=target.VisibleWorldBounds;destination=new Vector3(bounds.center.x,session.WorkshopSupportY,bounds.center.z);
            string scenario=request.scenarios[index];float factor=scenario.Contains("малое")?.7f:1.5f;
            float diameter=request.openingOverride>0?request.openingOverride:Mathf.Max(.1f,target.WorkshopProjectedDiameter*factor);
            if(target.TryGetComponent<PolarityBrawl.Runtime.Workshop.WorkshopPoseAnimation>(out var pose)&&pose.fixedPose)
            {pose.SampleOwned(0);target.WorkshopInvalidatePose();bounds=target.VisibleWorldBounds;destination=new Vector3(bounds.center.x,session.WorkshopSupportY,bounds.center.z);
             if(request.openingOverride<=0)diameter=Mathf.Max(.1f,target.WorkshopProjectedDiameter*factor);}
            float openingRatio=session.VisibleOpeningDiameter/session.VisualDiameter;
            session.WorkshopHoldTrialDiameter(diameter/openingRatio);
            Vector3 approach=scenario.Contains("Справа")?Vector3.right:scenario.Contains("Слева")?Vector3.left:scenario.Contains("Сзади")?Vector3.forward:Vector3.back;
            var hole=scenario.Contains("Центр")?destination:destination+approach*(diameter*.5f+Mathf.Max(bounds.extents.x,bounds.extents.z)+.75f);
            session.SetAperturePositionForValidation(new Vector2(hole.x,hole.z));session.SetMoveIntentOverride(Vector2.zero);
            caseReadySince=EditorApplication.timeSinceStartup;waitingForCaseReady=true;scoreEvents=0;
            active=new WorkshopTrialResult {scenario=scenario,status="RUNNING",scenePath=request.scenePath,sceneHash=request.sceneHash,bodyId=currentId,bodyHash=request.bodyHashes!=null&&index<request.bodyHashes.Length?request.bodyHashes[index]:request.bodyHash,
                isolated=request.isolated,seed=request.seed,snapshotPath=request.snapshotPath,snapshotHash=request.snapshotHash,conditionsPath=request.conditionsPath,
                openingDiameter=diameter,fixedDeltaTime=Time.fixedDeltaTime,timeLimit=request.timeLimit,expected=scenario.Contains("малое")?"NO_CAPTURE":"CAPTURE_ONCE",initialBodyPosition=target.Body.position,initialHolePosition=session.AperturePosition,
                createdUtc=DateTime.UtcNow.ToString("O"),editorRevision=WorkshopJournal.Revision};
        }
        internal static bool CaseReadinessExpired(double startedAt,double now)=>now-startedAt>5d;
        static float scoreAt=-1;
        static void Scored(RuntimeCollectibleBody body,int value){if(body==target){scoreEvents++;if(scoreAt<0)scoreAt=Time.fixedTime;}}
        static void Abort(string status,string reason)
        {
            if(active==null)active=new WorkshopTrialResult {scenario="Подготовка",bodyId=request?.bodyId,scenePath=request?.scenePath};
            Finish(status,reason,false);running=false;waitingForCaseReady=false;EditorApplication.isPaused=true;RestoreTrialSettings();
        }
        static void Finish(string status,string reason,bool continueQueue=true)
        {
            active.status=status;active.reason=reason;active.scoreEvents=scoreEvents;
            if(status!="PASS")
            {
                try{active.screenshot=CaptureFailure();}catch(Exception e){active.reason+=" Снимок недоступен: "+e.Message;}
            }
            results.Add(active);active=null;SaveReport();nextAt=Time.unscaledTime+.2f;
            if(!continueQueue&&session!=null)session.ClearMoveIntentOverride();
        }
        static string CaptureFailure()
        {
            var camera=session!=null?session.GameplayCamera:null;
            if(camera==null)throw new InvalidOperationException("Нет игровой камеры.");
            Directory.CreateDirectory(WorkshopPaths.EvidenceRoot);string path=Path.Combine(WorkshopPaths.EvidenceRoot,"failure-"+Guid.NewGuid().ToString("N")+".png");
            var old=camera.targetTexture;var previous=RenderTexture.active;var rt=RenderTexture.GetTemporary(1280,720,24);
            var texture=new Texture2D(1280,720,TextureFormat.RGB24,false);
            try{camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,1280,720),0,0);texture.Apply();File.WriteAllBytes(path,texture.EncodeToPNG());}
            finally{camera.targetTexture=old;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.DestroyImmediate(texture);}
            return path;
        }
        static void SaveReport()=>WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"latest-trials.json"),JsonUtility.ToJson(new WorkshopTrialReport{results=new List<WorkshopTrialResult>(results)},true));
        public static void Step()
        {
            if(!EditorApplication.isPlaying||!EditorApplication.isPaused)throw new InvalidOperationException("Один шаг требует Play Mode и паузы Unity.");
            session=WorkshopWorld.Session(SceneManager.GetActiveScene());
            if(session==null||!session.GameplaySimulationActive)throw new InvalidOperationException("Сессия не готова к физическому тику.");
            stepStart=session.WorkshopFixedTickCount;stepOldCapture=Time.captureDeltaTime;stepOldScale=Time.timeScale;
            Time.captureDeltaTime=Time.fixedDeltaTime;Time.timeScale=1;stepPending=true;stepRequestedAt=EditorApplication.timeSinceStartup;EditorApplication.Step();
        }
        public static void Draw(GameObject root,Action<Action> execute)
        {
            EditorGUILayout.LabelField("ИСПЫТАНИЯ НА НАСТОЯЩЕЙ МЕХАНИКЕ",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Сценарии запускают PolarityArenaSession, её физические тики и начисление очков. Результат устаревает при изменении предмета или карты. Изолированный стенд временно убирает остальные предметы, но использует ту же игровую сессию.",MessageType.Info);
            DrawOptions(execute);
            preset=EditorGUILayout.Popup("Сценарий",preset,Scenarios);isolated=EditorGUILayout.Toggle("Отдельный стенд",isolated);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Проверить сценарий"))execute(()=>Start(root,false,isolated));
                if(WorkshopUIProbe.Button("Пакет сценариев"))execute(()=>Start(root,true,isolated));
                if(WorkshopUIProbe.Button("Пакет для выделения"))execute(()=>StartMany(WorkshopWorld.SelectedRoots().SelectMany(g=>g.GetComponentsInChildren<RuntimeCollectibleBody>(true)).Select(b=>b.gameObject).Distinct().ToArray(),true,isolated));
                if(WorkshopUIProbe.Button("Сбросить всю сессию"))execute(()=>{
                    if(!EditorApplication.isPlaying)throw new InvalidOperationException("Сначала запустите игру.");
                    Cancel();var game=WorkshopWorld.Session(SceneManager.GetActiveScene());
                    if(game==null)throw new InvalidOperationException("Нет сессии.");game.WorkshopClearTrialDiameter();game.ClearMoveIntentOverride();game.RestartSession();EditorApplication.isPaused=true;
                });
            }
            if(running&&WorkshopUIProbe.Button("Остановить пакет"))execute(Cancel);
            if(EditorApplication.isPlaying){float speed=EditorGUILayout.Slider("Скорость времени",Time.timeScale,.1f,1);if(!running)Time.timeScale=speed;}
            if(active!=null)EditorGUILayout.LabelField(active.scenario+" · "+active.elapsed.ToString("F2")+" c · "+active.ticks+" тиков");
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Info);
            foreach(var item in results)
            {
                bool stale=!EditorApplication.isPlaying&&IsStale(item);
                EditorGUILayout.LabelField(item.scenario+" · "+(stale?"STALE (ранее "+item.status+")":item.status),EditorStyles.boldLabel);
                EditorGUILayout.LabelField(item.reason,EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField("Ожидание / факт",(item.expected=="NO_CAPTURE"?"Без поглощения":"Поглощение один раз")+" / начислений: "+item.scoreEvents);
                EditorGUILayout.LabelField("Условия",item.openingDiameter.ToString("F3")+" м · "+item.timeLimit.ToString("F2")+" с · seed "+item.seed+" · шаг "+item.fixedDeltaTime.ToString("F6"));
                EditorGUILayout.LabelField("Тики / события",item.ticks+" / "+item.scoreEvents);
                DrawComparison(item);
                if(!EditorApplication.isPlaying&&WorkshopUIProbe.Button("Повторить сохранённые условия"))execute(()=>Replay(item));
                if(!string.IsNullOrEmpty(item.screenshot)&&WorkshopUIProbe.Button("Открыть снимок проблемы"))EditorUtility.RevealInFinder(item.screenshot);
            }
            if(WorkshopUIProbe.Button("Открыть папку результатов"))EditorUtility.RevealInFinder(WorkshopPaths.EvidenceRoot);
        }
    }
}
