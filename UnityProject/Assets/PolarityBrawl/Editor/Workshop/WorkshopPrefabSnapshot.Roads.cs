using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopPrefabSnapshot
    {
        static void RemapRoadIdentities(GameObject source, GameObject destination,
            Dictionary<Object, Object> map, Dictionary<WorkshopRoadSegment, string> baseline)
        {
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var road in source.GetComponentsInChildren<WorkshopRoadSegment>(true))
            {
                var copy = (WorkshopRoadSegment)map[road];
                if (string.IsNullOrEmpty(road.roadId) || ids.ContainsKey(road.roadId))
                    throw new InvalidOperationException("Неоднозначные идентификаторы дорог участка.");
                ids.Add(road.roadId, baseline.TryGetValue(copy, out var original) && !string.IsNullOrEmpty(original)
                    ? original : Guid.NewGuid().ToString("N"));
                copy.roadId = ids[road.roadId];
                PrefabUtility.RecordPrefabInstancePropertyModifications(copy);
            }
            string Road(string value)
            {
                if (string.IsNullOrEmpty(value)) return value;
                int colon = value.IndexOf(':'); string id = colon < 0 ? value : value.Substring(0, colon);
                if (!ids.TryGetValue(id, out var replacement))
                    throw new InvalidOperationException("Маршрут ссылается на дорогу вне prefab: " + id + ". Сохраните полный участок.");
                return replacement + (colon < 0 ? "" : value.Substring(colon));
            }
            WorkshopTurnRule Rule(WorkshopTurnRule t) => new() { incoming = Road(t.incoming), outgoing = Road(t.outgoing), allowed = t.allowed };
            foreach (var follower in destination.GetComponentsInChildren<WorkshopRoadFollower>(true))
            {
                follower.manualRoute = (follower.manualRoute ?? Array.Empty<string>()).Select(Road).ToArray();
                follower.startEdgeId = follower.manualRoute.Length > 0 ? follower.manualRoute[0] : null;
                PrefabUtility.RecordPrefabInstancePropertyModifications(follower);
            }
            foreach (var block in destination.GetComponentsInChildren<WorkshopBlock>(true))
            {
                block.internalTurns = (block.internalTurns ?? Array.Empty<WorkshopTurnRule>()).Select(Rule).ToArray();
                block.portRoadIds = (block.portRoadIds ?? Array.Empty<string>()).Select(Road).ToArray();
                PrefabUtility.RecordPrefabInstancePropertyModifications(block);
            }
        }
    }
}
