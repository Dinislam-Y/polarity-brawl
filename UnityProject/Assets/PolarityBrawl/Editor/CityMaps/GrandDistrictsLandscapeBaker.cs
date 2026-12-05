using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsLandscapeBaker
    {
        [Serializable] private sealed class Entry { public string sourceGuid,sourcePath,role;public float uniformScale;public float[] dimensions; }
        [Serializable] private sealed class Placement {public string sourceGuid,id,district;public float x,z,yaw;public int[] plot;public int variant;}
        [Serializable] private sealed class Selected {public Placement[] placements;}
        [Serializable] private sealed class Manifest {public Entry[] registry;public Selected selected;public string[] removeInfillIds;}
        private static Manifest manifest;
        private static Dictionary<string,Entry> entries;
        private static Dictionary<string,ArenaMicroScene> sections;
        private static readonly Dictionary<string,Material> materials=new();
        private static List<RuntimeCollectibleBody> bodies;
        private static List<GrandDistrictsWorldLayout.Instance> instances;
        private static ArenaSceneBindings bindings;
        private static GrandDistrictsWorldLayout layout;
        private static Scene scene;
        private static CaptureGeometryLibrary geometry;
        private static int cursor;
        private static bool running;
        private static string output;

        public static object Begin(string path,bool replaceLandscape=false)
        {
            if(EditorApplication.isPlaying || running)throw new InvalidOperationException("Idle Edit Mode required.");
            scene=SceneManager.GetActiveScene();
            if(scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath || scene.isDirty)throw new InvalidOperationException("Saved full-map scene required.");
            layout=InScene<GrandDistrictsWorldLayout>().Single();bindings=InScene<ArenaSceneBindings>().Single();
            Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow(); // Reject an unready baseline before creating or removing roots.
            manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(path));entries=manifest.registry.ToDictionary(e=>e.sourceGuid);
            bodies=bindings.collectibleBodies.ToList();instances=layout.Instances.ToList();geometry=bodies[0].MapCaptureGeometry;
            if(manifest.removeInfillIds != null && manifest.removeInfillIds.Length > 0)
            {
                var removeIds=manifest.removeInfillIds.ToHashSet();
                var removing=bodies.Where(b=>removeIds.Contains(b.StableInstanceId)).ToHashSet();
                if(replaceLandscape || removeIds.Count!=manifest.removeInfillIds.Length || removing.Count!=removeIds.Count || removeIds.Any(id=>!id.StartsWith("gd-infill-",StringComparison.Ordinal) && !id.StartsWith("gd-color-",StringComparison.Ordinal)))
                    throw new InvalidOperationException("Only explicit unique optional infill duplicates can be replaced.");
                if(instances.Where(i=>!removing.Contains(i.body)).Select(i=>i.sourceGuid).Distinct().Count()!=instances.Select(i=>i.sourceGuid).Distinct().Count())
                    throw new InvalidOperationException("Replacement would remove a source model from the map.");
                var prospectiveIds=bodies.Where(b=>!removing.Contains(b)).Select(b=>b.StableInstanceId).ToHashSet();
                foreach(var p in manifest.selected.placements)
                    if(!entries.ContainsKey(p.sourceGuid)||!prospectiveIds.Add(p.id))throw new InvalidOperationException("Invalid replacement addition "+p.id);
                if(prospectiveIds.Count>3600)throw new InvalidOperationException("Visual authoring ceiling exceeded.");
                bodies.RemoveAll(b=>removing.Contains(b));instances.RemoveAll(i=>removing.Contains(i.body));
                foreach(var b in removing)Object.DestroyImmediate(b.gameObject);
            }
            if(replaceLandscape)
            {
                bool IsLandscape(string id)=>id.StartsWith("gd-color-",StringComparison.Ordinal)||id.StartsWith("gd-garden-",StringComparison.Ordinal)||id.StartsWith("gd-border-",StringComparison.Ordinal);
                if(manifest.selected.placements.Any(p=>!IsLandscape(p.id)||!entries.ContainsKey(p.sourceGuid)) || manifest.selected.placements.Select(p=>p.id).Distinct().Count()!=manifest.selected.placements.Length)
                    throw new InvalidOperationException("Replacement must contain only unique authored landscape identities.");
                var old=bodies.Where(b=>IsLandscape(b.StableInstanceId)).ToHashSet();
                bodies.RemoveAll(b=>old.Contains(b));instances.RemoveAll(i=>old.Contains(i.body));
                foreach(var body in old)Object.DestroyImmediate(body.gameObject);
            }
            var ids=new HashSet<string>(bodies.Select(b=>b.StableInstanceId));
            foreach(var p in manifest.selected.placements)
                if(!entries.ContainsKey(p.sourceGuid) || !ids.Add(p.id))throw new InvalidOperationException("Unknown or duplicate addition: "+p.id);
            if(ids.Count>3600)throw new InvalidOperationException("Revised visual authoring ceiling exceeded; see fourth-map SPEC revision 6.");
            sections=InScene<ArenaMicroScene>().ToDictionary(s=>s.name);materials.Clear();cursor=0;
            output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/fourth-map/full-map/landscape-progress.json"));
            running=true;EditorApplication.update+=Tick;
            return new {started=true,additions=manifest.selected.placements.Length};
        }

        private static void Tick()
        {
            try
            {
                var end=Math.Min(cursor+12,manifest.selected.placements.Length);
                while(cursor<end)
                {
                    var p=manifest.selected.placements[cursor++];var e=entries[p.sourceGuid];
                    var key=p.plot[0]<0?"gd-"+p.district+"-perimeter":$"gd-{p.district}-{p.plot[0]:D2}-{p.plot[1]:D2}";
                    if(!sections.TryGetValue(key,out var section))
                    {
                        var t=P.Child(layout.transform,key);var patch=P.Child(t,"SurfacePatch_VisualOnly");
                        section=t.gameObject.AddComponent<ArenaMicroScene>();section.Configure(key,"Saved landscaped parcel",patch,Array.Empty<RuntimeCollectibleBody>());
                        section.ConfigureIndependentSlotReceipt();sections.Add(key,section);
                    }
                    var footprint=new Vector2(e.dimensions[0],e.dimensions[2]).magnitude;
                    var reward=footprint<3?3:footprint<7?12:footprint<15?35:100;
                    var body=P.CreateBody(scene,section.transform,p.id,e.sourcePath,new Vector2(p.x,p.z),p.yaw,reward,bindings.supportCollider.sharedMaterial,e.uniformScale);
                    body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);body.ConfigureCaptureGeometry(geometry);
                    if(p.variant>0)foreach(var renderer in body.GetComponentsInChildren<Renderer>(true))renderer.sharedMaterials=renderer.sharedMaterials.Select(m=>Variant(m,p.variant)).ToArray();
                    bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance {sourceGuid=e.sourceGuid,district=p.district,colorVariant=p.variant>0?"district-palette-"+p.variant:"source",body=body});
                }
                File.WriteAllText(output,JsonUtility.ToJson(new Progress {state="authoring",cursor=cursor,total=manifest.selected.placements.Length},true));
                if(cursor<manifest.selected.placements.Length)return;
                EditorApplication.update-=Tick;running=false;Complete();
                File.WriteAllText(output,JsonUtility.ToJson(new Progress {state="saved",cursor=cursor,total=manifest.selected.placements.Length},true));
            }
            catch(Exception e)
            {
                EditorApplication.update-=Tick;running=false;
                File.WriteAllText(output,JsonUtility.ToJson(new Progress {state="failed",cursor=cursor,total=manifest.selected.placements.Length,error=e.ToString()},true));Debug.LogException(e);
            }
        }

        private static Material Variant(Material source,int variant)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source,out string guid,out long localId);
            var key=guid+"_"+localId+"_"+variant;
            if(materials.TryGetValue(key,out var cached))return cached;
            var path=P.AssetRoot+"/Materials/CityPalette_"+key+".mat";
            var result=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(result==null){result=new Material(source);AssetDatabase.CreateAsset(result,path);}
            var palette=new[]{new Color(.60f,.87f,1),new Color(.82f,.95f,1),new Color(.66f,1,.90f),new Color(.96f,.89f,.75f)};
            var property=result.HasProperty("_BaseColor")?"_BaseColor":"_Color";
            result.SetColor(property,source.GetColor(property)*palette[variant-1]);
            EditorUtility.SetDirty(result);materials.Add(key,result);return result;
        }

        private static void Complete()
        {
            foreach(var s in sections.Values)
            {
                // Existing infrastructure sections can have their own receipt
                // names (e.g. BridgeSurfaceReceipt); retain their saved identity.
                s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
                s.ConfigureIndependentSlotReceipt();
            }
            bindings.collectibleBodies=bodies;bindings.scenicClusters=sections.Values.Select(s=>s.transform).ToList();bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            Physics.SyncTransforms();
            foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
            bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(body=>new GrandDistrictsRecovery.Slot {body=body,section=sections.Values.Single(s=>body.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(body.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
            layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
            typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
            Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Landscape scene could not be saved.");
        }
        [Serializable] private sealed class Progress {public string state,error;public int cursor,total;}
        private static T[] InScene<T>() where T:Component=>scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<T>(true)).ToArray();
    }
}
