using System;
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
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;
namespace PolarityBrawl.Editor.CityMaps
{
 public static class GrandDistrictsTurnClearanceBaker
 {
  [Serializable] private class Move { public string id,sourceGuid,sourcePath,section; public float[] from,to,dimensions; }
  [Serializable] private class Plan { public Move[] moves; public float commonTurnCentreMagnitude,junctionCentreMagnitude,junctionAsphaltWidth,junctionSidewalkWidth; public int rootsPreserved; }
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlayingOrWillChangePlaymode||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved fourth-map Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.moves.Length!=6||plan.moves.Select(m=>m.id).Distinct().Count()!=6||plan.commonTurnCentreMagnitude!=113.95f||plan.junctionCentreMagnitude!=137.7f||plan.junctionAsphaltWidth!=25||plan.junctionSidewalkWidth!=27)throw new InvalidOperationException("Frozen turn plan required.");
   var binding=UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>();var layout=UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
   Canvas.ForceUpdateCanvases();binding.ValidateOrThrow();
   var bodies=binding.collectibleBodies;var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   if(bodies.Count!=plan.rootsPreserved||bodies.Count!=3245||layout.Instances.Select(i=>i.sourceGuid).Distinct().Count()!=618)throw new InvalidOperationException("Unexpected root/source baseline.");
   var sections=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
   var renderers=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Renderer>(true)).ToArray();
   var junctions=renderers.Where(r=>r.name=="RoadSurface"&&Mathf.Abs(r.bounds.size.x-22)<.01f&&Mathf.Abs(r.bounds.size.z-22)<.01f).ToArray();
   var walk=renderers.First(r=>r.name=="SidewalkAndBridgeSupport");
   if(junctions.Length!=4||renderers.Count(r=>r.name=="SidewalkAndBridgeSupport")!=234)throw new InvalidOperationException("Expected original four junctions and no junction underlays.");
   var agents=bodies.Select(b=>b.GetComponent<LivingTrafficAgent>()).Where(a=>a!=null&&a.Role==LivingTrafficRole.Vehicle).ToArray();
   if(agents.Length!=40)throw new InvalidOperationException("40 vehicles required.");
   var future=bodies.ToDictionary(b=>b.StableInstanceId,b=>b.VisibleWorldBounds);
   foreach(var m in plan.moves)
   {
    var b=byId[m.id];var v=future[m.id];
    if(AssetDatabase.AssetPathToGUID(m.sourcePath)!=m.sourceGuid||layout.Instances.Single(i=>i.body==b).sourceGuid!=m.sourceGuid||Vector2.Distance(new Vector2(v.center.x,v.center.z),new Vector2(m.from[0],m.from[1]))>.02f||!sections.Any(s=>s.name==m.section))throw new InvalidOperationException("Stale relocation "+m.id);
    if(Vector3.Distance(v.size,new Vector3(m.dimensions[0],m.dimensions[1],m.dimensions[2]))>.01f)throw new InvalidOperationException("Changed source dimensions "+m.id);
    v.center+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);future[m.id]=v;
   }
   var roads=renderers.Where(r=>r.name=="RoadSurface"&&!junctions.Contains(r)).Select(r=>r.bounds).ToList();
   foreach(var x in new[]{-137.7f,137.7f})foreach(var z in new[]{-137.7f,137.7f})roads.Add(new Bounds(new Vector3(x,0,z),new Vector3(25,0,25)));
   bool Overlap(Bounds a,Bounds b)=>Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+.99f&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+.99f;
   foreach(var m in plan.moves)if(future.Any(p=>p.Key!=m.id&&Overlap(future[m.id],p.Value))||roads.Any(r=>Overlap(future[m.id],r)))throw new InvalidOperationException("Insufficient clearance "+m.id);
   foreach(var m in plan.moves){var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.Body.position=b.transform.position;b.transform.SetParent(sections.Single(s=>s.name==m.section).transform,true);var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   foreach(var r in junctions){var p=r.transform.position;p.x=Mathf.Sign(p.x)*137.7f;p.z=Mathf.Sign(p.z)*137.7f;r.transform.position=p;r.transform.localScale=new Vector3(25,25,1);P.Surface(r.transform.parent,"SidewalkAndBridgeSupport",new Vector2(p.x,p.z),new Vector2(27,27),walk.bounds.center.y,walk.sharedMaterial);}
   foreach(var a in agents){var so=new SerializedObject(a.GetComponent<GrandDistrictsTrafficZone>());var radius=Mathf.Abs(so.FindProperty("pedestrianRoute").GetArrayElementAtIndex(0).vector2Value.x);so.FindProperty("vehicleCornerRadius").floatValue=radius-plan.commonTurnCentreMagnitude;so.ApplyModifiedPropertiesWithoutUndo();}
   Physics.SyncTransforms();
   foreach(var section in sections)section.Configure(section.ClusterId,section.Story,section.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(section.transform)));
   binding.session.GetComponent<GrandDistrictsRecovery>().Configure(binding.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{binding.supportCollider}}).ToArray(),new[]{binding.gameplayCamera});
   Canvas.ForceUpdateCanvases();binding.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Save failed.");
   return new{moved=6,junctions=4,vehicleRoutes=40,roots=bodies.Count};
  }
 }
}
