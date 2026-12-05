using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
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
 public static class GrandDistrictsStationScaleBaker
 {
  [Serializable] private class Entry { public string id,sourceGuid; public float[] from,to,originalDimensions,dimensions; public float scaleFactor; public int valueHalfUnits; }
  [Serializable] private class Plan { public Entry[] stations; }
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan==null||plan.stations==null||plan.stations.Length!=4||plan.stations.Select(e=>e.id).Distinct().Count()!=4)throw new InvalidOperationException("Expected four frozen station identities.");
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   var instances=layout.Instances.ToList();var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   if(instances.Count!=3438||instances.Select(i=>i.sourceGuid).Distinct().Count()!=618)throw new InvalidOperationException("Unexpected station source coverage.");
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s=>s.name);
   var affected=new HashSet<ArenaMicroScene>();
   foreach(var e in plan.stations)
   {
    if(!byId.TryGetValue(e.id,out var body)||!instances.Any(i=>i.body==body&&i.sourceGuid==e.sourceGuid)||e.scaleFactor!=1.25f||e.valueHalfUnits!=100)throw new InvalidOperationException("Invalid station source "+e.id);
    var b=P.RenderedBounds(body.gameObject);var d=new Vector3(e.originalDimensions[0],e.originalDimensions[1],e.originalDimensions[2]);
    if(Vector3.Distance(b.size,d)>.05f||Vector2.Distance(new Vector2(b.center.x,b.center.z),new Vector2(e.from[0],e.from[1]))>.02f)throw new InvalidOperationException("Stale station bounds "+e.id);
    var def=body.Collectible.definition;if(!AssetDatabase.GetAssetPath(def).StartsWith(P.AssetRoot+"/",StringComparison.Ordinal)||bodies.Any(x=>x!=body&&x.Collectible.definition==def))throw new InvalidOperationException("Definition must be exclusively map owned.");
    affected.Add(sections.Values.Single(s=>body.transform.IsChildOf(s.transform)));
   }
   foreach(var e in plan.stations)
   {
    var body=byId[e.id];var old=P.RenderedBounds(body.gameObject);var oldMinY=old.min.y;body.transform.localScale*=e.scaleFactor;
    var scaled=P.RenderedBounds(body.gameObject);body.transform.position+=new Vector3(e.to[0]-scaled.center.x,oldMinY-scaled.min.y,e.to[1]-scaled.center.z);
    var bounds=P.RenderedBounds(body.gameObject);var expected=new Vector3(e.dimensions[0],e.dimensions[1],e.dimensions[2]);if(Vector3.Distance(bounds.size,expected)>.05f)throw new InvalidOperationException("Scaled geometry mismatch "+e.id);
    var def=body.Collectible.definition;def.normalizedDimensions=expected;def.mass=Mathf.Clamp(expected.x*expected.y*expected.z*.12f,.1f,20000f);def.effectiveSize=new Vector2(expected.x,expected.z).magnitude;def.requiredCaptureDiameter=def.effectiveSize+.12f;def.placementClearanceRadius=.5f*def.effectiveSize+.05f;def.value=e.valueHalfUnits;def.balanceRationale="Grand Districts station scale calibration: frozen 1.25x native source.";body.Body.mass=def.mass;EditorUtility.SetDirty(def);
    var so=new SerializedObject(body);var ov=so.FindProperty("requiredCaptureDiameterOverride");if(ov.floatValue>0)ov.floatValue*=e.scaleFactor;so.ApplyModifiedPropertiesWithoutUndo();body.ConfigureAuthoredWorldCullingExtent(bounds.size.magnitude);
   }
   foreach(var s in affected)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in plan.stations.Select(e=>byId[e.id])){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   var recovery=bindings.session.GetComponent<GrandDistrictsRecovery>();var slots=recovery.Slots.ToArray();foreach(var e in plan.stations){var slot=slots.Single(s=>s.body.StableInstanceId==e.id);slot.authoredVisualBounds=P.RenderedBounds(slot.body.gameObject);}EditorUtility.SetDirty(recovery);
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{scaled=4,roots=bodies.Count,sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count()};
  }
 }
}
