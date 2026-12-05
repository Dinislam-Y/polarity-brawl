using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;
namespace PolarityBrawl.Editor.CityMaps
{
 public static class GrandDistrictsRailDetailBaker
 {
  public static object Bake()
  {
   var scene=SceneManager.GetActiveScene();
   if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var root=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="PermanentSurfaces");
   var roads=root.GetComponentsInChildren<Renderer>().Where(r=>r.name=="RoadSurface").Select(r=>r.bounds).ToArray();
   var vertices=new List<Vector3>();var triangles=new List<int>();
   foreach(bool alongX in new[]{true,false})foreach(float offset in new[]{-4f,4f})
   for(int step=-260;step<=260;step++)
   {
    float a=step*1.2f;float x=alongX?a:offset,z=alongX?offset:a;
    // Leave a flat road crossing and clear the central rail junction.
    if(Mathf.Abs(a)<8||roads.Any(b=>x>=b.min.x-.4f&&x<=b.max.x+.4f&&z>=b.min.z-.4f&&z<=b.max.z+.4f))continue;
    float hx=alongX?.17f:1.35f,hz=alongX?1.35f:.17f;int i=vertices.Count;
    vertices.Add(new Vector3(x-hx,.165f,z-hz));vertices.Add(new Vector3(x-hx,.165f,z+hz));
    vertices.Add(new Vector3(x+hx,.165f,z+hz));vertices.Add(new Vector3(x+hx,.165f,z-hz));
    triangles.AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
   }
   var path=P.AssetRoot+"/RailSleepers.asset";var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
   if(mesh==null){mesh=new Mesh();AssetDatabase.CreateAsset(mesh,path);}
   mesh.Clear();mesh.name="GrandDistrictsRailSleepers";mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
   var holder=root.Find("RailSleepers_VisualOnly");if(holder==null)holder=P.Child(root,"RailSleepers_VisualOnly");
   var filter=holder.GetComponent<MeshFilter>();if(filter==null)filter=holder.gameObject.AddComponent<MeshFilter>();filter.sharedMesh=mesh;
   var renderer=holder.GetComponent<MeshRenderer>();if(renderer==null)renderer=holder.gameObject.AddComponent<MeshRenderer>();
   renderer.sharedMaterial=P.SurfaceMaterial("RailSleeper",new Color32(75,55,38,255));renderer.shadowCastingMode=ShadowCastingMode.Off;
   AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
   return new {sleepers=vertices.Count/4,tracks=4,renderers=1,colliders=0};
  }
 }
}
