using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace PolarityBrawl.Editor.CityMaps
{
    public static class StadiumColliderShapeAudit
    {
        public static List<int[]> Islands(Mesh mesh)
        {
            var vertices = mesh.vertices; var triangles = mesh.triangles;
            var parent = Enumerable.Range(0, vertices.Length).ToArray();
            int Root(int i) { while(parent[i]!=i) { parent[i]=parent[parent[i]]; i=parent[i]; } return i; }
            void Join(int a,int b) { parent[Root(a)]=Root(b); }
            var weld = new Dictionary<Vector3Int,int>();
            for(var i=0;i<vertices.Length;i++)
            {
                var key=Vector3Int.RoundToInt(vertices[i]*10000f);
                if(weld.TryGetValue(key,out var other)) Join(i,other); else weld.Add(key,i);
            }
            for(var i=0;i<triangles.Length;i+=3) { Join(triangles[i],triangles[i+1]); Join(triangles[i],triangles[i+2]); }
            var groups=new Dictionary<int,List<int>>();
            foreach(var i in triangles) { var root=Root(i); if(!groups.TryGetValue(root,out var group))groups.Add(root,group=new List<int>()); group.Add(i); }
            return groups.Values.Select(x=>x.ToArray()).ToList();
        }
        public static void Inspect()
        {
            EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            var lines=new List<string>();
            foreach(var body in UnityEngine.Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsSortMode.None)
                .Where(b=>b.IsIndependentStadiumSection).OrderBy(b=>b.StableInstanceId))
            {
                var mesh=body.GetComponent<MeshFilter>().sharedMesh; var vertices=mesh.vertices;
                var islands=Islands(mesh);
                lines.Add(body.StableInstanceId+" islands="+islands.Count);
                for(var i=0;i<islands.Count;i++)
                {
                    var bounds=new Bounds(vertices[islands[i][0]],Vector3.zero);
                    foreach(var v in islands[i])bounds.Encapsulate(vertices[v]);
                    lines.Add($"  {i} triangles={islands[i].Length/3} bounds={bounds}");
                }
            }
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../docs/tasks/stadium-qa-fixes/evidence/shape-audit.txt"));
            File.WriteAllLines(path,lines); Debug.Log("STADIUM_SHAPE_AUDIT "+path);
        }
    }
}
