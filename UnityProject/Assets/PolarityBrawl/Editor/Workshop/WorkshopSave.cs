using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopSave
    {
        static int scope;static Vector2 scroll;
        public static string ScopeLabel=>new[]{"Экземпляр сцены","Исходный prefab","Общий профиль"}[scope];
        public static void Draw(GameObject target,Action<Action> execute)
        {
            EditorGUILayout.LabelField("ЯВНОЕ СОХРАНЕНИЕ",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("В Play правки временные. После остановки переносятся только ваши команды, не скорости, счёт и последствия падения.",MessageType.Info);
            scope=EditorGUILayout.Popup("Куда записать",scope,new[]{"Выбранный экземпляр сцены","Исходный prefab","Общее описание / профиль"});WorkshopUIProbe.Mark("save-scope",GUILayoutUtility.GetLastRect());
            string reason=ScopeReason(target,scope);
            if(reason!=null)EditorGUILayout.HelpBox(reason,MessageType.Info);
            using(new EditorGUI.DisabledScope(reason!=null))
                if(WorkshopUIProbe.Button("Сохранить выбранную цель",GUILayout.Height(28)))execute(()=>{
                    if(scope==0)SaveInstance(target);else if(scope==1)SavePrefab(target);else SaveProfile(target);
                });
            using(new EditorGUI.DisabledScope(EditorApplication.isPlaying))
                if(WorkshopUIProbe.Button("Сохранить всю карту"))execute(WorkshopDocument.SaveScene);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Черновик сейчас"))execute(WorkshopDocument.SaveDraft);
                using(new EditorGUI.DisabledScope(!File.Exists(WorkshopDocument.DraftPath)||EditorApplication.isPlaying))
                    if(WorkshopUIProbe.Button("Восстановить черновик"))execute(WorkshopDocument.Recover);
            }
            using(new EditorGUI.DisabledScope(EditorApplication.isPlaying))
            {
                if(WorkshopUIProbe.Button("Перечитать исходник — черновик оставить"))execute(WorkshopDocument.ReloadSource);
                if(WorkshopUIProbe.Button("Отбросить правки и текущий черновик"))execute(WorkshopDocument.DiscardDraftAndReload);
            }
            EditorGUILayout.Space();EditorGUILayout.LabelField("БЫЛО → СТАЛО",EditorStyles.boldLabel);
            scroll=EditorGUILayout.BeginScrollView(scroll,GUILayout.MinHeight(120),GUILayout.MaxHeight(320));
            foreach(var change in WorkshopJournal.Changes.AsEnumerable().Reverse().Take(200))
            {
                EditorGUILayout.LabelField(change.label+" · "+change.property,EditorStyles.boldLabel);
                EditorGUILayout.LabelField(WorkshopPropertyValue.Display(change.before)+" → "+WorkshopPropertyValue.Display(change.after),EditorStyles.wordWrappedLabel);
                EditorGUILayout.LabelField(change.sourcePath,EditorStyles.wordWrappedMiniLabel);
                if(change.fromPlay)EditorGUILayout.LabelField("Временная авторская правка из Play",EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField("ЖУРНАЛ ОПЕРАЦИЙ",EditorStyles.boldLabel);
            foreach(var entry in WorkshopJournal.Operations.AsEnumerable().Reverse().Take(40))
                EditorGUILayout.LabelField(entry,EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.HelpBox("После перезапуска восстанавливаются данные и журнал, но не прежний стек Unity Undo. Новые операции снова отменяемы.",MessageType.None);
        }
        static void Require(GameObject target)
        {
            WorkshopWorld.RequireEdit();WorkshopObjects.RequireEditable(target);WorkshopAnimation.StopPreview();
            if(WorkshopGeometry.HasShearOrInvalidScale(target.transform))throw new InvalidOperationException("Исправьте отражение или shear перед сохранением.");
            if(target.TryGetComponent<RuntimeCollectibleBody>(out var body))body.ValidateOrThrow();
        }
        static string Difference(GameObject target)
        {
            string id=Identity(target);
            var changes=WorkshopJournal.Changes.Where(c=>c.bodyId==id).ToArray();
            string details=changes.Length==0?"Проверьте структурные операции в журнале.":
                string.Join("\n",changes.TakeLast(12).Select(c=>c.property+": "+WorkshopPropertyValue.Display(c.before)+" → "+WorkshopPropertyValue.Display(c.after)));
            return target.name+" · оболочек: "+target.GetComponentsInChildren<Collider>(true).Length+"\n"+details;
        }
    }
}
