using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public static partial class WorkshopVerification
    {
        [Serializable] sealed class Check {public string name,status,detail;}
        [Serializable] sealed class Report {public string unity,utc,scope;public List<Check> checks=new();}
        static Report report;
        static Scene scene;
        static string testFolder;
        static readonly List<Object> ownedAssets=new();
        [MenuItem("Polarity Brawl/World Workshop Verification")]
        public static void Run()
        {
            report=new Report {unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O"),scope="Editor code and asset operations; NOT Player evidence or full V1 acceptance"};
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);SceneManager.SetActiveScene(scene);
            testFolder="Assets/PolarityBrawl/Editor/Workshop/Verification_"+Guid.NewGuid().ToString("N");
            WorkshopPaths.EnsureFolder(testFolder);
            try
            {
                RunScaleChecks();RunObjectChecks();RunRoadChecks();RunAnimationChecks();RunPersistenceChecks();RunIntegrationSafetyChecks();
                CheckIt("Editor assembly is Editor-only",()=>{
                    var asm=File.ReadAllText("Assets/PolarityBrawl/Editor/Workshop/PolarityBrawl.Workshop.Editor.asmdef");
                    Require(asm.Contains("\"Editor\""),"Editor inclusion missing");
                    var runtime=File.ReadAllText("Assets/PolarityBrawl/Runtime/PolarityBrawl.Runtime.asmdef");
                    Require(!runtime.Contains("PolarityBrawl.Workshop.Editor"),"Runtime depends on editor");
                });
                CheckIt("Window menu entry is declared (not visual evidence)",()=>{
                    Require(typeof(WorldWorkshopWindow).GetMethod("Open").GetCustomAttributes(typeof(MenuItem),false).Length==1,"Menu registration missing");
                });
            }
            finally
            {
                WorkshopAnimation.StopPreview();EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                foreach(var item in ownedAssets)if(item!=null&&!EditorUtility.IsPersistent(item))Object.DestroyImmediate(item);
                AssetDatabase.DeleteAsset(testFolder);
                int failures=report.checks.Count(c=>c.status!="PASS");
                WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"editor-checks.json"),JsonUtility.ToJson(report,true));
                Debug.Log($"WORKSHOP_EDITOR_CHECKS total={report.checks.Count} passed={report.checks.Count-failures} failed={failures}");
                if(Application.isBatchMode)EditorApplication.Exit(failures==0?0:1);
            }
        }
        static void CheckIt(string name,Action action)
        {
            try{action();report.checks.Add(new Check{name=name,status="PASS",detail="Executed in Unity Editor"});Debug.Log("WORKSHOP CHECK PASS: "+name);}
            catch(Exception e){report.checks.Add(new Check{name=name,status="FAIL",detail=e.ToString()});Debug.LogError("WORKSHOP CHECK FAIL: "+name+"\n"+e);}
        }
        static void Require(bool valid,string reason){if(!valid)throw new InvalidOperationException(reason);}
        static void Near(double a,double b,double epsilon=1e-5){Require(Math.Abs(a-b)<=epsilon,$"Expected {b}, actual {a}");}
        static void Throws(Action action)
        {bool threw=false;try{action();}catch(ArgumentException){threw=true;}catch(InvalidOperationException){threw=true;}Require(threw,"Expected rejection");}
        static GameObject Cube(string name="QA Cube")
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;SceneManager.MoveGameObjectToScene(go,scene);
            var a=go.AddComponent<CollectibleAuthoring>();a.definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();ownedAssets.Add(a.definition);
            a.definition.stableId=Guid.NewGuid().ToString("N");a.definition.mass=10;a.definition.value=20;a.definition.normalizedDimensions=Vector3.one;
            var rb=go.AddComponent<Rigidbody>();rb.mass=10;rb.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
            var body=go.AddComponent<RuntimeCollectibleBody>();body.Configure(Guid.NewGuid().ToString("N"),CapturePolicy.PhysicalAperture,rb,a);
            return go;
        }
        static void RunScaleChecks()
        {
            CheckIt("Uniform scale 2 gives mass x8, reward x2",()=>{var v=WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one*2,10,20);Near(v.Mass,80);Require(v.ValueHalfUnits==40,"Reward");});
            CheckIt("Single-axis scale 2 gives cube-root reward",()=>{var v=WorkshopScaleMath.Evaluate(Vector3.one,new Vector3(2,1,1),10,20);Near(v.Mass,20);Near(v.RawHalfUnits,20*Math.Pow(2,1d/3));});
            CheckIt("Uniform half scale gives volume one eighth",()=>{var v=WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one*.5f,10,20);Near(v.Mass,1.25);Require(v.ValueHalfUnits==10,"Reward");});
            CheckIt("Non-unit reference scale is not applied twice",()=>{var v=WorkshopScaleMath.Evaluate(new Vector3(100,2,4),new Vector3(200,2,4),10,20);Near(v.Mass,20);});
            CheckIt("Returning to baseline restores original values",()=>{var v=WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one,10,20);Near(v.Mass,10);Require(v.ValueHalfUnits==20,"Reward drift");});
            CheckIt("Repeated calculation does not compound reward",()=>{for(int i=0;i<100;i++)Near(WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one*2,10,20).RawHalfUnits,40);});
            CheckIt("Half-unit minimum is preserved",()=>{var v=WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one*.1f,10,1);Require(v.ValueHalfUnits==1,"Minimum");});
            CheckIt("Reject zero axis",()=>Throws(()=>WorkshopScaleMath.Evaluate(Vector3.one,Vector3.zero,10,20)));
            CheckIt("Reject negative axis",()=>Throws(()=>WorkshopScaleMath.Evaluate(Vector3.one,new Vector3(-1,1,1),10,20)));
            CheckIt("Reject NaN",()=>Throws(()=>WorkshopScaleMath.Evaluate(Vector3.one,new Vector3(float.NaN,1,1),10,20)));
            CheckIt("Reject infinity",()=>Throws(()=>WorkshopScaleMath.Evaluate(Vector3.one,new Vector3(float.PositiveInfinity,1,1),10,20)));
            CheckIt("Reject overflow",()=>Throws(()=>WorkshopScaleMath.Evaluate(Vector3.one,Vector3.one*1e20f,10,20)));
            CheckIt("Reject parent shear",()=>{
                var parent=new GameObject("Shear parent");var child=new GameObject("Shear child");child.transform.SetParent(parent.transform);
                parent.transform.localScale=new Vector3(2,1,1);child.transform.localRotation=Quaternion.Euler(0,45,0);
                try{Throws(()=>WorkshopScaleMath.OrthogonalWorldScale(child.transform));}finally{Object.DestroyImmediate(parent);}
            });
        }
        static void RunObjectChecks()
        {
            CheckIt("Instance scale updates actual mass and isolated reward",()=>{
                var go=Cube();WorkshopObjects.SetScale(go,Vector3.one*2);
                Near(go.GetComponent<Rigidbody>().mass,80);Require(WorkshopAuthoringValues.Value(go.GetComponent<CollectibleAuthoring>())==40,"Effective reward");
                Require(go.GetComponent<CollectibleAuthoring>().definition.value==20,"Shared asset unexpectedly changed");Object.DestroyImmediate(go);
            });
            CheckIt("Collider-only edits do not change balance",()=>{
                var go=Cube();var author=WorkshopObjects.Author(go);float mass=author.referenceMass;
                go.GetComponent<BoxCollider>().size=Vector3.one*.5f;Near(author.referenceMass,mass);Require(!author.hasBalanceOverride,"Collider changed balance");Object.DestroyImmediate(go);
            });
            CheckIt("Autofit uses source mesh bounds",()=>{
                var go=Cube();go.GetComponent<BoxCollider>().size=Vector3.one*3;var b=WorkshopObjects.ProposeCollider(go);
                Near(b.size.x,1);Near(b.size.y,1);Near(go.GetComponent<BoxCollider>().size.x,3);Object.DestroyImmediate(go);
            });
            CheckIt("Copy authoring excludes prefab root placement",()=>{
                var a=Cube("Source");var b=Cube("Destination");a.transform.position=new Vector3(20,4,9);a.transform.localScale=Vector3.one*2;
                var old=b.transform.position;WorkshopCopyAuthored.Copy(a,b,false);Require(b.transform.position==old,"Prefab location leaked");Near(b.transform.localScale.x,2);
                Object.DestroyImmediate(a);Object.DestroyImmediate(b);
            });
            CheckIt("Copy authoring includes instance placement",()=>{
                var a=Cube("Source");var b=Cube("Destination");a.transform.position=new Vector3(4,3,2);WorkshopCopyAuthored.Copy(a,b,true);
                Require(b.transform.position==a.transform.position,"Instance placement missing");Object.DestroyImmediate(a);Object.DestroyImmediate(b);
            });
            CheckIt("Scene instance IDs regenerate without source identity reuse",()=>{
                var go=Cube();var before=go.GetComponent<RuntimeCollectibleBody>().StableInstanceId;WorkshopObjects.NewIds(go);
                Require(go.GetComponent<RuntimeCollectibleBody>().StableInstanceId!=before,"ID retained");Object.DestroyImmediate(go);
            });
            CheckIt("Undo restores scale and mass",()=>{
                var go=Cube();WorkshopObjects.Author(go);Undo.IncrementCurrentGroup();WorkshopObjects.SetScale(go,Vector3.one*2);
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Near(go.transform.localScale.x,1);Near(go.GetComponent<Rigidbody>().mass,10);Object.DestroyImmediate(go);
            });
            CheckIt("Property roundtrip preserves vectors",()=>{
                var go=new GameObject("Value roundtrip");go.transform.localScale=new Vector3(2,3,4);var s=new SerializedObject(go.transform);
                string json=WorkshopPropertyValue.Read(s.FindProperty("m_LocalScale"));go.transform.localScale=Vector3.one;s.Update();
                WorkshopPropertyValue.Write(s.FindProperty("m_LocalScale"),json);s.ApplyModifiedProperties();Require(go.transform.localScale==new Vector3(2,3,4),"Vector corrupted");Object.DestroyImmediate(go);
            });
        }
        static WorkshopRoadSegment Road(string id,Vector3 a,Vector3 b,bool two=true)
        {var go=new GameObject("Road "+id);SceneManager.MoveGameObjectToScene(go,scene);var road=go.AddComponent<WorkshopRoadSegment>();road.roadId=id;road.points=new[]{a,b};road.twoWay=two;return road;}
        static void RunRoadChecks()
        {
            CheckIt("Crossing roads split into a connected intersection",()=>{
                var a=Road("A",new Vector3(-10,0,0),new Vector3(10,0,0));var b=Road("B",new Vector3(0,0,-10),new Vector3(0,0,10));
                var plan=WorkshopRoadEditor.BuildPlan(new[]{a,b});Require(plan.nodes.Length==5&&plan.edges.Length==8&&plan.Junctions==1,"Graph split mismatch");Object.DestroyImmediate(a.gameObject);Object.DestroyImmediate(b.gameObject);
            });
            CheckIt("One-way roads do not create reverse edges",()=>{var a=Road("one",Vector3.zero,Vector3.forward*10,false);var plan=WorkshopRoadEditor.BuildPlan(new[]{a});Require(plan.edges.Length==1,"Reverse edge created");Object.DestroyImmediate(a.gameObject);});
            CheckIt("Different elevations do not connect",()=>{
                var a=Road("lower",Vector3.left*10,Vector3.right*10);var b=Road("upper",Vector3.back*10+Vector3.up*5,Vector3.forward*10+Vector3.up*5);
                var plan=WorkshopRoadEditor.BuildPlan(new[]{a,b});Require(plan.Junctions==0,"Grade separated roads incorrectly connect");Object.DestroyImmediate(a.gameObject);Object.DestroyImmediate(b.gameObject);
            });
            CheckIt("Reject duplicate road IDs",()=>{var a=Road("duplicate",Vector3.zero,Vector3.forward);var b=Road("duplicate",Vector3.right,Vector3.right+Vector3.forward);try{Throws(()=>WorkshopRoadEditor.BuildPlan(new[]{a,b}));}finally{Object.DestroyImmediate(a.gameObject);Object.DestroyImmediate(b.gameObject);}});
            CheckIt("Reject degenerate road segment",()=>{var a=Road("zero",Vector3.zero,Vector3.zero);try{Throws(()=>WorkshopRoadEditor.BuildPlan(new[]{a}));}finally{Object.DestroyImmediate(a.gameObject);}});
            CheckIt("Manual turn prohibition is respected",()=>{
                var go=new GameObject("Turn network");var n=go.AddComponent<WorkshopRoadNetwork>();n.networkId="test";
                n.nodes=new[]{new WorkshopRoadNode{id="a"},new WorkshopRoadNode{id="b"},new WorkshopRoadNode{id="c"}};
                n.edges=new[]{new WorkshopRoadEdge{id="in",from="a",to="b",width=6},new WorkshopRoadEdge{id="out",from="b",to="c",width=6}};
                n.turns=new[]{new WorkshopTurnRule{incoming="in",outgoing="out",allowed=false}};
                n.ValidateOrThrow();Require(!n.Allowed("in","out")&&n.Next("in",0)==null,"Forbidden turn used");Object.DestroyImmediate(go);
            });
        }
        static void RunAnimationChecks()
        {
            CheckIt("Bone keys sample the recorded pose",()=>{
                var root=new GameObject("Rig");var bone=new GameObject("Bone");bone.transform.SetParent(root.transform);
                var clip=new AnimationClip();bone.transform.localPosition=Vector3.zero;WorkshopAnimation.SetBoneKey(clip,root,bone.transform,0);
                bone.transform.localPosition=Vector3.up*2;WorkshopAnimation.SetBoneKey(clip,root,bone.transform,1);
                WorkshopAnimation.ValidateClip(clip,root);clip.SampleAnimation(root,.5f);Near(bone.transform.localPosition.y,1,.001);
                Object.DestroyImmediate(root);Object.DestroyImmediate(clip);
            });
            CheckIt("Animation refuses root-motion key",()=>{
                var root=new GameObject("Root");var clip=new AnimationClip();try{Throws(()=>WorkshopAnimation.SetBoneKey(clip,root,root.transform,0));}finally{Object.DestroyImmediate(root);Object.DestroyImmediate(clip);}
            });
        }
        static void RunPersistenceChecks()
        {
            CheckIt("Atomic draft write preserves latest complete content",()=>{
                string path=Path.Combine(WorkshopPaths.DraftRoot,"verification-atomic.json");
                WorkshopPaths.AtomicText(path,"first");WorkshopPaths.AtomicText(path,"second");Require(File.ReadAllText(path)=="second"&&!File.Exists(path+".tmp"),"Atomic write failed");File.Delete(path);
            });
            CheckIt("Source conflict rejects an externally changed file",()=>{
                string path=Path.Combine(WorkshopPaths.DraftRoot,"verification-conflict.txt");WorkshopPaths.AtomicText(path,"old");WorkshopDocument.TrackSource(path);
                WorkshopPaths.AtomicText(path,"new");try{Throws(()=>WorkshopDocument.RequireUnchanged(path));Require(File.ReadAllText(path)=="new","Conflict file overwritten");}finally{File.Delete(path);}
            });
            CheckIt("Scene draft roundtrip does not overwrite saved scene",()=>{
                string path=testFolder+"/DraftScene.unity";var go=new GameObject("DraftOnlyMarker");SceneManager.MoveGameObjectToScene(go,scene);
                Require(EditorSceneManager.SaveScene(scene,path),"Scene save failed");string before=WorkshopPaths.FileHash(path);
                go.transform.position=Vector3.one*7;WorkshopDocument.Attach(scene);WorkshopJournal.Note("Draft verification");WorkshopDocument.SaveDraft();
                var draft=WorkshopDocument.ReadDraft();Require(System.Text.Encoding.UTF8.GetString(WorkshopDocument.SceneBytes(draft)).Contains("DraftOnlyMarker"),"Object missing from draft");Require(WorkshopPaths.FileHash(path)==before,"Draft overwrote source scene");
            });
        }
    }
}
