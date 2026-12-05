using System;
using System.IO;
using System.Linq;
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
 public static class GrandDistrictsResidentialFacadeBaker
 {
  [Serializable] private class Orientation {public string id,sourceGuid,sourcePath,section;public float fromYaw,toYaw,x,z;public float[] dimensions;}
  [Serializable] private class Plan {public int rootCount,sourceFamilyCount;public Orientation[] orientations;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.rootCount!=3385||plan.sourceFamilyCount!=618||plan.orientations==null||plan.orientations.Length!=31||plan.orientations.Select(o=>o.id).Distinct().Count()!=31)throw new InvalidOperationException("Expected frozen residential facade plan.");
   var bindings=Object.FindFirstObjectByType<ArenaSceneBindings>();var layout=Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();
   var bodies=bindings.collectibleBodies.ToList();var byId=bodies.ToDictionary(b=>b.StableInstanceId);var instances=layout.Instances.ToList();
   var sections=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s=>s.name);
   if(bodies.Count!=plan.rootCount||instances.Select(i=>i.sourceGuid).Distinct().Count()!=plan.sourceFamilyCount)throw new InvalidOperationException("Stale root/source-family count.");
   foreach(var o in plan.orientations)
   {
    if(!byId.TryGetValue(o.id,out var body)||!sections.TryGetValue(o.section,out var section)||!o.section.StartsWith("gd-residential-",StringComparison.Ordinal)||!o.sourcePath.Contains("/Buildings/",StringComparison.Ordinal)||AssetDatabase.AssetPathToGUID(o.sourcePath)!=o.sourceGuid||instances.Single(i=>i.body==body).sourceGuid!=o.sourceGuid||o.dimensions==null||o.dimensions.Length!=3)throw new InvalidOperationException("Invalid facade identity "+o.id);
    if(!body.transform.IsChildOf(section.transform))throw new InvalidOperationException("Stale facade section "+o.id);
    var before=P.RenderedBounds(body.gameObject);
    if(Vector2.Distance(new Vector2(before.center.x,before.center.z),new Vector2(o.x,o.z))>.02f||Vector3.Distance(before.size,new Vector3(o.dimensions[0],o.dimensions[1],o.dimensions[2]))>.02f||Mathf.Abs(Mathf.DeltaAngle(body.transform.eulerAngles.y,o.fromYaw))>.01f||Mathf.Abs(Mathf.DeltaAngle(o.toYaw,o.fromYaw+180))>.01f)throw new InvalidOperationException("Stale facade pose "+o.id);
   }
   foreach(var o in plan.orientations)
   {
    var body=byId[o.id];var before=P.RenderedBounds(body.gameObject);body.transform.RotateAround(before.center,Vector3.up,o.toYaw-o.fromYaw);var after=P.RenderedBounds(body.gameObject);body.transform.position+=before.center-after.center;
    if(Vector3.Distance(before.size,after.size)>.02f)throw new InvalidOperationException("Orientation changed bounds "+o.id);
   }
   Physics.SyncTransforms();
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));
   bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);
   foreach(var body in bodies){var so=new SerializedObject(body);body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Values.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();EditorSceneManager.MarkSceneDirty(scene);
   if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new{oriented=plan.orientations.Length,roots=bodies.Count,sourceFamilyCount=instances.Select(i=>i.sourceGuid).Distinct().Count()};
  }
 }
}
