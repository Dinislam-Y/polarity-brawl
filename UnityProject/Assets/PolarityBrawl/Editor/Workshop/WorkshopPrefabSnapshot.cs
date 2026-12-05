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
    // Mutate only LoadPrefabContents output. Source scene objects are never rewritten here.
    public static partial class WorkshopPrefabSnapshot
    {
        public static IReadOnlyDictionary<Object, Object> Apply(GameObject source, GameObject destination, string path)
        {
            WorkshopWorld.RequireEdit();
            ValidateReferences(source);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null || destination == null) throw new InvalidOperationException("Исходный prefab не найден.");
            var oldNodes = destination.GetComponentsInChildren<Transform>(true);
            var oldComponents = destination.GetComponentsInChildren<Component>(true);
            var anchors = new Dictionary<Object, Object>();
            IndexAsset(asset, destination, anchors);
            var map = new Dictionary<Object, Object> { [source] = destination, [source.transform] = destination.transform };
            var bodyIds = oldComponents.OfType<RuntimeCollectibleBody>().ToDictionary(b => b, b => b.StableInstanceId);
            var roadIds = oldComponents.OfType<WorkshopRoadSegment>().ToDictionary(r => r, r => r.roadId);
            var blockIds = oldComponents.OfType<WorkshopBlock>().ToDictionary(b => b, b => b.blockId);
            Vector3 rootPosition = destination.transform.localPosition;
            Quaternion rootRotation = destination.transform.localRotation;
            var nodes = source.GetComponentsInChildren<Transform>(true);
            foreach (var node in nodes)
            {
                WorkshopScaleMath.OrthogonalWorldScale(node);
                if (map.ContainsKey(node)) continue;
                var counterpart = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(node.gameObject, path);
                if (counterpart != null && anchors.TryGetValue(counterpart, out var existing))
                {
                    var go = (GameObject)existing;
                    map.Add(node.gameObject, go); map.Add(node, go.transform);
                }
                else
                {
                    // Allocate the whole graph before copying fields. Cloning a subtree now would
                    // temporarily connect a Joint in this preview to a Rigidbody in the live scene.
                    // The final native Apply uses the real instance and retains its nested prefab links.
                    var go = new GameObject(node.name, node is RectTransform ? typeof(RectTransform) : typeof(Transform));
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, destination.scene);
                    go.transform.SetParent((Transform)map[node.parent], false);
                    map.Add(node.gameObject, go); map.Add(node, go.transform);
                }
            }
            foreach (var node in nodes)
            {
                var copy = (Transform)map[node];
                if (node != source.transform) copy.SetParent((Transform)map[node.parent], false);
                copy.SetLocalPositionAndRotation(node.localPosition, node.localRotation);
                copy.localScale = node.localScale;
                copy.gameObject.name = node.gameObject.name;
                copy.gameObject.layer = node.gameObject.layer; copy.gameObject.tag = node.gameObject.tag;
                copy.gameObject.SetActive(node.gameObject.activeSelf);
                GameObjectUtility.SetStaticEditorFlags(copy.gameObject, GameObjectUtility.GetStaticEditorFlags(node.gameObject));
            }
            foreach (var component in source.GetComponentsInChildren<Component>(true))
            {
                if (component is Transform || map.ContainsKey(component)) continue;
                var counterpart = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(component, path);
                Component match = counterpart != null && anchors.TryGetValue(counterpart, out var existing)
                    ? existing as Component : null;
                var go = (GameObject)map[component.gameObject];
                if (match != null && match.gameObject != go) throw new InvalidOperationException("Неоднозначная идентичность компонента.");
                if (match == null)
                {
                    match = go.GetComponents(component.GetType()).FirstOrDefault(c => !oldComponents.Contains(c) && !map.Values.Contains(c));
                    if (match == null) match = go.AddComponent(component.GetType());
                }
                if (match == null) throw new InvalidOperationException("Невозможно сохранить компонент: " + component.GetType().Name);
                map.Add(component, match);
            }
            foreach (var component in source.GetComponentsInChildren<Component>(true))
            {
                if (component is Transform) continue;
                var copy = (Component)map[component];
                using var data = new SerializedObject(copy);
                WorkshopClone.CopyFields(component, data);
                var field = data.GetIterator();
                while (field.Next(true))
                    if (field.propertyType == SerializedPropertyType.ObjectReference && !NativeIdentity.Contains(field.propertyPath))
                        field.objectReferenceValue = ResolveReference(component, field.propertyPath, field.objectReferenceValue, map);
                data.ApplyModifiedPropertiesWithoutUndo();
                if (copy is RuntimeCollectibleBody body)
                {
                    using var serialized = new SerializedObject(body);
                    serialized.FindProperty("stableInstanceId").stringValue = bodyIds.TryGetValue(body, out string id)
                        ? id : "template-" + Guid.NewGuid().ToString("N");
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                if (copy is WorkshopObjectAuthoring author) author.authoringId = "";
                if (copy is WorkshopBlock block) block.blockId = blockIds.TryGetValue(block, out var blockId) ? blockId : Guid.NewGuid().ToString("N");
                PrefabUtility.RecordPrefabInstancePropertyModifications(copy);
            }
            RemapRoadIdentities(source, destination, map, roadIds);
            var retained = new HashSet<Object>(map.Values);
            foreach (var extra in oldComponents.Reverse())
                if (extra != null && extra is not Transform && !retained.Contains(extra)) Object.DestroyImmediate(extra);
            foreach (var extra in oldNodes.Reverse())
                if (extra != null && !retained.Contains(extra)) Object.DestroyImmediate(extra.gameObject);
            // Order only after removed siblings are gone; names and indices never choose correspondence.
            foreach (var node in nodes)
                if (node != source.transform) ((Transform)map[node]).SetSiblingIndex(node.GetSiblingIndex());
            destination.transform.SetLocalPositionAndRotation(rootPosition, rootRotation);
            foreach (var node in destination.GetComponentsInChildren<Transform>(true))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(node);
                PrefabUtility.RecordPrefabInstancePropertyModifications(node.gameObject);
            }
            foreach (var body in destination.GetComponentsInChildren<RuntimeCollectibleBody>(true)) body.WorkshopInvalidateAuthoring();
            return map;
        }
    }
}
