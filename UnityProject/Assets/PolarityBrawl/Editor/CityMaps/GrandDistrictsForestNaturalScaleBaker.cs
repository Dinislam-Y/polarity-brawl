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
 public static class GrandDistrictsForestNaturalScaleBaker
 {
  [Serializable] private class Entry { public string id,sourceGuid,source; public float[] centre,currentDimensions,proposedDimensions; public float proposedUniformMultiplier; }
  [Serializable] private class Plan { public Entry[] candidates; }
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   if(plan.candidates.Length!=11 || plan.candidates.Select(e=>e.id).Distinct().Count()!=11)throw new InvalidOperationException("Expected eleven frozen identities.");
   var instances=layout.Instances.ToList();var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
   if(bodies.Count!=3108 || instances.Select(i=>i.sourceGuid).Distinct().Count()!=618)throw new InvalidOperationException("Unexpected source coverage.");
   foreach(var e in plan.candidates)
   {
    var b=byId[e.id];var bounds=P.RenderedBounds(b.gameObject);
    if(e.proposedUniformMultiplier<=0 || e.proposedUniformMultiplier>=1 || AssetDatabase.AssetPathToGUID(e.source)!=e.sourceGuid || instances.Single(i=>i.body==b).sourceGuid!=e.sourceGuid)throw new InvalidOperationException("Invalid source "+e.id);
    if(Vector3.Distance(bounds.size,new Vector3(e.currentDimensions[0],e.currentDimensions[1],e.currentDimensions[2]))>.05f || Vector2.Distance(new Vector2(bounds.center.x,bounds.center.z),new Vector2(e.centre[0],e.centre[1]))>.02f)throw new InvalidOperationException("Stale bounds "+e.id);
    var definition=b.Collectible.definition;
    if(!AssetDatabase.GetAssetPath(definition).StartsWith(P.AssetRoot+"/",StringComparison.Ordinal) || bodies.Any(other=>other!=b && other.Collectible.definition==definition))throw new InvalidOperationException("Definition must be exclusively map owned.");
   }
   foreach(var e in plan.candidates)
   {
    var b=byId[e.id];b.transform.localScale*=e.proposedUniformMultiplier;
    var bounds=P.RenderedBounds(b.gameObject);var dimensions=bounds.size;
    if(Vector3.Distance(dimensions,new Vector3(e.proposedDimensions[0],e.proposedDimensions[1],e.proposedDimensions[2]))>.05f)throw new InvalidOperationException("Scaled geometry mismatch "+e.id);
    var definition=b.Collectible.definition;
    b.Body.mass=Mathf.Clamp(dimensions.x*dimensions.y*dimensions.z*.12f,.1f,20000f);
    definition.normalizedDimensions=dimensions;definition.mass=b.Body.mass;
    definition.effectiveSize=new Vector2(dimensions.x,dimensions.z).magnitude;
    definition.requiredCaptureDiameter=definition.effectiveSize+.12f;definition.placementClearanceRadius=definition.effectiveSize*.5f+.05f;
    definition.balanceRationale="Grand Districts forest nature calibration: "+e.source;
    EditorUtility.SetDirty(definition);
    var so=new SerializedObject(b);var diameter=so.FindProperty("requiredCaptureDiameterOverride");if(diameter.floatValue>0)diameter.floatValue*=e.proposedUniformMultiplier;so.ApplyModifiedPropertiesWithoutUndo();
    b.ConfigureAuthoredWorldCullingExtent(dimensions.magnitude);
   }
   foreach(var s in sections)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in bodies){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
   typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bindings.session,null);
   Canvas.ForceUpdateCanvases();
   bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new { scaled=plan.candidates.Length,roots=bodies.Count,sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count() };
  }
 }
}
