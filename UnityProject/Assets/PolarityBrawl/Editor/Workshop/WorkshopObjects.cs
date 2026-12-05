using System;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopObjects
    {
        public static T Component<T>(GameObject go) where T:UnityEngine.Component
        {
            var value=go.GetComponent<T>();return value!=null?value:Undo.AddComponent<T>(go);
        }
        public static UnityEngine.Component Component(GameObject go,Type type)
        {
            var value=go.GetComponent(type);return value!=null?value:Undo.AddComponent(go,type);
        }
        public static GameObject Root(GameObject go)
        {
            if(go==null)return null;
            var body=go.GetComponentInParent<RuntimeCollectibleBody>();if(body!=null)return body.gameObject;
            var author=go.GetComponentInParent<WorkshopObjectAuthoring>();if(author!=null)return author.gameObject;
            return PrefabUtility.GetOutermostPrefabInstanceRoot(go)??go;
        }
        public static void RequireEditable(GameObject go,bool structural=true)
        {
            if(go==null||EditorUtility.IsPersistent(go))throw new InvalidOperationException("Выберите экземпляр на сцене или откройте рабочую копию prefab.");
            if(!EditorApplication.isPlaying)return;
            var body=go.GetComponent<RuntimeCollectibleBody>();
            bool rest=body!=null && body.State==CaptureLifecycleState.Grounded && !body.IsRevealInProgress && !body.IsTransportCarried;
            if(!rest || structural && !EditorApplication.isPaused || !structural && !EditorApplication.isPaused && !body.Body.IsSleeping())
                throw new InvalidOperationException("Сбросьте испытание; для формы и размеров также включите паузу Unity. Live-поля доступны только покоящемуся Grounded-объекту.");
            if(structural && ((body.Body.position-body.SpawnPosition).sqrMagnitude>.0001f || Quaternion.Angle(body.Body.rotation,body.SpawnRotation)>.1f))
                throw new InvalidOperationException("Перед структурной правкой верните предмет в исходное положение кнопкой сброса.");
            if(structural && UnityEngine.Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Any(b=>b.gameObject.activeInHierarchy && (b.State!=CaptureLifecycleState.Grounded||b.IsRevealInProgress)))
                throw new InvalidOperationException("Другие объекты ещё поглощаются. Сначала сбросьте испытание целиком.");
        }
        public static WorkshopObjectAuthoring Author(GameObject go)
        {
            var profile=go.GetComponent<WorkshopObjectAuthoring>();
            if(profile!=null)
            {
                if(string.IsNullOrEmpty(profile.authoringId)&&!EditorApplication.isPlaying){Undo.RecordObject(profile,"Identity");profile.authoringId=Guid.NewGuid().ToString("N");}
                var source=go.GetComponent<CollectibleAuthoring>();
                if(!profile.hasBalanceOverride&&source!=null&&source.definition!=null&&source.definition.workshopUseDefinitionBalance&&
                    (profile.referenceMass!=source.definition.mass||profile.referenceValueHalfUnits!=source.definition.value))
                {
                    Undo.RecordObject(profile,"Обновить базу общего профиля");profile.referenceMass=source.definition.mass;
                    profile.mass=source.definition.mass;profile.referenceValueHalfUnits=source.definition.value;profile.valueHalfUnits=source.definition.value;
                    profile.rawValueHalfUnits=source.definition.value;PrefabUtility.RecordPrefabInstancePropertyModifications(profile);
                }
                return profile;
            }
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Сначала подготовьте объект в Edit Mode: нужен устойчивый авторский профиль.");
            profile=Undo.AddComponent<WorkshopObjectAuthoring>(go);
            profile.authoringId=Guid.NewGuid().ToString("N");
            profile.referenceWorldScale=WorkshopScaleMath.OrthogonalWorldScale(go.transform);
            var a=go.GetComponent<CollectibleAuthoring>();var rb=go.GetComponent<Rigidbody>();
            profile.referenceMass=rb!=null?rb.mass:a!=null&&a.definition!=null?a.definition.mass:1;
            profile.referenceValueHalfUnits=a!=null&&a.definition!=null?a.definition.value:1;
            if(go.TryGetComponent<LivingTrafficAgent>(out var actor))profile.referenceValueHalfUnits=actor.ResolveCaptureValueHalfUnits(profile.referenceValueHalfUnits);
            profile.referenceDimensions=WorkshopGeometry.WorldBounds(go).size;
            profile.mass=profile.referenceMass;profile.valueHalfUnits=profile.referenceValueHalfUnits;
            profile.rawValueHalfUnits=profile.referenceValueHalfUnits;profile.dimensions=profile.referenceDimensions;
            return profile;
        }
        public static void SetScale(GameObject go,Vector3 scale)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run("Размер предмета",()=>SetScale(go,scale));return;}
            RequireEditable(go);WorkshopScaleMath.RequirePositive(scale,"scale");
            var groupBodies=go.GetComponentsInChildren<RuntimeCollectibleBody>(true);
            if(go.GetComponent<RuntimeCollectibleBody>()==null&&groupBodies.Length>0){SetGroupScale(go,scale,groupBodies);return;}
            var profile=Author(go);var prior=go.transform.localScale;
            go.transform.localScale=scale;
            WorkshopScaleMath.Result values;Vector3 world;
            try{world=WorkshopScaleMath.OrthogonalWorldScale(go.transform);values=WorkshopScaleMath.Evaluate(profile.referenceWorldScale,world,profile.referenceMass,profile.referenceValueHalfUnits);}
            finally{go.transform.localScale=prior;}
            int group=Undo.GetCurrentGroup();
            WorkshopJournal.Edit("Размер предмета",go.transform,()=>go.transform.localScale=scale);
            var bounds=WorkshopGeometry.WorldBounds(go);
            WorkshopJournal.Edit("Масса и награда по масштабу",profile,()=>{
                profile.hasBalanceOverride=true;profile.mass=values.Mass;profile.valueHalfUnits=values.ValueHalfUnits;
                profile.rawValueHalfUnits=values.RawHalfUnits;profile.dimensions=bounds.size;
                profile.placementRadius=new Vector2(bounds.extents.x,bounds.extents.z).magnitude+
                    new Vector2(bounds.center.x-go.transform.position.x,bounds.center.z-go.transform.position.z).magnitude;
                profile.captureDiameter=Mathf.Max(bounds.size.x,bounds.size.z);profile.revision++;
            });
            var rb=go.GetComponent<Rigidbody>();if(rb!=null)WorkshopJournal.Edit("Физическая масса",rb,()=>{rb.mass=values.Mass;rb.ResetInertiaTensor();});
            if(go.TryGetComponent<LivingTrafficAgent>(out var agent) && !EditorApplication.isPlaying)agent.ConfigureAuthoredBalance();
            if(go.TryGetComponent<RuntimeCollectibleBody>(out var scaledBody))
                WorkshopJournal.Edit("Мировой размер для отсечения",scaledBody,()=>{
                    var so=new SerializedObject(scaledBody);so.FindProperty("authoredWorldCullingExtent").floatValue=bounds.size.magnitude;so.ApplyModifiedPropertiesWithoutUndo();
                });
            Invalidate(go);Undo.CollapseUndoOperations(group);
        }
        public static void SetMass(GameObject go,float mass)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run("Масса предмета",()=>SetMass(go,mass));return;}
            SetMassCore(go,mass,true);
        }
        static void SetMassCore(GameObject go,float mass,bool invalidate)
        {
            RequireEditable(go,false);
            if(!float.IsFinite(mass)||mass<=0)throw new ArgumentOutOfRangeException(nameof(mass));
            var profile=Author(go);var scale=WorkshopScaleMath.OrthogonalWorldScale(go.transform);
            var current=WorkshopScaleMath.Evaluate(profile.referenceWorldScale,scale,profile.referenceMass,profile.referenceValueHalfUnits);
            WorkshopJournal.Edit("Базовая масса",profile,()=>{profile.hasBalanceOverride=true;profile.referenceMass=(float)(mass/current.VolumeRatio);profile.mass=mass;profile.revision++;});
            if(go.TryGetComponent<Rigidbody>(out var rb))WorkshopJournal.Edit("Масса Rigidbody",rb,()=>rb.mass=mass);
            // A mass edit does not invalidate topology or reset a live sleeping body's spawn pose.
            if(invalidate&&!EditorApplication.isPlaying)Invalidate(go);
        }
        public static void Invalidate(GameObject go,bool changedPhysics=false)
        {
            if(go.TryGetComponent<RuntimeCollectibleBody>(out var body))body.WorkshopInvalidateAuthoring(changedPhysics);
            if(EditorApplication.isPlaying)
                foreach(var session in UnityEngine.Object.FindObjectsByType<PolarityArenaSession>(FindObjectsSortMode.None))session.WorkshopRefreshAuthoring();
            SceneView.RepaintAll();
        }
        public static void NewIds(GameObject root)
        {
            foreach(var body in root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
            {
                Undo.RecordObject(body,"New instance identity");
                var so=new SerializedObject(body);so.FindProperty("stableInstanceId").stringValue="workshop-"+Guid.NewGuid().ToString("N");so.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            }
            foreach(var author in root.GetComponentsInChildren<WorkshopObjectAuthoring>(true))
            {
                Undo.RecordObject(author,"New author identity");
                author.authoringId=Guid.NewGuid().ToString("N");
                PrefabUtility.RecordPrefabInstancePropertyModifications(author);
            }
        }
        public static Bounds ProposeCollider(GameObject root)
        {
            RequireEditable(root);return WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(root));
        }
        public static void ApplyColliderProposal(GameObject root,Bounds bounds)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run("Подгонка оболочки",()=>ApplyColliderProposal(root,bounds));return;}
            RequireEditable(root);WorkshopScaleMath.RequirePositive(bounds.size,"collider size");
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Добавление/удаление компонентов выполняется в Edit Mode; в Play меняйте существующие формы на паузе.");
            var author=Author(root);int group=Undo.GetCurrentGroup();
            var existing=root.GetComponentsInChildren<Collider>(true);
            foreach(var collider in existing)
                if(WorkshopCopyAuthored.ReferencedBy(root,collider).Any())
                    throw new InvalidOperationException("Эта оболочка используется другим компонентом. Подгоните существующую форму вручную, не удаляя связь.");
            foreach(var collider in existing)Undo.DestroyObjectImmediate(collider);
            var box=Undo.AddComponent<BoxCollider>(root);box.center=bounds.center;box.size=bounds.size;
            WorkshopJournal.Edit("Ручной профиль коллайдеров",author,()=>{author.manualColliders=true;author.revision++;});
            Invalidate(root);Undo.CollapseUndoOperations(group);WorkshopJournal.Note("Применено предложение коллайдера: "+root.name);
        }
        public static void AddCollider(GameObject root,int type)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run("Добавить оболочку",()=>AddCollider(root,type));return;}
            RequireEditable(root);if(EditorApplication.isPlaying)throw new InvalidOperationException("Состав compound меняется в Edit Mode.");
            var author=Author(root);
            if(type==0)Undo.AddComponent<BoxCollider>(root);else if(type==1)Undo.AddComponent<SphereCollider>(root);else Undo.AddComponent<CapsuleCollider>(root);
            WorkshopJournal.Edit("Ручная оболочка",author,()=>{author.manualColliders=true;author.revision++;});Invalidate(root);
            WorkshopJournal.Note("Добавлен коллайдер: "+root.name);
        }
    }
}
