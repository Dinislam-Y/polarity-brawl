using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopDraft
    {
        public int schemaVersion=2;
        public string animationState, sceneEncoding;
        public WorkshopSourceStamp[] sources=Array.Empty<WorkshopSourceStamp>();
        public string sourcePath,sourceHash,sceneText,sceneHash,createdUtc;
        public List<WorkshopFieldChange> changes=new();
        public List<string> journal=new();
    }
    [InitializeOnLoad]
    public static partial class WorkshopDocument
    {
        static readonly Dictionary<string,string> SourceHashes=new(StringComparer.Ordinal);
        static int savedRevision=-1;
        static bool busy;
        static string cachedSceneText;
        public static string SourcePath {get;private set;}
        public static string LastError {get;private set;}
        public static string DraftPath=>Path.Combine(WorkshopPaths.DraftRoot,"latest.draft.json");
        static WorkshopDocument()
        {
            SourcePath=SessionState.GetString("Workshop.Document.SourcePath", "");
            EditorApplication.update+=Tick;
            EditorApplication.playModeStateChanged+=PlayState;
            Undo.undoRedoPerformed+=WorkshopJournal.SynchronizeUndo;
        }
        public static string SourceHash(string path)
        {
            if(string.IsNullOrEmpty(path))return "unsaved";
            if(!SourceHashes.TryGetValue(path,out var hash)){string key="Workshop.Source."+WorkshopPaths.Hash(Path.GetFullPath(path));hash=SessionState.GetString(key,"");if(string.IsNullOrEmpty(hash)){hash=WorkshopPaths.FileHash(path);SessionState.SetString(key,hash);}SourceHashes.Add(path,hash);}
            return hash;
        }
        public static void Attach(Scene scene)
        {
            if(!scene.IsValid())return;
            if(SourcePath==scene.path)return;
            SourcePath=scene.path;SourceHash(scene.path);cachedSceneText=null;SessionState.SetString("Workshop.Document.SourcePath",SourcePath);
        }
        public static void AcceptSavedSource(string path) {string hash=WorkshopPaths.FileHash(path);SourceHashes[path]=hash;SessionState.SetString("Workshop.Source."+WorkshopPaths.Hash(Path.GetFullPath(path)),hash);}
        public static void TrackSource(string path) { if(!string.IsNullOrEmpty(path)) SourceHash(path); }
        public static void RequireUnchanged(string path)
        {
            if(SourceHash(path)!=WorkshopPaths.FileHash(path))
                throw new InvalidOperationException("Конфликт: файл изменён другим процессом. Исходник НЕ перезаписан: "+path);
        }
        static void Tick()
        {
            if(WorkshopWriteGuard.IsHandoffActive)return;
            if(busy||EditorApplication.isCompiling||EditorApplication.isUpdating||savedRevision==WorkshopJournal.Revision||
                WorkshopJournal.Operations.Count==0||EditorApplication.timeSinceStartup-WorkshopJournal.LastChangeTime<2)return;
            try { SaveDraft();LastError=null; }catch(Exception e){LastError=e.Message;savedRevision=WorkshopJournal.Revision;}
        }
        public static void SaveDraft()
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Авточерновик остановлен активной операцией M6B.");
            busy=true;
            try
            {
                var scene=SceneManager.GetActiveScene();
                if(!scene.IsValid()||string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("Сначала сохраните новую карту под именем.");
                Attach(scene);
                Directory.CreateDirectory(WorkshopPaths.DraftRoot);
                if(!EditorApplication.isPlaying)
                {
                    cachedSceneText=WorkshopAnimation.WithAuthoredPose(()=>CaptureSceneText(scene));
                }
                if(cachedSceneText==null && EditorApplication.isPlaying && File.Exists(DraftPath))
                {var prior=ReadDraft();if(prior.sourcePath==scene.path)cachedSceneText=Convert.ToBase64String(SceneBytes(prior));}
                if(cachedSceneText==null)throw new InvalidOperationException("Нет авторского снимка до Play. Остановите игру для безопасного черновика.");
                var draft=new WorkshopDraft {sourcePath=SourcePath,sourceHash=SourceHash(SourcePath),sceneText=cachedSceneText,
                    sceneEncoding="base64",sceneHash=WorkshopPaths.HashBytes(Convert.FromBase64String(cachedSceneText)),createdUtc=DateTime.UtcNow.ToString("O"),
                    changes=new List<WorkshopFieldChange>(WorkshopJournal.Changes),journal=new List<string>(WorkshopJournal.Operations),
                    animationState=WorkshopAnimation.ExportDraft(),sources=CaptureSourceStamps()};
                WriteDraft(draft);savedRevision=WorkshopJournal.Revision;
            }
            finally{busy=false;}
        }
        public static WorkshopDraft ReadDraft()
        {
            return ParseDraft(File.ReadAllText(DraftPath));
        }
        public static void Recover()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Остановите Play для восстановления.");
            var draft=ReadDraft();
            if(WorkshopPaths.FileHash(draft.sourcePath)!=draft.sourceHash)
                throw new InvalidOperationException("Исходная карта изменилась. Черновик сохранён; автоматическая перезапись заблокирована.");
            if(!WorkshopPaths.Confirm("Восстановить черновик?","Будет открыта отдельная восстановленная копия. Исходная карта не заменяется."))return;
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            var path=WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Recovered","Recovered_"+Path.GetFileNameWithoutExtension(draft.sourcePath),".unity");
            RestoreDraft(draft,path);
        }
        static void PlayState(PlayModeStateChange state)
        {
            if(WorkshopWriteGuard.IsHandoffActive)return;
            if(state==PlayModeStateChange.ExitingEditMode && WorkshopJournal.Operations.Count>0)
            {try{SaveDraft();}catch(Exception e){LastError=e.Message;}}
            if(state==PlayModeStateChange.EnteredEditMode && WorkshopJournal.Changes.Any(c=>c.fromPlay))
                EditorApplication.delayCall+=()=>{
                    if(WorkshopPaths.Confirm("Авторские правки из Play","Применить только изменения, сделанные через мастерскую? Скорости, счёт и упавшие позиции не переносятся."))
                    {
                        try { ApplyPlayChanges(); }
                        catch(Exception e) { LastError=e.Message; }
                    }
                };
        }
        public static void SaveScene()
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Сохранение карты заблокировано активной операцией M6B.");
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Остановите Play: сохранять последствия испытания запрещено.");
            var scene=SceneManager.GetActiveScene();Attach(scene);
            if(string.IsNullOrEmpty(scene.path))throw new InvalidOperationException("Используйте «Сохранить карту как».");
            RequireUnchanged(scene.path);
            if(!WorkshopPaths.Confirm("Сохранить карту",scene.path+"\nПроверьте список авторских изменений в разделе «Изменения»."))return;
            SaveSceneSnapshot(scene);
        }
        public static void ReloadSource()
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Перезагрузка карты заблокирована активной операцией M6B.");
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Остановите Play.");
            var path=SceneManager.GetActiveScene().path;
            if(string.IsNullOrEmpty(path)||!WorkshopPaths.Confirm("Отбросить авторские правки?","Будет загружена сохранённая версия карты. Авточерновик останется."))return;
            EditorSceneManager.OpenScene(path);AcceptSavedSource(path);WorkshopJournal.Clear();
        }
    }
}
