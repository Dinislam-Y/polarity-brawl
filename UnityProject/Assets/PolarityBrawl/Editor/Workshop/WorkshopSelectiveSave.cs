using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    // Native selective serialization: unrelated live properties are restored in finally.
    // Never replace the bytes of an open scene and trigger a destructive Reload prompt.
    public static class WorkshopSelectiveSave
    {
        static readonly HashSet<string> Excluded=new(){"m_ObjectHideFlags","m_CorrespondingSourceObject","m_PrefabInstance","m_PrefabAsset",
            "m_GameObject","m_EditorHideFlags","m_Script","m_EditorClassIdentifier","m_Component","m_Father","m_Children","m_RootOrder"};
        public static void Save(GameObject target,Scene baseline)
        {
            var scene=target.scene;var actual=WorkshopClone.SceneIdentities(scene);var saved=WorkshopClone.SceneIdentities(baseline);
            string key=Key(target);if(!saved.TryGetValue(key,out var savedTarget)||savedTarget is not GameObject savedRoot)
                throw new InvalidOperationException("Новый экземпляр требует сохранения карты и реестра целиком.");
            var keep=new HashSet<Object>(target.GetComponentsInChildren<Component>(true).Cast<Object>().Concat(target.GetComponentsInChildren<Transform>(true).Select(t=>(Object)t.gameObject)));
            var savedKeep=new HashSet<Object>(savedRoot.GetComponentsInChildren<Component>(true).Cast<Object>().Concat(savedRoot.GetComponentsInChildren<Transform>(true).Select(t=>(Object)t.gameObject)));
            var map=new Dictionary<Object,Object>();var pairs=new List<(Object source,Object destination)>();
            foreach(var entry in saved)
            {
                if(actual.TryGetValue(entry.Key,out var destination))map[entry.Value]=destination;
                else if(!savedKeep.Contains(entry.Value))throw StructureConflict(entry.Value);
                if(!savedKeep.Contains(entry.Value)&&destination!=null)pairs.Add((entry.Value,destination));
            }
            foreach(var entry in actual)
                if(!keep.Contains(entry.Value)&&!saved.ContainsKey(entry.Key))throw StructureConflict(entry.Value);
            foreach(var pair in pairs)
                if(pair.source is Transform a&&pair.destination is Transform b)
                {
                    var parent=a.parent==null?null:map.GetValueOrDefault(a.parent) as Transform;
                    if(b.parent!=parent||a.GetSiblingIndex()!=b.GetSiblingIndex())throw StructureConflict(b);
                }
            var journal=WorkshopJournal.ExportState();var restores=new List<(Object target,SerializedObject snapshot)>();
            var temporary=new Dictionary<Object,Object>();bool success=false;
            try
            {
                foreach(var pair in pairs)InspectReferences(pair.source);
                foreach(var pair in pairs)
                {
                    var snapshot=new SerializedObject(pair.destination);snapshot.Update();restores.Add((pair.destination,snapshot));
                    Copy(pair.source,pair.destination);
                }
                WorkshopDocument.RequireUnchanged(scene.path);
                if(!EditorSceneManager.SaveScene(scene))throw new IOException("Unity не сохранила выбранный экземпляр.");
                success=true;
            }
            finally
            {
                foreach(var entry in restores)
                    if(entry.target!=null){Restore(entry.snapshot,entry.target);entry.snapshot.Dispose();}
                foreach(var value in temporary.Values)if(value!=null&&!EditorUtility.IsPersistent(value))Object.DestroyImmediate(value);
                WorkshopJournal.RestoreState(journal);WorkshopCommand.RefreshCaches();
                if(restores.Count>0)EditorSceneManager.MarkSceneDirty(scene);
                if(success)WorkshopDocument.AcceptSavedSource(scene.path);
            }
            void InspectReferences(Object source)
            {
                var data=new SerializedObject(source);var p=data.GetIterator();
                while(p.Next(true))if(p.propertyType==SerializedPropertyType.ObjectReference&&!Excluded.Contains(p.propertyPath))Resolve(p.objectReferenceValue);
            }
            Object Resolve(Object source)
            {
                if(source==null)return null;
                if(map.TryGetValue(source,out var result))return result;
                if(source is Component c&&c.gameObject.scene==baseline||source is GameObject g&&g.scene==baseline)
                    throw new InvalidOperationException("Сохранённая ссылка ведёт на удалённую часть выбранного объекта. Исправьте связанную ссылку или сохраните карту.");
                string path=AssetDatabase.GetAssetPath(source);
                if(EditorUtility.IsPersistent(source)&&path!=baseline.path)return source;
                if(source is Component||source is GameObject)return source;
                if(temporary.TryGetValue(source,out result))return result;
                result=Object.Instantiate(source);result.hideFlags=HideFlags.None;temporary.Add(source,result);
                var data=new SerializedObject(result);var p=data.GetIterator();
                while(p.Next(true))if(p.propertyType==SerializedPropertyType.ObjectReference&&!Excluded.Contains(p.propertyPath))p.objectReferenceValue=Resolve(p.objectReferenceValue);
                data.ApplyModifiedPropertiesWithoutUndo();return result;
            }
            void Restore(SerializedObject snapshot,Object destination)
            {
                // Restore only property values. Whole-GameObject JSON restoration can replace
                // its component identities and invalidate references held by other objects.
                using var data=new SerializedObject(destination);var p=snapshot.GetIterator();bool children=true;
                while(p.Next(children)){children=false;if(!Excluded.Contains(p.propertyPath)&&data.FindProperty(p.propertyPath)!=null)data.CopyFromSerializedProperty(p);}
                data.ApplyModifiedPropertiesWithoutUndo();if(destination is Component c)PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            }
            void Copy(Object source,Object destination)
            {
                var a=new SerializedObject(source);var b=new SerializedObject(destination);var p=a.GetIterator();bool children=true;
                while(p.Next(children))
                {
                    children=false;if(Excluded.Contains(p.propertyPath))continue;
                    if(b.FindProperty(p.propertyPath)!=null)b.CopyFromSerializedProperty(p);
                }
                p=b.GetIterator();
                while(p.Next(true))if(p.propertyType==SerializedPropertyType.ObjectReference&&!Excluded.Contains(p.propertyPath))p.objectReferenceValue=Resolve(p.objectReferenceValue);
                b.ApplyModifiedPropertiesWithoutUndo();if(destination is Component c)PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            }
        }
        static string Key(Object value)=>WorkshopClone.LocalIdentity(GlobalObjectId.GetGlobalObjectIdSlow(value));
        static Exception StructureConflict(Object value)=>new InvalidOperationException("У другого объекта есть несохранённое изменение структуры: "+value.name+". Выборочная запись отменена без потери данных; сохраните всю карту или отмените структурную правку соседа.");
    }
}
