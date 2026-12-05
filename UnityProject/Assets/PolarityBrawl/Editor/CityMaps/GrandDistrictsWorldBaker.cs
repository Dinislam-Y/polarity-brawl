using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Bounded Editor authoring of the saved world, using the frozen measured manifest.</summary>
    public static class GrandDistrictsWorldBaker
    {
        [Serializable] private sealed class Entry
        {
            public string sourceGuid, sourcePath, name, status, district, role;
            public float uniformScale;
            public float[] dimensions;
        }
        [Serializable] private sealed class Placement { public string sourceGuid, id, district; public float x, z, yaw; public int[] plot; }
        [Serializable] private sealed class Plot { public string district, landmark; public int ix, iz; public float x,z,width,depth; }
        [Serializable] private sealed class Selected { public float pitch, roadStep, plotWidth; public int gridCount; public Placement[] placements; public Plot[] plots; }
        [Serializable] private sealed class Manifest { public Entry[] registry; public Selected selected; }
        private static Scene scene;
        private static ArenaSceneBindings bindings;
        private static Transform root, surfaceRoot;
        private static Manifest manifest;
        private static Dictionary<string, Entry> entries;
        private static readonly List<RuntimeCollectibleBody> bodies = new();
        private static readonly List<GrandDistrictsWorldLayout.Instance> receipt = new();
        private static readonly Dictionary<string, ArenaMicroScene> sections = new();
        private static readonly List<Vector3> spawns = new();
        private static PhysicsMaterial physicalMaterial;
        private static int cursor;
        private static string digest;
        private static bool running;
        private static string ArtifactRoot => Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/fourth-map/full-map"));

        public static object Begin()
        {
            if (EditorApplication.isPlaying || running) throw new InvalidOperationException("World authoring needs idle Edit Mode.");
            scene = SceneManager.GetActiveScene();
            if (scene.path != CityMapSceneCatalog.GrandDistrictsScenePath || scene.isDirty)
                throw new InvalidOperationException("Open the saved fourth-map pilot before authoring the full world.");
            if(InScene<GrandDistrictsWorldLayout>().Length!=0)
                throw new InvalidOperationException("The full world already exists. Rebuild the pilot explicitly before starting a fresh world bake.");
            var manifestPath = Path.GetFullPath(Path.Combine(Application.dataPath,"../../docs/tasks/fourth-map/FULL_MAP_LAYOUT.json"));
            var raw = File.ReadAllText(manifestPath);
            manifest = JsonUtility.FromJson<Manifest>(raw);
            if (manifest.selected == null || manifest.selected.pitch != 320 || manifest.selected.placements.Length != 560)
                throw new InvalidOperationException("Unexpected frozen full-map layout.");
            using (var sha = SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(manifestPath))).Replace("-","").ToLowerInvariant();
            entries = manifest.registry.ToDictionary(e=>e.sourceGuid,StringComparer.Ordinal);
            Directory.CreateDirectory(ArtifactRoot);
            var backup = Path.Combine(ArtifactRoot,"pilot-before-full-map.unity");
            if (!File.Exists(backup)) File.Copy(Path.GetFullPath(scene.path),backup);
            P.HelperInitializeFolders();
            AssetDatabase.Refresh();
            bindings = InScene<ArenaSceneBindings>().Single();
            root = InScene<CityMapIdentity>().Single(x=>x.gameObject.name.StartsWith("GrandDistricts",StringComparison.Ordinal)).transform;
            root.name = "GrandDistricts_640m_FourDistricts";
            bodies.Clear(); receipt.Clear(); sections.Clear(); spawns.Clear(); cursor=0;
            var traffic = InScene<LivingTrafficCoordinator>().Single();
            var preserved = new HashSet<RuntimeCollectibleBody>(traffic.Agents.Select(a=>a.CollectibleBody));
            foreach (var truck in InScene<CargoTruck>()) foreach (var food in truck.Cargo) preserved.Add(food);
            foreach (var body in bindings.collectibleBodies.ToArray()) if (!preserved.Contains(body)) Object.DestroyImmediate(body.gameObject);
            foreach (var recovery in InScene<GrandDistrictsRecovery>()) Object.DestroyImmediate(recovery);
            foreach (var section in InScene<ArenaMicroScene>()) Object.DestroyImmediate(section.gameObject);
            var priorLayout = root.GetComponent<GrandDistrictsWorldLayout>();
            if (priorLayout != null) Object.DestroyImmediate(priorLayout);
            var support=(BoxCollider)bindings.supportCollider;
            support.center=new Vector3(0,-20,0); support.size=new Vector3(640,40,640);
            physicalMaterial = support.sharedMaterial;
            surfaceRoot=P.Child(root,"PermanentSurfaces");
            BuildRoadsAndWater();
            foreach (var plot in manifest.selected.plots)
            {
                var key=PlotKey(plot.district,plot.ix,plot.iz);
                var t=P.Child(root,key);
                var surface=P.Child(t,"SurfacePatch_VisualOnly");
                var section=t.gameObject.AddComponent<ArenaMicroScene>();
                section.Configure(key,"Saved independent parcel",surface,Array.Empty<RuntimeCollectibleBody>());
                section.ConfigureReplenishment(false); sections.Add(key,section);
            }
            var moving=P.Child(root,"RoutesAndTransport");
            var movingSurface=P.Child(moving,"SurfacePatch_VisualOnly");
            var routeSection=moving.gameObject.AddComponent<ArenaMicroScene>();
            routeSection.Configure("gd-routes","Saved traffic, river and railway roots",movingSurface,Array.Empty<RuntimeCollectibleBody>());
            routeSection.ConfigureReplenishment(false);sections.Add("gd-routes",routeSection);
            foreach (var body in preserved) { body.transform.SetParent(moving,true); bodies.Add(body); }
            ConfigureRetainedTraffic(traffic);
            BuildSpawns();
            running=true;
            EditorApplication.update+=Tick;
            WriteProgress("authoring",null);
            return new { started=true, staticRoots=manifest.selected.placements.Length, districtMetres=320, worldMetres=640 };
        }

        public static object ApplyPlacementRefinement(string path)
        {
            if(EditorApplication.isPlaying || running)throw new InvalidOperationException("Idle Edit Mode required.");
            scene=SceneManager.GetActiveScene();
            if(scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath || scene.isDirty)throw new InvalidOperationException("Saved full-map scene required.");
            var refined=JsonUtility.FromJson<Manifest>(File.ReadAllText(path));
            if(refined.selected.pitch!=320 || refined.selected.placements.Length!=560)throw new InvalidOperationException("Refinement changes the frozen world extent or source coverage.");
            var layout=InScene<GrandDistrictsWorldLayout>().Single();root=layout.transform;
            bindings=InScene<ArenaSceneBindings>().Single();
            var byId=bindings.collectibleBodies.ToDictionary(b=>b.StableInstanceId,StringComparer.Ordinal);
            foreach(var p in refined.selected.placements)
                if(!byId.ContainsKey(p.id))throw new InvalidOperationException("Refinement contains an unknown instance: "+p.id);
            sections.Clear();foreach(var section in InScene<ArenaMicroScene>())sections.Add(section.name,section);
            surfaceRoot=root.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="PermanentSurfaces");
            surfaceRoot.SetParent(root,true);
            foreach(var p in refined.selected.placements)
            {
                var key=PlotKey(p.district,p.plot[0],p.plot[1]);
                if(!sections.TryGetValue(key,out var section))
                {
                    var t=P.Child(root,key);var patch=P.Child(t,"SurfacePatch_VisualOnly");
                    section=t.gameObject.AddComponent<ArenaMicroScene>();section.Configure(key,"Saved independent parcel",patch,Array.Empty<RuntimeCollectibleBody>());
                    section.ConfigureIndependentSlotReceipt();sections.Add(key,section);
                }
                var body=byId[p.id];body.transform.SetParent(section.transform,true);
                body.transform.SetPositionAndRotation(new Vector3(p.x,.12f,p.z),Quaternion.Euler(0,p.yaw,0));
                body.Body.position=body.transform.position;body.Body.rotation=body.transform.rotation;
            }
            var boatIndex=0;
            foreach(var e in refined.registry.Where(e=>e.status=="GAMEPLAY" && e.role=="boat"))
            {
                var body=byId["gd-"+e.sourceGuid[..12]+"-00"];
                body.transform.position=new Vector3(19,.12f,65+boatIndex++*65);body.Body.position=body.transform.position;
            }
            foreach(var pair in sections.ToArray())
            {
                var section=pair.Value;var members=bindings.collectibleBodies.Where(b=>b.transform.IsChildOf(section.transform)).ToArray();
                if(members.Length==0){sections.Remove(pair.Key);Object.DestroyImmediate(section.gameObject);continue;}
                section.Configure(section.name,"Saved full-map independent roots",section.transform.Find("SurfacePatch_VisualOnly"),members);section.ConfigureIndependentSlotReceipt();
            }
            surfaceRoot.SetParent(sections.Values.First().transform.Find("SurfacePatch_VisualOnly"),true);
            bindings.scenicClusters=sections.Values.Select(s=>s.transform).ToList();
            Physics.SyncTransforms();
            foreach(var body in bindings.collectibleBodies)
            {
                var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);
            }
            bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bindings.collectibleBodies.Select(body=>new GrandDistrictsRecovery.Slot {
                body=body,section=sections.Values.Single(s=>body.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(body.gameObject),requiredSupports=new[]{bindings.supportCollider}
            }).ToArray(),new[]{bindings.gameplayCamera});
            typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(bindings.session,null);
            bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Refined scene could not be saved.");
            return new {saved=true,moved=refined.selected.placements.Length,sections=sections.Count,boats=boatIndex,bodies=bindings.collectibleBodies.Count};
        }

        private static void Tick()
        {
            if (!running) return;
            try
            {
                // One frame authors at most twelve models; no unbounded CLI main-thread request.
                var end=Math.Min(cursor+12,manifest.selected.placements.Length);
                while (cursor<end)
                {
                    var p=manifest.selected.placements[cursor++];var e=entries[p.sourceGuid];
                    var parent=sections[PlotKey(p.district,p.plot[0],p.plot[1])].transform;
                    Add(e,p.id,parent,new Vector2(p.x,p.z),p.yaw);
                }
                WriteProgress("authoring",null);
                if (cursor<manifest.selected.placements.Length) return;
                EditorApplication.update-=Tick;running=false;
                AddRouteAssets();
                AddStartTargets();
                Complete();
                WriteProgress("saved",null);
            }
            catch (Exception error)
            {
                EditorApplication.update-=Tick;running=false;
                WriteProgress("failed",error.ToString());Debug.LogException(error);
            }
        }

        private static RuntimeCollectibleBody Add(Entry e,string id,Transform parent,Vector2 position,float yaw)
        {
            var footprint=Mathf.Sqrt(e.dimensions[0]*e.dimensions[0]+e.dimensions[2]*e.dimensions[2]);
            var value=footprint<1.6f?1:footprint<3?3:footprint<7?12:footprint<15?35:footprint<30?100:footprint<55?350:900;
            var body=P.CreateBody(scene,parent,id,e.sourcePath,position,yaw,value,physicalMaterial,e.uniformScale);
            if (e.role=="building" || (e.role=="prop" && e.dimensions[1]>3)) body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);
            bodies.Add(body);receipt.Add(new GrandDistrictsWorldLayout.Instance {sourceGuid=e.sourceGuid,district=e.district,body=body});
            return body;
        }

        private static void BuildRoadsAndWater()
        {
            var grass=P.SurfaceMaterial("Grass",new Color32(108,154,64,255));
            var sand=P.SurfaceMaterial("Sand",new Color32(228,185,94,255));
            var asphalt=P.SurfaceMaterial("Road",new Color32(65,78,86,255));
            var walk=P.SurfaceMaterial("Sidewalk",new Color32(193,195,169,255));
            var water=P.SurfaceMaterial("Water",new Color32(26,166,211,255));
            var paint=P.SurfaceMaterial("LanePaint",new Color32(244,230,185,255));
            P.Surface(surfaceRoot,"ThreeGreenDistricts",Vector2.zero,new Vector2(640,640),.121f,grass);
            P.Surface(surfaceRoot,"DesertTile",new Vector2(160,160),new Vector2(320,320),.123f,sand);
            P.Surface(surfaceRoot,"DesertRiverWest",new Vector2(19,168),new Vector2(14,304),.128f,water);
            P.Surface(surfaceRoot,"DesertRiverSouth",new Vector2(168,19),new Vector2(304,14),.128f,water);
            var signs=new[]{new Vector2(-1,1),new Vector2(1,1),new Vector2(1,-1),new Vector2(-1,-1)};
            for (var district=0;district<4;district++)
            {
                var sign=signs[district];var name=District(district);var step=manifest.selected.roadStep;
                for (var i=0;i<=5;i++) for (var j=0;j<5;j++)
                {
                    // Every line is segmented so merged landmark parcels retain clear interiors.
                    if (!InsideMerged(name,i,j,true) && !(name=="desert" && i==0))
                        Road(new Vector2(sign.x*(24+i*step),sign.y*(24+(j+.5f)*step)),new Vector2(11,step),asphalt,walk);
                    if (!InsideMerged(name,i,j,false) && !(name=="desert" && i==0))
                        Road(new Vector2(sign.x*(24+(j+.5f)*step),sign.y*(24+i*step)),new Vector2(step,11),asphalt,walk);
                }
            }
            // Four-sided arterial loop, including dry river bridges and rail bypasses.
            foreach (var offset in new[]{-139.2f,139.2f})
            {
                Road(new Vector2(offset,0),new Vector2(22,624),asphalt,walk);
                Road(new Vector2(0,offset),new Vector2(624,22),asphalt,walk);
            }
            // Local seam crossings connect the district networks outside the centre.
            foreach (var a in new[]{81.6f,196.8f,254.4f}) foreach(var sign in new[]{-1f,1f})
            {
                Road(new Vector2(0,sign*a),new Vector2(60,11),asphalt,walk);
                Road(new Vector2(sign*a,0),new Vector2(11,60),asphalt,walk);
            }
            var ballast=P.SurfaceMaterial("RailBallast",new Color32(133,119,102,255));
            foreach(var offset in new[]{-4f,4f})
            {
                P.Surface(surfaceRoot,"RailBedX",new Vector2(0,offset),new Vector2(632,4.9f),.16f,ballast);
                P.Surface(surfaceRoot,"RailBedZ",new Vector2(offset,0),new Vector2(4.9f,632),.16f,ballast);
                foreach(var rail in new[]{-.85f,.85f})
                {
                    P.Surface(surfaceRoot,"SteelRailX",new Vector2(0,offset+rail),new Vector2(632,.12f),.17f,paint);
                    P.Surface(surfaceRoot,"SteelRailZ",new Vector2(offset+rail,0),new Vector2(.12f,632),.17f,paint);
                }
            }
        }

        private static bool InsideMerged(string district,int line,int segment,bool vertical)
        {
            if(district!="forest")return false;
            foreach(var p in manifest.selected.plots.Where(p=>p.district==district && !string.IsNullOrEmpty(p.landmark)))
            {
                var axis=vertical?p.ix:p.iz;var along=vertical?p.iz:p.ix;
                if(line==axis+1 && segment>=along && segment<along+2)return true;
            }
            return false;
        }

        private static void Road(Vector2 centre,Vector2 size,Material asphalt,Material sidewalk)
        {
            P.Surface(surfaceRoot,"SidewalkAndBridgeSupport",centre,size+(size.x<size.y?new Vector2(6,0):new Vector2(0,6)),.142f,sidewalk);
            P.Surface(surfaceRoot,"RoadSurface",centre,size,.146f,asphalt);
        }

        private static void ConfigureRetainedTraffic(LivingTrafficCoordinator traffic)
        {
            var north=139.2f;
            var agentIndex=0;
            foreach(var agent in traffic.Agents)
            {
                var isPerson=agent.Role==LivingTrafficRole.Person;
                var x=isPerson?north+12.5f:north-5.5f;
                var z=agent.Role==LivingTrafficRole.Person?-210:agent.GetComponent<CargoTruck>()!=null?-165:-220;
                var displacement=new Vector3(x,.12f,z)-agent.transform.position;
                var truck=agent.GetComponent<CargoTruck>();
                agent.transform.position+=displacement;
                if(truck!=null)foreach(var food in truck.Cargo)food.transform.position+=displacement;
                var zone=agent.GetComponent<GrandDistrictsTrafficZone>();
                zone.Configure(Rectangle(isPerson?north+11.1f:north-10.8f,-290,isPerson?north+13.9f:north+10.8f,290));
                if(isPerson)zone.ConfigurePedestrianRoute(new[]{new Vector2(x,275),new Vector2(x,-275)});
                agent.Configure(agentIndex++,agent.Role,agent.CollectibleBody,agent.Body,agent.transform.Find("VisualPivot"));
            }
        }

        private static void BuildSpawns()
        {
            var signs=new[]{new Vector2(-1,1),new Vector2(1,1),new Vector2(1,-1),new Vector2(-1,-1)};
            for(var district=0;district<4;district++)
            {
                var wanted=district%2==0?12:13;
                var candidates=new List<Vector3>();
                for(var x=1;x<=4;x++)for(var z=1;z<=4;z++)
                {
                    if(InsideMerged(District(district),x,z,true)||InsideMerged(District(district),z,x,false))continue;
                    candidates.Add(new Vector3(signs[district].x*(24+x*57.6f),.138f,signs[district].y*(24+z*57.6f)));
                }
                // Forest merged blocks reserve several intersections; use perimeter crossings as well.
                if(candidates.Count<wanted)for(var x=1;x<=4;x++)candidates.Add(new Vector3(signs[district].x*(24+x*57.6f),.138f,signs[district].y*312));
                spawns.AddRange(candidates.Take(wanted));
            }
        }

        private static void AddRouteAssets()
        {
            var parent=sections["gd-routes"].transform;
            var moving=manifest.registry.Where(e=>e.status=="GAMEPLAY" && new[]{"vehicle","person","boat","station","train-part"}.Contains(e.role)).ToArray();
            var index=0;var boatIndex=0;
            foreach(var e in moving)
            {
                Vector2 position;float yaw=0;
                if(e.role=="boat")position=new Vector2(19,new[]{60f,110f,224f}[boatIndex++]);
                else if(e.role=="station")position=new Vector2(-110,20);
                else if(e.role=="train-part")position=new Vector2(-220+index++*18,-4);
                else { var lane=index++%4;var along=-280+(index/4)*19;position=lane<2?new Vector2(lane==0?-141.95f:136.45f,along):new Vector2(along,lane==2?-141.95f:136.45f);yaw=lane<2?0:90; }
                Add(e,"gd-"+e.sourceGuid[..12]+"-00",parent,position,yaw);
            }
        }

        private static void AddStartTargets()
        {
            var box=manifest.registry.First(e=>e.status=="GAMEPLAY" && e.name=="box" && e.sourcePath.Contains("Palmov"));
            var parent=sections["gd-routes"].transform;
            for(var i=0;i<spawns.Count;i++)for(var corner=0;corner<4;corner++)for(var ring=0;ring<2;ring++)
            {
                var s=spawns[i];var offset=7+ring*2;
                var p=new Vector2(s.x+((corner&1)==0?-offset:offset),s.z+((corner&2)==0?-offset:offset));
                if(Mathf.Abs(p.x)>317 || Mathf.Abs(p.y)>317) p=new Vector2(Mathf.Clamp(p.x,-317,317),Mathf.Clamp(p.y,-317,317));
                Add(box,$"gd-start-{i:D2}-{corner}-{ring}",parent,p,0);
            }
        }

        internal static string PreservedSourceGuid(RuntimeCollectibleBody body)
        {
            switch(body.StableInstanceId)
            {
                case "gd-pilot-saved-00": return "f4e73d783d681e04ca355f6c8a50af8e";
                case "gd-pilot-saved-01": return "5b47e8ac1ce6c5c479313da4094e8caf";
                case "gd-pilot-saved-02": return "fc2b2b65264c13f48a615fa7dbc2ef24";
            }
            if(body.StableInstanceId.StartsWith("cargo-1-",StringComparison.Ordinal))
            {
                var source=body.GetComponentsInChildren<MeshFilter>(true).Select(m=>AssetDatabase.GetAssetPath(m.sharedMesh)).Distinct().Single();
                var guid=AssetDatabase.AssetPathToGUID(source);
                if(!string.IsNullOrEmpty(guid))return guid;
            }
            throw new InvalidOperationException("Unbound preserved source: "+body.StableInstanceId);
        }
        private static void Complete()
        {
            Physics.SyncTransforms();
            foreach(var pair in sections.ToArray())
            {
                var section=pair.Value;
                var members=bodies.Where(b=>b.transform.IsChildOf(section.transform)).ToArray();
                if(members.Length==0){sections.Remove(pair.Key);Object.DestroyImmediate(section.gameObject);continue;}
                section.Configure(section.name,"Saved full-map independent roots",section.transform.Find("SurfacePatch_VisualOnly"),members);
                section.ConfigureReplenishment(false);
                section.ConfigureIndependentSlotReceipt();
            }
            // All surfaces participate in the existing aperture stencil binding.
            surfaceRoot.SetParent(sections.Values.First().transform.Find("SurfacePatch_VisualOnly"),true);
            bindings.collectibleBodies=bodies;bindings.scenicClusters=sections.Values.Select(s=>s.transform).ToList();
            bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            var serialized=new SerializedObject(bindings.session);
            var polygon=serialized.FindProperty("boundaryVertices");var points=Rectangle(-320,-320,320,320);polygon.arraySize=4;
            for(var i=0;i<4;i++)polygon.GetArrayElementAtIndex(i).vector2Value=points[i];
            serialized.FindProperty("spawnXZ").vector2Value=new Vector2(spawns[0].x,spawns[0].z);serialized.ApplyModifiedPropertiesWithoutUndo();
            bindings.aperture.position=spawns[0];
            (bindings.gameplayCamera.GetComponent<GrandDistrictsCameraOcclusion>()??bindings.gameplayCamera.gameObject.AddComponent<GrandDistrictsCameraOcclusion>()).Configure(bindings.session);
            var geometry=P.BakeCaptureGeometry(bodies);foreach(var body in bodies)body.ConfigureCaptureGeometry(geometry);
            var recovery=bindings.session.gameObject.AddComponent<GrandDistrictsRecovery>();
            recovery.Configure(bindings.session,bodies.Select(body=>new GrandDistrictsRecovery.Slot {body=body,section=sections.Values.Single(s=>body.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(body.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
            foreach(var body in bodies.Where(b=>!receipt.Any(r=>r.body==b)))receipt.Add(new GrandDistrictsWorldLayout.Instance {sourceGuid=PreservedSourceGuid(body),district="residential",body=body});
            root.gameObject.AddComponent<GrandDistrictsWorldLayout>().Configure(digest,spawns.ToArray(),receipt.ToArray(),new[]{new Vector3(-312,.12f,0),new Vector3(312,.12f,0),new Vector3(0,.12f,-312),new Vector3(0,.12f,312)});
            foreach(var body in bodies)
            {
                var authoring=new SerializedObject(body);
                body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,
                    authoring.FindProperty("requiredCaptureDiameterOverride").floatValue);
            }
            // Serialized changes during incremental authoring can leave Editor-only
            // discovery caches from the empty intermediate hierarchy. Awake normally
            // fills these; refresh explicitly for the pre-play authoring validation.
            typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(bindings.session,null);
            bindings.followCamera.Snap();bindings.ValidateOrThrow();
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Full world could not be saved.");
            File.WriteAllText(Path.Combine(ArtifactRoot,"saved-instance-receipt.tsv"),"id\tsourceGuid\tdistrict\tx\ty\tz\n"+string.Join("\n",receipt.Select(r=>r.body.StableInstanceId+"\t"+r.sourceGuid+"\t"+r.district+"\t"+r.body.transform.position.x.ToString("R",CultureInfo.InvariantCulture)+"\t"+r.body.transform.position.y.ToString("R",CultureInfo.InvariantCulture)+"\t"+r.body.transform.position.z.ToString("R",CultureInfo.InvariantCulture)))+"\n");
        }

        private static void WriteProgress(string state,string error)=>File.WriteAllText(Path.Combine(ArtifactRoot,"authoring-progress.json"),JsonUtility.ToJson(new Progress {state=state,cursor=cursor,total=manifest.selected.placements.Length,bodies=bodies.Count,error=error},true));
        [Serializable] private sealed class Progress {public string state,error;public int cursor,total,bodies;}
        private static string District(int index)=>new[]{"forest","desert","residential","business"}[index];
        private static string PlotKey(string district,int x,int z)=>$"gd-{district}-{x:D2}-{z:D2}";
        private static Vector2[] Rectangle(float x0,float z0,float x1,float z1)=>new[]{new Vector2(x0,z0),new Vector2(x1,z0),new Vector2(x1,z1),new Vector2(x0,z1)};
        private static T[] InScene<T>() where T:Component=>scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<T>(true)).ToArray();
    }
}
