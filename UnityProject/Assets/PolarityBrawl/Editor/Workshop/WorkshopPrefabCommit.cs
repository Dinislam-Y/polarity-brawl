using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    internal static class WorkshopPrefabCommit
    {
        static readonly HashSet<string> Identity = new() { "m_ObjectHideFlags", "m_CorrespondingSourceObject",
            "m_PrefabInstance", "m_PrefabAsset", "m_GameObject", "m_EditorHideFlags", "m_Script",
            "m_EditorClassIdentifier", "m_Component", "m_Father", "m_Children", "m_RootOrder" };
        public static void Apply(GameObject live, IReadOnlyDictionary<Object, Object> prepared)
        {
            if (PrefabUtility.GetOutermostPrefabInstanceRoot(live) != live)
                throw new InvalidOperationException("Для общего сохранения выберите внешний корень prefab. Вложенный шаблон редактируйте отдельно, чтобы не изменить его родителя.");
            var inverse = prepared.ToDictionary(p => p.Value, p => p.Key);
            var snapshots = new List<(Object target, SerializedObject data)>();
            bool applied = false;
            try
            {
                foreach (var pair in prepared)
                {
                    if (pair.Key is not Component || pair.Key is Transform) continue;
                    var snapshot = new SerializedObject(pair.Key); snapshot.Update();
                    snapshots.Add((pair.Key, snapshot));
                    using var staged = new SerializedObject(pair.Value);
                    Copy(staged, pair.Key, inverse);
                }
                foreach (var node in live.GetComponentsInChildren<Transform>(true))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(node);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(node.gameObject);
                }
                // Applying the real instance consumes added/removed overrides and preserves native identities.
                // Saving a disconnected preview would leave added overrides and duplicate live children.
                PrefabUtility.ApplyPrefabInstance(live, InteractionMode.AutomatedAction);
                applied = true;
            }
            finally
            {
                foreach (var entry in snapshots)
                {
                    try { if (entry.target != null) { if (applied) RestoreLocalState(entry.data, entry.target); else Copy(entry.data, entry.target, null); } }
                    finally { entry.data.Dispose(); }
                }
                EditorSceneManager.MarkSceneDirty(live.scene);
            }
        }
        static void RestoreLocalState(SerializedObject before, Object target)
        {
            string[] fields = target switch
            {
                RuntimeCollectibleBody => new[] { "stableInstanceId" },
                WorkshopObjectAuthoring => new[] { "authoringId" },
                WorkshopRoadSegment => new[] { "roadId" },
                WorkshopRoadFollower => new[] { "network", "startEdgeId", "manualRoute", "validationNotice" },
                WorkshopBlock => new[] { "blockId", "portRoadIds", "internalTurns" },
                _ => Array.Empty<string>()
            };
            using var data = new SerializedObject(target);
            foreach (string name in fields)
                if (before.FindProperty(name) is { } property && data.FindProperty(name) != null)
                    data.CopyFromSerializedProperty(property);
            data.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
        static void Copy(SerializedObject source, Object target, Dictionary<Object, Object> references)
        {
            using var destination = new SerializedObject(target);
            var field = source.GetIterator(); bool children = true;
            while (field.Next(children))
            {
                children = false;
                if (!Identity.Contains(field.propertyPath) && destination.FindProperty(field.propertyPath) != null)
                    destination.CopyFromSerializedProperty(field);
            }
            if (references != null)
            {
                field = destination.GetIterator();
                while (field.Next(true))
                    if (field.propertyType == SerializedPropertyType.ObjectReference && !Identity.Contains(field.propertyPath) &&
                        field.objectReferenceValue != null && references.TryGetValue(field.objectReferenceValue, out var mapped))
                        field.objectReferenceValue = mapped;
            }
            destination.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
    }
}
