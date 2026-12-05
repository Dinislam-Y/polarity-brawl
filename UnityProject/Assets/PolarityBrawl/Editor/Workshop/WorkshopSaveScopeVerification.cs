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
    public static partial class WorkshopSaveScopeVerification
    {
        [Serializable] sealed class Row {public string name,status,detail;}
        [Serializable] sealed class Report {public string unity,utc;public List<Row> checks=new();}
        static Report report;static Scene scene;static string folder;
        static string Evidence=>Path.GetFullPath(Environment.GetEnvironmentVariable("WORKSHOP_SAVE_EVIDENCE") ?? "../_agent/workshop-save-integration/evidence");
        static void Require(bool condition,string reason){if(!condition)throw new InvalidOperationException(reason);}
        static void Near(float a,float b){Require(Mathf.Abs(a-b)<.001f,$"Expected {b}, actual {a}");}
        static void Test(string name,Action action)
        {
            var errors = new List<string>();
            Application.LogCallback observe = (message, stack, type) => {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert ||
                    message.Contains("different physics scenes")) errors.Add(message);
            };
            Exception failure = null; Application.logMessageReceived += observe;
            try { action(); } catch (Exception e) { failure = e; }
            finally { Application.logMessageReceived -= observe; }
            if (failure == null && errors.Count > 0)
                failure = new InvalidOperationException("Unity logged errors during operation: " + string.Join("; ", errors));
            if (failure == null) {
                report.checks.Add(new Row{name=name,status="PASS",detail="Executed native Editor save/load with no Unity error/exception/assert"});
                Debug.Log("SAVE_SCOPE PASS " + name);
            } else {
                report.checks.Add(new Row{name=name,status="FAIL",detail=failure.ToString()});
                Debug.LogError("SAVE_SCOPE FAIL " + name + "\n" + failure);
            }
        }
        static void Fresh(string name)
        {
            WorkshopAnimation.StopPreview();WorkshopJournal.Clear();Undo.ClearAll();
            scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            Require(EditorSceneManager.SaveScene(scene,folder+"/"+name+".unity"),"Cannot name fixture scene");
            WorkshopDocument.Attach(scene);WorkshopDocument.AcceptSavedSource(scene.path);
        }
        static GameObject Cube(string name,Vector3 position)
        {
            var root=GameObject.CreatePrimitive(PrimitiveType.Cube);root.name=name;root.transform.position=position;
            var a=root.AddComponent<CollectibleAuthoring>();a.definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            a.definition.stableId=Guid.NewGuid().ToString("N");a.definition.mass=10;a.definition.value=20;a.definition.semanticRole="Save fixture";
            var rb=root.AddComponent<Rigidbody>();rb.mass=10;
            root.AddComponent<RuntimeCollectibleBody>().Configure("save-"+Guid.NewGuid().ToString("N"),CapturePolicy.PhysicalAperture,rb,a);
            WorkshopObjects.Author(root);return root;
        }
        static void SaveScene(){Require(EditorSceneManager.SaveScene(scene),"Scene save failed");WorkshopDocument.AcceptSavedSource(scene.path);}
        public static void Run()
        {
            if(EditorApplication.isPlaying)throw new InvalidOperationException("Stop Play Mode before verification.");
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            report=new Report{unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O")};
            folder="Assets/PolarityBrawl/Editor/Workshop/SaveScope_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            string bank=WorkshopAnimation.ExportDraft(),journal=WorkshopJournal.ExportState();
            byte[] draft=File.Exists(WorkshopDocument.DraftPath)?File.ReadAllBytes(WorkshopDocument.DraftPath):null;
            try{StructuralPrefab();SelectiveStructure();UnsafeReference();ResourcePromotion();AdditionalPrefabChecks();PrefabBoundaryChecks();PrefabRegressionChecks();}
            finally
            {
                WorkshopAnimation.StopPreview();EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                WorkshopJournal.RestoreState(journal);WorkshopAnimation.ImportDraft(bank);
                if(draft!=null)WorkshopPaths.AtomicBytes(WorkshopDocument.DraftPath,draft);else if(File.Exists(WorkshopDocument.DraftPath))File.Delete(WorkshopDocument.DraftPath);
                WorkshopPaths.AtomicText(Path.Combine(Evidence,"scope-checks.json"),JsonUtility.ToJson(report,true));
                WorkshopPaths.AtomicText(Path.Combine(Evidence,"fixture-path.txt"),folder);
                int failed=report.checks.Count(c=>c.status!="PASS");Debug.Log($"SAVE_SCOPE total={report.checks.Count} failed={failed}");
                if(Application.isBatchMode)EditorApplication.Exit(failed==0?0:1);
            }
        }
        static void StructuralPrefab()=>Test("Prefab structural save preserves identity through rename, reorder, child deletion/addition",()=>{
            Fresh("PrefabStructure");var initial=Cube("SaveVerification_Template",Vector3.zero);
            var kept=new GameObject("Keep");kept.transform.SetParent(initial.transform,false);kept.AddComponent<BoxCollider>().size=Vector3.one*.3f;
            var removed=new GameObject("Remove");removed.transform.SetParent(initial.transform,false);removed.AddComponent<SphereCollider>().radius=.2f;
            var pose=initial.AddComponent<WorkshopPoseAnimation>();pose.animationRoot=kept;
            string path=folder+"/Template.prefab";using(var assets=new WorkshopAssetPromotion(initial)){PrefabUtility.SaveAsPrefabAsset(initial,path);assets.Commit();}
            Object.DestroyImmediate(initial);var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(prefab.transform.Find("Keep").GetComponent<BoxCollider>(),out string guid,out long colliderId);
            string stable=prefab.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
            var live=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);WorkshopObjects.NewIds(live);live.transform.position=Vector3.one*7;
            var retained=live.transform.Find("Keep");retained.name="Renamed";retained.SetSiblingIndex(1);
            Object.DestroyImmediate(live.transform.Find("Remove").gameObject);
            var added=new GameObject("Added");added.transform.SetParent(live.transform,false);added.AddComponent<CapsuleCollider>().height=2.7f;
            retained.GetComponent<BoxCollider>().size=Vector3.one*.8f;
            WorkshopDocument.TrackSource(path);WorkshopSave.SavePrefabSnapshot(live,path);
            prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Require(prefab.transform.Find("Remove")==null&&prefab.transform.Find("Added")!=null,"Structural changes lost");
            var saved= prefab.transform.Find("Renamed");Require(saved!=null,"Rename lost");
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(saved.GetComponent<BoxCollider>(),out string savedGuid,out long savedId);
            Require(savedId==colliderId&&savedGuid==guid,"Existing collider asset identity changed");
            Require(prefab.GetComponent<WorkshopPoseAnimation>().animationRoot==saved.gameObject,"Bone-root reference not preserved");
            Require(prefab.GetComponent<RuntimeCollectibleBody>().StableInstanceId==stable,"Scene instance ID leaked to shared prefab");
            Near(prefab.transform.position.x,0);Near(saved.GetComponent<BoxCollider>().size.x,.8f);Near(live.transform.position.x,7);
        });
        static void SelectiveStructure()=>Test("Selected child rename/removal persists while neighbour values and live identities remain untouched",()=>{
            Fresh("SelectedStructure");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*5);
            var retained=new GameObject("Keep");retained.transform.SetParent(a.transform,false);retained.AddComponent<BoxCollider>();
            var removed=new GameObject("Remove");removed.transform.SetParent(a.transform,false);removed.AddComponent<SphereCollider>();
            SaveScene();string path=scene.path;int neighbour=b.GetInstanceID();
            retained.name="Renamed";Object.DestroyImmediate(removed);var added=new GameObject("Added");added.transform.SetParent(a.transform,false);added.AddComponent<BoxCollider>();
            WorkshopJournal.Edit("Neighbour",b.transform,()=>b.transform.position=Vector3.right*9);Undo.FlushUndoRecordObjects();
            WorkshopSave.SaveInstanceSnapshot(a);Require(b!=null&&b.GetInstanceID()==neighbour,"Neighbour replaced");Near(b.transform.position.x,9);
            Undo.PerformUndo();Near(b.transform.position.x,5);
            scene=EditorSceneManager.OpenScene(path);a=scene.GetRootGameObjects().Single(g=>g.name=="A");b=scene.GetRootGameObjects().Single(g=>g.name=="B");
            Require(a.transform.Find("Renamed")!=null&&a.transform.Find("Added")!=null&&a.transform.Find("Remove")==null,"Selected structure lost");Near(b.transform.position.x,5);
        });
        static void UnsafeReference()=>Test("Prefab save rejects an external scene-body reference before touching the asset",()=>{
            Fresh("ExternalReference");var a=Cube("SaveVerification_External",Vector3.zero);string path=folder+"/External.prefab";
            using(var assets=new WorkshopAssetPromotion(a)){PrefabUtility.SaveAsPrefabAsset(a,path);assets.Commit();}Object.DestroyImmediate(a);
            a=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path),scene);var b=Cube("Outside",Vector3.right*4);
            a.AddComponent<FixedJoint>().connectedBody=b.GetComponent<Rigidbody>();string hash=WorkshopPaths.FileHash(path);WorkshopDocument.TrackSource(path);
            bool rejected=false;try{WorkshopSave.SavePrefabSnapshot(a,path);}catch(InvalidOperationException){rejected=true;}
            Require(rejected,"Save silently ignored or serialized the new external connection");Require(WorkshopPaths.FileHash(path)==hash,"Rejected save changed prefab");
            Require(a.GetComponent<FixedJoint>().connectedBody==b.GetComponent<Rigidbody>(),"Live connection changed on rejected save");
        });
        static void ResourcePromotion()=>Test("Resources from a reopened binary scene become prefab-owned without references to that scene",()=>{
            Fresh("SavedResources");var a=Cube("SaveVerification_Resources",Vector3.zero);
            a.GetComponent<MeshFilter>().sharedMesh=Object.Instantiate(a.GetComponent<MeshFilter>().sharedMesh);
            var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));material.name="Inline material";
            var texture=new Texture2D(2,2);texture.SetPixels(new[]{Color.red,Color.green,Color.blue,Color.white});texture.Apply();material.mainTexture=texture;
            a.GetComponent<MeshRenderer>().sharedMaterial=material;a.GetComponent<BoxCollider>().sharedMaterial=new PhysicsMaterial("Inline physics"){dynamicFriction=.19f};
            WorkshopGeometry.EnsureCaptureLibrary(new[]{a.GetComponent<RuntimeCollectibleBody>()});SaveScene();string source=scene.path;
            scene=EditorSceneManager.OpenScene(source);a=scene.GetRootGameObjects().Single(g=>g.name=="SaveVerification_Resources");
            string hash=WorkshopPaths.FileHash(source);string blockPath=folder+"/Resources.prefab";WorkshopWorld.SaveBlock(new[]{a},blockPath);
            Require(WorkshopPaths.FileHash(source)==hash,"Save block overwrote source scene");
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(blockPath);var body=prefab.GetComponentInChildren<RuntimeCollectibleBody>();
            Require(body!=null&&body.Collectible.definition!=null,"Definition lost");Near(body.GetComponent<Collider>().sharedMaterial.dynamicFriction,.19f);
            Require(body.GetComponent<MeshRenderer>().sharedMaterial.mainTexture!=null,"Nested texture lost");
            Require(!AssetDatabase.GetDependencies(blockPath,true).Any(p=>p.EndsWith(".unity",StringComparison.Ordinal)),"Prefab still depends on scene-local data");
            WorkshopPaths.AtomicText(Path.Combine(Evidence,"resource-prefab.txt"),blockPath);
        });
    }
}
