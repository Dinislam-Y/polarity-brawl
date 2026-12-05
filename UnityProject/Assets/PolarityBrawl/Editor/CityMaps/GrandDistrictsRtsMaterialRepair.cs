using System;using System.IO;using System.Linq;using UnityEditor;using UnityEditor.SceneManagement;using UnityEngine;using UnityEngine.SceneManagement;using PolarityBrawl.Runtime.CityMaps;
namespace PolarityBrawl.Editor.CityMaps {
 public static class GrandDistrictsRtsMaterialRepair {
  public static object Repair(string file){
   var allowed=new[]{"Barrel","Crate","Houses_FirstAge_2_Level1","Houses_SecondAge_1_Level1","Houses_SecondAge_2_Level1","Market_FirstAge_Level1"};
   if(!allowed.Contains(file))throw new ArgumentException("Unapproved repair source.");
   var scene=SceneManager.GetActiveScene();if(EditorApplication.isPlaying||scene.isDirty||scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)throw new InvalidOperationException("Saved Grand Districts required.");
   const string folder="Assets/FourthMapMaterialProbe_20260914";
   if(!AssetDatabase.IsValidFolder(folder))AssetDatabase.CreateFolder("Assets","FourthMapMaterialProbe_20260914");
   var source="Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/"+file+".fbx";var copy=folder+"/"+file+".fbx";
   if(AssetDatabase.LoadMainAssetAtPath(copy)==null&&!AssetDatabase.CopyAsset(source,copy))throw new IOException("Probe copy failed.");
   var importer=(ModelImporter)AssetImporter.GetAtPath(copy);importer.materialImportMode=ModelImporterMaterialImportMode.ImportViaMaterialDescription;importer.SaveAndReimport();
   var originals=AssetDatabase.LoadAssetAtPath<GameObject>(source).GetComponentsInChildren<Renderer>(true);
   var recovered=AssetDatabase.LoadAssetAtPath<GameObject>(copy).GetComponentsInChildren<Renderer>(true);
   if(originals.Length!=recovered.Length)throw new InvalidOperationException("Renderer structure changed.");
   var guid=AssetDatabase.AssetPathToGUID(source);var saved=new Material[recovered.Length][];
   for(int ri=0;ri<recovered.Length;ri++){
    var a=originals[ri];var b=recovered[ri];if(a.name!=b.name||a.sharedMaterials.Length!=b.sharedMaterials.Length)throw new InvalidOperationException("Material-slot structure changed.");
    saved[ri]=new Material[b.sharedMaterials.Length];
    for(int mi=0;mi<b.sharedMaterials.Length;mi++){
     var native=b.sharedMaterials[mi];if(native==null||AssetDatabase.GetAssetPath(native).StartsWith("Packages/",StringComparison.Ordinal))throw new InvalidOperationException("Source material was not recovered.");
     var path=GrandDistrictsAuthoringPrimitives.AssetRoot+"/Materials/RecoveredSource_"+guid+"_"+ri+"_"+mi+".mat";
     var mat=AssetDatabase.LoadAssetAtPath<Material>(path);if(mat==null){mat=new Material(native);AssetDatabase.CreateAsset(mat,path);}else mat.CopyPropertiesFromMaterial(native);
     EditorUtility.SetDirty(mat);saved[ri][mi]=mat;
    }
   }
   int count=0;var layout=UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
   foreach(var instance in layout.Instances.Where(i=>i.sourceGuid==guid)){
    var renderers=instance.body.GetComponentsInChildren<Renderer>(true);if(renderers.Length!=saved.Length)throw new InvalidOperationException("Instance structure differs.");
    for(int ri=0;ri<renderers.Length;ri++)renderers[ri].sharedMaterials=saved[ri];count++;
   }
   AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Save failed.");
   return new{source=file,instances=count,materialSlots=saved.Sum(a=>a.Length)};
  }
 }
}
