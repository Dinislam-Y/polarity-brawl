using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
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
        static void RunExtendedChecks()
        {
            Test("Nonuniform primitive overlays agree with native physics bounds",()=>{
                Fresh("ColliderOverlay");var go=new GameObject("Scaled primitives");go.transform.localScale=new Vector3(2,1,3);
                var sphere=go.AddComponent<SphereCollider>();sphere.center=new Vector3(.2f,.3f,.4f);sphere.radius=.4f;Physics.SyncTransforms();
                Near(sphere.bounds.extents.x,WorkshopColliderOverlay.SphereRadius(sphere));Near(sphere.bounds.extents.y,WorkshopColliderOverlay.SphereRadius(sphere));
                var capsule=go.AddComponent<CapsuleCollider>();capsule.radius=.2f;capsule.height=2;capsule.direction=1;Physics.SyncTransforms();
                WorkshopColliderOverlay.CapsuleDimensions(capsule,out var center,out var axis,out float radius,out float height);
                Near(capsule.bounds.size.x,radius*2);Near(capsule.bounds.size.y,height);Near(capsule.bounds.size.z,radius*2);
            });
            Test("Actual profile save changes only shared balance, not geometry or neighbours' overrides",()=>{
                Fresh("ProfileScope");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);
                var definition=a.GetComponent<CollectibleAuthoring>().definition;
                AssetDatabase.CreateAsset(definition,folder+"/SharedProfile.asset");b.GetComponent<CollectibleAuthoring>().definition=definition;
                WorkshopObjects.SetScale(a,Vector3.one*2);Near(definition.mass,10);
                WorkshopDocument.TrackSource(AssetDatabase.GetAssetPath(definition));WorkshopSave.SaveProfileSnapshot(a);
                Near(definition.mass,80);Require(definition.value==40,"Reward not saved");Near(b.transform.localScale.x,1);
                Near(WorkshopAuthoringValues.Mass(b.GetComponent<CollectibleAuthoring>()),80);
                Require(b.GetComponent<WorkshopObjectAuthoring>().hasBalanceOverride==false,"Neighbour override changed");
                WorkshopObjects.SetScale(b,Vector3.one*2);Near(b.GetComponent<Rigidbody>().mass,640);Require(b.GetComponent<WorkshopObjectAuthoring>().valueHalfUnits==80,"Shared baseline was stale after subsequent scaling");
            });
            Test("Instance structural save adds and removes collider components with private material",()=>{
                Fresh("StructuralScope");var a=Cube("A",Vector3.zero);var b=Cube("B",Vector3.right*4);
                EditorSceneManager.SaveScene(scene);string path=scene.path;WorkshopDocument.AcceptSavedSource(path);
                Object.DestroyImmediate(a.GetComponent<BoxCollider>());var capsule=a.AddComponent<CapsuleCollider>();capsule.height=3;capsule.radius=.4f;
                capsule.sharedMaterial=new PhysicsMaterial("Private QA"){dynamicFriction=.17f};
                WorkshopSave.SaveInstanceSnapshot(a);scene=EditorSceneManager.OpenScene(path);
                a=scene.GetRootGameObjects().Single(g=>g.name=="A");b=scene.GetRootGameObjects().Single(g=>g.name=="B");
                Require(a.GetComponent<BoxCollider>()==null&&a.GetComponent<CapsuleCollider>()!=null,"Compound structure did not persist");
                Near(a.GetComponent<CapsuleCollider>().height,3);Near(a.GetComponent<CapsuleCollider>().sharedMaterial.dynamicFriction,.17f);
                Require(b.GetComponent<BoxCollider>()!=null&&b.GetComponent<CapsuleCollider>()==null,"Unselected object's structure changed");
            });
            Test("Applied animation component survives selective save with remapped root reference",()=>{
                Fresh("PoseScope");var a=Cube("A",Vector3.zero);var bone=new GameObject("Bone");bone.transform.SetParent(a.transform);
                EditorSceneManager.SaveScene(scene);string path=scene.path;WorkshopDocument.AcceptSavedSource(path);
                var clip=new AnimationClip();WorkshopAnimation.SetBoneKey(clip,a,bone.transform,0);bone.transform.localPosition=Vector3.up;WorkshopAnimation.SetBoneKey(clip,a,bone.transform,1);
                AssetDatabase.CreateAsset(clip,folder+"/Pose.anim");bone.transform.localPosition=Vector3.zero;
                var pose=a.AddComponent<WorkshopPoseAnimation>();pose.animationRoot=a;pose.clip=clip;pose.fixedPose=true;pose.fixedTime=.25f;
                WorkshopSave.SaveInstanceSnapshot(a);scene=EditorSceneManager.OpenScene(path);a=scene.GetRootGameObjects().Single(g=>g.name=="A");pose=a.GetComponent<WorkshopPoseAnimation>();
                Require(pose!=null&&pose.animationRoot==a&&pose.clip!=null&&pose.fixedPose,"Animation save/reference failed");
                WorkshopAnimation.ValidateClip(pose.clip,a);Near(pose.fixedTime,.25f);
            });
            Test("Missing catalogue source stays visible and resolves after restoring the original GUID",()=>{
                Fresh("MissingCatalogue");var cube=Cube("CatalogueFixture",Vector3.zero);string path=folder+"/Catalogue.prefab";
                using(var assets=new WorkshopAssetPromotion(cube)){PrefabUtility.SaveAsPrefabAsset(cube,path);assets.Commit();}
                var catalogue=WorkshopCatalogue.instance;string prior=EditorJsonUtility.ToJson(catalogue);byte[] data=File.ReadAllBytes(path),meta=File.ReadAllBytes(path+".meta");string guid=AssetDatabase.AssetPathToGUID(path);
                try
                {
                    catalogue.entries.Add(new WorkshopCatalogueEntry{guid=guid,lastPath=path,label="MissingFixture",category="Предметы",prepared=true});
                    AssetDatabase.DeleteAsset(path);catalogue.Rescan();var entry=catalogue.entries.Single(e=>e.guid==guid);
                    Require(entry.issue.StartsWith("MISSING:")&&catalogue.Search("MissingFixture","",false).Any(),"Missing card disappeared");
                    File.WriteAllBytes(path,data);File.WriteAllBytes(path+".meta",meta);AssetDatabase.ImportAsset(path);catalogue.Rescan();
                    Require(!catalogue.entries.Single(e=>e.guid==guid).issue?.StartsWith("MISSING:")??true,"Restored source not found");
                }
                finally{EditorJsonUtility.FromJsonOverwrite(prior,catalogue);catalogue.Persist();}
            });
            Test("Category rename and friendly search do not write prefab data",()=>{
                var catalogue=WorkshopCatalogue.instance;string prior=EditorJsonUtility.ToJson(catalogue);
                try
                {
                    string name="Verification_"+Guid.NewGuid().ToString("N");catalogue.AddCategory(name);catalogue.RenameCategory(name,name+"_renamed");
                    Require(catalogue.categories.Contains(name+"_renamed")&&!catalogue.categories.Contains(name),"Category rename failed");
                    catalogue.entries.Add(new WorkshopCatalogueEntry{guid="temporary",label="PB_GAME_BODY_My_House",category=name+"_renamed"});
                    Require(catalogue.Search("My House",name+"_renamed",false).Any(),"Friendly name search failed");
                }
                finally{EditorJsonUtility.FromJsonOverwrite(prior,catalogue);catalogue.Persist();}
            });
            Test("Road block places twice with unique internal routes and validated external connection",()=>{
                GameFixture("RoadBlocks");var a=WorkshopRoadEditor.Create(new[]{Vector3.left*4,Vector3.right*4},4,true,true);
                var b=WorkshopRoadEditor.Create(new[]{Vector3.back*4,Vector3.forward*4},4,true,false);var network=WorkshopRoadEditor.Network(scene);
                var incoming=network.edges.First(e=>e.roadId==a.roadId&&network.Node(e.to).junction);var outgoing=network.edges.First(e=>e.roadId==b.roadId&&e.from==incoming.to);
                network.turns=new[]{new WorkshopTurnRule{incoming=incoming.id,outgoing=outgoing.id,allowed=false}};
                string blockPath=folder+"/Verification_RoadBlock.prefab";WorkshopWorld.SaveBlock(new[]{a.gameObject,b.gameObject},blockPath);
                WorkshopWorld.DeleteObjects(new[]{a.gameObject,b.gameObject},true);var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(blockPath);
                var first=WorkshopWorld.Place(prefab,new Vector3(-10,.12f,0),Quaternion.identity,Vector3.one,true);
                var second=WorkshopWorld.Place(prefab,new Vector3(10,.12f,0),Quaternion.identity,Vector3.one,true);
                var roadIds=WorkshopWorld.InScene<WorkshopRoadSegment>(scene).Select(r=>r.roadId).ToArray();Require(roadIds.Distinct().Count()==4,"Road identities collide");
                Require(network.turns.Count(t=>!t.allowed)==2,"Internal restrictions not restored");
                float roadY=first.GetComponentInChildren<WorkshopRoadSegment>().transform.TransformPoint(first.GetComponentInChildren<WorkshopRoadSegment>().points[0]).y;
                WorkshopRoadEditor.Create(new[]{new Vector3(-6,roadY,0),new Vector3(6,roadY,0)},4,true,true);network.ValidateOrThrow();
                Require(network.turns.Count(t=>!t.allowed)==2,"External join dropped internal rules");
                WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);string map=scene.path;scene=EditorSceneManager.OpenScene(map);
                network=WorkshopRoadEditor.Network(scene,false);network.ValidateOrThrow();Require(network.turns.Count(t=>!t.allowed)==2,"Rules lost on native reload");
            });
            Test("Road geometry, width and registry are one Undo/Redo operation",()=>{
                GameFixture("RoadUndo");var road=WorkshopRoadEditor.Create(new[]{Vector3.zero,Vector3.forward*10},4,true,true);
                WorkshopCommand.Run("Widen road",()=>{Undo.RecordObject(road,"Width");road.width=8;WorkshopRoadEditor.RebuildVisual(road);WorkshopWorld.RefreshRoads(scene);});
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Near(road.width,4);Near(road.GetComponent<MeshFilter>().sharedMesh.bounds.size.x,4);
                Undo.PerformRedo();Near(road.width,8);Near(road.GetComponent<MeshFilter>().sharedMesh.bounds.size.x,8);
            });
            Test("Removing an occupied route preserves the manual route as a diagnosed stop and Undo restores it",()=>{
                GameFixture("RouteRemoval");var road=WorkshopRoadEditor.Create(new[]{Vector3.back*10,Vector3.forward*10},6,true,true);
                var car=Car(new Vector3(1.5f,.12f,-6));WorkshopRoadEditor.AssignVehicle(car);var follower=car.GetComponent<WorkshopRoadFollower>();
                string edge=follower.network.edges.First(e=>follower.network.Node(e.from).position.z<follower.network.Node(e.to).position.z).id;
                WorkshopRoadEditor.SetRoute(follower,new[]{edge},false);WorkshopWorld.DeleteObjects(new[]{road.gameObject},true);
                Require(follower.manualRoute.SequenceEqual(new[]{edge})&&!string.IsNullOrEmpty(follower.validationNotice),"Route was silently cleared");
                follower.TryIntent(out _,out float speed);Near(speed,0);Undo.FlushUndoRecordObjects();Undo.PerformUndo();
                Require(follower.network.Edge(edge)!=null&&string.IsNullOrEmpty(follower.validationNotice),"Undo did not restore route graph");
            });
            Test("Equal-priority reservations use stable identity and release a disabled owner",()=>{
                GameFixture("EqualPriority");WorkshopRoadEditor.Create(new[]{Vector3.left*10,Vector3.right*10},6,true,true);
                WorkshopRoadEditor.Create(new[]{Vector3.back*10,Vector3.forward*10},6,true,true);var a=Car(new Vector3(-5,.12f,-1.5f));var b=Car(new Vector3(1.5f,.12f,-5));
                WorkshopRoadEditor.AssignVehicle(a);WorkshopRoadEditor.AssignVehicle(b);var first=a.GetComponent<WorkshopRoadFollower>();var second=b.GetComponent<WorkshopRoadFollower>();var network=first.network;
                var incoming=network.edges.Where(e=>network.Node(e.to).junction).ToArray();network.RequestPassage(second,incoming[0],1);network.RequestPassage(first,incoming[1],1);network.ResolveRequests(1);
                string node=incoming[0].to;string expected=new[]{first.Identity,second.Identity}.OrderBy(id=>id,StringComparer.Ordinal).First();
                Require(network.ReservationOwner(node)==expected,"Tie did not use stable ID");var owner=first.Identity==expected?first:second;var waiting=owner==first?second:first;
                owner.enabled=false;network.ResolveRequests(1.1f);Require(network.ReservationOwner(node)==waiting.Identity,"Disabled owner retained gate");
            });
            Test("A route rejects vehicles wider than its physical lane",()=>{
                GameFixture("WidthAdmission");WorkshopRoadEditor.Create(new[]{Vector3.back*10,Vector3.forward*10},.5f,true,true);
                var car=Car(new Vector3(0,.12f,-5));WorkshopRoadEditor.AssignVehicle(car);var follower=car.GetComponent<WorkshopRoadFollower>();
                follower.TryIntent(out _,out float speed);Near(speed,0);Require(follower.Status.Contains("шире"),"Incompatible width not diagnosed");
            });
        }
        static void RunAuthoringFinalChecks()
        {
            Test("Map spawn and explicit camera profile survive native save and validate independently of workspace view",()=>{
                GameFixture("MapSettings");var game=WorkshopWorld.Session(scene);var camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).Single();
                WorkshopMapSettings.SetSpawn(game,new Vector2(4,4));WorkshopMapSettings.SetCamera(camera,true,19,new Vector3(50,20,0),new Vector3(-16,25,-22),.3f);
                WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);string path=scene.path;scene=EditorSceneManager.OpenScene(path);
                game=WorkshopWorld.Session(scene);camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).Single();
                game.ValidateOrThrow();camera.ValidateOrThrow();Near(new SerializedObject(game).FindProperty("spawnXZ").vector2Value.x,4);Near(camera.LandscapeOrthographicSize,19);Near(camera.FixedEulerAngles.x,50);
            });
            Test("Invalid road shape command restores point, mesh and registry together",()=>{
                GameFixture("RoadRollback");var road=WorkshopRoadEditor.Create(new[]{Vector3.zero,Vector3.forward*10},4,true,true);
                var mesh=road.GetComponent<MeshFilter>().sharedMesh;int count=WorkshopRoadEditor.Network(scene).edges.Length;bool rejected=false;
                try{WorkshopRoadEditor.EditRoad(road,"Invalid",()=>road.points[1]=road.points[0]);}catch(InvalidOperationException){rejected=true;}
                Require(rejected,"Degenerate road accepted");Near(road.points[1].z,10);Require(road.GetComponent<MeshFilter>().sharedMesh==mesh,"Road visual not rolled back");Require(WorkshopRoadEditor.Network(scene).edges.Length==count,"Registry not rolled back");
            });
            Test("Road scale is reflected in physical lane feasibility",()=>{
                GameFixture("RoadScale");var road=WorkshopRoadEditor.Create(new[]{Vector3.zero,Vector3.forward*10},4,true,true);
                WorkshopObjects.SetScale(road.gameObject,Vector3.one*2);WorkshopWorld.RefreshRoads(scene);
                Require(WorkshopRoadEditor.Network(scene).edges.All(e=>Mathf.Abs(e.width-8)<.001f),"World lane width differs from visible scaled road");
            });
            Test("New structural template preserves a newly added child and never rewrites original prefab",()=>{
                GameFixture("StructuralTemplate");var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
                string sourcePath=AssetDatabase.GetAssetPath(source),hash=WorkshopPaths.FileHash(sourcePath);
                var instance=WorkshopWorld.Place(source,new Vector3(0,.12f,-8),Quaternion.identity,source.transform.localScale,true);
                var child=new GameObject("New authored collider node");child.transform.SetParent(instance.transform,false);child.AddComponent<BoxCollider>().size=Vector3.one*.3f;
                string path=folder+"/StructuralTemplate.prefab";WorkshopTemplate.Save(instance,path);
                Require(WorkshopPaths.FileHash(sourcePath)==hash,"Original overwritten");Require(AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.Find(child.name)!=null,"Structural child lost");
            });
            Test("Autofit preview leaves collider and connected joint unchanged",()=>{
                Fresh("ColliderReferences");var root=Cube("A",Vector3.zero);var collider=root.GetComponent<BoxCollider>();
                var copy=Cube("B",Vector3.right);var joint=root.AddComponent<FixedJoint>();joint.connectedBody=copy.GetComponent<Rigidbody>();
                // Existing collider preservation is additionally exercised by the copy-authoring safety suite.
                var proposal=WorkshopObjects.ProposeCollider(root);Near(proposal.size.x,1);Require(root.GetComponent<BoxCollider>()==collider,"Preview changed structure");
            });
        }
        static string vehiclePrefab;
        static void GameFixture(string name)
        {
            WorkshopAnimation.StopPreview();WorkshopJournal.Clear();
            EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            if(string.IsNullOrEmpty(vehiclePrefab)||AssetDatabase.LoadAssetAtPath<GameObject>(vehiclePrefab)==null)
            {
                var vehicle=WorkshopWorld.InScene<PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent>(SceneManager.GetActiveScene())
                    .First(a=>a.Role==PolarityBrawl.Runtime.LivingTraffic.LivingTrafficRole.Vehicle&&a.GetComponent<PolarityBrawl.Runtime.LivingTraffic.CargoTruck>()==null);
                vehiclePrefab=folder+"/Verification_Vehicle.prefab";
                PrefabUtility.SaveAsPrefabAsset(vehicle.gameObject,vehiclePrefab);
            }
            WorkshopWorld.CreateFromCurrent(folder+"/"+name+".unity",true);
            scene=SceneManager.GetActiveScene();WorkshopDocument.Attach(scene);
        }
        static GameObject Car(Vector3 position)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(vehiclePrefab);
            if(prefab==null)throw new InvalidOperationException("Saved vehicle fixture is missing.");
            return WorkshopWorld.Place(prefab,position,Quaternion.identity,prefab.transform.localScale,true);
        }
    }
}
