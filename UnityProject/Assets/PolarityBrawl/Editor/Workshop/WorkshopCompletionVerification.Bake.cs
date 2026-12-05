using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Authoring;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopCompletionVerification
    {
        static void RunBakeProtectionCheck()
        {
            Test("Real production baker skips a saved Manual profile on an isolated owned prefab",()=>{
                Fresh("BakeProtection");var cube=Cube("Verification_Bake",Vector3.zero);string path=folder+"/ManualBake.prefab";
                using(var resources=new WorkshopAssetPromotion(cube)){PrefabUtility.SaveAsPrefabAsset(cube,path);resources.Commit();}
                var baker=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("PolarityBrawl.Editor.CollectibleCaptureProfileBaker")).First(t=>t!=null);
                var contractType=baker.GetNestedType("ProfileContract",BindingFlags.NonPublic);
                var shapeType=baker.GetNestedType("ProfileShape",BindingFlags.NonPublic);
                var contract=Activator.CreateInstance(contractType,new object[]{path,3,.1f,Enum.ToObject(shapeType,0),null});
                var bake=baker.GetMethod("Bake",BindingFlags.NonPublic|BindingFlags.Static);bake.Invoke(null,new[]{contract});
                var saved=PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Require(saved.GetComponentsInChildren<Collider>(true).Length==3,"Real baker did not generate three bands");
                    var author=saved.GetComponent<WorkshopObjectAuthoring>();author.manualColliders=true;
                    saved.GetComponentsInChildren<BoxCollider>(true)[0].size=Vector3.one*.21f;
                    PrefabUtility.SaveAsPrefabAsset(saved,path);
                }
                finally{PrefabUtility.UnloadPrefabContents(saved);}
                string hash=WorkshopPaths.FileHash(path);bake.Invoke(null,new[]{contract});
                Require(WorkshopPaths.FileHash(path)==hash,"Manual source changed on rebake");
                Require(AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<WorkshopObjectAuthoring>().manualColliders,"Manual ownership lost");
            });
        }
    }
}
