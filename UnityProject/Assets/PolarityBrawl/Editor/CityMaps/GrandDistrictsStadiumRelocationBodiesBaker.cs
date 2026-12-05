using System;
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
 public static class GrandDistrictsStadiumRelocationBodiesBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,section,fromSection,district;public float[] from,to;public float width,height,depth;}
  [Serializable] private class Counts {public int roots;}
  [Serializable] private class Plan {public Counts counts;public Move[] moves;}
  public static object Bake(string path, bool saveScene = true)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||(saveScene&&scene.isDirty)||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.counts==null||plan.counts.roots!=3385||plan.moves==null||plan.moves.Length!=228||plan.moves.Select(m=>m.id).Distinct().Count()!=228)throw new InvalidOperationException("Expected frozen stadium parcel relocation plan.");
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();bindings.ValidateOrThrow();
   var instances=layout.Instances.ToList();var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();var bySection=sections.ToDictionary(s=>s.name);var sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count();
   if(bodies.Count!=3385||sourceCount!=618)throw new InvalidOperationException("Unexpected root/source baseline.");
   foreach(var m in plan.moves)
   {
    if(m.from==null||m.from.Length!=2||m.to==null||m.to.Length!=2||!byId.TryGetValue(m.id,out var b)||!bySection.TryGetValue(m.fromSection,out var from)||!bySection.ContainsKey(m.section)||!b.transform.IsChildOf(from.transform)||instances.Single(i=>i.body==b).sourceGuid!=m.sourceGuid)throw new InvalidOperationException("Invalid stadium parcel relocation "+m.id);
    var bounds=b.VisibleWorldBounds;if(Vector2.Distance(new Vector2(bounds.center.x,bounds.center.z),new Vector2(m.from[0],m.from[1]))>.02f||Vector3.Distance(bounds.size,new Vector3(m.width,m.height,m.depth))>.02f)throw new InvalidOperationException("Stale stadium geometry "+m.id);
   }
   // Validate every final footprint before mutating any object.
   var future=bodies.ToDictionary(b=>b.StableInstanceId,b=>b.VisibleWorldBounds);
   foreach(var m in plan.moves)
   {
    if(m.to.Any(v=>!float.IsFinite(v)))throw new InvalidOperationException("Non-finite destination "+m.id);
    var bounds=future[m.id];bounds.center+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);future[m.id]=bounds;
   }
   bool Overlap(Bounds a,Bounds b,float margin)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+margin && Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+margin;
   var permanent=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="PermanentSurfaces");
   var walks=permanent.GetComponentsInChildren<Renderer>().Where(r=>r.name=="SidewalkAndBridgeSupport").ToArray();
   foreach(var m in plan.moves)
   {
    var bounds=future[m.id];
    foreach(var other in future)if(other.Key!=m.id&&Overlap(bounds,other.Value,.99f))throw new InvalidOperationException("Destination body overlap "+m.id+" / "+other.Key);
    foreach(var walk in walks)if(Overlap(bounds,walk.bounds,.99f))throw new InvalidOperationException("Destination sidewalk overlap "+m.id+" / "+walk.transform.position);
    foreach(var anchor in layout.SpawnAnchors)
    {
     var dx=Mathf.Max(0,Mathf.Abs(anchor.x-bounds.center.x)-bounds.extents.x);var dz=Mathf.Max(0,Mathf.Abs(anchor.z-bounds.center.z)-bounds.extents.z);
     if(dx*dx+dz*dz<2.5f*2.5f)throw new InvalidOperationException("Destination obstructs starter aperture "+m.id);
    }
   }
   foreach(var m in plan.moves)
   {
    var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.Body.position=b.transform.position;b.transform.SetParent(bySection[m.section].transform,true);
    var index=instances.FindIndex(i=>i.body==b);var instance=instances[index];instance.district=m.district;instances[index]=instance;
   }
   if(bodies.Count!=plan.counts.roots||instances.Select(i=>i.sourceGuid).Distinct().Count()!=sourceCount)throw new InvalidOperationException("Coverage/count mismatch.");
   foreach(var s in sections)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in bodies){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   bindings.ValidateOrThrow();EditorSceneManager.MarkSceneDirty(scene);if(saveScene){AssetDatabase.SaveAssets();if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");}
   return new{moved=plan.moves.Length,roots=bodies.Count,sourceCount};
  }
 }
}
