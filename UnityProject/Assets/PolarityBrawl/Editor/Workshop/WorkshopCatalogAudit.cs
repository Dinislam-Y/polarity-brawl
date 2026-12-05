using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopRigRecord
    {public string name,path,category,rig,workflow;public int skinnedMeshes,bones,animators;public bool physical;}
    [Serializable] public sealed class WorkshopRigAudit
    {public string unity,utc;public int prefabs;public List<WorkshopRigRecord> entries=new();}
    public static class WorkshopCatalogAudit
    {
        public static void Run()
        {
            var report=new WorkshopRigAudit{unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O")};
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab",new[]{"Assets"}))
            {
                string path=AssetDatabase.GUIDToAssetPath(guid);if(path.Contains("/Editor/"))continue;
                report.prefabs++;string lower=path.ToLowerInvariant();
                if(!lower.Contains("animal")&&!lower.Contains("human")&&!lower.Contains("person")&&!lower.Contains("male01")&&!lower.Contains("horse")&&!lower.Contains("/people/"))continue;
                var root=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(root!=null)Record(root,path,lower.Contains("animal")||lower.Contains("horse")?"Животные":"Люди");
            }
            EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
            foreach(var actor in WorkshopWorld.InScene<LivingTrafficAgent>(SceneManager.GetActiveScene()).Where(a=>a.Role==LivingTrafficRole.Person))Record(actor.gameObject,WorkshopWorld.BaseScene+"::"+actor.StableInstanceId,"Люди — игровые экземпляры");
            void Record(GameObject root,string path,string category)
            {
                var skins=root.GetComponentsInChildren<SkinnedMeshRenderer>(true);var animators=root.GetComponentsInChildren<Animator>(true);
                int bones=skins.SelectMany(s=>s.bones).Where(b=>b!=null).Distinct().Count();
                string rig=bones>0?animators.Any(a=>a.avatar!=null&&a.avatar.isHuman)?"Humanoid + Avatar":"Existing bone hierarchy / custom motor":"Static mesh / transform nodes (no skeleton)";
                report.entries.Add(new WorkshopRigRecord{name=root.name,path=path,category=category,skinnedMeshes=skins.Length,bones=bones,animators=animators.Length,
                    physical=root.GetComponent<RuntimeCollectibleBody>()!=null,rig=rig,workflow=bones>0?"Кости, ключи, отдельный .anim; Humanoid-клип требует совместимого существующего Avatar":"Размещение и физика; анимация доступных дочерних узлов. Кости и веса у статической модели не выдумываются."});
            }
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/rig-inventory.json"),JsonUtility.ToJson(report,true));
            Debug.Log("WORKSHOP_RIG_AUDIT prefabs="+report.prefabs+" livingRecords="+report.entries.Count+" rigged="+report.entries.Count(e=>e.bones>0));
            if(Application.isBatchMode)EditorApplication.Exit(0);
        }
    }
}
