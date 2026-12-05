using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopCompletionVerification
    {
        [Serializable] sealed class Check{public string name,status,detail;}
        [Serializable] sealed class Report{public string unity,utc;public List<Check> checks=new();}
        static Report report;static string folder;static Scene scene;
        static void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        static void Near(float a,float b){Require(Mathf.Abs(a-b)<.001f,$"Expected {b}, actual {a}");}
        static void Test(string name,Action action)
        {
            try{action();report.checks.Add(new Check{name=name,status="PASS",detail="Executed in Unity Editor"});Debug.Log("WORKSHOP COMPLETION PASS "+name);}
            catch(Exception e){report.checks.Add(new Check{name=name,status="FAIL",detail=e.ToString()});Debug.LogError("WORKSHOP COMPLETION FAIL "+name+"\n"+e);}
        }
        static void Fresh(string name)
        {
            WorkshopAnimation.StopPreview();WorkshopJournal.Clear();
            scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Require(EditorSceneManager.SaveScene(scene,folder+"/"+name+".unity"),"Cannot name fixture scene");
            WorkshopDocument.Attach(scene);WorkshopDocument.AcceptSavedSource(scene.path);
        }
        static GameObject Cube(string name,Vector3 position)
        {
            var root=GameObject.CreatePrimitive(PrimitiveType.Cube);root.name=name;root.transform.position=position;
            var a=root.AddComponent<CollectibleAuthoring>();a.definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            a.definition.stableId=Guid.NewGuid().ToString("N");a.definition.mass=10;a.definition.value=20;a.definition.semanticRole="Verification";
            var rb=root.AddComponent<Rigidbody>();rb.mass=10;
            root.AddComponent<RuntimeCollectibleBody>().Configure("check-"+Guid.NewGuid().ToString("N"),CapturePolicy.PhysicalAperture,rb,a);
            WorkshopObjects.Author(root);return root;
        }
        public static void Run()
        {
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            report=new Report{unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O")};
            folder="Assets/PolarityBrawl/Editor/Workshop/Completion_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            byte[] draft=File.Exists(WorkshopDocument.DraftPath)?File.ReadAllBytes(WorkshopDocument.DraftPath):null;
            var ownedBefore=Directory.Exists(WorkshopPaths.AssetRoot+"/OwnedData")?Directory.GetFiles(WorkshopPaths.AssetRoot+"/OwnedData","*.asset").ToHashSet():new HashSet<string>();
            try{RunSaveChecks();RunBlockChecks();RunRoadChecks();RunTrialChecks();RunExtendedChecks();RunAuthoringFinalChecks();RunBakeProtectionCheck();RunOwnerPathRegressions();}
            finally
            {
                WorkshopAnimation.StopPreview();EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);WorkshopJournal.Clear();
                AssetDatabase.DeleteAsset(folder);
                if(Directory.Exists(WorkshopPaths.AssetRoot+"/OwnedData"))foreach(string path in Directory.GetFiles(WorkshopPaths.AssetRoot+"/OwnedData","*.asset"))
                    if(!ownedBefore.Contains(path)&&Path.GetFileName(path).StartsWith("Verification_",StringComparison.Ordinal))AssetDatabase.DeleteAsset(path);
                if(draft!=null)WorkshopPaths.AtomicBytes(WorkshopDocument.DraftPath,draft);else if(File.Exists(WorkshopDocument.DraftPath))File.Delete(WorkshopDocument.DraftPath);
                WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"final/completion-checks.json"),JsonUtility.ToJson(report,true));
                int failed=report.checks.Count(c=>c.status!="PASS");Debug.Log($"WORKSHOP_COMPLETION total={report.checks.Count} failed={failed}");
                if(Application.isBatchMode)EditorApplication.Exit(failed==0?0:1);
            }
        }
        static void RunSaveChecks()
        {
            Test("Instance save writes selected body without unrelated dirty transforms",()=>{
                Fresh("InstanceSave");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);
                EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(scene.path);
                string path=scene.path,id=a.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
                WorkshopObjects.SetScale(a,Vector3.one*2);b.transform.position=Vector3.right*9;EditorSceneManager.MarkSceneDirty(scene);
                WorkshopSave.SaveInstanceSnapshot(a);
                Require(b!=null,"Unrelated live object was destroyed by save");Near(b.transform.position.x,9);
                scene=EditorSceneManager.OpenScene(path);
                a=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Single(x=>x.StableInstanceId==id).gameObject;
                b=scene.GetRootGameObjects().Single(x=>x.name=="B");Near(a.transform.localScale.x,2);Near(a.GetComponent<Rigidbody>().mass,80);Near(b.transform.position.x,4);
            });
            Test("Prefab save helper retains source placement and collider references",()=>{
                Fresh("PrefabSave");var a=Cube("Verification_Template",Vector3.zero);string path=folder+"/Template.prefab";
                using(var resources=new WorkshopAssetPromotion(a)){PrefabUtility.SaveAsPrefabAsset(a,path);resources.Commit();}
                Object.DestroyImmediate(a);var instance=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path),scene);
                WorkshopObjects.NewIds(instance);WorkshopObjects.SetScale(instance,Vector3.one*2);instance.transform.position=new Vector3(7,2,3);
                WorkshopDocument.TrackSource(path);
                WorkshopSave.SavePrefabSnapshot(instance,path);
                var saved=AssetDatabase.LoadAssetAtPath<GameObject>(path);Near(saved.transform.position.x,0);Near(saved.transform.localScale.x,2);Near(saved.GetComponent<Rigidbody>().mass,80);
                Require(saved.GetComponent<CollectibleAuthoring>().definition!=null,"Persistent definition lost");
            });
            Test("Scale save reload retains immutable baseline",()=>{
                Fresh("ScaleBaseline");var a=Cube("A",Vector3.zero);WorkshopObjects.SetScale(a,Vector3.one*2);EditorSceneManager.SaveScene(scene);string path=scene.path;
                scene=EditorSceneManager.OpenScene(path);a=scene.GetRootGameObjects().Single(x=>x.name=="A");WorkshopObjects.SetScale(a,Vector3.one);
                Near(a.GetComponent<Rigidbody>().mass,10);Require(a.GetComponent<WorkshopObjectAuthoring>().valueHalfUnits==20,"Compounded reward");
            });
        }
        static void RunBlockChecks()
        {
            Test("Reusable block saves two linked bodies and persistent inline resources",()=>{
                Fresh("BlockSave");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);a.AddComponent<FixedJoint>().connectedBody=b.GetComponent<Rigidbody>();
                string path=folder+"/Verification_Block.prefab";WorkshopWorld.SaveBlock(new[]{a,b},path);
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);Require(prefab!=null,"Block not saved");
                var copy=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);WorkshopIdentity.Reidentify(new[]{copy});
                var bodies=copy.GetComponentsInChildren<RuntimeCollectibleBody>(true);Require(bodies.Length==2,"Missing semantic bodies");
                var joint=copy.GetComponentInChildren<FixedJoint>();Require(joint.connectedBody!=null&&joint.connectedBody.transform.IsChildOf(copy.transform),"External joint leaked");
                Require(bodies.All(x=>x.Collectible.definition!=null),"Inline definitions lost");
                Near(Mathf.Abs(bodies[0].transform.position.x-bodies[1].transform.position.x),4);
                var second=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);WorkshopIdentity.Reidentify(new[]{second});
                Require(!bodies.Select(x=>x.StableInstanceId).Intersect(second.GetComponentsInChildren<RuntimeCollectibleBody>().Select(x=>x.StableInstanceId)).Any(),"IDs duplicated");
            });
            Test("Block road IDs and manual turn references remap together",()=>{
                Fresh("BlockRoads");var parent=new GameObject("RoadBlock");var block=parent.AddComponent<WorkshopBlock>();
                var a=new GameObject("RoadA");a.transform.SetParent(parent.transform);var road=a.AddComponent<WorkshopRoadSegment>();road.roadId="original";road.points=new[]{Vector3.zero,Vector3.forward*10};
                block.internalTurns=new[]{new WorkshopTurnRule{incoming="original:0:0:f",outgoing="original:0:0:r",allowed=false}};
                block.portRoadIds=new[]{"original"};WorkshopIdentity.Reidentify(new[]{parent});
                Require(road.roadId!="original"&&block.internalTurns[0].incoming.StartsWith(road.roadId+":"),"Internal turn not remapped");Require(block.portRoadIds[0]==road.roadId,"Port not remapped");
            });
            Test("Group scaling updates each independent body's mass once",()=>{
                Fresh("GroupScale");var parent=new GameObject("Group");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*3);a.transform.SetParent(parent.transform);b.transform.SetParent(parent.transform);
                WorkshopObjects.SetScale(parent,Vector3.one*2);Near(a.GetComponent<Rigidbody>().mass,80);Near(b.GetComponent<Rigidbody>().mass,80);
                WorkshopObjects.SetScale(parent,Vector3.one);Near(a.GetComponent<Rigidbody>().mass,10);Near(b.GetComponent<Rigidbody>().mass,10);
            });
        }
        static void RunRoadChecks()
        {
            Test("Cross-shaped module joins painted road using the same graph",()=>{
                Fresh("ModuleGraph");var a=new GameObject("Module").AddComponent<WorkshopRoadSegment>();a.roadId="module";a.modular=true;
                a.points=new[]{Vector3.zero,Vector3.left*5,Vector3.right*5,Vector3.forward*5,Vector3.back*5};a.connections=Enumerable.Range(1,4).Select(i=>new WorkshopRoadConnection{from=0,to=i}).ToArray();
                var b=new GameObject("Painted").AddComponent<WorkshopRoadSegment>();b.roadId="painted";b.points=new[]{Vector3.right*5,Vector3.right*15};
                var plan=WorkshopRoadEditor.BuildPlan(new[]{a,b});Require(plan.Junctions==1&&plan.edges.Length==10,"Incompatible graph");
                Require(plan.nodes.Count(n=>Vector3.Distance(n.position,Vector3.right*5)<.01f)==1,"Disconnected joining port");
            });
            Test("Malformed module refuses out-of-range connector",()=>{
                Fresh("InvalidModule");var road=new GameObject("Module").AddComponent<WorkshopRoadSegment>();road.roadId="module";road.points=new[]{Vector3.zero,Vector3.forward};road.connections=new[]{new WorkshopRoadConnection{from=0,to=99}};
                bool refused=false;try{WorkshopRoadEditor.BuildPlan(new[]{road});}catch(InvalidOperationException){refused=true;}Require(refused,"Bad connector accepted");
            });
        }
        static void RunTrialChecks()
        {
            Test("Authoring fingerprint survives native scene reload",()=>{
                Fresh("Fingerprint");var a=Cube("A",Vector3.zero);EditorSceneManager.SaveScene(scene);string path=scene.path;string before=WorkshopTrials.Fingerprint(a);
                scene=EditorSceneManager.OpenScene(path);a=scene.GetRootGameObjects().Single(x=>x.name=="A");Require(before==WorkshopTrials.Fingerprint(a),"Fingerprint depends on transient instance ID");
                a.GetComponent<BoxCollider>().size=Vector3.one*2;Require(before!=WorkshopTrials.Fingerprint(a),"Collider change not detected");
            });
            Test("Fixed runtime pose samples fixed time independently of gait phase",()=>{
                Fresh("FixedPose");var root=new GameObject("Actor");var bone=new GameObject("Bone");bone.transform.SetParent(root.transform);
                var clip=new AnimationClip();bone.transform.localPosition=Vector3.zero;WorkshopAnimation.SetBoneKey(clip,root,bone.transform,0);bone.transform.localPosition=Vector3.up*2;WorkshopAnimation.SetBoneKey(clip,root,bone.transform,1);
                var pose=root.AddComponent<WorkshopPoseAnimation>();pose.animationRoot=root;pose.clip=clip;pose.fixedPose=true;pose.fixedTime=.25f;pose.SampleOwned(.9);Near(bone.transform.localPosition.y,.5f);
                pose.SampleOwned(.1);Near(bone.transform.localPosition.y,.5f);pose.fixedPose=false;pose.SampleOwned(.75);Near(bone.transform.localPosition.y,1.5f);
                Object.DestroyImmediate(clip);
            });
            Test("Player assembly graph excludes Workshop editor window",()=>{
                var assemblies=UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Player);
                Require(assemblies.Length>0,"Empty assembly query");Require(!assemblies.Any(a=>a.name=="PolarityBrawl.Workshop.Editor"),"Editor assembly included in Player graph");
            });
        }
    }
}
