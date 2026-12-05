using System;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopRoadEditor
    {
        public static string RemovalImpact(GameObject[] roots)
        {
            var ids=roots.SelectMany(r=>r.GetComponentsInChildren<WorkshopRoadSegment>(true)).Select(r=>r.roadId).ToHashSet();
            if(ids.Count==0)return null;
            var network=Network(roots[0].scene,false);if(network==null)return null;
            var rules=network.turns.Where(t=>ids.Contains(network.Edge(t.incoming)?.roadId??"")||ids.Contains(network.Edge(t.outgoing)?.roadId??"")).ToArray();
            int vehicles=WorkshopWorld.InScene<WorkshopRoadFollower>(roots[0].scene).Count(f=>
                f.manualRoute.Any(id=>ids.Contains(network.Edge(id)?.roadId??""))||ids.Contains(network.Edge(f.startEdgeId)?.roadId??""));
            return "Улиц: "+ids.Count+". Ручных правил для удаляемых улиц: "+rules.Length+". Связанных машин: "+vehicles+".\n"+
                "Правила удаляемых улиц уйдут вместе с ними и восстановятся через Undo. Ручной маршрут машины останется видимым, но остановится при разрыве.";
        }
        public static void RemoveAssociatedRules(GameObject[] roots)
        {
            var ids=roots.SelectMany(r=>r.GetComponentsInChildren<WorkshopRoadSegment>(true)).Select(r=>r.roadId).ToHashSet();
            if(ids.Count==0)return;var network=Network(roots[0].scene,false);if(network==null)return;
            Undo.RecordObject(network,"Удаляемые дорожные правила");
            network.turns=network.turns.Where(t=>!ids.Contains(network.Edge(t.incoming)?.roadId??"")&&!ids.Contains(network.Edge(t.outgoing)?.roadId??"")).ToArray();
            foreach(var block in WorkshopWorld.InScene<WorkshopBlock>(roots[0].scene))
            {
                Undo.RecordObject(block,"Правила участка");
                block.internalTurns=block.internalTurns.Where(t=>!ids.Any(id=>t.incoming.StartsWith(id+":",StringComparison.Ordinal)||t.outgoing.StartsWith(id+":",StringComparison.Ordinal))).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(block);
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        }
        public static void ClearRulesForRoad(WorkshopRoadSegment road)
        {
            WorkshopWorld.RequireEdit();if(road==null)throw new ArgumentNullException(nameof(road));
            if(!WorkshopPaths.Confirm("Очистить ручные повороты улицы?",RemovalImpact(new[]{road.gameObject})??road.displayName))return;
            WorkshopCommand.Run("Очистить ручные правила улицы",()=>{
                RemoveAssociatedRules(new[]{road.gameObject});WorkshopWorld.RefreshRoads(road.gameObject.scene);
                WorkshopJournal.Note("Явно очищены ручные повороты улицы: "+road.displayName);
            });
        }
    }
}
