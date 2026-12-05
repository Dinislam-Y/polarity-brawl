using System;using System.Linq;using PolarityBrawl.Runtime.CityMaps;using UnityEditor;using UnityEditor.SceneManagement;using UnityEngine;using UnityEngine.SceneManagement;
namespace PolarityBrawl.Editor.CityMaps {
 public static class GrandDistrictsNatureMaterialRepair {
  public static object Bake(){
   var scene=SceneManager.GetActiveScene();if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
   var layout=UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();int bodies=0,renderers=0;
   foreach(var instance in layout.Instances.Where(i=>AssetDatabase.GUIDToAssetPath(i.sourceGuid).StartsWith("Assets/PolarityBrawl/Art/ThirdParty/JustCreateNature/Original/",StringComparison.Ordinal))){
    bodies++;foreach(var renderer in instance.body.GetComponentsInChildren<Renderer>(true)){renderer.sharedMaterials=renderer.sharedMaterials.Select(GrandDistrictsAuthoringPrimitives.AdaptMaterial).ToArray();renderers++;}
   }
   AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");return new{bodies,renderers};
  }
 }
}
