using System;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopRoadEditor
    {
        static void MergeBlockRules(Scene scene,Plan plan)
        {
            var network=Network(scene);var extra=WorkshopWorld.InScene<WorkshopBlock>(scene)
                .SelectMany(b=>b.internalTurns??Array.Empty<WorkshopTurnRule>()).ToArray();
            if(extra.Length==0)return;
            Undo.RecordObject(network,"Внутренние правила участка");
            foreach(var rule in extra)
            {
                if(network.turns.Any(t=>t.incoming==rule.incoming&&t.outgoing==rule.outgoing))continue;
                if(!plan.edges.Any(e=>e.id==rule.incoming)||!plan.edges.Any(e=>e.id==rule.outgoing))
                    throw new InvalidOperationException("Соединение изменяет внутренний ручной поворот участка. Пересмотрите соединители, правило не потеряно.");
                network.turns=network.turns.Concat(new[]{new WorkshopTurnRule{incoming=rule.incoming,outgoing=rule.outgoing,allowed=rule.allowed}}).ToArray();
            }
        }
        static void ValidateFollowerRoutes(Scene scene,Plan plan)
        {
            foreach(var follower in WorkshopWorld.InScene<WorkshopRoadFollower>(scene))
            {
                Undo.RecordObject(follower,"Проверить маршрут");
                follower.validationNotice="";
                var manual=follower.manualRoute??Array.Empty<string>();
                for(int i=0;i<manual.Length;i++)
                {
                    var edge=plan.edges.FirstOrDefault(e=>e.id==manual[i]);
                    var prior=i>0?plan.edges.FirstOrDefault(e=>e.id==manual[i-1]):null;
                    if(edge==null||i>0&&(prior==null||prior.to!=edge.from))
                    {follower.validationNotice="Ручной маршрут разорван. Машина остановлена до исправления.";break;}
                }
                if(manual.Length==0&&!plan.edges.Any(e=>e.id==follower.startEdgeId))
                    follower.startEdgeId=Network(scene).Nearest(follower.transform.position,follower.transform.forward)?.id;
                PrefabUtility.RecordPrefabInstancePropertyModifications(follower);
            }
        }
        public static void SetModuleShape(WorkshopRoadSegment road,int shape)
        {
            WorkshopWorld.RequireEdit();if(road==null||!road.modular)throw new InvalidOperationException("Выберите дорожный модуль.");
            var bounds=WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(road.gameObject));
            WorkshopCommand.Run("Соединители модуля",()=>{
                Undo.RecordObject(road,"Соединители модуля");var c=bounds.center;c.y=bounds.min.y;
                if(shape==0){road.points=new[]{c+Vector3.back*bounds.extents.z,c+Vector3.forward*bounds.extents.z};road.connections=Array.Empty<WorkshopRoadConnection>();}
                else if(shape==1){road.points=new[]{c+Vector3.back*bounds.extents.z,c,c+Vector3.right*bounds.extents.x};road.connections=Array.Empty<WorkshopRoadConnection>();}
                else
                {
                    road.points=new[]{c,c+Vector3.back*bounds.extents.z,c+Vector3.forward*bounds.extents.z,c+Vector3.right*bounds.extents.x,c+Vector3.left*bounds.extents.x};
                    road.connections=Enumerable.Range(1,shape==2?3:4).Select(i=>new WorkshopRoadConnection{from=0,to=i}).ToArray();
                }
                road.revision++;PrefabUtility.RecordPrefabInstancePropertyModifications(road);WorkshopWorld.RefreshRoads(road.gameObject.scene);
                WorkshopJournal.Note("Изменена топология дорожного модуля");
            });
        }
        public static void SetRoute(WorkshopRoadFollower follower,string[] edges,bool loop)
        {
            WorkshopWorld.RequireEdit();if(follower==null||follower.network==null)throw new InvalidOperationException("Нет дорожной сети.");
            edges??=Array.Empty<string>();var n=follower.network;
            if(edges.Any(id=>n.Edge(id)==null))throw new InvalidOperationException("Неизвестное ребро маршрута.");
            for(int i=1;i<edges.Length;i++)if(!n.Allowed(edges[i-1],edges[i]))throw new InvalidOperationException("Разрыв или запрещённый поворот.");
            if(loop&&edges.Length>0&&!n.Allowed(edges[^1],edges[0]))throw new InvalidOperationException("Маршрут не замкнут.");
            WorkshopCommand.Run("Маршрут машины",()=>{Undo.RecordObject(follower,"Маршрут машины");follower.manualRoute=edges.ToArray();follower.loop=loop;follower.validationNotice="";follower.ResetRoute();PrefabUtility.RecordPrefabInstancePropertyModifications(follower);WorkshopJournal.Note("Сохранён "+(edges.Length==0?"автоматический":"ручной")+" маршрут");});
        }
        public static string EdgeLabel(WorkshopRoadNetwork network,WorkshopRoadEdge edge)
        {
            var road=WorkshopWorld.InScene<WorkshopRoadSegment>(network.gameObject.scene).FirstOrDefault(r=>r.roadId==edge.roadId);
            string name=road!=null?road.displayName:"Улица";
            return name+" · "+network.Node(edge.from)?.position.ToString("F0")+" → "+network.Node(edge.to)?.position.ToString("F0")+(edge.major?" · главная":"");
        }
    }
}
