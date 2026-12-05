using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopCompletionVerification
    {
        static void RunOwnerPathRegressions()
        {
            Test("Edit-mode validation refreshes an empty stale collider cache",()=>{
                Fresh("StaleColliderCache");var a=Cube("A",Vector3.zero);var body=a.GetComponent<RuntimeCollectibleBody>();
                typeof(RuntimeCollectibleBody).GetField("colliders",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(body,Array.Empty<Collider>());
                Require(a.GetComponentsInChildren<Collider>(true).Length==1,"Fixture has no native collider");
                body.ValidateOrThrow();var cache=(Collider[])typeof(RuntimeCollectibleBody).GetField("colliders",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(body);
                Require(cache.Length==1&&cache[0]==a.GetComponent<Collider>(),"Stale cache survived native hierarchy validation");
            });
            Test("Selective Save refuses unrelated structural edits without changing disk or live data",()=>{
                Fresh("UnrelatedStructure");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);
                EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(scene.path);string hash=WorkshopPaths.FileHash(scene.path);
                var child=new GameObject("Unsaved neighbour child");child.transform.SetParent(b.transform);WorkshopObjects.SetScale(a,Vector3.one*2);
                bool refused=false;try{WorkshopSave.SaveInstanceSnapshot(a);}catch(InvalidOperationException e){refused=e.Message.Contains("структур");}
                Require(refused,"Unrelated structure was silently included in selected save");
                Require(WorkshopPaths.FileHash(scene.path)==hash&&child!=null&&child.transform.parent==b.transform,"Rejected save changed disk or neighbour");Near(a.transform.localScale.x,2);
            });
            Test("Native selective writer keeps game bindings, object identities and neighbour Undo intact",()=>{
                WorkshopAnimation.StopPreview();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);WorkshopJournal.Clear();
                string path=folder+"/NativeOwnerPath.unity";WorkshopWorld.CreateFromCurrent(path,true);scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
                var a=WorkshopWorld.Place(prefab,new Vector3(-3,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);
                var b=WorkshopWorld.Place(prefab,new Vector3(5,.12f,-8),Quaternion.identity,prefab.transform.localScale,true);
                WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(path);
                string aid=a.GetComponent<RuntimeCollectibleBody>().StableInstanceId,bid=b.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
                var native=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Component>(true)).Where(c=>c!=null).ToArray();
                var camera=WorkshopWorld.Session(scene).GameplayCamera;
                WorkshopObjects.SetScale(a,a.transform.localScale*1.25f);
                WorkshopJournal.Edit("Unsaved neighbour movement",b.transform,()=>b.transform.position+=Vector3.right*3);
                Undo.FlushUndoRecordObjects();Selection.activeGameObject=a;WorkshopSave.SaveInstanceSnapshot(a);
                Require(native.All(c=>c!=null),"Native save replaced live object identities");Near(b.transform.position.x,8);
                Require(Selection.activeGameObject==a,"Save discarded the user's selection");
                var game=WorkshopWorld.Session(scene);game.WorkshopInvalidateSceneAuthoring();game.ValidateOrThrow();Require(game.GameplayCamera==camera,"Camera reference changed");
                Undo.PerformUndo();Near(b.transform.position.x,5);Near(a.transform.localScale.x,1.25f);
                scene=EditorSceneManager.OpenScene(path);game=WorkshopWorld.Session(scene);game.WorkshopInvalidateSceneAuthoring();game.ValidateOrThrow();
                Near(game.CollectibleBodies.Single(x=>x.StableInstanceId==aid).transform.localScale.x,1.25f);Near(game.CollectibleBodies.Single(x=>x.StableInstanceId==bid).transform.position.x,5);
            });
            Test("Selected subtree structural additions persist without adding neighbours",()=>{
                Fresh("SelectedChild");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);
                EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(scene.path);
                var child=GameObject.CreatePrimitive(PrimitiveType.Cube);child.name="Authored child";child.transform.SetParent(a.transform,false);child.transform.localPosition=Vector3.up;
                b.transform.position=Vector3.right*9;string path=scene.path;WorkshopSave.SaveInstanceSnapshot(a);
                Require(b!=null,"Neighbour identity lost");Near(b.transform.position.x,9);
                scene=EditorSceneManager.OpenScene(path);a=scene.GetRootGameObjects().Single(g=>g.name=="A");b=scene.GetRootGameObjects().Single(g=>g.name=="B");
                Require(a.transform.Find("Authored child")!=null,"Selected child was not saved");Near(b.transform.position.x,4);
                a.GetComponent<RuntimeCollectibleBody>().ValidateOrThrow();
            });
            Test("Runtime UI font clone owns disposable textures and material without touching source assets",()=>{
                var original=Resources.Load<TMPro.TMP_FontAsset>("ApprovedUIFont/Scalable");Require(original!=null,"Missing approved scalable font");
                string path=AssetDatabase.GetAssetPath(original),hash=WorkshopPaths.FileHash(path);
                var type=typeof(FrontendFlowController).Assembly.GetType("PolarityBrawl.Runtime.ApprovedUiLayout",true);
                var property=type.GetProperty("Font",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static);Require(property!=null,"Missing font factory");
                var font=(TMPro.TMP_FontAsset)property.GetValue(null);Require(font!=null&&font!=original&&!EditorUtility.IsPersistent(font),"Factory did not create an owned instance");
                Require(font.material!=original.material&&!EditorUtility.IsPersistent(font.material),"Clone still shares a disposable source material");
                Require(font.atlasTextures.Length==original.atlasTextures.Length&&font.atlasTextures.All(t=>t==null||!EditorUtility.IsPersistent(t)),"Clone still shares disposable source atlas textures");
                var errors=new System.Collections.Generic.List<string>();Application.LogCallback observe=(message,stack,kind)=>{if(kind==LogType.Error||kind==LogType.Exception)errors.Add(message);};
                Application.logMessageReceived+=observe;
                try{Object.DestroyImmediate(font);}finally{Application.logMessageReceived-=observe;}
                Require(errors.Count==0,"Font teardown errors: "+string.Join(";",errors));
                Require(original!=null&&original.material!=null&&original.atlasTextures.All(t=>t!=null)&&WorkshopPaths.FileHash(path)==hash,"Source font damaged during clone teardown");
            });
        }
    }
}
