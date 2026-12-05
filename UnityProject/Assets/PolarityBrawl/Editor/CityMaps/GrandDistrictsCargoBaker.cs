using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Saved finite loads reuse Downtown's approved food and measured bed packing.</summary>
    public static class GrandDistrictsCargoBaker
    {
        private static readonly string[] Sources = {
            "b1969db97c2d8604ba4bfe3000a13858", "675baac8bae68964e948aabc6ff2857c",
            "636cb627739652c418fcc4f683a138b1", "f119644f5530c1044aa946bb6b18bb13", "1508f459923b7df4889f466e17864ab4" };
        private static readonly string[] Foods = { "ChickenLeg", "Steak", "Sausage_Cooked", "Lettuce_Whole", "Carrot", "Tomato", "SingleCrate" };

        public static object Bake()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts Edit Mode scene required.");
            var roots=scene.GetRootGameObjects();
            var bindings=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var layout=roots.SelectMany(r=>r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            var sections=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            var trucks=roots.SelectMany(r=>r.GetComponentsInChildren<CargoTruck>(true)).ToArray();
            if(trucks.Length==8){ValidateSaved(scene);return new {saved=true,alreadyPresent=true};}
            var pilot=bindings.collectibleBodies.Single(b=>b.StableInstanceId=="gd-pilot-saved-02");
            if(trucks.Length!=1 || trucks[0].gameObject!=pilot.gameObject || trucks[0].Cargo.Count!=12)
                throw new InvalidOperationException("Only the intact pilot load may precede this bake.");
            var prefabs=Foods.Select(n=>AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/CargoFood/"+n+".prefab")).ToArray();
            if(prefabs.Any(p=>p==null))throw new InvalidOperationException("Approved saved cargo prefabs missing.");
            var bodies=bindings.collectibleBodies.ToList();
            var instances=layout.Instances.ToList();
            var carriers=Sources.Select(g=>instances.Single(i=>i.sourceGuid==g).body).ToList();
            if(carriers.Any(b=>b.GetComponent<CargoTruck>()!=null))throw new InvalidOperationException("Partial cargo bake.");
            var order=roots.SelectMany(r=>r.GetComponentsInChildren<LivingTrafficAgent>(true)).Max(a=>a.CoordinatorOrder)+1;
            P.HelperInitializeFolders();
            foreach(var sourceIndex in new[]{2,4})
            {
                var original=carriers[sourceIndex];
                var section=sections.Single(s=>original.transform.IsChildOf(s.transform));
                var guid=Sources[sourceIndex];
                var body=P.CreateBody(scene,section.transform,"gd-box-truck-"+(carriers.Count-5),AssetDatabase.GUIDToAssetPath(guid),
                    new Vector2(original.transform.position.x,original.transform.position.z),original.transform.eulerAngles.y,
                    original.Collectible.definition.value,bindings.supportCollider.sharedMaterial,1);
                GrandDistrictsTrafficBaker.AddVehicle(body,guid,order++);
                bodies.Add(body);carriers.Add(body);
                instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=guid,district="routes",colorVariant="crate-load",body=body});
            }
            for(var carrierIndex=0;carrierIndex<carriers.Count;carrierIndex++)
            {
                var body=carriers[carrierIndex];var pickup=carrierIndex<2;var box=carrierIndex>=5;
                var capacity=pickup?12:box?32:64;
                var section=sections.Single(s=>body.transform.IsChildOf(s.transform));
                var mesh=body.GetComponentsInChildren<MeshFilter>(true).Single(m=>m.name==(pickup?"Car Body":"Body"));
                var floor=CargoTruckAuthoring.TopSurface(mesh.sharedMesh,0,-2);
                if(!float.IsFinite(floor))throw new InvalidOperationException("Missing measured cargo deck: "+body.name);
                var supports=CargoTruckAuthoring.CreateBedSupports(body,mesh,floor,out var bed,out var containment);
                var members=new RuntimeCollectibleBody[capacity];
                for(var slot=0;slot<capacity;slot++)
                {
                    var foodIndex=box?6:pickup?(slot+carrierIndex+1)%3:slot>=47?4:((slot+slot/4+carrierIndex+1)%2==0?3:5);
                    var food=(GameObject)PrefabUtility.InstantiatePrefab(prefabs[foodIndex],scene);
                    food.name="gd-cargo-load-"+(carrierIndex+1)+"-"+slot.ToString("00");
                    food.transform.SetParent(section.transform,true);
                    var position=PackingPosition(slot,pickup,box,carrierIndex+1,members);
                    var deck=mesh.transform.TransformPoint(new Vector3(position.x,floor,position.z));
                    var definition=food.GetComponent<CollectibleAuthoring>().definition;
                    var carrot=definition.stableId=="cargo-carrot";
                    var height=carrot?definition.normalizedDimensions.z:definition.normalizedDimensions.y;
                    food.transform.position=deck+Vector3.up*(height*.5f+.025f+position.y);
                    // The load turns with its actual measured bed, including native source orientation.
                    food.transform.rotation=Quaternion.Euler(0,mesh.transform.eulerAngles.y,0)*Quaternion.Euler(carrot?90:0,slot%4*90+(!pickup&&carrot?27:0),0);
                    var item=food.GetComponent<RuntimeCollectibleBody>();
                    item.Configure(food.name,CapturePolicy.PhysicalAperture,food.GetComponent<Rigidbody>(),food.GetComponent<CollectibleAuthoring>());
                    CargoTruckAuthoring.ResolvePacking(item,members.Take(slot),supports);
                    item.Body.position=food.transform.position;item.Body.rotation=food.transform.rotation;
                    members[slot]=item;bodies.Add(item);
                    var source=foodIndex==6?"Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/Crate.fbx":
                        "Assets/PolarityBrawl/Art/Imported/CargoFood/"+Foods[foodIndex]+".fbx";
                    var guid=AssetDatabase.AssetPathToGUID(source);
                    if(string.IsNullOrEmpty(guid))throw new InvalidOperationException("Missing cargo source identity: "+source);
                    instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=guid,district="routes",colorVariant="finite-cargo",body=item});
                }
                var truck=body.gameObject.AddComponent<CargoTruck>();
                truck.Configure(body.GetComponent<LivingTrafficAgent>(),members,capacity,false,bed,supports,containment);
                truck.ValidateOrThrow();
            }
            foreach(var section in sections)
                section.Configure(section.ClusterId,section.Story,section.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(section.transform)).ToArray());
            bindings.collectibleBodies=bodies;
            layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
            // Traffic bake rebinds geometry, per-slot recovery and all routes after the complete roster exists.
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Cargo scene save failed.");
            var traffic=GrandDistrictsTrafficBaker.Bake();
            ValidateSaved(scene);return new{saved=true,carriers=8,cargo=292,traffic};
        }
        private static Vector3 PackingPosition(int slot,bool pickup,bool box,int truckIndex,RuntimeCollectibleBody[] members)
        {
            float x,z,stack;
            if(box)
            {
                var upper=slot>=24;var local=upper?slot-24:slot;var columns=upper?2:4;
                x=(local%columns-(columns-1)*.5f)*.73f;z=(upper?-.42f:.38f)-local/columns*.8f;stack=upper?.455f:0;
            }
            else if(!pickup)
            {
                var layer=slot<24?0:slot<39?1:2;var local=slot-(layer==0?0:layer==1?24:39);var columns=4-layer;
                x=(local%columns-(columns-1)*.5f)*.715f;z=.38f-layer*.38f-local/columns*.76f;stack=layer*.37f;
                if(slot>=47)
                {
                    var carrot=slot-47;x=(carrot%4-1.5f)*.65f;z=.03f-carrot/4*.97f;
                    stack=Mathf.Abs(x)<.55f&&z<-.2f&&z>-2.8f?1.1f:.74f;
                    if(carrot==16){x=0;z=-1.52f;stack=1.1f;}
                }
                x+=Mathf.Sin(slot*2.4f+truckIndex)*.015f;z+=Mathf.Cos(slot*1.7f+truckIndex)*.015f;
            }
            else
            {
                x=slot%2==0?-.39f:.39f;z=-2.05f+(slot/2%2==0?.05f:-.05f);stack=0;
                for(var lower=slot%2;lower<slot;lower+=2)stack+=members[lower].Collectible.definition.normalizedDimensions.y+.005f;
            }
            return new Vector3(x,stack,z);
        }
        public static void ValidateSaved(Scene scene)
        {
            var trucks=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<CargoTruck>(true)).ToArray();
            if(trucks.Length!=8 || trucks.Sum(t=>t.LoadCapacity)!=292 || trucks.Sum(t=>t.Cargo.Count)!=292)
                throw new InvalidOperationException("Eight finite supported loads / 292 independent cargo items required.");
            foreach(var truck in trucks)truck.ValidateOrThrow();
            var cargo=trucks.SelectMany(t=>t.Cargo).ToArray();
            if(cargo.Distinct().Count()!=292 || cargo.Select(b=>b.StableInstanceId).Distinct().Count()!=292 || cargo.Any(b=>!b.gameObject.activeSelf))
                throw new InvalidOperationException("Cargo roots must be unique, saved and initially active.");
        }
    }
}
