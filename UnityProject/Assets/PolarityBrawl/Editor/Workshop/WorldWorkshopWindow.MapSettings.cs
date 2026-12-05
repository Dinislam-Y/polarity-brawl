using System;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        [SerializeField] bool mapSettings;
        void DrawMapSettings()
        {
            mapSettings=EditorGUILayout.Foldout(mapSettings,"Параметры карты: старт, камера, пополнение",true);
            if(!mapSettings)return;
            var scene=SceneManager.GetActiveScene();var game=WorkshopWorld.Session(scene);
            if(game==null){EditorGUILayout.HelpBox("Откройте игровую карту.",MessageType.Info);return;}
            using(new EditorGUI.DisabledScope(EditorApplication.isPlaying))
            {
                var so=new SerializedObject(game);var spawn=so.FindProperty("spawnXZ");
                EditorGUI.BeginChangeCheck();var point=EditorGUILayout.Vector2Field("Старт X / Z, м",spawn.vector2Value);
                if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopMapSettings.SetSpawn(game,point));
                if(GUILayout.Button("Старт в центре рабочего вида"))Execute(()=>{
                    var view=SceneView.lastActiveSceneView;if(view==null)throw new InvalidOperationException("Откройте Scene View.");
                    WorkshopMapSettings.SetSpawn(game,new Vector2(view.pivot.x,view.pivot.z));
                });
                var camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).FirstOrDefault();
                if(camera!=null)
                {
                    var settings=new SerializedObject(camera);
                    bool custom=settings.FindProperty("workshopCustomFraming").boolValue;
                    EditorGUI.BeginChangeCheck();custom=EditorGUILayout.Toggle("Свой профиль игровой камеры",custom);
                    float size=EditorGUILayout.FloatField("Размер обзора, м",camera.LandscapeOrthographicSize);
                    var angles=EditorGUILayout.Vector3Field("Ракурс камеры, °",camera.FixedEulerAngles);
                    var offset=EditorGUILayout.Vector3Field("Смещение камеры, м",camera.LandscapeRelativeOffset);
                    float damping=EditorGUILayout.Slider("Сглаживание камеры, с",camera.DampingSeconds,.01f,2);
                    if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopMapSettings.SetCamera(camera,custom,size,angles,offset,damping));
                    EditorGUILayout.HelpBox("Профиль сохраняется в этой карте. Рабочие виды сверху/сбоку не меняют игровую камеру. Без своего профиля действует исходная камера проекта.",MessageType.None);
                }
                foreach(var section in WorkshopWorld.InScene<ArenaMicroScene>(scene))
                {
                    var data=new SerializedObject(section);var independent=data.FindProperty("independentSlotReceipt");
                    using(new EditorGUI.DisabledScope(independent!=null&&independent.boolValue))
                    {
                        EditorGUI.BeginChangeCheck();bool enabled=EditorGUILayout.Toggle("Пополнение: "+section.ClusterId,section.ReplenishmentEnabled);
                        if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopCommand.Run("Пополнение участка",()=>{
                            Undo.RecordObject(section,"Пополнение участка");section.ConfigureReplenishment(enabled);section.ValidateOrThrow();
                            PrefabUtility.RecordPrefabInstancePropertyModifications(section);WorkshopJournal.Note("Пополнение "+section.ClusterId+": "+enabled);
                        }));
                    }
                }
            }
        }
    }
}
