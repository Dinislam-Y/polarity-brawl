using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    // Prefabs cannot rely on another scene's inline data. Copy that data into one owned asset file.
    public sealed class WorkshopAssetPromotion : IDisposable
    {
        readonly Dictionary<Object,Object> copies = new();
        readonly IReadOnlyDictionary<Object,Object> references;
        WorkshopAssetCollection collection;
        string path;
        bool committed;
        public string AssetPath => path;
        public WorkshopAssetPromotion(GameObject root, IReadOnlyDictionary<Object,Object> references = null)
        {
            this.references = references;
            try
            {
                foreach (var component in root.GetComponentsInChildren<Component>(true))
                {
                    if (component == null) throw new InvalidOperationException("Missing Script в сохраняемом шаблоне.");
                    Remap(component);
                }
                if (copies.Count == 0) return;
                path = WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot + "/OwnedData", root.name + "_Data", ".asset");
                collection = ScriptableObject.CreateInstance<WorkshopAssetCollection>(); collection.name = root.name + " data";
                collection.assets = copies.Values.ToArray(); AssetDatabase.CreateAsset(collection, path);
                foreach (var copy in copies.Values) AssetDatabase.AddObjectToAsset(copy, collection);
                EditorUtility.SetDirty(collection); AssetDatabase.SaveAssetIfDirty(collection);
            }
            catch { Dispose(); throw; }
        }
        void Remap(Object value)
        {
            var so = new SerializedObject(value); var field = so.GetIterator();
            while (field.Next(true))
            {
                if (field.propertyType != SerializedPropertyType.ObjectReference || field.propertyPath == "m_Script" ||
                    field.propertyPath == "m_CorrespondingSourceObject" || field.propertyPath == "m_PrefabInstance" ||
                    field.propertyPath == "m_PrefabAsset" || field.propertyPath == "m_GameObject") continue;
                var referenced = field.objectReferenceValue;
                if (referenced != null && references != null && references.TryGetValue(referenced, out var mapped))
                { field.objectReferenceValue = mapped; continue; }
                if (referenced == null || referenced is GameObject || referenced is Component || EditorUtility.IsPersistent(referenced) && !AssetDatabase.GetAssetPath(referenced).EndsWith(".unity",StringComparison.Ordinal)) continue;
                field.objectReferenceValue = Promote(referenced);
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            if (value is Component component) PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        }
        Object Promote(Object source)
        {
            if (copies.TryGetValue(source, out var existing)) return existing;
            if (source is not Mesh && source is not Material && source is not PhysicsMaterial &&
                source is not Texture2D && source is not AnimationClip && source is not CollectibleDefinitionAsset &&
                source is not CaptureGeometryLibrary)
                throw new InvalidOperationException("Временный ресурс требует явного сохранения: " + source.GetType().Name + " / " + source.name);
            var copy = Object.Instantiate(source); copy.name = source.name; copy.hideFlags = HideFlags.None;
            copies.Add(source, copy); Remap(copy); return copy;
        }
        public void Commit() => committed = true;
        public void Dispose()
        {
            if (committed) return;
            if (!string.IsNullOrEmpty(path) && AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            foreach (var copy in copies.Values)
                if (copy != null && !EditorUtility.IsPersistent(copy)) Object.DestroyImmediate(copy);
            if (collection != null && !EditorUtility.IsPersistent(collection)) Object.DestroyImmediate(collection);
            copies.Clear();
        }
    }
}
