using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Workshop.Editor
{
    // Copy a set as one reference graph, preserving its prefab connections.
    public static class WorkshopClone
    {
        public sealed class Result
        {
            public readonly List<GameObject> roots = new();
            public readonly Dictionary<Object,Object> objects = new();
        }
        static readonly HashSet<string> IdentityFields = new() {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
            "m_GameObject", "m_EditorHideFlags", "m_Script", "m_Name", "m_EditorClassIdentifier" };
        public static void CopyFields(Component source, Component destination)
        {
            using var data = new SerializedObject(destination);
            CopyFields(source, data);
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        // Stage values first so all references can be remapped before the engine sees them.
        internal static void CopyFields(Component source, SerializedObject destination)
        {
            using var data = new SerializedObject(source);
            var field = data.GetIterator(); bool children = true;
            while (field.Next(children)) { children = false;
                if (!IdentityFields.Contains(field.propertyPath)) destination.CopyFromSerializedProperty(field); }
        }
        public static Result Copy(GameObject[] sources, Scene scene, Transform parent,
            Func<Object,Object> external = null, bool detachRoadNetwork = false)
        {
            if (sources == null || sources.Length == 0) throw new ArgumentException("Нет объектов для копирования.");
            foreach (var source in sources)
                if (source == null || sources.Any(o => o != source && source.transform.IsChildOf(o.transform)))
                    throw new ArgumentException("Выделение содержит отсутствующий объект или вложенные корни.");
            var result = new Result();
            foreach (var source in sources)
            {
                var root = Create(source, scene); root.transform.SetParent(parent, false);
                result.roots.Add(root); MapHierarchy(source, root, result.objects, scene);
            }
            foreach (var pair in result.objects)
            {
                if (pair.Key is not Component source || source is Transform) continue;
                var destination = (Component)pair.Value;
                Undo.RecordObject(destination, "Скопировать компоненты");
                using var so = new SerializedObject(destination);
                CopyFields(source, so);
                var field = so.GetIterator();
                while (field.Next(true))
                {
                    if (field.propertyType != SerializedPropertyType.ObjectReference || IdentityFields.Contains(field.propertyPath)) continue;
                    var value = field.objectReferenceValue;
                    if (value == null) continue;
                    if (result.objects.TryGetValue(value, out var remapped)) { field.objectReferenceValue = remapped; continue; }
                    if (EditorUtility.IsPersistent(value) || value is not Component && value is not GameObject) continue;
                    if (detachRoadNetwork && source is WorkshopRoadFollower && field.propertyPath == "network")
                    { field.objectReferenceValue = null; continue; }
                    var resolved = external?.Invoke(value);
                    if (resolved == null) throw new InvalidOperationException("Внешняя связь не включена в участок: " + source.name +
                        "." + field.propertyPath + " → " + value.name + ". Добавьте связанный объект в выделение.");
                    field.objectReferenceValue = resolved;
                }
                so.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.RecordPrefabInstancePropertyModifications(destination);
            }
            return result;
        }
        static GameObject Create(GameObject source, Scene scene)
        {
            var prefab = EditorUtility.IsPersistent(source) ? source : PrefabUtility.GetCorrespondingObjectFromSource(source);
            GameObject destination;
            if (prefab != null && (PrefabUtility.IsAnyPrefabInstanceRoot(source) || EditorUtility.IsPersistent(source)))
                destination = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            else
            { destination = new GameObject(source.name); SceneManager.MoveGameObjectToScene(destination, scene); }
            Undo.RegisterCreatedObjectUndo(destination, "Скопировать объект"); return destination;
        }
        static void MapHierarchy(GameObject source, GameObject destination, Dictionary<Object,Object> map, Scene scene)
        {
            map.Add(source, destination); map.Add(source.transform, destination.transform);
            Undo.RecordObject(destination, "Свойства копии"); Undo.RecordObject(destination.transform, "Положение копии");
            destination.name = source.name; destination.layer = source.layer; destination.tag = source.tag;
            destination.SetActive(source.activeSelf);
            GameObjectUtility.SetStaticEditorFlags(destination, GameObjectUtility.GetStaticEditorFlags(source));
            destination.transform.SetLocalPositionAndRotation(source.transform.localPosition, source.transform.localRotation);
            destination.transform.localScale = source.transform.localScale;
            var desiredComponents = new HashSet<Component> { destination.transform }; var counts = new Dictionary<Type,int>();
            foreach (var component in source.GetComponents<Component>())
            {
                if (component == null) throw new InvalidOperationException("Missing Script в объекте " + source.name);
                if (component is Transform) continue;
                var type = component.GetType(); counts.TryGetValue(type, out int index); counts[type] = index + 1;
                var existing = destination.GetComponents(type);
                var copy = index < existing.Length ? existing[index] : Undo.AddComponent(destination, type);
                if (copy == null) throw new InvalidOperationException("Невозможно скопировать компонент " + type.Name);
                map.Add(component, copy); desiredComponents.Add(copy);
            }
            foreach (var extra in destination.GetComponents<Component>().Where(c => c != null && !desiredComponents.Contains(c)).Reverse())
                Undo.DestroyObjectImmediate(extra);
            var remaining = destination.transform.Cast<Transform>().ToList(); int order = 0;
            foreach (Transform child in source.transform)
            {
                var prefabChild = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject); Transform match = null;
                if (prefabChild != null) match = remaining.FirstOrDefault(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == prefabChild);
                if (match == null) match = remaining.FirstOrDefault(t => t.name == child.name);
                if (match == null) { match = Create(child.gameObject, scene).transform; match.SetParent(destination.transform, false); }
                else remaining.Remove(match);
                match.SetSiblingIndex(order++); MapHierarchy(child.gameObject, match.gameObject, map, scene);
            }
            foreach (var extra in remaining) Undo.DestroyObjectImmediate(extra.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(destination.transform);
        }
        public static Dictionary<string,Object> SceneIdentities(Scene scene)
        {
            var result = new Dictionary<string,Object>(StringComparer.Ordinal);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    Add(transform.gameObject);
                    foreach (var component in transform.GetComponents<Component>()) if (component != null) Add(component);
                }
            return result;
            void Add(Object value)
            {
                var id = GlobalObjectId.GetGlobalObjectIdSlow(value);
                if (id.targetObjectId != 0) result[LocalIdentity(id)] = value;
            }
        }
        public static string LocalIdentity(GlobalObjectId id) => id.identifierType + ":" + id.targetObjectId + ":" + id.targetPrefabId;
    }
}
