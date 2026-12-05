using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopCopyAuthored
    {
        public static void Copy(GameObject source, GameObject destination, bool rootPlacement)
        {
            if (!WorkshopCommand.Active)
            { WorkshopCommand.Run("Копировать авторские настройки", () => Copy(source, destination, rootPlacement)); return; }
            var pairs = new List<(Transform source, Transform destination)>();
            foreach (var original in source.GetComponentsInChildren<Transform>(true))
            {
                var dest = WorkshopJournal.Follow(destination.transform, WorkshopJournal.PathFrom(source.transform, original));
                if (dest == null || original != source.transform && dest.name != original.name)
                    throw new InvalidOperationException("Структура дочерних узлов изменилась. Сохраните новую структурную ревизию шаблона.");
                WorkshopScaleMath.OrthogonalWorldScale(original); pairs.Add((original, dest));
            }
            var references = new Dictionary<Object,Object>();
            foreach (var pair in pairs)
            {
                references[pair.source] = pair.destination;
                references[pair.source.gameObject] = pair.destination.gameObject;
                Undo.RecordObject(pair.destination, "Авторский Transform");
                if (pair.source != source.transform || rootPlacement)
                    pair.destination.SetLocalPositionAndRotation(pair.source.localPosition, pair.source.localRotation);
                pair.destination.localScale = pair.source.localScale;
                foreach (var original in pair.source.GetComponents<Component>())
                {
                    if (original is not Rigidbody && original is not WorkshopObjectAuthoring && original is not WorkshopPoseAnimation &&
                        original is not RuntimeCollectibleBody && original is not Collider) continue;
                    var type = original.GetType(); int index = Array.IndexOf(pair.source.GetComponents(type), original);
                    var targets = pair.destination.GetComponents(type);
                    var target = index < targets.Length ? targets[index] : Undo.AddComponent(pair.destination.gameObject, type);
                    references[original] = target;
                }
            }
            foreach (var pair in references.ToArray())
            {
                if (pair.Key is not Component original || original is Transform) continue;
                var target = (Component)pair.Value; Undo.RecordObject(target, "Авторские параметры");
                if (original is RuntimeCollectibleBody)
                {
                    var s = new SerializedObject(original); var d = new SerializedObject(target);
                    foreach (string name in WorkshopJournal.Paths(original)) d.CopyFromSerializedProperty(s.FindProperty(name));
                    d.ApplyModifiedPropertiesWithoutUndo(); continue;
                }
                string destinationId = (target as WorkshopObjectAuthoring)?.authoringId;
                WorkshopClone.CopyFields(original, target);
                if (target is WorkshopObjectAuthoring author) author.authoringId = rootPlacement ? destinationId : "";
                var so = new SerializedObject(target); var field = so.GetIterator();
                while (field.Next(true))
                    if (field.propertyType == SerializedPropertyType.ObjectReference && field.objectReferenceValue != null &&
                        references.TryGetValue(field.objectReferenceValue, out var mapped)) field.objectReferenceValue = mapped;
                so.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.RecordPrefabInstancePropertyModifications(target);
            }
            foreach (var pair in pairs)
            {
                foreach (var component in pair.destination.GetComponents<Component>())
                {
                    if (component is not Collider && component is not WorkshopPoseAnimation) continue;
                    if (references.Values.Contains(component)) continue;
                    var users = ReferencedBy(destination, component).ToArray();
                    if (users.Length > 0) throw new InvalidOperationException("Удаляемая оболочка используется: " + string.Join(", ", users));
                    Undo.DestroyObjectImmediate(component);
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(pair.destination);
            }
            foreach (var body in destination.GetComponentsInChildren<RuntimeCollectibleBody>(true)) body.WorkshopInvalidateAuthoring();
        }
        public static IEnumerable<string> ReferencedBy(GameObject root, Object value)
        {
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component == value || component is Transform) continue;
                var so = new SerializedObject(component); var field = so.GetIterator();
                while (field.Next(true))
                    if (field.propertyType == SerializedPropertyType.ObjectReference && field.objectReferenceValue == value)
                        yield return component.name + "." + field.propertyPath;
            }
        }
    }
}
