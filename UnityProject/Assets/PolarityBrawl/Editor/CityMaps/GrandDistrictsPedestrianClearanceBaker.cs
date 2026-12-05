using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
 public static class GrandDistrictsPedestrianClearanceBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,sourcePath,fromSection,section,district;public float[] from,to,dimensions;}
  [Serializable] private class Plan {public Move[] moves;public int rootsPreserved,sourceFamiliesPreserved;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.moves==null||plan.moves.Length!=15||plan.rootsPreserved!=3385||plan.sourceFamiliesPreserved!=618||plan.moves.Select(m=>m.id).Distinct().Count()!=15||plan.moves.Any(m=>!m.id.StartsWith("gd-infill-tree-",StringComparison.Ordinal)))throw new InvalidOperationException("Expected frozen SPEC28 pedestrian tree plan.");
   var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   var bodies=bindings.collectibleBodies.ToList();var instances=layout.Instances.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s=>s.name);
   if(bodies.Count!=3385||instances.Select(i=>i.sourceGuid).Distinct().Count()!=618)throw new InvalidOperationException("Unexpected root/source baseline.");
   foreach(var m in plan.moves)
   {
    if(m.from==null||m.from.Length!=2||m.to==null||m.to.Length!=2||m.dimensions==null||m.dimensions.Length!=3||m.from.Concat(m.to).Concat(m.dimensions).Any(v=>!float.IsFinite(v)))throw new InvalidOperationException("Invalid move coordinates "+m.id);
    if(!byId.TryGetValue(m.id,out var body)||!sections.TryGetValue(m.fromSection,out var from)||!sections.TryGetValue(m.section,out var to)||!m.section.StartsWith("gd-"+m.district+"-",StringComparison.Ordinal)||!body.transform.IsChildOf(from.transform)||!instances.Single(i=>i.body==body).sourceGuid.Equals(m.sourceGuid,StringComparison.Ordinal)||instances.Single(i=>i.body==body).district!=m.district||AssetDatabase.AssetPathToGUID(m.sourcePath)!=m.sourceGuid)throw new InvalidOperationException("Invalid relocation "+m.id);
    var b=P.RenderedBounds(body.gameObject);if(Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(m.from[0],m.from[1]))>.02f||Vector3.Distance(b.size,new Vector3(m.dimensions[0],m.dimensions[1],m.dimensions[2]))>.02f)throw new InvalidOperationException("Stale geometry "+m.id);
   }
   var future=bodies.ToDictionary(b=>b.StableInstanceId,b=>P.RenderedBounds(b.gameObject));foreach(var m in plan.moves){var b=future[m.id];b.center=new Vector3(m.to[0],b.center.y,m.to[1]);future[m.id]=b;}
   var roadRenderers=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Renderer>(true)).Where(r=>r.name=="RoadSurface"||r.name=="SidewalkAndBridgeSupport").ToArray();var roads=roadRenderers.Select(r=>r.bounds).ToArray();bool Overlap(Bounds a,Bounds b)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+.99f&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+.99f;
   foreach(var m in plan.moves)if(future.Any(p=>p.Key!=m.id&&Overlap(future[m.id],p.Value))||roads.Any(r=>Overlap(future[m.id],r)))throw new InvalidOperationException("Insufficient clearance "+m.id);
   foreach(var m in plan.moves){var parts=m.section.Split('-');var px=(52.8f+57.6f*int.Parse(parts[2]))*Mathf.Sign(m.to[0]);var pz=(52.8f+57.6f*int.Parse(parts[3]))*Mathf.Sign(m.to[1]);var b=future[m.id];if(Mathf.Abs(b.center.x-px)+b.extents.x>20.31f||Mathf.Abs(b.center.z-pz)+b.extents.z>20.31f)throw new InvalidOperationException("Outside nominal parcel "+m.id);}
   foreach(var m in plan.moves){var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.Body.position=b.transform.position;b.transform.SetParent(sections[m.section].transform,true);var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in bodies){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Values.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");return new{moved=15,sectionTransfers=plan.moves.Count(m=>m.fromSection!=m.section),roots=bodies.Count,families=instances.Select(i=>i.sourceGuid).Distinct().Count()};
  }
 }
}
