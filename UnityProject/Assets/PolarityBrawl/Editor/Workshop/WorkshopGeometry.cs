using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopGeometry
    {
        public static CaptureGeometryLibrary.Entry ReadMesh(Mesh mesh)
        {
            using var dataSet=MeshUtility.AcquireReadOnlyMeshData(mesh);
            var data=dataSet[0];
            using var vertices=new NativeArray<Vector3>(data.vertexCount,Allocator.Temp);
            data.GetVertices(vertices);var triangles=new List<int>();
            for(int s=0;s<data.subMeshCount;s++)
            {
                var sub=data.GetSubMesh(s);if(sub.topology!=MeshTopology.Triangles)continue;
                using var indices=new NativeArray<int>(sub.indexCount,Allocator.Temp);
                data.GetIndices(indices,s,true);triangles.AddRange(indices.ToArray());
            }
            return new CaptureGeometryLibrary.Entry {source=mesh,vertices=vertices.ToArray(),triangles=triangles.ToArray()};
        }
        public static List<Vector3> VisualVertices(GameObject root,bool world=false)
        {
            var result=new List<Vector3>();var inverse=world?Matrix4x4.identity:root.transform.worldToLocalMatrix;
            foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer=filter.GetComponent<Renderer>();
                if(filter.sharedMesh==null||renderer==null||!renderer.enabled)continue;
                var matrix=inverse*filter.transform.localToWorldMatrix;
                foreach(var v in ReadMesh(filter.sharedMesh).vertices)result.Add(matrix.MultiplyPoint3x4(v));
            }
            foreach(var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if(skin.sharedMesh==null||!skin.enabled)continue;
                var baked=new Mesh();
                try
                {
                    skin.BakeMesh(baked);var matrix=inverse*skin.transform.localToWorldMatrix;
                    foreach(var v in baked.vertices)result.Add(matrix.MultiplyPoint3x4(v));
                }
                finally{UnityEngine.Object.DestroyImmediate(baked);}
            }
            return result;
        }
        public static Bounds Bounds(IEnumerable<Vector3> points)
        {
            bool any=false;var b=new Bounds();
            foreach(var p in points)
            {
                if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z))throw new InvalidOperationException("Невалидная геометрия.");
                if(any)b.Encapsulate(p);else{b=new Bounds(p,Vector3.zero);any=true;}
            }
            if(!any)throw new InvalidOperationException("У объекта нет доступной геометрии.");return b;
        }
        public static Bounds WorldBounds(GameObject root)
        {
            var renderers=root.GetComponentsInChildren<Renderer>(true).Where(r=>r.enabled && !(r is ParticleSystemRenderer)).ToArray();
            if(renderers.Length==0)return new Bounds(root.transform.position,Vector3.one);
            var b=renderers[0].bounds;foreach(var renderer in renderers.Skip(1))b.Encapsulate(renderer.bounds);return b;
        }
        public static void EnsureCaptureLibrary(IEnumerable<RuntimeCollectibleBody> bodies,string assetPath=null) => RefreshCaptureLibrary(bodies,assetPath);
        public static bool HasShearOrInvalidScale(Transform t)
        {
            try{PolarityBrawl.Authoring.WorkshopScaleMath.OrthogonalWorldScale(t);return false;}catch{return true;}
        }
    }
}
