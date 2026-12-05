using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopWorld
    {
        public const string BaseScene="Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        public static T[] InScene<T>(Scene scene) where T:Component => scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<T>(true)).ToArray();
        public static PolarityArenaSession Session(Scene scene)=>InScene<PolarityArenaSession>(scene).SingleOrDefault();
        public static void RequireEdit()
        {if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Строительство и структура карты изменяются в Edit Mode. Остановите испытание.");}
        public static WorkshopMapContract Contract(Scene scene)
        {
            var session=Session(scene);if(session==null)throw new InvalidOperationException("В карте отсутствует PolarityArenaSession. Откройте игровую арену.");
            var contract=session.GetComponent<WorkshopMapContract>();
            if(contract!=null)return contract;
            contract=Undo.AddComponent<WorkshopMapContract>(session.gameObject);
            contract.mapId=Guid.NewGuid().ToString("N");contract.displayName=scene.name;
            contract.sourceSceneGuid=AssetDatabase.AssetPathToGUID(scene.path);
            var root=new GameObject("Workshop Content");Undo.RegisterCreatedObjectUndo(root,"Workshop content");
            SceneManager.MoveGameObjectToScene(root,scene);contract.contentRoot=root.transform;
            contract.expectedBodyCount=session.CollectibleBodies.Count;
            return contract;
        }
        public static void Open(string path)
        {
            RequireEdit();if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            WorkshopJournal.Clear();var scene=EditorSceneManager.OpenScene(path);WorkshopDocument.Attach(scene);SceneView.RepaintAll();
        }
        public static string CreateFromCurrent(string path,bool empty) => NewMap(path,empty);
        public static GameObject Place(GameObject prefab,Vector3 position,Quaternion rotation,Vector3 scale,bool allowOverlap=false) => PlaceCore(prefab,position,rotation,scale,allowOverlap);
        public static void SnapToGround(GameObject go,float groundY)
        {
            var bounds=WorkshopGeometry.WorldBounds(go);go.transform.position+=Vector3.up*(groundY-bounds.min.y);
        }
        public static List<GameObject> Overlapping(GameObject go)
        {
            Physics.SyncTransforms();var b=WorkshopGeometry.WorldBounds(go);
            var hits=Physics.OverlapBox(b.center,Vector3.Max(b.extents-Vector3.one*.015f,Vector3.one*.001f),Quaternion.identity,~0,QueryTriggerInteraction.Ignore);
            return hits.Where(c=>!c.transform.IsChildOf(go.transform) && c.bounds.max.y>b.min.y+.025f)
                .Select(c=>WorkshopObjects.Root(c.gameObject)).Distinct().ToList();
        }
        public static GameObject[] SelectedRoots()=>Selection.gameObjects.Where(g=>!EditorUtility.IsPersistent(g))
            .Select(WorkshopObjects.Root).Where(g=>g!=null).Distinct().Where(g=>!Selection.gameObjects.Any(a=>a!=g&&g.transform.IsChildOf(a.transform))).ToArray();
        public static void Duplicate() => DuplicateObjects(SelectedRoots());
        public static void Delete() => DeleteObjects(SelectedRoots());
        public static void RebuildRegistries(Scene scene)
        {
            RequireEdit();var session=Session(scene);if(session==null)return;
            var contract=Contract(scene);var bodies=InScene<RuntimeCollectibleBody>(scene);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var body in bodies)
                if(string.IsNullOrEmpty(body.StableInstanceId)||!seen.Add(body.StableInstanceId))
                    throw new InvalidOperationException("Отсутствует или дублируется ID: "+body.name);
            Undo.RecordObject(session,"Реестр предметов");var so=new SerializedObject(session);
            var list=so.FindProperty("collectibleBodies");list.arraySize=bodies.Length;
            for(int i=0;i<bodies.Length;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=bodies[i];
            so.FindProperty("expectedSavedBodyCount").intValue=bodies.Length;so.ApplyModifiedProperties();
            Undo.RecordObject(contract,"Число предметов");contract.expectedBodyCount=bodies.Length;
            var assigned=new HashSet<RuntimeCollectibleBody>();
            foreach(var micro in InScene<ArenaMicroScene>(scene))
            {
                var retained=micro.Bodies.Where(b=>b!=null && b.gameObject.scene==scene && assigned.Add(b)).ToArray();
                if(retained.Length==0){Undo.DestroyObjectImmediate(micro);continue;}
                Undo.RecordObject(micro,"Состав участка");micro.ConfigureWorkshopReceipt();
                micro.Configure(micro.ClusterId,micro.Story,micro.SurfacePatch,retained);
            }
            foreach(var body in bodies.Where(b=>!assigned.Contains(b)))
            {
                var holder=new GameObject("Receipt "+body.StableInstanceId);SceneManager.MoveGameObjectToScene(holder,scene);
                holder.transform.SetParent(contract.contentRoot,false);Undo.RegisterCreatedObjectUndo(holder,"Участок предмета");
                var patch=new GameObject("Surface Reference");patch.transform.SetParent(holder.transform,false);
                var micro=Undo.AddComponent<ArenaMicroScene>(holder);micro.ConfigureWorkshopReceipt();
                micro.Configure("slot-"+body.StableInstanceId,"Авторский предмет",patch.transform,new[]{body});
                micro.ConfigureReplenishment(false);
            }
            var coordinator=InScene<LivingTrafficCoordinator>(scene).SingleOrDefault();
            if(coordinator!=null)
            {
                var agents=InScene<LivingTrafficAgent>(scene).OrderBy(a=>a.StableInstanceId,StringComparer.Ordinal).ToArray();
                for(int i=0;i<agents.Length;i++)
                {
                    var a=new SerializedObject(agents[i]);a.FindProperty("coordinatorOrder").intValue=i;a.ApplyModifiedProperties();
                }
                Undo.RecordObject(coordinator,"Реестр движения");coordinator.ConfigureWorkshopRoster(agents);
            }
            foreach(var bindings in InScene<ArenaSceneBindings>(scene))
            {
                Undo.RecordObject(bindings,"Ссылки авторской карты");
                bindings.collectibleBodies=bodies.ToList();
                bindings.scenicClusters=InScene<ArenaMicroScene>(scene).Select(m=>m.transform).ToList();
                if(bindings.ferrisWheel==null)bindings.ferrisWheel=null;
                PrefabUtility.RecordPrefabInstancePropertyModifications(bindings);
            }
            session.WorkshopInvalidateSceneAuthoring();
            PrefabUtility.RecordPrefabInstancePropertyModifications(session);
            EditorSceneManager.MarkSceneDirty(scene);
        }
        public static void PrepareSave(Scene scene)
        {
            RebuildRegistries(scene);RefreshRoads(scene);
            var bodies=InScene<RuntimeCollectibleBody>(scene);
            WorkshopGeometry.EnsureCaptureLibrary(bodies);
            foreach(var body in bodies)body.ValidateOrThrow();
            var session=Session(scene);if(session!=null)session.ValidateOrThrow();
            foreach(var bindings in InScene<ArenaSceneBindings>(scene))bindings.ValidateOrThrow();
            // Scene-local materials, meshes and definitions are serialized inline by Unity.
            // Do not save unrelated dirty assets or create new data assets for every scene save.
        }
        public static string SaveBlock(GameObject[] objects,string path) => SaveBlockSnapshot(objects,path);
        static int Depth(Transform t){int depth=0;while(t.parent!=null){depth++;t=t.parent;}return depth;}
    }
}
