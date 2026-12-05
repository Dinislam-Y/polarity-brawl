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
 public static class GrandDistrictsTwoLaneBodiesBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,section;public float[] before,after,dimensions;}
  [Serializable] private class Plan {public int roots;public Move[] moves;}
  public static object Bake(string path, bool saveScene = true)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||(saveScene&&scene.isDirty)||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.roots!=3385||plan.moves==null||plan.moves.Length!=366||plan.moves.Select(m=>m.id).Distinct().Count()!=366)throw new InvalidOperationException("Expected frozen two-lane boulevard plan.");
   var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();bindings.ValidateOrThrow();
   var instances=layout.Instances.ToList();var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();var bySection=sections.ToDictionary(s=>s.name);var sourceCount=instances.Select(i=>i.sourceGuid).Distinct().Count();
   if(bodies.Count!=3385||sourceCount!=618)throw new InvalidOperationException("Unexpected root/source baseline.");
   foreach(var m in plan.moves)
   {
    if(m.before==null||m.before.Length!=2||m.after==null||m.after.Length!=2||m.dimensions==null||m.dimensions.Length!=3||m.before.Concat(m.after).Concat(m.dimensions).Any(v=>!float.IsFinite(v))||!byId.TryGetValue(m.id,out var b)||!bySection.ContainsKey(m.section)||!b.transform.IsChildOf(bySection[m.section].transform)||instances.Single(i=>i.body==b).sourceGuid!=m.sourceGuid)throw new InvalidOperationException("Invalid two-lane body "+m.id);
    var bounds=b.VisibleWorldBounds;if(Vector2.Distance(new Vector2(bounds.center.x,bounds.center.z),new Vector2(m.before[0],m.before[1]))>.02f||Vector3.Distance(bounds.size,new Vector3(m.dimensions[0],m.dimensions[1],m.dimensions[2]))>.02f)throw new InvalidOperationException("Stale two-lane geometry "+m.id);
   }
   foreach(var m in plan.moves)
   {
    var b=byId[m.id];b.transform.position+=new Vector3(m.after[0]-m.before[0],0,m.after[1]-m.before[1]);b.Body.position=b.transform.position;
   }
   if(bodies.Count!=plan.roots||instances.Select(i=>i.sourceGuid).Distinct().Count()!=sourceCount)throw new InvalidOperationException("Coverage/count mismatch.");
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
