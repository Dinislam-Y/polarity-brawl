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
 public static class GrandDistrictsArterialFilletBaker
 {
  [Serializable] private class Move {public string id,sourceGuid,sourcePath,fromSection,section,district;public float[] from,to,dimensions;}
  [Serializable] private class Fillet {public int quadrants;public float centreMagnitude,innerRadius,outerSquareCoordinate;}
  [Serializable] private class Plan {public Move[] moves;public int rootsPreserved,arcSegments;public Fillet fillet;}
  public static object Bake(string path)
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
   if(plan.moves==null||plan.moves.Length!=9||plan.rootsPreserved!=3385||plan.arcSegments!=64||plan.fillet==null||plan.fillet.quadrants!=4||plan.fillet.centreMagnitude!=113.95f||plan.fillet.innerRadius!=16.25f||plan.fillet.outerSquareCoordinate!=130.2f||plan.moves.Select(m=>m.id).Distinct().Count()!=9)throw new InvalidOperationException("Expected frozen SPEC27 arterial fillet plan.");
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
   // Moving road agents already occupy their asphalt routes; check static placement obstacles.
   foreach(var pair in future.Where(p=>byId[p.Key].GetComponent<LivingTrafficAgent>()==null)){var b=pair.Value;float x=Mathf.Abs(b.center.x),z=Mathf.Abs(b.center.z);float minX=Mathf.Max(x-b.extents.x-.99f,113.95f),maxX=Mathf.Min(x+b.extents.x+.99f,130.2f),minZ=Mathf.Max(z-b.extents.z-.99f,113.95f),maxZ=Mathf.Min(z+b.extents.z+.99f,130.2f);if(minX<=maxX&&minZ<=maxZ&&Vector2.Distance(new Vector2(113.95f,113.95f),new Vector2(maxX,maxZ))>16.25f)throw new InvalidOperationException("Static root enters arterial fillet "+pair.Key);}
   var root=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="PermanentSurfaces");if(root.Find("ArterialCornerFillets")!=null)throw new InvalidOperationException("Arterial fillets already exist.");
   var road=roadRenderers.First(r=>r.name=="RoadSurface");if(Mathf.Abs(road.bounds.size.y)>.05f||road.sharedMaterial==null)throw new InvalidOperationException("Expected horizontal material-backed road.");if(AssetDatabase.LoadAssetAtPath<Mesh>(P.AssetRoot+"/ArterialCornerFillets.asset")!=null)throw new InvalidOperationException("Fillet asset already exists.");
   foreach(var m in plan.moves){var b=byId[m.id];b.transform.position+=new Vector3(m.to[0]-m.from[0],0,m.to[1]-m.from[1]);b.Body.position=b.transform.position;b.transform.SetParent(sections[m.section].transform,true);var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   foreach(var s in sections.Values)s.Configure(s.ClusterId,s.Story,s.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(s.transform)));bindings.collectibleBodies=bodies;bindings.session.ConfigureGrandDistrictsGameplay(bodies);Physics.SyncTransforms();
   foreach(var b in bodies){var so=new SerializedObject(b);b.Configure(b.StableInstanceId,CapturePolicy.PhysicalAperture,b.Body,b.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);}
   bindings.session.GetComponent<GrandDistrictsRecovery>().Configure(bindings.session,bodies.Select(b=>new GrandDistrictsRecovery.Slot{body=b,section=sections.Values.Single(s=>b.transform.IsChildOf(s.transform)),authoredVisualBounds=P.RenderedBounds(b.gameObject),requiredSupports=new[]{bindings.supportCollider}}).ToArray(),new[]{bindings.gameplayCamera});
   var verts=new List<Vector3>();var tris=new List<int>();for(int q=0;q<4;q++){int sx=q%2==0?1:-1,sz=q<2?1:-1;int center=verts.Count;verts.Add(new Vector3(sx*130.2f,road.bounds.center.y,sz*130.2f));for(int i=0;i<=64;i++){var t=i*Mathf.PI*.5f/64f;verts.Add(new Vector3(sx*(113.95f+16.25f*Mathf.Cos(t)),road.bounds.center.y,sz*(113.95f+16.25f*Mathf.Sin(t))));}for(int i=0;i<64;i++){int a=center+1+i,c=center+2+i;var e1=verts[a]-verts[center];var e2=verts[c]-verts[center];if(Vector3.Cross(e1,e2).y>=0){tris.Add(center);tris.Add(a);tris.Add(c);}else{tris.Add(center);tris.Add(c);tris.Add(a);}}}
   var mesh=new Mesh{name="ArterialCornerFillets",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(verts.Select(v=>root.InverseTransformPoint(v)).ToList());mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();AssetDatabase.CreateAsset(mesh,P.AssetRoot+"/ArterialCornerFillets.asset");var holder=new GameObject("ArterialCornerFillets");holder.transform.SetParent(root,false);var mf=holder.AddComponent<MeshFilter>();mf.sharedMesh=mesh;var mr=holder.AddComponent<MeshRenderer>();mr.sharedMaterial=road.sharedMaterial;
   Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");return new{moved=9,fillets=4,roots=bodies.Count,families=instances.Select(i=>i.sourceGuid).Distinct().Count(),triangles=tris.Count/3,colliders=0};
  }
 }
}
