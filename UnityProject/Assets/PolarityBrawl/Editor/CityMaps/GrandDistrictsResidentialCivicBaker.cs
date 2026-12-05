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
 public static class GrandDistrictsResidentialCivicBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,fromSection,section;public float[] from,to,dimensions;}
  [Serializable] private class Square {public float x,z,width,depth;}
  [Serializable] private class Orientation {public string id;public float fromYaw,toYaw;}
  [Serializable] private class Plan {public int existingRoots,finalRoots;public Move[] moves,additions;public Square forecourt;public Orientation[] orientations;}
  private static void Orient(Plan plan, ArenaSceneBindings bindings)
  {
   var expected=new[]{"gd-69ef800cef72-00","gd-0ef7430d3738-00","gd-43be0b5a02ca-00"};
   if(plan.orientations==null||plan.orientations.Length!=3||!plan.orientations.Select(o=>o.id).OrderBy(id=>id).SequenceEqual(expected.OrderBy(id=>id)))throw new InvalidOperationException("Expected three frozen civic orientations.");
   var byId=bindings.collectibleBodies.ToDictionary(b=>b.StableInstanceId);
   foreach(var o in plan.orientations)
    if(o.fromYaw!=0||o.toYaw!=180||!byId.ContainsKey(o.id)||Mathf.Abs(Mathf.DeltaAngle(byId[o.id].transform.eulerAngles.y,o.fromYaw))>.01f)throw new InvalidOperationException("Stale civic orientation "+o.id);
   foreach(var o in plan.orientations)
   {
    var body=byId[o.id];var before=P.RenderedBounds(body.gameObject);
    body.transform.RotateAround(before.center,Vector3.up,o.toYaw-o.fromYaw);
    var after=P.RenderedBounds(body.gameObject);body.transform.position+=before.center-after.center;
    if(Vector3.Distance(before.size,after.size)>.02f)throw new InvalidOperationException("Orientation changed bounds "+o.id);
   }
  }
  public static object OrientPlacedCivic(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();
   var bodies=bindings.collectibleBodies;var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   if(bodies.Count!=3385||plan.moves.Length!=59)throw new InvalidOperationException("Stale civic candidate.");
   foreach(var m in plan.moves){var b=P.RenderedBounds(byId[m.id].gameObject);if(Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(m.to[0],m.to[1]))>.02f)throw new InvalidOperationException("Civic positions not applied.");}
   Orient(plan,bindings);Physics.SyncTransforms();
   foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{oriented=3,roots=bodies.Count};
  }
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.additions==null||plan.additions.Length!=0||plan.moves.Length!=59||plan.existingRoots!=3385||plan.finalRoots!=3385||plan.forecourt==null||plan.forecourt.x!=110||plan.forecourt.z!=-213||plan.forecourt.width!=8||plan.forecourt.depth!=13)throw new InvalidOperationException("Expected frozen revision25 civic plan.");
   var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   var bodies=bindings.collectibleBodies.ToList();var instances=layout.Instances.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s=>s.name);
   if(bodies.Count!=plan.existingRoots)throw new InvalidOperationException("Stale root count.");
   var residential=sections.Where(p=>p.Key.StartsWith("gd-residential-",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>p.Value);
   var future=bodies.ToDictionary(b=>b.StableInstanceId,b=>P.RenderedBounds(b.gameObject));
   if(plan.moves.Select(m=>m.id).Distinct().Count()!=plan.moves.Length)throw new InvalidOperationException("Duplicate plan identity.");
   foreach(var m in plan.moves)
   {
    if(!byId.TryGetValue(m.id,out var body)||!sections.ContainsKey(m.fromSection)||!residential.ContainsKey(m.section)||!body.transform.IsChildOf(sections[m.fromSection].transform)||instances.Single(i=>i.body==body).sourceGuid!=m.sourceGuid)throw new InvalidOperationException("Invalid relocation "+m.id);
    var b=future[m.id];
    if(Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(m.from[0],m.from[1]))>.02f||Vector3.Distance(b.size,new Vector3(m.dimensions[0],m.dimensions[1],m.dimensions[2]))>.02f)throw new InvalidOperationException("Stale geometry "+m.id);
    b.center=new Vector3(m.to[0],b.center.y,m.to[1]);future[m.id]=b;
   }
   var roads=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Renderer>(true)).Where(r=>r.name=="RoadSurface"||r.name=="SidewalkAndBridgeSupport").Select(r=>r.bounds).ToArray();
   bool Overlap(Bounds a,Bounds b,float gap)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+gap&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+gap;
   var squareBounds=new Bounds(new Vector3(plan.forecourt.x,.143f,plan.forecourt.z),new Vector3(plan.forecourt.width,0,plan.forecourt.depth));
   foreach(var m in plan.moves)if(future.Any(p=>p.Key!=m.id&&Overlap(future[m.id],p.Value,.99f))||roads.Any(r=>Overlap(future[m.id],r,.99f))||Overlap(future[m.id],squareBounds,.99f))throw new InvalidOperationException("Insufficient clearance "+m.id);
   if(future.Values.Any(b=>Overlap(b,squareBounds,.99f))||roads.Any(b=>Overlap(b,squareBounds,0)))throw new InvalidOperationException("Forecourt is occupied.");
   var surface=layout.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="PermanentSurfaces");
   var material=AssetDatabase.LoadAssetAtPath<Material>(P.AssetRoot+"/Materials/Sidewalk.mat");
   if(material==null||surface==null)throw new InvalidOperationException("Existing sidewalk material or PermanentSurfaces missing.");
   foreach(var m in plan.moves){var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.transform.SetParent(sections[m.section].transform,true);}
   Orient(plan,bindings);
   if(bodies.Count!=plan.finalRoots||instances.Select(i=>i.sourceGuid).Distinct().Count()!=layout.Instances.Select(i=>i.sourceGuid).Distinct().Count())throw new InvalidOperationException("Coverage mismatch.");
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Values.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   var previous=surface.Find("ResidentialCivicForecourt_VisualOnly");if(previous!=null)Object.DestroyImmediate(previous.gameObject);
   P.Surface(surface,"ResidentialCivicForecourt_VisualOnly",new Vector2(plan.forecourt.x,plan.forecourt.z),new Vector2(plan.forecourt.width,plan.forecourt.depth),.143f,material);
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{moved=plan.moves.Length,roots=bodies.Count,sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count()};
  }
 }
}
