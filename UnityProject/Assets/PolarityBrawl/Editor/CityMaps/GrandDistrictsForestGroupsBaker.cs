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
 public static class GrandDistrictsForestGroupsBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,section;public float[] from,to,dimensions;}
  [Serializable] private class Addition {public string id,sourceGuid,section,templateId;public float x,z,width,height,depth;}
  [Serializable] private class Plan {public int existingRoots,finalRoots;public Move[] moves;public Addition[] additions;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
    throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.moves.Length!=580||plan.additions.Length!=74||plan.existingRoots!=3311||plan.finalRoots!=3385)
    throw new InvalidOperationException("Expected frozen revision23 forest groups plan.");
   var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   var bodies=bindings.collectibleBodies.ToList();var instances=layout.Instances.ToList();
   var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s=>s.name);
   if(bodies.Count!=plan.existingRoots)throw new InvalidOperationException("Stale root count.");
   var future=bodies.ToDictionary(b=>b.StableInstanceId,b=>P.RenderedBounds(b.gameObject));
   var changed=plan.moves.Select(m=>m.id).Concat(plan.additions.Select(a=>a.id)).ToArray();
   if(changed.Distinct().Count()!=changed.Length)throw new InvalidOperationException("Duplicate plan identity.");
   foreach(var m in plan.moves)
   {
    if(!byId.TryGetValue(m.id,out var body)||!sections.ContainsKey(m.section)||!body.transform.IsChildOf(sections[m.section].transform)||
       instances.Single(i=>i.body==body).sourceGuid!=m.sourceGuid)throw new InvalidOperationException("Invalid relocation "+m.id);
    var b=future[m.id];
    if(Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(m.from[0],m.from[1]))>.02f||
       Vector3.Distance(b.size,new Vector3(m.dimensions[0],m.dimensions[1],m.dimensions[2]))>.02f)throw new InvalidOperationException("Stale geometry "+m.id);
    b.center=new Vector3(m.to[0],b.center.y,m.to[1]);future[m.id]=b;
   }
   foreach(var a in plan.additions)
   {
    if(byId.ContainsKey(a.id)||!byId.TryGetValue(a.templateId,out var template)||!sections.ContainsKey(a.section)||
       instances.Single(i=>i.body==template).sourceGuid!=a.sourceGuid||!a.id.StartsWith("gd-forest-group-",StringComparison.Ordinal))
     throw new InvalidOperationException("Invalid addition "+a.id);
    var b=P.RenderedBounds(template.gameObject);
    if(Vector3.Distance(b.size,new Vector3(a.width,a.height,a.depth))>.02f)throw new InvalidOperationException("Stale template "+a.id);
    b.center=new Vector3(a.x,b.center.y,a.z);future.Add(a.id,b);
   }
   var roads=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Renderer>(true)).Where(r=>r.name=="RoadSurface"||r.name=="SidewalkAndBridgeSupport").Select(r=>r.bounds).ToList();
   roads.Add(new Bounds(new Vector3(-83,0,68),new Vector3(28,0,12)));
   roads.Add(new Bounds(new Vector3(-250,0,244),new Vector3(15,0,15)));
   bool Overlap(Bounds a,Bounds b)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+.99f&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+.99f;
   foreach(var id in changed)
    if(future.Any(p=>p.Key!=id&&Overlap(future[id],p.Value))||roads.Any(r=>Overlap(future[id],r)))throw new InvalidOperationException("Insufficient clearance "+id);
   foreach(var m in plan.moves)byId[m.id].transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);
   foreach(var a in plan.additions)
   {
    var template=byId[a.templateId];var go=Object.Instantiate(template.gameObject,sections[a.section].transform);go.name=a.id;
    var centre=P.RenderedBounds(go).center;go.transform.position+=new Vector3(a.x-centre.x,0,a.z-centre.z);
    var body=go.GetComponent<RuntimeCollectibleBody>();var so=new SerializedObject(body);
    body.Configure(a.id,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);
    bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=a.sourceGuid,district="forest",colorVariant="source",body=body});
   }
   if(bodies.Count!=plan.finalRoots||instances.Select(i=>i.sourceGuid).Distinct().Count()!=layout.Instances.Select(i=>i.sourceGuid).Distinct().Count())
    throw new InvalidOperationException("Coverage mismatch.");
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Values.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{moved=plan.moves.Length,added=plan.additions.Length,roots=bodies.Count};
  }
 }
}
