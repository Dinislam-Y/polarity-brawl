using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopFieldChange
    {
        public string targetId, bodyId, childPath, componentType, property, before, after, label, sourcePath, sourceHash;
        public int componentIndex;
        public bool fromPlay;
        public string time;
    }
    [Serializable] public sealed class WorkshopPropertyValue
    {
        public string kind, text, guid, globalId, transientType, transientJson;
        public long integer, localId;
        public double number;
        public Vector3 vector;
        public Quaternion rotation;
        public bool boolean;
        public static string Read(SerializedProperty p)
        {
            var v=new WorkshopPropertyValue { kind=p.propertyType.ToString() };
            switch(p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.Enum: v.integer=p.longValue; break;
                case SerializedPropertyType.Boolean: v.boolean=p.boolValue; break;
                case SerializedPropertyType.Float: v.number=p.doubleValue; break;
                case SerializedPropertyType.String: v.text=p.stringValue; break;
                case SerializedPropertyType.Vector3: v.vector=p.vector3Value; break;
                case SerializedPropertyType.Vector2: v.vector=p.vector2Value; break;
                case SerializedPropertyType.Quaternion: v.rotation=p.quaternionValue; break;
                case SerializedPropertyType.ObjectReference:
                    var o=p.objectReferenceValue;
                    if(o!=null)
                    {
                        if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o,out v.guid,out v.localId))
                        {
                            if(o is PhysicsMaterial) { v.transientType=typeof(PhysicsMaterial).FullName;v.transientJson=EditorJsonUtility.ToJson(o); }
                            else v.globalId=GlobalObjectId.GetGlobalObjectIdSlow(o).ToString();
                        }
                    }
                    break;
                default: return null;
            }
            return JsonUtility.ToJson(v);
        }
        public static void Write(SerializedProperty p,string json)
        {
            var v=JsonUtility.FromJson<WorkshopPropertyValue>(json);
            if(p.propertyType.ToString()!=v.kind) throw new InvalidOperationException("Тип свойства изменился: "+p.propertyPath);
            switch(p.propertyType)
            {
                case SerializedPropertyType.Integer: case SerializedPropertyType.Enum: p.longValue=v.integer;break;
                case SerializedPropertyType.Boolean:p.boolValue=v.boolean;break;
                case SerializedPropertyType.Float:p.doubleValue=v.number;break;
                case SerializedPropertyType.String:p.stringValue=v.text;break;
                case SerializedPropertyType.Vector3:p.vector3Value=v.vector;break;
                case SerializedPropertyType.Vector2:p.vector2Value=v.vector;break;
                case SerializedPropertyType.Quaternion:p.quaternionValue=v.rotation;break;
                case SerializedPropertyType.ObjectReference:
                    Object resolved=null;
                    if(!string.IsNullOrEmpty(v.guid))
                    {
                        resolved=AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(v.guid)).FirstOrDefault(o=>
                            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o,out string g,out long id)&&g==v.guid&&id==v.localId);
                        if(resolved==null) throw new InvalidOperationException("Недоступная ссылка "+v.guid+":"+v.localId);
                    }
                    else if(!string.IsNullOrEmpty(v.transientType))
                    { resolved=new PhysicsMaterial("Workshop material");EditorJsonUtility.FromJsonOverwrite(v.transientJson,resolved); }
                    else if(!string.IsNullOrEmpty(v.globalId))
                    {
                        if(GlobalObjectId.TryParse(v.globalId,out var id)) resolved=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
                        if(resolved==null) throw new InvalidOperationException("Недоступная ссылка сцены "+v.globalId);
                    }
                    p.objectReferenceValue=resolved;break;
            }
        }
        public static string Display(string json)
        {
            var v=JsonUtility.FromJson<WorkshopPropertyValue>(json);
            return v.kind switch {
                "Float"=>v.number.ToString("G6"),"Integer" or "Enum"=>v.integer.ToString(),"Boolean"=>v.boolean?"Да":"Нет",
                "String"=>v.text,"Vector3" or "Vector2"=>v.vector.ToString("F3"),"Quaternion"=>v.rotation.eulerAngles.ToString("F1"),
                _=>!string.IsNullOrEmpty(v.guid)?AssetDatabase.GUIDToAssetPath(v.guid):v.transientType??"Нет"};
        }
    }
    [Serializable] sealed class WorkshopJournalState
    {public List<WorkshopFieldChange> changes=new();public List<string> operations=new();public int revision;}
    [InitializeOnLoad]
    public static class WorkshopJournal
    {
        public static readonly List<WorkshopFieldChange> Changes=new();
        public static readonly List<string> Operations=new();
        public static int Revision {get;private set;}
        public static double LastChangeTime {get;private set;}
        public static event Action Changed;
        const string StateKey="PolarityBrawl.Workshop.AuthoringJournal";
        static WorkshopJournal()
        {
            string json=SessionState.GetString(StateKey, "");
            if(!string.IsNullOrEmpty(json))
            {
                var state=JsonUtility.FromJson<WorkshopJournalState>(json);
                if(state!=null){Changes.AddRange(state.changes);Operations.AddRange(state.operations);Revision=state.revision;}
            }
            AssemblyReloadEvents.beforeAssemblyReload+=Persist;
        }
        public static string ExportState() => JsonUtility.ToJson(new WorkshopJournalState
            {changes=Changes,operations=Operations,revision=Revision});
        public static void RestoreState(string json)
        {
            var state=JsonUtility.FromJson<WorkshopJournalState>(json);
            Changes.Clear();Operations.Clear();
            if(state!=null){Changes.AddRange(state.changes);Operations.AddRange(state.operations);Revision=state.revision;}
            LastChangeTime=EditorApplication.timeSinceStartup;Persist();Changed?.Invoke();
        }
        static void Persist()=>SessionState.SetString(StateKey,ExportState());
        public static void AcceptChanges(string sourcePath, string bodyId=null)
        {
            Changes.RemoveAll(c=>c.sourcePath==sourcePath && (bodyId==null||c.bodyId==bodyId));
            Persist();Changed?.Invoke();
        }

        public static void SynchronizeUndo()
        {
            if(WorkshopCommand.RollingBack || Operations.Count==0) return;
            WorkshopCommand.RefreshCaches();
            foreach(var group in Changes.GroupBy(c=>c.targetId+"|"+c.property))
            {
                var last=group.Last();var target=Resolve(last);if(target==null)continue;
                var so=new SerializedObject(target);var p=so.FindProperty(last.property);
                if(p!=null && WorkshopPropertyValue.Read(p) is string value)last.after=value;
            }
            Note("Undo / Redo — журнал синхронизирован с фактическими свойствами");
        }

        public static void Note(string message)
        {
            Operations.Add(DateTime.UtcNow.ToString("O")+" | "+message);
            // Keep the operation feed bounded; field changes remain coalesced by semantic property.
            if(Operations.Count>500)Operations.RemoveRange(0,Operations.Count-500);
            Revision++;LastChangeTime=EditorApplication.timeSinceStartup;Persist();Changed?.Invoke();
        }
        public static void Edit(string label,Component target,Action mutation)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run(label,()=>Edit(label,target,mutation));return;}
            if(target==null || EditorUtility.IsPersistent(target)) throw new InvalidOperationException("Редактируйте экземпляр или рабочую копию, не исходный ассет.");
            var paths=Paths(target); var so=new SerializedObject(target);
            var before=new Dictionary<string,string>();
            foreach(var path in paths) { var p=so.FindProperty(path);if(p!=null && WorkshopPropertyValue.Read(p) is string value)before[path]=value; }
            string id=GlobalObjectId.GetGlobalObjectIdSlow(target).ToString();
            var body=target.GetComponentInParent<RuntimeCollectibleBody>();
            var author=target.GetComponentInParent<WorkshopObjectAuthoring>();
            var root=body!=null?body.transform:author!=null?author.transform:target.transform;
            string stable=body!=null?body.StableInstanceId:author!=null?author.authoringId:"";
            string source=target.gameObject.scene.path;
            int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName(label);Undo.RecordObject(target,label);
            mutation();
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);EditorUtility.SetDirty(target);
            so.Update();bool changed=false;
            foreach(var item in before)
            {
                var p=so.FindProperty(item.Key);string after=p==null?null:WorkshopPropertyValue.Read(p);
                if(after==null||after==item.Value)continue;
                string child=PathFrom(root,target.transform);
                var prior=Changes.LastOrDefault(c=>c.sourcePath==source&&c.bodyId==stable&&c.targetId==id&&c.property==item.Key&&c.fromPlay==EditorApplication.isPlaying);
                if(prior!=null){prior.after=after;prior.time=DateTime.UtcNow.ToString("O");changed=true;continue;}
                Changes.Add(new WorkshopFieldChange {targetId=id,bodyId=stable,childPath=child,
                    componentType=target.GetType().AssemblyQualifiedName,componentIndex=Array.IndexOf(target.GetComponents(target.GetType()),target),
                    property=item.Key,before=item.Value,after=after,label=label,sourcePath=source,sourceHash=WorkshopDocument.SourceHash(source),
                    fromPlay=EditorApplication.isPlaying,time=DateTime.UtcNow.ToString("O")}); changed=true;
            }
            if(changed)Note(label+" · "+target.name);
        }
        public static string PathFrom(Transform root,Transform child)
        {
            var path=new List<int>();while(child!=root && child.parent!=null){path.Add(child.GetSiblingIndex());child=child.parent;}
            path.Reverse();return string.Join("/",path);
        }
        public static Transform Follow(Transform root,string path)
        {
            if(string.IsNullOrEmpty(path))return root;
            foreach(var token in path.Split('/'))
            { if(!int.TryParse(token,out int i)||i<0||i>=root.childCount)return null;root=root.GetChild(i); }
            return root;
        }
        public static Component Resolve(WorkshopFieldChange change,GameObject explicitRoot=null)
        {
            if(explicitRoot==null && GlobalObjectId.TryParse(change.targetId,out var id))
                if(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is Component existing &&
                    existing.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene())return existing;
            Transform root=explicitRoot!=null?explicitRoot.transform:null;
            if(root==null && !string.IsNullOrEmpty(change.bodyId))
            {
                var body=Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .FirstOrDefault(b=>b.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&b.StableInstanceId==change.bodyId);
                if(body!=null)root=body.transform;
                else root=Object.FindObjectsByType<WorkshopObjectAuthoring>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .FirstOrDefault(a=>a.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&a.authoringId==change.bodyId)?.transform;
            }
            if(root==null && explicitRoot==null)
            {
                // Map settings have no collectible ID. Resolve only in the active authoring scene.
                var mapType=Type.GetType(change.componentType);
                if(mapType==typeof(PolarityArenaSession)||mapType==typeof(ArenaFollowCamera))
                    return UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()
                        .SelectMany(g=>g.GetComponentsInChildren(mapType,true)).SingleOrDefault();
            }
            if(root==null)return null;
            var child=Follow(root,change.childPath);var type=Type.GetType(change.componentType);
            if(child==null||type==null)return null;
            var components=child.GetComponents(type);
            return change.componentIndex>=0 && change.componentIndex<components.Length?components[change.componentIndex]:null;
        }
        public static void Apply(WorkshopFieldChange change,bool after,GameObject explicitRoot=null)
        {
            var target=Resolve(change,explicitRoot);
            if(target==null)throw new InvalidOperationException("Не найден объект изменения: "+change.label);
            if(!Paths(target).Contains(change.property))throw new InvalidOperationException("Свойство вне авторского списка.");
            Undo.RecordObject(target,"Workshop apply");var so=new SerializedObject(target);var p=so.FindProperty(change.property);
            if(p==null)throw new InvalidOperationException("Свойство больше не существует: "+change.property);
            WorkshopPropertyValue.Write(p,after?change.after:change.before);so.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
        public static string[] Paths(Component c)
        {
            if(c is Transform)return new[]{"m_LocalPosition","m_LocalRotation","m_LocalScale"};
            if(c is Rigidbody)return new[]{"m_Mass","m_LinearDamping","m_AngularDamping","m_UseGravity","m_IsKinematic","m_Constraints","m_CollisionDetection","m_Interpolate","m_ImplicitCom","m_CenterOfMass"};
            if(c is BoxCollider)return new[]{"m_Center","m_Size","m_Enabled","m_IsTrigger","m_Material"};
            if(c is SphereCollider)return new[]{"m_Center","m_Radius","m_Enabled","m_IsTrigger","m_Material"};
            if(c is CapsuleCollider)return new[]{"m_Center","m_Radius","m_Height","m_Direction","m_Enabled","m_IsTrigger","m_Material"};
            if(c is MeshCollider)return new[]{"m_Mesh","m_Convex","m_Enabled","m_IsTrigger","m_Material"};
            if(c is WorkshopObjectAuthoring)return new[]{"hasBalanceOverride","referenceWorldScale","referenceMass","referenceValueHalfUnits","referenceDimensions","mass","valueHalfUnits","rawValueHalfUnits","dimensions","placementRadius","captureDiameter","manualColliders","revision","authoringId","category"};
            if(c is PolarityArenaSession)return new[]{"spawnXZ"};
            if(c is ArenaFollowCamera)return new[]{"workshopCustomFraming","landscapeRelativeOffset","portraitRelativeOffset","fixedEulerAngles","landscapeOrthographicSize","portraitOrthographicSize","landscapeRestViewportY","portraitRestViewportY","dampingSeconds"};
            if(c is PolarityBrawl.Runtime.Workshop.WorkshopPoseAnimation)return new[]{"clip","animationRoot","overrideEnabled","loop","speed","fixedPose","fixedTime","syncToMovement"};
            if(c is RuntimeCollectibleBody)return new[]{"groundedMobility","requiredCaptureDiameterOverride","authoredWorldCullingExtent"};
            return Array.Empty<string>();
        }
        public static void Clear(){Changes.Clear();Operations.Clear();Revision++;Persist();Changed?.Invoke();}
    }
}
