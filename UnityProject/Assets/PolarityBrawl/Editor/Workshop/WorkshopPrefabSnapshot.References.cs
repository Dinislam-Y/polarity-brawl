using System;
using System.Collections.Generic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopPrefabSnapshot
    {
        static readonly HashSet<string> NativeIdentity = new()
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset",
            "m_GameObject", "m_EditorHideFlags", "m_Script", "m_EditorClassIdentifier",
            "m_Father", "m_Children", "m_RootOrder"
        };
        // A routing service belongs to the destination scene, never to a reusable vehicle prefab.
        static bool SceneBinding(Object owner, string property) => owner is WorkshopRoadFollower && property == "network";
        public static void ValidateReferences(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var visited = new HashSet<Object>();
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) throw new InvalidOperationException("Missing Script в сохраняемом prefab.");
                Inspect(component, component.GetType().Name + " / " + component.name);
            }
            void Inspect(Object owner, string trail)
            {
                if (owner == null || !visited.Add(owner)) return;
                using var data = new SerializedObject(owner);
                var field = data.GetIterator();
                while (field.Next(true))
                {
                    if (field.propertyType != SerializedPropertyType.ObjectReference || NativeIdentity.Contains(field.propertyPath) || SceneBinding(owner, field.propertyPath)) continue;
                    var value = field.objectReferenceValue;
                    if (value == null) continue;
                    if (EditorUtility.IsPersistent(value) && !AssetDatabase.GetAssetPath(value).EndsWith(".unity", StringComparison.Ordinal)) continue;
                    var node = value is Component c ? c.transform : value is GameObject go ? go.transform : null;
                    string location = trail + "." + field.propertyPath;
                    if (node != null)
                    {
                        if (!node.IsChildOf(root.transform)) throw ExternalReference(location, value);
                    }
                    else Inspect(value, location + " → " + value.name);
                }
            }
        }
        static Object ResolveReference(Object owner, string property, Object value, Dictionary<Object, Object> map)
        {
            if (value == null) return null;
            if (map.TryGetValue(value, out var result)) return result;
            if (SceneBinding(owner, property)) return null;
            if (EditorUtility.IsPersistent(value) && !AssetDatabase.GetAssetPath(value).EndsWith(".unity", StringComparison.Ordinal)) return value;
            if (value is Component || value is GameObject) throw ExternalReference(owner.GetType().Name + "." + property, value);
            return value; // Inline resources are cloned/persisted by WorkshopAssetPromotion before the native save.
        }
        static Exception ExternalReference(string location, Object target) => new InvalidOperationException(
            "Prefab не сохранён: внешняя ссылка " + location + " → «" + target.name + "». Сохраните связь в экземпляре сцены либо включите оба объекта в готовый участок.");
        static void IndexAsset(GameObject asset, GameObject contents, Dictionary<Object, Object> anchors)
        {
            // Both arguments are the untouched same prefab revision, before any user hierarchy edits.
            // This baseline index anchors native asset identities, not names/indices of the edited scene.
            if (asset.transform.childCount != contents.transform.childCount)
                throw new InvalidOperationException("Исходный prefab изменился при открытии; повторите сохранение.");
            anchors.Add(asset, contents); anchors.Add(asset.transform, contents.transform);
            var originals = asset.GetComponents<Component>();
            var copies = contents.GetComponents<Component>();
            if (originals.Length != copies.Length) throw new InvalidOperationException("Состав исходных компонентов изменился.");
            for (int i = 0; i < originals.Length; i++)
            {
                if (originals[i] == null || copies[i] == null || originals[i].GetType() != copies[i].GetType())
                    throw new InvalidOperationException("Missing Script или несовпадение исходного prefab.");
                if (originals[i] is not Transform) anchors.Add(originals[i], copies[i]);
            }
            for (int i = 0; i < asset.transform.childCount; i++)
                IndexAsset(asset.transform.GetChild(i).gameObject, contents.transform.GetChild(i).gameObject, anchors);
        }
    }
}
