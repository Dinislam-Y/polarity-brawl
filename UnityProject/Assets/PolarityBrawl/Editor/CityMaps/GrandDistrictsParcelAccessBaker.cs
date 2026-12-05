using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    // Static pedestrian paving. It cannot change collision, rewards or recovery.
    public static class GrandDistrictsParcelAccessBaker
    {
        [Serializable] private sealed class Quad { public float x,z,width,depth; public string section,target; }
        [Serializable] private sealed class Plan { public Quad[] quads; }
        private sealed class AsphaltTriangle
        {
            private readonly Vector2 a,b,c;
            public AsphaltTriangle(Vector3 a,Vector3 b,Vector3 c)
            {this.a=new Vector2(a.x,a.z);this.b=new Vector2(b.x,b.z);this.c=new Vector2(c.x,c.z);}
            public bool Intersects(Quad q)
            {
                bool Separated(Vector2 axis)
                {
                    var center=Vector2.Dot(new Vector2(q.x,q.z),axis);
                    var radius=(q.width*Mathf.Abs(axis.x)+q.depth*Mathf.Abs(axis.y))*.5f;
                    var pa=Vector2.Dot(a,axis);var pb=Vector2.Dot(b,axis);var pc=Vector2.Dot(c,axis);
                    const float epsilon=.00001f;
                    return Mathf.Max(pa,Mathf.Max(pb,pc))<=center-radius+epsilon ||
                           Mathf.Min(pa,Mathf.Min(pb,pc))>=center+radius-epsilon;
                }
                var ab=b-a;var bc=c-b;var ca=a-c;
                return !Separated(Vector2.right)&&!Separated(Vector2.up)&&
                       !Separated(new Vector2(-ab.y,ab.x))&&!Separated(new Vector2(-bc.y,bc.x))&&
                       !Separated(new Vector2(-ca.y,ca.x));
            }
        }
        public static object Bake(string path)
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts scene in Edit Mode required.");
            var plan=JsonUtility.FromJson<Plan>(File.ReadAllText(path));
            if(plan?.quads==null || plan.quads.Length==0)throw new InvalidOperationException("Empty access plan.");
            var transforms=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).ToArray();
            var root=transforms.Single(t=>t.name=="PermanentSurfaces");
            var curvedAsphalt=new List<AsphaltTriangle>();
            foreach(var curveFilter in root.GetComponentsInChildren<MeshFilter>().Where(f=>f.name=="ArterialCornerFillets" || (f.name=="RoadSurface" && f.sharedMesh!=null && f.sharedMesh.vertexCount>4)))
            {
                if(curveFilter.sharedMesh==null)throw new InvalidOperationException("Curved asphalt mesh missing.");
                var v=curveFilter.sharedMesh.vertices.Select(curveFilter.transform.TransformPoint).ToArray();
                var curveIndices=curveFilter.sharedMesh.triangles;
                for(int i=0;i<curveIndices.Length;i+=3)curvedAsphalt.Add(new AsphaltTriangle(v[curveIndices[i]],v[curveIndices[i+1]],v[curveIndices[i+2]]));
            }
            var roads=root.GetComponentsInChildren<Renderer>().Where(r=>r.name=="RoadSurface" && r.GetComponent<MeshFilter>().sharedMesh.vertexCount==4).Select(r=>r.bounds).ToArray();
            var layout=transforms.Select(t=>t.GetComponent<GrandDistrictsWorldLayout>()).Single(t=>t!=null);
            var bodies=layout.Instances.Select(i=>i.body).ToArray();
            var ids=bodies.Select(b=>b.StableInstanceId).ToHashSet();
            var measured=bodies.Select(b=>new {id=b.StableInstanceId,bounds=b.VisibleWorldBounds}).ToArray();
            var sections=transforms.Where(t=>t.GetComponent<ArenaMicroScene>()!=null).Select(t=>t.name).ToHashSet();
            var material=AssetDatabase.LoadAssetAtPath<Material>(P.AssetRoot+"/Materials/Sidewalk.mat");
            if(material==null)throw new InvalidOperationException("Existing sidewalk material missing.");
            bool Overlaps(Quad q,Bounds b,float margin)=>Mathf.Abs(q.x-b.center.x)<(q.width+b.size.x)/2+margin && Mathf.Abs(q.z-b.center.z)<(q.depth+b.size.z)/2+margin;
            foreach(var q in plan.quads)
            {
                if(!float.IsFinite(q.x)||!float.IsFinite(q.z)||!float.IsFinite(q.width)||!float.IsFinite(q.depth)||q.width<=0||q.depth<=0||!sections.Contains(q.section))
                    throw new InvalidOperationException("Invalid paving rectangle.");
                if(!string.IsNullOrEmpty(q.target)&&!ids.Contains(q.target))throw new InvalidOperationException("Stale target "+q.target);
                if(curvedAsphalt.Any(t=>t.Intersects(q)))throw new InvalidOperationException("Paving intersects curved carriageway.");
                if(roads.Any(b=>Overlaps(q,b,0)))throw new InvalidOperationException("Paving intersects carriageway.");
                if(measured.Any(b=>b.id!=q.target&&Overlaps(q,b.bounds,0)))throw new InvalidOperationException("Paving intersects another object.");
            }
            var vertices=new List<Vector3>();var triangles=new List<int>();
            foreach(var q in plan.quads)
            {
                int i=vertices.Count;float x=q.width/2,z=q.depth/2;
                vertices.Add(new Vector3(q.x-x,.143f,q.z-z));vertices.Add(new Vector3(q.x-x,.143f,q.z+z));
                vertices.Add(new Vector3(q.x+x,.143f,q.z+z));vertices.Add(new Vector3(q.x+x,.143f,q.z-z));
                triangles.AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
            }
            var asset=P.AssetRoot+"/ParcelAccess.asset";var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(asset);
            if(mesh==null){mesh=new Mesh();AssetDatabase.CreateAsset(mesh,asset);}
            mesh.Clear();mesh.name="GrandDistrictsParcelAccess";mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
            var holder=root.Find("ParcelAccess_VisualOnly");
            if(holder==null){holder=new GameObject("ParcelAccess_VisualOnly").transform;holder.SetParent(root,false);}
            var filter=holder.GetComponent<MeshFilter>();if(filter==null)filter=holder.gameObject.AddComponent<MeshFilter>();
            var renderer=holder.GetComponent<MeshRenderer>();if(renderer==null)renderer=holder.gameObject.AddComponent<MeshRenderer>();
            filter.sharedMesh=mesh;renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
            return new {quads=plan.quads.Length,vertices=vertices.Count,renderers=1,colliders=holder.GetComponentsInChildren<Collider>().Length,unchangedBodies=bodies.Length};
        }
    }
}
