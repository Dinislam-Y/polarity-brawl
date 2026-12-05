using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopSave
    {
        public static void SaveInstance(GameObject target)
        {
            Require(target);var path=target.scene.path;
            string id=Identity(target);
            if(string.IsNullOrEmpty(path)||string.IsNullOrEmpty(id))throw new InvalidOperationException("Нужны сохранённая карта и устойчивый ID предмета.");
            WorkshopDocument.RequireUnchanged(path);
            if(WorkshopPaths.Confirm("Сохранить экземпляр",path+"\nДругие предметы не включаются.\n"+Difference(target)))SaveInstanceSnapshot(target);
        }
        static string Identity(GameObject target)=>target.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId??target.GetComponent<WorkshopObjectAuthoring>()?.authoringId;
        public static void SaveInstanceSnapshot(GameObject target)
        {
            WorkshopWriteLease.Require();
            Require(target);var path=target.scene.path;WorkshopPaths.RequireAssetPath(path,".unity");WorkshopDocument.RequireUnchanged(path);
            string id=Identity(target);if(string.IsNullOrEmpty(id))throw new InvalidOperationException("У предмета нет устойчивого ID.");
            var originalScene=target.scene;
            // Open a read-only preview of saved bytes. Unlike importing a copied binary scene,
            // this does not reconstruct the live scene or invalidate its objects/Undo history.
            var stage=EditorSceneManager.OpenPreviewScene(path);
            try
            {
                WorkshopSelectiveSave.Save(target,stage);
                WorkshopDocument.AcceptSavedSource(path);WorkshopJournal.AcceptChanges(path,id);
                WorkshopJournal.Note("Сохранён только экземпляр: "+id);
            }
            finally
            {
                if(stage.IsValid())EditorSceneManager.ClosePreviewScene(stage);
                if(originalScene.IsValid()&&originalScene.isLoaded)SceneManager.SetActiveScene(originalScene);
                if(target!=null)Selection.activeGameObject=target;
            }
        }
        static GameObject ResolveSavedIdentity(Scene scene,string identity)
        {
            if(!scene.IsValid()||!scene.isLoaded)return null;
            return WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).FirstOrDefault(b=>b.StableInstanceId==identity)?.gameObject??
                WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene).FirstOrDefault(a=>a.authoringId==identity)?.gameObject;
        }
        public static void SavePrefab(GameObject target)
        {
            Require(target);string path=PrefabPath(target);WorkshopDocument.RequireUnchanged(path);
            if(WorkshopPaths.Confirm("Записать общий prefab?",path+"\nКорневая позиция и поворот не записываются.\nВсе наследующие экземпляры получат базовую правку.\n"+Difference(target)))SavePrefabSnapshot(target,path);
        }
        static string PrefabPath(GameObject target)
        {
            var prefab=PrefabUtility.GetCorrespondingObjectFromSource(target);
            if(prefab==null||PrefabUtility.IsPartOfModelPrefab(prefab)||prefab.transform.parent!=null)
                throw new InvalidOperationException("Выберите корень собственного prefab, не FBX и не вложенную деталь.");
            if(target.transform.parent!=null&&Vector3.Distance(target.transform.parent.lossyScale,Vector3.one)>.0001f)
                throw new InvalidOperationException("Для общего prefab нужен единичный масштаб родителя.");
            return AssetDatabase.GetAssetPath(prefab);
        }
        public static void SavePrefabSnapshot(GameObject target,string path)
        {
            WorkshopWriteLease.Require();
            Require(target);WorkshopPaths.RequireAssetPath(path,".prefab");
            if(PrefabPath(target)!=path)throw new InvalidOperationException("Цель не является исходным prefab выбранного объекта.");
            WorkshopDocument.RequireUnchanged(path);WorkshopPrefabSnapshot.ValidateReferences(target);
            var contents=PrefabUtility.LoadPrefabContents(path);
            try
            {
                var references=WorkshopPrefabSnapshot.Apply(target,contents,path);
                using var resources=new WorkshopAssetPromotion(contents,references);
                foreach(var body in contents.GetComponentsInChildren<RuntimeCollectibleBody>(true))body.ValidateOrThrow();
                WorkshopDocument.RequireUnchanged(path);
                // Preserve the working instance's default placement overrides during native prefab reimport.
                PrefabUtility.RecordPrefabInstancePropertyModifications(target.transform);
                WorkshopPrefabCommit.Apply(target,references);
                resources.Commit();WorkshopDocument.AcceptSavedSource(path);WorkshopJournal.Note("Сохранён prefab: "+path);
            }
            finally{PrefabUtility.UnloadPrefabContents(contents);}
        }
        public static void SaveProfile(GameObject target)
        {
            Require(target);string reason=ScopeReason(target,2);if(reason!=null)throw new InvalidOperationException(reason);
            var definition=target.GetComponent<CollectibleAuthoring>().definition;var profile=target.GetComponent<WorkshopObjectAuthoring>();
            string path=AssetDatabase.GetAssetPath(definition);
            if(WorkshopPaths.Confirm("Общий профиль",path+"\nИзменяются только масса и награда общего описания.\nМасса: "+definition.mass+" → "+profile.mass+"\nНаграда: "+(definition.value*.5)+" → "+(profile.valueHalfUnits*.5)))SaveProfileSnapshot(target);
        }
        public static void SaveProfileSnapshot(GameObject target)
        {
            WorkshopWriteLease.Require();
            Require(target);string reason=ScopeReason(target,2);if(reason!=null)throw new InvalidOperationException(reason);
            var definition=target.GetComponent<CollectibleAuthoring>().definition;var profile=target.GetComponent<WorkshopObjectAuthoring>();
            string path=AssetDatabase.GetAssetPath(definition);WorkshopDocument.RequireUnchanged(path);
            if(!float.IsFinite(profile.mass)||profile.mass<=0||profile.valueHalfUnits<=0)throw new InvalidOperationException("Невалидные масса или награда.");
            Undo.RecordObject(definition,"Общий профиль");definition.mass=profile.mass;definition.value=profile.valueHalfUnits;definition.workshopUseDefinitionBalance=true;
            EditorUtility.SetDirty(definition);AssetDatabase.SaveAssetIfDirty(definition);
            WorkshopDocument.AcceptSavedSource(path);WorkshopJournal.Note("Сохранён профиль: "+path);
        }
        public static string ScopeReason(GameObject target,int selectedScope)
        {
            if(EditorApplication.isPlaying)return "Остановите испытание. Исходники не записываются из Play.";
            if(target==null||EditorUtility.IsPersistent(target))return "Выберите рабочий экземпляр на карте.";
            if(selectedScope==0)return string.IsNullOrEmpty(target.scene.path)?"Сначала сохраните новую карту.":null;
            if(selectedScope==1){try{PrefabPath(target);return null;}catch(Exception e){return e.Message;}}
            var definition=target.GetComponent<CollectibleAuthoring>()?.definition;var author=target.GetComponent<WorkshopObjectAuthoring>();
            if(definition==null||author==null||!author.hasBalanceOverride)return "Нет авторской правки общего физического профиля.";
            var path=AssetDatabase.GetAssetPath(definition);
            return string.IsNullOrEmpty(path)||path.EndsWith(".unity",StringComparison.Ordinal)?"Описание встроено в карту; общий профиль требует отдельного .asset.":null;
        }
    }
}
