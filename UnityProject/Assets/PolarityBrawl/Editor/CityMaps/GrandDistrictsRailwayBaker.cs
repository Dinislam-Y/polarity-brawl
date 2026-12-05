using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsRailwayBaker
    {
        private static PhysicsMaterial RollingMaterial()
        {
            var path=P.AssetRoot+"/Materials/TrainRollingContact.physicMaterial";
            var material=AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if(material==null){material=new PhysicsMaterial("Train rolling contact");AssetDatabase.CreateAsset(material,path);}
            material.staticFriction=.025f;material.dynamicFriction=.02f;material.frictionCombine=PhysicsMaterialCombine.Minimum;material.bounciness=0;
            EditorUtility.SetDirty(material);return material;
        }
        public static object ApplyRollingContact()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlaying || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Grand Districts Edit Mode required.");
            var railway=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<GrandDistrictsRailway>(true)).Single();
            var material=RollingMaterial();
            foreach(var c in railway.Consists)foreach(var p in c.parts)p.body.GetComponent<BoxCollider>().sharedMaterial=material;
            EditorSceneManager.MarkSceneDirty(scene);AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(scene);return new{saved=true,parts=12};
        }
        public static object Bake()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlaying || scene.isDirty || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved full map in Edit Mode required.");
            var roots=scene.GetRootGameObjects();
            var layout=roots.SelectMany(r=>r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            if(layout.GetComponent<GrandDistrictsRailway>()!=null)throw new InvalidOperationException("Railway is already saved.");
            var bindings=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var bodies=bindings.collectibleBodies.ToList();var instances=layout.Instances.ToList();
            var sectionTransform=P.Child(layout.transform,"gd-railway");var patch=P.Child(sectionTransform,"SurfacePatch_VisualOnly");
            var section=sectionTransform.gameObject.AddComponent<ArenaMicroScene>();
            var railway=layout.gameObject.AddComponent<GrandDistrictsRailway>();
            var geometry=bodies[0].MapCaptureGeometry;
            var rollingMaterial=RollingMaterial();
            var physicalSupports=new List<Collider>{bindings.supportCollider};
            // Persistent, unrendered approach support inside the end portal volumes.
            foreach(var axis in new[]{Vector3.right,Vector3.forward})foreach(var sign in new[]{-1f,1f})
            {
                var t=P.Child(layout.transform,"PortalApproachSupport");t.position=axis*(sign*372);
                var box=t.gameObject.AddComponent<BoxCollider>();box.center=new Vector3(0,-20+.12f,0);
                box.size=axis.x!=0?new Vector3(136,40,16):new Vector3(16,40,136);box.sharedMaterial=bindings.supportCollider.sharedMaterial;
                physicalSupports.Add(box);
            }
            var sourceGuids=new[]{"c72a673d93e37b04a95de4917cee158d","5771a7e0f1c7ed44fab985455ee3b61e","c06aa0ab30720304b8e1941b743df0bb"};
            var sourceBodies=sourceGuids.ToDictionary(g=>g,g=>instances.Single(e=>e.sourceGuid==g).body);
            var trainBodies=new List<RuntimeCollectibleBody>();var consists=new GrandDistrictsRailway.Consist[4];
            for(var i=0;i<4;i++)
            {
                var direction=i==0?Vector3.right:i==1?Vector3.left:i==2?Vector3.forward:Vector3.back;
                var origin=i<2?new Vector3(0,.12f,i==0?-4:4):new Vector3(i==2?4:-4,.12f,0);
                var phase=-260f+i*10;var yaw=Quaternion.LookRotation(direction).eulerAngles.y;
                var parts=new GrandDistrictsRailway.Part[3];float behind=0,previousLength=0;
                for(var j=0;j<3;j++)
                {
                    var guid=sourceGuids[j];var existing=sourceBodies[guid];
                    var native=existing.Collectible.definition.normalizedDimensions;
                    var length=native.z;
                    if(j>0)behind+=previousLength*.5f+length*.5f+2;
                    var pos=origin+direction*(phase-behind);
                    RuntimeCollectibleBody body;
                    if(i==0)
                    {
                        body=existing;body.transform.SetParent(sectionTransform,true);
                        body.transform.SetPositionAndRotation(pos,Quaternion.Euler(0,yaw,0));body.Body.position=pos;body.Body.rotation=body.transform.rotation;
                    }
                    else
                    {
                        body=P.CreateBody(scene,sectionTransform,$"gd-train-{i}-{j}",AssetDatabase.GUIDToAssetPath(guid),new Vector2(pos.x,pos.z),yaw,35,bindings.supportCollider.sharedMaterial,1);
                        bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=guid,district="railway",colorVariant="source",body=body});
                    }
                    body.ConfigureGroundedMobility(GroundedMobility.Movable);body.ConfigureCaptureGeometry(geometry);
                    body.GetComponent<BoxCollider>().sharedMaterial=rollingMaterial;
                    body.Body.mass=j==0?5000:3000;body.Collectible.definition.mass=body.Body.mass;EditorUtility.SetDirty(body.Collectible.definition);
                    body.gameObject.AddComponent<GrandDistrictsRailPart>().Configure(railway);
                    var bounds=P.RenderedBounds(body.gameObject);
                    parts[j]=new GrandDistrictsRailway.Part{body=body,behindHead=behind,visualCenterOffset=bounds.center-pos,visualSize=bounds.size,rotation=body.transform.rotation};
                    trainBodies.Add(body);previousLength=length;
                }
                consists[i]=new GrandDistrictsRailway.Consist{id="gd-consist-"+i,direction=direction,trackOrigin=origin,parts=parts,initialPhase=phase};
            }
            const string stationGuid="e6c5a2bf49e7a57498df51805886b778";
            var existingStation=instances.Single(e=>e.sourceGuid==stationGuid).body;
            var stationPositions=new[]{new Vector2(-180,-18),new Vector2(180,-18),new Vector2(-18,180),new Vector2(-18,-180)};
            for(var i=0;i<4;i++)
            {
                var p=stationPositions[i];var yaw=i<2?0:90;RuntimeCollectibleBody body;
                if(i==0){body=existingStation;body.transform.SetParent(sectionTransform,true);body.transform.SetPositionAndRotation(new Vector3(p.x,.12f,p.y),Quaternion.Euler(0,yaw,0));body.Body.position=body.transform.position;body.Body.rotation=body.transform.rotation;}
                else{body=P.CreateBody(scene,sectionTransform,"gd-station-"+i,AssetDatabase.GUIDToAssetPath(stationGuid),p,yaw,100,bindings.supportCollider.sharedMaterial,1);bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=stationGuid,district="railway",colorVariant="source",body=body});}
                body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);body.ConfigureCaptureGeometry(geometry);trainBodies.Add(body);
                P.Surface(patch,"StationPlatform",p,i<2?new Vector2(32,15):new Vector2(15,32),.145f,P.SurfaceMaterial("StationPlatform",new Color32(180,175,152,255)));
            }
            section.Configure("gd-railway","Independent locomotives, wagons and station buildings",patch,trainBodies);section.ConfigureIndependentSlotReceipt();
            railway.Configure(bindings.session,consists,new[]{bindings.gameplayCamera},physicalSupports.ToArray());
            var sections=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToList();
            if(!sections.Contains(section))sections.Add(section);
            foreach(var s in sections){s.Configure(s.name,"Saved independent roots",s.transform.Find("SurfacePatch_VisualOnly"),bodies.Where(b=>b.transform.IsChildOf(s.transform)));s.ConfigureIndependentSlotReceipt();}
            bindings.collectibleBodies=bodies;bindings.scenicClusters=sections.Select(s=>s.transform).ToList();bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            Physics.SyncTransforms();
            foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
            bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(body=>new GrandDistrictsRecovery.Slot{body=body,section=sections.Single(s=>body.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(body.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
            layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
            typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
            bindings.ValidateOrThrow();railway.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Railway scene save failed.");
            return new{saved=true,consists=4,trainParts=12,stations=4,bodies=bodies.Count};
        }
    }
}
