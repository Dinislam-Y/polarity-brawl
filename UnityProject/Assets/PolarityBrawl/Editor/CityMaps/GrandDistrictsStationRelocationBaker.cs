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
 public static class GrandDistrictsStationRelocationBaker
 {
  [Serializable] private class Move { public string id,section,district; public float[] from,to; }
  [Serializable] private class Removed { public string id,sourceGuid; }
  [Serializable] private class Plan {public int rootCount;public Move[] moves;public Removed[] removedInfillDuplicates;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();
   var instances=layout.Instances.ToList();var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
   var bySection=sections.ToDictionary(s=>s.name);
   var sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count();
   foreach(var m in plan.moves)
   {
    if(!byId.TryGetValue(m.id,out var b)||!bySection.ContainsKey(m.section))throw new InvalidOperationException("Missing body/section "+m.id);
    var centre=b.VisibleWorldBounds.center;
    if(Vector2.Distance(new Vector2(centre.x,centre.z),new Vector2(m.from[0],m.from[1]))>.02f)throw new InvalidOperationException("Stale relocation "+m.id);
   }
   foreach(var r in plan.removedInfillDuplicates)
    if(!r.id.StartsWith("gd-infill-",StringComparison.Ordinal)||!byId.ContainsKey(r.id)||instances.Count(i=>i.sourceGuid==r.sourceGuid)<=1)throw new InvalidOperationException("Unsafe duplicate removal "+r.id);
   foreach(var m in plan.moves)
   {
    var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.transform.SetParent(bySection[m.section].transform,true);
    var index=instances.FindIndex(i=>i.body==b);var instance=instances[index];instance.district=m.district;instances[index]=instance;
   }
   foreach(var r in plan.removedInfillDuplicates){var b=byId[r.id];instances.RemoveAll(i=>i.body==b);bodies.Remove(b);Object.DestroyImmediate(b.gameObject);}
   if(instances.Select(i=>i.sourceGuid).Distinct().Count()!=sourceCount||bodies.Count!=plan.rootCount)throw new InvalidOperationException("Coverage/count mismatch.");
   foreach(var s in sections)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in bodies){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   var surface=layout.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="PermanentSurfaces");
   var material=AssetDatabase.LoadAssetAtPath<Material>(P.AssetRoot+"/Materials/Sidewalk.mat");
   foreach(var i in instances.Where(i=>i.sourceGuid=="e6c5a2bf49e7a57498df51805886b778"))
   {
    var b=i.body.VisibleWorldBounds;bool alongX=Mathf.Abs(b.center.x)>100;
    float inner=(alongX?Mathf.Abs(b.center.z)-b.extents.z:Mathf.Abs(b.center.x)-b.extents.x);
    float length=inner-29.5f;if(length<=0)throw new InvalidOperationException("Station still overlaps roadway.");
    float mid=(inner+29.5f)/2;
    P.Surface(surface,"StationApproach_"+i.body.StableInstanceId,alongX?new Vector2(b.center.x,Mathf.Sign(b.center.z)*mid):new Vector2(Mathf.Sign(b.center.x)*mid,b.center.z),alongX?new Vector2(4,length):new Vector2(length,4),.143f,material);
   }
   bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new { moved=plan.moves.Length,removed=plan.removedInfillDuplicates.Length,roots=bodies.Count,sourceCount };
  }
 }
}
