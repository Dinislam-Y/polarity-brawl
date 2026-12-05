using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsStartPlacementBaker
    {
        private static readonly Collider[] Hits=new Collider[128];
        public static object Bake()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth map in Edit Mode required.");
            var roots=scene.GetRootGameObjects();
            var layout=roots.SelectMany(r=>r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            var binding=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var starts=binding.collectibleBodies.Where(b=>b.StableInstanceId.StartsWith("gd-start-",StringComparison.Ordinal)).ToDictionary(b=>b.StableInstanceId);
            if(starts.Count!=400)throw new InvalidOperationException("Fifty eight-item start groups required.");
            var planned=new List<Vector3>();
            var moves=new Dictionary<RuntimeCollectibleBody,Vector3>();
            var offsets=new List<Vector2>();
            for(var x=-72;x<=72;x+=2)for(var z=-72;z<=72;z+=2)
                if(x*x+z*z<=72*72)offsets.Add(new Vector2(x,z));
            offsets=offsets.OrderBy(p=>p.sqrMagnitude).ThenBy(p=>p.x).ThenBy(p=>p.y).ToList();
            Physics.SyncTransforms();
            for(var i=0;i<50;i++)
            {
                var original=layout.SpawnAnchors[i];var found=false;
                foreach(var offset in offsets)
                {
                    var candidate=original+new Vector3(offset.x,0,offset.y);
                    if(Mathf.Sign(candidate.x)!=Mathf.Sign(original.x)||Mathf.Sign(candidate.z)!=Mathf.Sign(original.z))continue;
                    if(planned.Any(p=>(new Vector2(p.x-candidate.x,p.z-candidate.z)).sqrMagnitude<16*16))continue;
                    if(!Clear(new Vector3(candidate.x,.95f,candidate.z),new Vector3(.9f,.8f,.9f),binding.supportCollider))continue;
                    var okay=true;
                    for(var corner=0;corner<4&&okay;corner++)for(var ring=0;ring<2&&okay;ring++)
                    {
                        var item=starts[$"gd-start-{i:D2}-{corner}-{ring}"];
                        var position=Target(candidate,corner,ring,item.transform.position.y);
                        var size=item.Collectible.definition.normalizedDimensions;
                        okay=Clear(position+Vector3.up*(size.y*.5f),size*.5f+new Vector3(.2f,.02f,.2f),binding.supportCollider);
                    }
                    if(!okay)continue;
                    planned.Add(candidate);
                    for(var corner=0;corner<4;corner++)for(var ring=0;ring<2;ring++)
                    {
                        var item=starts[$"gd-start-{i:D2}-{corner}-{ring}"];
                        moves.Add(item,Target(candidate,corner,ring,item.transform.position.y));
                    }
                    found=true;break;
                }
                if(!found)throw new InvalidOperationException("No unobstructed roadside start pocket for anchor "+i+". Scene remains unchanged.");
            }
            foreach(var move in moves){move.Key.transform.position=move.Value;move.Key.Body.position=move.Value;}
            var session=new SerializedObject(binding.session);session.FindProperty("spawnXZ").vector2Value=new Vector2(planned[0].x,planned[0].z);session.ApplyModifiedPropertiesWithoutUndo();
            binding.aperture.position=planned[0];
            if(binding.aperture.TryGetComponent<Rigidbody>(out var aperture))aperture.position=planned[0];
            layout.Configure(layout.SourceManifestSha256,planned.ToArray(),layout.Instances.ToArray(),layout.PortalAnchors.ToArray());
            Physics.SyncTransforms();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            var traffic=GrandDistrictsTrafficBaker.Bake();
            return new{saved=true,anchors=50,starters=400,traffic};
        }
        private static Vector3 Target(Vector3 anchor,int corner,int ring,float y)
        {
            var distance=3+ring*2;
            return new Vector3(anchor.x+((corner&1)==0?-distance:distance),y,anchor.z+((corner&2)==0?-distance:distance));
        }
        private static bool Clear(Vector3 centre,Vector3 extents,Collider ground)
        {
            if(Mathf.Abs(centre.x)+extents.x>316 || Mathf.Abs(centre.z)+extents.z>316)return false;
            if(Mathf.Abs(centre.x)<14+extents.x || Mathf.Abs(centre.z)<14+extents.z)return false;
            // Complete arterial deck + sidewalk + a one metre safety margin.
            if(Mathf.Abs(Mathf.Abs(centre.x)-139.2f)<15+extents.x || Mathf.Abs(Mathf.Abs(centre.z)-139.2f)<15+extents.z)return false;
            var count=Physics.OverlapBoxNonAlloc(centre,extents,Hits,Quaternion.identity,~0,QueryTriggerInteraction.Ignore);
            if(count==Hits.Length)return false;
            for(var i=0;i<count;i++)
            {
                var collider=Hits[i];if(collider==ground || collider.bounds.max.y<=.14f)continue;
                var body=collider.GetComponentInParent<RuntimeCollectibleBody>();
                if(body!=null && body.StableInstanceId.StartsWith("gd-start-",StringComparison.Ordinal))continue;
                return false;
            }
            return true;
        }
    }
}
