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
 public static class GrandDistrictsResidentialMacroFrontageBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,section;public float[] from,to,dimensions;}
  [Serializable] private class Addition {public string id,sourceGuid,section,templateId,palette;public float x,z,width,height,depth;}
  [Serializable] private class Plan {public int existingRoots,finalRoots;public Move[] moves;public Addition[] additions;}
  private static bool SurfaceOverlaps(Bounds body, MeshFilter surface)
  {
   if(surface.sharedMesh==null)throw new InvalidOperationException("Road/support mesh missing.");
   var bounds=surface.GetComponent<Renderer>().bounds;
   if(Mathf.Abs(body.center.x-bounds.center.x)>=body.extents.x+bounds.extents.x+.99f ||
      Mathf.Abs(body.center.z-bounds.center.z)>=body.extents.z+bounds.extents.z+.99f)return false;
   var v=surface.sharedMesh.vertices.Select(surface.transform.TransformPoint).Select(p=>new Vector2(p.x,p.z)).ToArray();
   var indices=surface.sharedMesh.triangles;var center=new Vector2(body.center.x,body.center.z);
   bool Separated(Vector2 axis,Vector2 a,Vector2 b,Vector2 c)
   {
    float mid=Vector2.Dot(center,axis),radius=(body.extents.x+.99f)*Mathf.Abs(axis.x)+(body.extents.z+.99f)*Mathf.Abs(axis.y);
    float x=Vector2.Dot(a,axis),y=Vector2.Dot(b,axis),z=Vector2.Dot(c,axis);
    return Mathf.Max(x,Mathf.Max(y,z))<=mid-radius+.00001f||Mathf.Min(x,Mathf.Min(y,z))>=mid+radius-.00001f;
   }
   for(int i=0;i<indices.Length;i+=3)
   {
    var a=v[indices[i]];var b=v[indices[i+1]];var c=v[indices[i+2]];var ab=b-a;var bc=c-b;var ca=a-c;
    if(!Separated(Vector2.right,a,b,c)&&!Separated(Vector2.up,a,b,c)&&!Separated(new Vector2(-ab.y,ab.x),a,b,c)&&
       !Separated(new Vector2(-bc.y,bc.x),a,b,c)&&!Separated(new Vector2(-ca.y,ca.x),a,b,c))return true;
   }
   return false;
  }
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
    throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.moves.Length!=206||plan.additions.Length!=34||plan.existingRoots!=3404||plan.finalRoots!=3438)
    throw new InvalidOperationException("Expected frozen revision41 residential macro frontage plan.");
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
       instances.Single(i=>i.body==template).sourceGuid!=a.sourceGuid||!a.id.StartsWith("gd-frontage-macro-",StringComparison.Ordinal))
     throw new InvalidOperationException("Invalid addition "+a.id);
    var b=P.RenderedBounds(template.gameObject);
    if(Vector3.Distance(b.size,new Vector3(a.width,a.height,a.depth))>.02f)throw new InvalidOperationException("Stale template "+a.id);
    b.center=new Vector3(a.x,b.center.y,a.z);future.Add(a.id,b);
   }
   var roads=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Renderer>(true)).Where(r=>r.name=="RoadSurface"||r.name=="SidewalkAndBridgeSupport").Select(r=>r.GetComponent<MeshFilter>()).ToArray();
   bool Overlap(Bounds a,Bounds b)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+.99f&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+.99f;
   foreach(var id in changed)
    if(future.Any(p=>p.Key!=id&&Overlap(future[id],p.Value))||roads.Any(r=>SurfaceOverlaps(future[id],r)))throw new InvalidOperationException("Insufficient clearance "+id);
   foreach(var m in plan.moves)byId[m.id].transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);
   foreach(var a in plan.additions)
   {
    var template=byId[a.templateId];var go=Object.Instantiate(template.gameObject,sections[a.section].transform);go.name=a.id;
    var centre=P.RenderedBounds(go).center;go.transform.position+=new Vector3(a.x-centre.x,0,a.z-centre.z);
    var body=go.GetComponent<RuntimeCollectibleBody>();var so=new SerializedObject(body);
    body.Configure(a.id,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);
    bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=a.sourceGuid,district="residential",colorVariant=a.palette,body=body});
   }
   if(bodies.Count!=plan.finalRoots||instances.Select(i=>i.sourceGuid).Distinct().Count()!=layout.Instances.Select(i=>i.sourceGuid).Distinct().Count())
    throw new InvalidOperationException("Coverage mismatch.");
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   var recovery=bindings.session.GetComponent<GrandDistrictsRecovery>();var existingSlots=recovery.Slots.ToList();var movedIds=plan.moves.Select(m=>m.id).ToHashSet();
   foreach(var slot in existingSlots)if(movedIds.Contains(slot.body.StableInstanceId))slot.authoredVisualBounds=P.RenderedBounds(slot.body.gameObject);
   foreach(var a in plan.additions){var body=bodies.Single(b=>b.StableInstanceId==a.id);existingSlots.Add(new GrandDistrictsRecovery.Slot{body=body,section=sections.Values.Single(s=>body.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(body.gameObject),requiredSupports=new[]{bindings.supportCollider}});}
   recovery.Configure(bindings.session,existingSlots.ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{moved=plan.moves.Length,added=plan.additions.Length,roots=bodies.Count};
  }
 }
}
