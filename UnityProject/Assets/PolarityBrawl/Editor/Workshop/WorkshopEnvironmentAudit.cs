using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopEnvironmentAudit
    {
        public static void Run()
        {
            string folder = "Assets/PolarityBrawl/Editor/Workshop/AuditTransient";
            WorkshopPaths.EnsureFolder(folder);
            string path = folder + "/Probe.unity";
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.name = "Draft material"; material.color = Color.green;
                go.GetComponent<Renderer>().sharedMaterial = material;
                var mesh = Object.Instantiate(go.GetComponent<MeshFilter>().sharedMesh);
                mesh.name = "Draft mesh"; go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var author = go.AddComponent<PolarityBrawl.Authoring.CollectibleAuthoring>();
                author.definition = ScriptableObject.CreateInstance<PolarityBrawl.Authoring.CollectibleDefinitionAsset>();
                author.definition.name = "Draft definition"; author.definition.mass = 17;
                bool saved = EditorSceneManager.SaveScene(scene, path);
                Debug.Log("AUDIT transient save=" + saved + " bytes=" + new FileInfo(path).Length);
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                go = scene.GetRootGameObjects()[0];
                Debug.Log("AUDIT transient roundtrip mesh=" + (go.GetComponent<MeshFilter>().sharedMesh != null) +
                    " material=" + (go.GetComponent<Renderer>().sharedMaterial != null) +
                    " definition=" + (go.GetComponent<PolarityBrawl.Authoring.CollectibleAuthoring>().definition != null));
                File.Copy(path, Path.Combine(WorkshopPaths.EvidenceRoot, "transient-scene-audit.unity.txt"), true);
                EditorSceneManager.OpenScene(WorkshopWorld.BaseScene);
                scene = SceneManager.GetActiveScene();
                foreach (var root in scene.GetRootGameObjects())
                {
                    Debug.Log("AUDIT ROOT " + root.name + " components=" + string.Join(",", root.GetComponents<Component>().Where(c=>c!=null).Select(c=>c.GetType().Name)));
                    foreach (Transform child in root.transform)
                        Debug.Log("AUDIT CHILD " + root.name + "/" + child.name + " children=" + child.childCount +
                            " bodies=" + child.GetComponentsInChildren<RuntimeCollectibleBody>(true).Length +
                            " components=" + string.Join(",",child.GetComponents<Component>().Where(c=>c!=null).Select(c=>c.GetType().Name)));
                }
                var agents = WorkshopWorld.InScene<LivingTrafficAgent>(scene);
                Debug.Log("AUDIT agents vehicles=" + agents.Count(a=>a.Role==LivingTrafficRole.Vehicle) + " humans=" + agents.Count(a=>a.Role==LivingTrafficRole.Person));
                foreach(var a in agents.Where(a=>a.Role==LivingTrafficRole.Person).Take(3))
                    Debug.Log("AUDIT PERSON " + a.name + " path=" + PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(a) +
                        " skin=" + a.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length + " animator=" + a.GetComponentsInChildren<Animator>(true).Length);
                foreach(var guid in AssetDatabase.FindAssets("t:Prefab", new[]{"Assets"}))
                {
                    var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    if(assetPath.IndexOf("animal",StringComparison.OrdinalIgnoreCase)<0 &&
                        assetPath.IndexOf("dog",StringComparison.OrdinalIgnoreCase)<0 &&
                        assetPath.IndexOf("cat",StringComparison.OrdinalIgnoreCase)<0 &&
                        assetPath.IndexOf("human",StringComparison.OrdinalIgnoreCase)<0) continue;
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    Debug.Log("AUDIT RIG " + assetPath + " skin=" + prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length +
                        " animator=" + prefab.GetComponentsInChildren<Animator>(true).Length + " childNodes=" + prefab.GetComponentsInChildren<Transform>(true).Length);
                }
            }
            catch(Exception e) { Debug.LogError("AUDIT FAILED " + e); EditorApplication.Exit(1); return; }
            finally { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); AssetDatabase.DeleteAsset(folder); }
            Debug.Log("WORKSHOP_ENVIRONMENT_AUDIT_COMPLETE");
            EditorApplication.Exit(0);
        }
    }
}
