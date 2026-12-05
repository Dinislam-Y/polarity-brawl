using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopStarterScene
    {
        public static void Create()
        {
            WorkshopWorld.RequireEdit();WorkshopJournal.Clear();EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            string folder=WorkshopPaths.AssetRoot+"/Starter";WorkshopPaths.EnsureFolder(folder);
            string car=WorkshopPaths.NewAsset(folder,"Workshop_Vehicle",".prefab"),person=WorkshopPaths.NewAsset(folder,"Workshop_Person",".prefab");
            var agents=WorkshopWorld.InScene<LivingTrafficAgent>(SceneManager.GetActiveScene());
            PrefabUtility.SaveAsPrefabAsset(agents.First(a=>a.Role==LivingTrafficRole.Vehicle&&a.GetComponent<CargoTruck>()==null).gameObject,car);
            PrefabUtility.SaveAsPrefabAsset(agents.First(a=>a.Role==LivingTrafficRole.Person).gameObject,person);
            string path=WorkshopPaths.NewAsset(folder,"World_Workshop_Starter",".unity");WorkshopWorld.CreateFromCurrent(path,true);
            var scene=SceneManager.GetActiveScene();
            GameObject Put(string asset,Vector3 position,float yaw=0)
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(asset);if(prefab==null)throw new InvalidOperationException("Missing starter source: "+asset);
                return WorkshopWorld.Place(prefab,position,Quaternion.Euler(0,yaw,0),prefab.transform.localScale,true);
            }
            var house=Put("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Landmark_HouseSmall_Tier05.prefab",new Vector3(-7,.12f,-6));
            var crate=Put("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab",new Vector3(-2,.12f,-7));
            var bench=Put("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Bench.prefab",new Vector3(-7,.12f,5),90);
            var human=Put(person,new Vector3(6,.12f,6));human.name="Workshop Person";
            var horse=Put("Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/Animals/horse brown.prefab",new Vector3(9,.12f,-6));
            horse.name="Workshop Horse";
            var bounds=WorkshopGeometry.WorldBounds(horse);float ratio=2.2f/Mathf.Max(bounds.size.x,bounds.size.y,bounds.size.z);
            WorkshopObjects.SetScale(horse,horse.transform.localScale*ratio);
            foreach(var renderer in horse.GetComponentsInChildren<Renderer>(true))
            {
                var old=renderer.sharedMaterials;var next=new Material[old.Length];
                for(int i=0;i<old.Length;i++)
                {
                    var shader=Shader.Find("PolarityBrawl/Aperture Masked Lit");if(shader==null)throw new InvalidOperationException("Missing game material shader.");
                    var material=new Material(shader){name="Workshop Horse Material"};
                    if(old[i]!=null){if(material.HasProperty("_BaseMap")&&old[i].mainTexture!=null)material.SetTexture("_BaseMap",old[i].mainTexture);if(material.HasProperty("_BaseColor")&&old[i].HasProperty("_Color"))material.SetColor("_BaseColor",old[i].color);}
                    next[i]=material;
                }
                renderer.sharedMaterials=next;
            }
            WorkshopInstall.Collectible(horse);WorkshopWorld.SnapToGround(horse,.12f);
            WorkshopTemplate.Save(horse,WorkshopPaths.NewAsset(folder,"Workshop_Animal_Horse",".prefab"));
            var street=WorkshopRoadEditor.Create(new[]{new Vector3(-18,.12f,0),new Vector3(18,.12f,0)},6,true,true);
            var crossing=WorkshopRoadEditor.Create(new[]{new Vector3(0,.12f,-15),new Vector3(0,.12f,15)},6,true,false);
            var vehicle=Put(car,new Vector3(-13,.12f,-1.5f),90);vehicle.name="Workshop Road Vehicle";WorkshopRoadEditor.AssignVehicle(vehicle);
            var follow=vehicle.GetComponent<WorkshopRoadFollower>();
            var route=follow.network.edges.Where(e=>e.roadId==street.roadId&&follow.network.Node(e.from).position.x<follow.network.Node(e.to).position.x)
                .OrderBy(e=>follow.network.Node(e.from).position.x).Select(e=>e.id).ToArray();WorkshopRoadEditor.SetRoute(follow,route,false);
            WorkshopWorld.SaveBlock(new[]{house,crate},WorkshopPaths.NewAsset(folder,"Workshop_House_Block",".prefab"));
            WorkshopMapSettings.SetSpawn(WorkshopWorld.Session(scene),new Vector2(4,-10));
            WorkshopWorld.PrepareSave(scene);EditorSceneManager.SaveScene(scene);WorkshopDocument.AcceptSavedSource(path);
            WorkshopCatalogue.instance.Rescan();
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/starter-scene.txt"),path);
            Debug.Log("WORKSHOP_STARTER_CREATED "+path);WorkshopJournal.Clear();
            if(Application.isBatchMode)EditorApplication.Exit(0);
        }
    }
}
