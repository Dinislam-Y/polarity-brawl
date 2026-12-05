using System;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        WorkshopRoadEditor.Plan roadPlan;
        int incomingIndex,outgoingIndex;
        string manualRouteText="";
        int moduleShape;
        string pickedIncoming;
        void DrawRoads()
        {
            EditorGUILayout.LabelField("СТРОИТЕЛЬСТВО ДОРОГ",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Рисование: щёлкайте точки в Scene View, затем завершите дорогу. Модули: разместите готовый prefab из каталога и задайте его соединители. Покрытие и маршруты сохраняются отдельно от интерфейса редактора.",MessageType.Info);
            roadWidth=EditorGUILayout.FloatField("Ширина, м",roadWidth);WorkshopUIProbe.Mark("road-width",GUILayoutUtility.GetLastRect());
            twoWay=EditorGUILayout.Toggle("Двусторонняя",twoWay);WorkshopUIProbe.Mark("road-two-way",GUILayoutUtility.GetLastRect());
            major=EditorGUILayout.Toggle("Главная дорога",major);WorkshopUIProbe.Mark("road-major",GUILayoutUtility.GetLastRect());
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Рисовать дорогу")){SetTool(WorkshopTool.Road);tab=2;}
                using(new EditorGUI.DisabledScope(roadPoints.Count<2))
                    if(WorkshopUIProbe.Button("Завершить: "+roadPoints.Count+" точек"))Execute(()=>{
                        var road=WorkshopRoadEditor.Create(roadPoints,roadWidth,twoWay,major);roadPoints.Clear();
                        Selection.activeGameObject=road.gameObject;SetTool(WorkshopTool.Select);roadPlan=null;
                    });
                if(WorkshopUIProbe.Button("Убрать точки")){roadPoints.Clear();SceneView.RepaintAll();}
            }
            if(target!=null&&!EditorUtility.IsPersistent(target))
            {
                var road=target.GetComponent<WorkshopRoadSegment>();
                if(road==null)
                {
                    if(WorkshopUIProbe.Button("Сделать выбранный prefab дорожным модулем"))Execute(()=>WorkshopRoadEditor.ConvertModule(target));
                }
                else
                {
                    EditorGUILayout.LabelField("Выбранная дорога",road.displayName);
                    if(road.modular){moduleShape=EditorGUILayout.Popup("Форма соединения",moduleShape,new[]{"Прямая","Поворот","Т-образная","Перекрёсток"});if(WorkshopUIProbe.Button("Задать соединители формы"))Execute(()=>WorkshopRoadEditor.SetModuleShape(road,moduleShape));}
                    EditorGUI.BeginChangeCheck();float width=EditorGUILayout.FloatField("Ширина участка",road.width);WorkshopUIProbe.Mark("segment-width",GUILayoutUtility.GetLastRect());
                    bool both=EditorGUILayout.Toggle("Два направления",road.twoWay);WorkshopUIProbe.Mark("segment-two-way",GUILayoutUtility.GetLastRect());
                    bool priority=EditorGUILayout.Toggle("Приоритет главной",road.majorRoad);WorkshopUIProbe.Mark("segment-major",GUILayoutUtility.GetLastRect());
                    bool connect=EditorGUILayout.Toggle("Соединять пересечения",road.joinIntersections);WorkshopUIProbe.Mark("segment-connect",GUILayoutUtility.GetLastRect());
                    if(EditorGUI.EndChangeCheck())Execute(()=>{
                        WorkshopWorld.RequireEdit();if(!float.IsFinite(width)||width<.25f)throw new ArgumentException("Ширина должна быть не меньше 0,25 м.");
                        WorkshopRoadEditor.EditRoad(road,"Свойства дороги",()=>{road.width=width;road.twoWay=both;road.majorRoad=priority;road.joinIntersections=connect;});roadPlan=null;
                    });
                    if(WorkshopUIProbe.Button("Удалить участок дороги"))Execute(WorkshopWorld.Delete);
                    if(advanced&&WorkshopUIProbe.Button("Очистить ручные повороты этой улицы"))Execute(()=>WorkshopRoadEditor.ClearRulesForRoad(road));
                }
            }
            GUILayout.Space(8);EditorGUILayout.LabelField("СОЕДИНЕНИЯ И МАРШРУТЫ",EditorStyles.boldLabel);
            var scene=SceneManager.GetActiveScene();var network=WorkshopRoadEditor.Network(scene,false);
            if(WorkshopUIProbe.Button("Предложить дорожную сеть"))Execute(()=>roadPlan=WorkshopRoadEditor.BuildPlan(WorkshopWorld.InScene<WorkshopRoadSegment>(scene)));
            if(roadPlan!=null)
            {
                EditorGUILayout.LabelField("Предложение",$"{roadPlan.nodes.Length} узлов · {roadPlan.edges.Length} направлений · {roadPlan.Junctions} перекрёстков");
                if(WorkshopUIProbe.Button("Применить предложенную сеть"))Execute(()=>{
                    WorkshopRoadEditor.ApplyPlan(scene,roadPlan);roadPlan=null;
                });
            }
            if(network==null)return;
            EditorGUILayout.LabelField("Сохранённая сеть",network.edges.Length+" направлений · версия "+network.revision);
            var names=network.edges.Select(e=>WorkshopRoadEditor.EdgeLabel(network,e)).ToArray();
            EditorGUILayout.HelpBox("Стрелки в Scene View: нажмите въезд, затем выезд — переключится разрешение поворота. Жёлтые стрелки обозначают главную улицу.",MessageType.Info);
            if(names.Length>0)
            {
                incomingIndex=EditorGUILayout.Popup("Въезд",Mathf.Clamp(incomingIndex,0,names.Length-1),names);WorkshopUIProbe.Mark("route-incoming",GUILayoutUtility.GetLastRect());
                var entry=network.edges[incomingIndex];var exits=network.edges.Where(e=>e.from==entry.to).ToArray();
                if(exits.Length>0)
                {
                    outgoingIndex=EditorGUILayout.Popup("Выезд",Mathf.Clamp(outgoingIndex,0,exits.Length-1),exits.Select(e=>WorkshopRoadEditor.EdgeLabel(network,e)).ToArray());WorkshopUIProbe.Mark("route-outgoing",GUILayoutUtility.GetLastRect());
                    var exit=exits[outgoingIndex];bool allowed=network.Allowed(entry.id,exit.id);
                    if(WorkshopUIProbe.Button(allowed?"Запретить этот поворот":"Разрешить этот поворот"))Execute(()=>{
                        WorkshopWorld.RequireEdit();Undo.RecordObject(network,"Правило поворота");
                        network.turns=network.turns.Where(t=>t.incoming!=entry.id||t.outgoing!=exit.id)
                            .Concat(new[]{new WorkshopTurnRule{incoming=entry.id,outgoing=exit.id,allowed=!allowed}}).ToArray();
                        network.revision++;WorkshopJournal.Note("Изменён поворот "+entry.id+" → "+exit.id);
                    });
                }
                if(advanced&&WorkshopUIProbe.Button("Удалить только устаревшие правила поворотов"))Execute(()=>{
                    WorkshopWorld.RequireEdit();Undo.RecordObject(network,"Устаревшие правила");
                    network.turns=network.turns.Where(t=>network.Edge(t.incoming)!=null&&network.Edge(t.outgoing)!=null&&network.Edge(t.incoming).to==network.Edge(t.outgoing).from).ToArray();
                    WorkshopJournal.Note("Удалены устаревшие правила");
                });
            }
            if(target!=null&&!EditorUtility.IsPersistent(target))
            {
                if(WorkshopUIProbe.Button("Назначить выбранной машине дорожный маршрут"))Execute(()=>WorkshopRoadEditor.AssignVehicle(target));
                var follower=target.GetComponent<WorkshopRoadFollower>();
                if(follower!=null)
                {
                    EditorGUILayout.LabelField("Состояние машины",EditorApplication.isPlaying?follower.Status:"До запуска");
                    EditorGUILayout.LabelField("Маршрут",follower.manualRoute.Length==0?"Автоматический":"Ручной · "+follower.manualRoute.Length+" участков");
                    if(!string.IsNullOrEmpty(follower.validationNotice))EditorGUILayout.HelpBox(follower.validationNotice,MessageType.Warning);
                    if(names.Length>0&&WorkshopUIProbe.Button("Добавить выбранный выше въезд в маршрут"))Execute(()=>WorkshopRoadEditor.SetRoute(follower,follower.manualRoute.Concat(new[]{network.edges[incomingIndex].id}).ToArray(),false));
                    if(follower.manualRoute.Length>0&&WorkshopUIProbe.Button("Убрать последний участок маршрута"))Execute(()=>WorkshopRoadEditor.SetRoute(follower,follower.manualRoute.Take(follower.manualRoute.Length-1).ToArray(),false));
                    if(advanced)manualRouteText=EditorGUILayout.TextField("ID через ; (технический ввод)",manualRouteText);
                    if(advanced&&WorkshopUIProbe.Button("Применить ручной маршрут"))Execute(()=>{
                        WorkshopWorld.RequireEdit();var ids=manualRouteText.Split(';').Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
                        if(ids.Any(id=>network.Edge(id)==null))throw new InvalidOperationException("В маршруте есть неизвестное направление.");
                        for(int i=1;i<ids.Length;i++)if(!network.Allowed(ids[i-1],ids[i]))throw new InvalidOperationException("Маршрут разорван или содержит запрещённый поворот.");
                        WorkshopRoadEditor.SetRoute(follower,ids,false);
                    });
                    if(WorkshopUIProbe.Button("Вернуть автоматический маршрут"))Execute(()=>{
                        WorkshopRoadEditor.SetRoute(follower,Array.Empty<string>(),true);
                    });
                }
            }
        }
    }
}
