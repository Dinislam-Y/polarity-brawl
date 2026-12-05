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
 public static class GrandDistrictsForestCoreBaker
 {
  [Serializable] private class Move { public string id,section,district,sourceGuid,sourcePath; public float[] from,to,beforeDimensions,afterDimensions; public float uniformScaleMultiplier; }
  [Serializable] private class Removed { public string id,sourceGuid; }
  [Serializable] private class Square {public float x,z,width,depth;}
  [Serializable] private class Plan {public Square civicSquare;public int rootCount;public Move[] moves;public Removed[] removedInfillDuplicates;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   if(plan.moves.Length!=95 || plan.removedInfillDuplicates.Length!=0 || plan.moves.Any(m=>m.section!="gd-forest-00-00" || (m.uniformScaleMultiplier!=1 && m.id!="gd-a25f3874ad4f-00" && m.id!="gd-ccd7266a16b1-00")))throw new InvalidOperationException("Expected frozen95-root civic-core plan.");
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
   if(plan.moves.Select(m=>m.id).Distinct().Count()!=plan.moves.Length || plan.removedInfillDuplicates.Select(r=>r.id).Distinct().Count()!=plan.removedInfillDuplicates.Length)
    throw new InvalidOperationException("Duplicate plan identities.");
   var removeIds=plan.removedInfillDuplicates.Select(r=>r.id).ToHashSet();
   if(plan.moves.Any(m=>removeIds.Contains(m.id)) || bodies.Count-removeIds.Count!=plan.rootCount || instances.Where(i=>!removeIds.Contains(i.body.StableInstanceId)).Select(i=>i.sourceGuid).Distinct().Count()!=sourceCount)
    throw new InvalidOperationException("Invalid removal/coverage plan.");
   var future=bodies.Where(b=>!removeIds.Contains(b.StableInstanceId)).ToDictionary(b=>b.StableInstanceId,b=>b.VisibleWorldBounds);
   foreach(var m in plan.moves)
   {
    if(m.uniformScaleMultiplier<.5f || m.uniformScaleMultiplier>2f || AssetDatabase.AssetPathToGUID(m.sourcePath)!=m.sourceGuid || instances.Single(i=>i.body==byId[m.id]).sourceGuid!=m.sourceGuid)
     throw new InvalidOperationException("Invalid calibrated source "+m.id);
    var bounds=future[m.id];bounds.center=new Vector3(m.to[0],bounds.center.y,m.to[1]);bounds.size*=m.uniformScaleMultiplier;future[m.id]=bounds;
   }
   var roadBounds=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Renderer>(true)).Where(r=>r.name=="RoadSurface").Select(r=>r.bounds).ToArray();
   bool Overlap(Bounds a,Bounds b,float gap)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+gap && Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+gap;
   foreach(var m in plan.moves)
    if(future.Any(p=>p.Key!=m.id&&Overlap(future[m.id],p.Value,.99f)) || roadBounds.Any(b=>Overlap(future[m.id],b,0)))
     throw new InvalidOperationException("Insufficient measured clearance "+m.id);
   var square=plan.civicSquare;
   if(square==null||square.width!=28||square.depth!=12)throw new InvalidOperationException("Invalid civic square.");
   var squareBounds=new Bounds(new Vector3(square.x,.143f,square.z),new Vector3(square.width,0,square.depth));
   if(future.Values.Any(b=>Overlap(squareBounds,b,.99f))||roadBounds.Any(b=>Overlap(squareBounds,b,0)))throw new InvalidOperationException("Civic square is occupied.");
   P.HelperInitializeFolders();
   foreach(var m in plan.moves)
   {
    var b=byId[m.id];
    if(m.uniformScaleMultiplier!=1)
    {
     b.transform.localScale*=m.uniformScaleMultiplier;
     var dimensions=P.RenderedBounds(b.gameObject).size;
     var definition=b.Collectible.definition;
     b.Body.mass=Mathf.Clamp(dimensions.x*dimensions.y*dimensions.z*.12f,.1f,20000f);
     definition.normalizedDimensions=dimensions;definition.mass=b.Body.mass;
     definition.effectiveSize=new Vector2(dimensions.x,dimensions.z).magnitude;
     definition.requiredCaptureDiameter=definition.effectiveSize+.12f;definition.placementClearanceRadius=definition.effectiveSize*.5f+.05f;
     EditorUtility.SetDirty(definition);b.ConfigureAuthoredWorldCullingExtent(dimensions.magnitude);
     var serialized=new SerializedObject(b);var diameter=serialized.FindProperty("requiredCaptureDiameterOverride");if(diameter.floatValue>0)diameter.floatValue*=m.uniformScaleMultiplier;serialized.ApplyModifiedPropertiesWithoutUndo();
    }
    b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.transform.SetParent(bySection[m.section].transform,true);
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
   var previous=surface.Find("ForestCoreForecourt_VisualOnly");if(previous!=null)Object.DestroyImmediate(previous.gameObject);
   var material=AssetDatabase.LoadAssetAtPath<Material>(P.AssetRoot+"/Materials/Sidewalk.mat");
   if(material==null)throw new InvalidOperationException("Existing sidewalk material missing.");
   P.Surface(surface,"ForestCoreForecourt_VisualOnly",new Vector2(square.x,square.z),new Vector2(square.width,square.depth),.143f,material);
   Canvas.ForceUpdateCanvases();
   bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new { moved=plan.moves.Length,removed=plan.removedInfillDuplicates.Length,roots=bodies.Count,sourceCount };
  }
 }
}
