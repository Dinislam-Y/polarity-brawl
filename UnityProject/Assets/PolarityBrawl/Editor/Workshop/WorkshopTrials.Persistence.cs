using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] sealed class WorkshopTrialConditions
    {
        public int schema=1,seed=1729;
        public string scenePath,sceneHash,snapshotPath,snapshotHash;
        public WorkshopSourceStamp[] sources;
    }
    public static partial class WorkshopTrials
    {
        static float originalTimeScale=1,originalFixedStep;
        static float replayFixedStep;
        static UnityEngine.Random.State originalRandom;
        static bool settingsCaptured;
        static void InitializePersistence()
        {
            string path=Path.Combine(WorkshopPaths.EvidenceRoot,"latest-trials.json");
            if(File.Exists(path))
            {
                try{var report=JsonUtility.FromJson<WorkshopTrialReport>(File.ReadAllText(path));if(report?.results!=null)results.AddRange(report.results.TakeLast(384));}
                catch(Exception e){message="Предыдущий отчёт не прочитан: "+e.Message;}
            }
        }
        public static void StartMany(GameObject[] roots,bool batch,bool isolate)
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Испытание заблокировано активной операцией M6B.");
            WorkshopWorld.RequireEdit();if(running)throw new InvalidOperationException("Пакет уже выполняется.");
            if(roots==null||roots.Length==0||roots.Length>64)throw new InvalidOperationException("Выберите от 1 до 64 игровых предметов.");
            var scene=SceneManager.GetActiveScene();
            if(!float.IsFinite(limit)||limit<.25f||limit>120||customOpening&&(!float.IsFinite(opening)||opening<=0))
                throw new InvalidOperationException("Лимит: от 0,25 до 120 с; диаметр положительный и конечный.");
            foreach(var root in roots)if(root==null||root.scene!=scene||!root.TryGetComponent<RuntimeCollectibleBody>(out _))
                throw new InvalidOperationException("Каждая цель должна быть игровым предметом активной карты.");
            WorkshopAnimation.StopPreview();
            foreach(var root in roots)WorkshopObjects.Author(root);
            WorkshopGeometry.EnsureCaptureLibrary(WorkshopWorld.InScene<RuntimeCollectibleBody>(scene));
            var game=WorkshopWorld.Session(scene);if(game==null)throw new InvalidOperationException("Нет игровой сессии.");
            game.WorkshopInvalidateSceneAuthoring();game.ValidateOrThrow();WorkshopDocument.Attach(scene);WorkshopDocument.SaveDraft();
            string run=Path.Combine(WorkshopPaths.EvidenceRoot,"trials",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(run);
            string snapshot=Path.Combine(run,"authoring.unity");
            WorkshopPaths.AtomicBytes(snapshot,Convert.FromBase64String(WorkshopDocument.CaptureSceneText(scene)));
            var conditions=new WorkshopTrialConditions{scenePath=scene.path,sceneHash=WorkshopPaths.FileHash(scene.path),
                seed=seed,snapshotPath=snapshot,snapshotHash=WorkshopPaths.FileHash(snapshot),sources=WorkshopDocument.CaptureSourceStamps()};
            string conditionsPath=Path.Combine(run,"conditions.json");WorkshopPaths.AtomicText(conditionsPath,JsonUtility.ToJson(conditions,true));
            var chosen=batch?SelectedScenarios():new[]{Scenarios[preset]};var cases=roots.SelectMany(root=>chosen.Select(name=>(root,name))).ToArray();
            request=new WorkshopTrialRequest{bodyId=roots[0].GetComponent<RuntimeCollectibleBody>().StableInstanceId,
                scenePath=TrialScenePath(scene.path),sceneHash=TrialSceneHash(conditions.sceneHash),bodyHash=TrialBodyHash(roots[0]),isolated=isolate,
                scenarios=cases.Select(c=>c.name).ToArray(),bodyIds=cases.Select(c=>c.root.GetComponent<RuntimeCollectibleBody>().StableInstanceId).ToArray(),
                bodyHashes=cases.Select(c=>TrialBodyHash(c.root)).ToArray(),seed=seed,timeLimit=limit,openingOverride=customOpening?opening:0,fixedStep=replayFixedStep>0?replayFixedStep:Time.fixedDeltaTime,snapshotPath=snapshot,snapshotHash=conditions.snapshotHash,conditionsPath=conditionsPath};
            RememberPrevious();results.Clear();SaveReport();replayFixedStep=0;SessionState.SetString(RequestKey,JsonUtility.ToJson(request));EnterManual();
        }
        static void CaptureTrialSettings()
        {
            originalTimeScale=Time.timeScale;originalFixedStep=Time.fixedDeltaTime;originalCaptureDelta=Time.captureDeltaTime;originalRandom=UnityEngine.Random.state;settingsCaptured=true;
        }
        static void RestoreTrialSettings()
        {
            if(session!=null){session.ClearMoveIntentOverride();session.WorkshopClearTrialDiameter();session.ScoreCommitted-=Scored;}
            if(settingsCaptured){Time.fixedDeltaTime=originalFixedStep;Time.timeScale=originalTimeScale;Time.captureDeltaTime=originalCaptureDelta;UnityEngine.Random.state=originalRandom;settingsCaptured=false;}
        }
        public static void Cancel()
        {
            if(running&&active!=null)Finish("CANCELLED","Пакет остановлен пользователем.",false);
            running=false;waitingForCaseReady=false;SessionState.EraseString(RequestKey);SessionState.EraseBool("Workshop.ManualStart");RestoreTrialSettings();
            if(EditorApplication.isPlaying)EditorApplication.isPaused=true;
            message="Пакет остановлен; управление и настройки времени освобождены.";
        }
        public static bool IsStale(WorkshopTrialResult result)
        {
            if(result==null||WorkshopPaths.FileHash(result.scenePath)!=result.sceneHash)return true;
            var scene=SceneManager.GetActiveScene();if(scene.path!=result.scenePath)return true;
            var body=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).FirstOrDefault(b=>b.StableInstanceId==result.bodyId);
            return body==null||Fingerprint(body.gameObject)!=result.bodyHash||WorkshopJournal.Revision!=result.editorRevision;
        }
        public static void Replay(WorkshopTrialResult result)
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Повтор испытания заблокирован активной операцией M6B.");
            WorkshopWorld.RequireEdit();if(result==null||string.IsNullOrEmpty(result.conditionsPath)||!File.Exists(result.conditionsPath))
                throw new InvalidOperationException("Для этой старой записи нет сохранённых условий; запустите новое испытание.");
            var c=JsonUtility.FromJson<WorkshopTrialConditions>(File.ReadAllText(result.conditionsPath));
            if(c==null||c.schema!=1||WorkshopPaths.FileHash(c.snapshotPath)!=c.snapshotHash)throw new InvalidOperationException("Снимок условий повреждён или отсутствует.");
            foreach(var source in c.sources??Array.Empty<WorkshopSourceStamp>())
                if(source.path!=c.scenePath&&WorkshopPaths.FileHash(source.path)!=source.hash)
                    throw new InvalidOperationException("Версия зависимости изменилась: "+source.path+". Повтор заблокирован, старый PASS не переносится.");
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            string path=WorkshopPaths.NewAsset("Assets/PolarityBrawl/Editor/Workshop/Replays","Trial_"+Guid.NewGuid().ToString("N"),".unity");
            WorkshopPaths.AtomicBytes(path,File.ReadAllBytes(c.snapshotPath));AssetDatabase.ImportAsset(path);
            WorkshopWorld.Open(path);
            var body=WorkshopWorld.InScene<RuntimeCollectibleBody>(SceneManager.GetActiveScene()).SingleOrDefault(b=>b.StableInstanceId==result.bodyId);
            if(body==null)throw new InvalidOperationException("Цель отсутствует в сохранённом снимке.");
            int selected=Array.IndexOf(Scenarios,result.scenario);if(selected<0)throw new InvalidOperationException("Версия сценария больше не поддерживается.");
            preset=selected;seed=result.seed;limit=result.timeLimit>0?result.timeLimit:8;customOpening=true;opening=result.openingDiameter;replayFixedStep=result.fixedDeltaTime;Selection.activeGameObject=body.gameObject;
            VisualReplayPrepared?.Invoke(SceneManager.GetActiveScene(),body.gameObject);
            StartMany(new[]{body.gameObject},false,result.isolated);
        }
        static bool KeepInIsolation(RuntimeCollectibleBody body)
        {
            if(body==target)return true;
            var truck=target.GetComponent<CargoTruck>();if(truck==null)truck=target.CargoCarrier;
            return truck!=null&&(body==truck.GetComponent<RuntimeCollectibleBody>()||body.CargoCarrier==truck);
        }
    }
}
