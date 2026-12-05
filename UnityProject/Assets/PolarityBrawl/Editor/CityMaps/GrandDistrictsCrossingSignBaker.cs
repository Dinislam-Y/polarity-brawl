using System;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P=PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;
namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsCrossingSignBaker
    {
        private const string Source="6c862cab8ca035a448da05df5868553a";
        public static object Bake()
        {
            var scene=SceneManager.GetActiveScene();
            if(EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth map in Edit Mode required.");
            var roots=scene.GetRootGameObjects();
            var layout=roots.SelectMany(r=>r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            var binding=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var section=roots.SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true)).Single(s=>s.ClusterId=="gd-railway");
            var bodies=binding.collectibleBodies.ToList();var instances=layout.Instances.ToList();
            var present=bodies.Count(b=>b.StableInstanceId.StartsWith("gd-crossing-stop-",StringComparison.Ordinal));
            if(present==8)return new{saved=true,alreadyPresent=true};
            if(present!=0)throw new InvalidOperationException("Partial crossing sign authoring.");
            var source=instances.Single(i=>i.sourceGuid==Source).body;
            var path=AssetDatabase.GUIDToAssetPath(Source);P.HelperInitializeFolders();
            var index=0;
            for(var axis=0;axis<2;axis++)foreach(var arm in new[]{-1,1})foreach(var approach in new[]{-1,1})
            {
                var roadCentre=arm*139.2f;
                // Eight stop faces sit beside the four road/rail crossings, clear
                // of the complete sidewalk and physical vehicle swept corridor.
                var position=axis==0?new Vector2(roadCentre+approach*16f,approach*31f):
                    new Vector2(approach*31f,roadCentre-approach*16f);
                var outward=axis==0?new Vector3(0,0,approach):new Vector3(approach,0,0);
                var body=P.CreateBody(scene,section.transform,"gd-crossing-stop-"+index++,path,position,
                    Quaternion.LookRotation(outward).eulerAngles.y,source.Collectible.definition.value,binding.supportCollider.sharedMaterial,1);
                bodies.Add(body);instances.Add(new GrandDistrictsWorldLayout.Instance{sourceGuid=Source,district="railway",colorVariant="crossing-warning",body=body});
            }
            section.Configure(section.ClusterId,section.Story,section.SurfacePatch,bodies.Where(b=>b.transform.IsChildOf(section.transform)));
            binding.collectibleBodies=bodies;
            layout.Configure(layout.SourceManifestSha256,layout.SpawnAnchors.ToArray(),instances.ToArray(),layout.PortalAnchors.ToArray());
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            var result=GrandDistrictsTrafficBaker.Bake();
            return new{saved=true,signs=8,traffic=result};
        }
    }
}
