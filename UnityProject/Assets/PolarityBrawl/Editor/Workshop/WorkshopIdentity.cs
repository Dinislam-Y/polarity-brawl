using System;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopIdentity
    {
        public static void Reidentify(GameObject[] roots)
        {
            var roads = roots.SelectMany(r => r.GetComponentsInChildren<WorkshopRoadSegment>(true)).Distinct().ToArray();
            var ids = new Dictionary<string,string>(StringComparer.Ordinal);
            foreach (var road in roads)
            {
                if (string.IsNullOrEmpty(road.roadId) || ids.ContainsKey(road.roadId))
                    throw new InvalidOperationException("Исходный участок содержит неоднозначные ID дорог.");
                ids.Add(road.roadId, Guid.NewGuid().ToString("N"));
            }
            foreach (var root in roots) WorkshopObjects.NewIds(root);
            foreach (var road in roads)
            {
                Undo.RecordObject(road, "Новый ID дороги"); road.roadId = ids[road.roadId];
                PrefabUtility.RecordPrefabInstancePropertyModifications(road);
            }
            foreach (var network in roots.SelectMany(r => r.GetComponentsInChildren<WorkshopRoadNetwork>(true)).Distinct())
            {
                Undo.RecordObject(network, "Новый ID сети"); network.networkId = Guid.NewGuid().ToString("N");
                foreach (var edge in network.edges) { edge.id = Remap(edge.id); edge.roadId = Remap(edge.roadId); }
                network.turns = network.turns.Select(Rule).ToArray(); network.ResetReservations(); network.revision++;
                PrefabUtility.RecordPrefabInstancePropertyModifications(network);
            }
            foreach (var follower in roots.SelectMany(r => r.GetComponentsInChildren<WorkshopRoadFollower>(true)).Distinct())
            {
                Undo.RecordObject(follower, "Новые связи маршрута"); follower.startEdgeId = Remap(follower.startEdgeId);
                follower.manualRoute = follower.manualRoute.Select(Remap).ToArray(); follower.ResetRoute();
                PrefabUtility.RecordPrefabInstancePropertyModifications(follower);
            }
            foreach (var block in roots.SelectMany(r => r.GetComponentsInChildren<WorkshopBlock>(true)).Distinct())
            {
                Undo.RecordObject(block, "Новый ID участка"); block.blockId = Guid.NewGuid().ToString("N");
                block.internalTurns = block.internalTurns.Select(Rule).ToArray(); block.portRoadIds = block.portRoadIds.Select(Remap).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(block);
            }
            WorkshopTurnRule Rule(WorkshopTurnRule value) => new WorkshopTurnRule {
                incoming = Remap(value.incoming), outgoing = Remap(value.outgoing), allowed = value.allowed };
            string Remap(string value)
            {
                if (string.IsNullOrEmpty(value)) return value;
                foreach (var pair in ids)
                    if (value == pair.Key || value.StartsWith(pair.Key + ":", StringComparison.Ordinal)) return pair.Value + value.Substring(pair.Key.Length);
                return value;
            }
        }
    }
}
