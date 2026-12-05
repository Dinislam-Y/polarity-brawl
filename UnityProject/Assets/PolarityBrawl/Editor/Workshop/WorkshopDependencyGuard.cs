using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    // Reject map-object removal that would leave another gameplay object's saved references dangling.
    public static class WorkshopDependencyGuard
    {
        public static void RequireRemovalSafe(GameObject[] roots)
        {
            var scene = roots[0].scene;
            if (roots.Any(r => r.scene != scene)) throw new InvalidOperationException("Выделение принадлежит разным картам.");
            var errors = new List<string>();
            foreach (var component in WorkshopWorld.InScene<MonoBehaviour>(scene))
            {
                if (component == null || roots.Any(r => component.transform.IsChildOf(r.transform))) continue;
                // The scene registries below are rebuilt by the same edit transaction.
                if (component is PolarityArenaSession || component is ArenaSceneBindings ||
                    component is ArenaMicroScene || component is LivingTrafficCoordinator) continue;
                var so = new SerializedObject(component); var field = so.GetIterator();
                while (field.Next(true))
                {
                    if (field.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var value = field.objectReferenceValue;
                    var target = value is Component c ? c.transform : value is GameObject g ? g.transform : null;
                    if (target != null && roots.Any(r => target.IsChildOf(r.transform)))
                        errors.Add(component.name + "." + field.propertyPath + " → " + target.name);
                }
            }
            if (errors.Count > 0) throw new InvalidOperationException("Удаление разорвёт игровые связи. Включите связанные объекты в выделение:\n" + string.Join("\n", errors.Take(12)));
        }
    }
}
