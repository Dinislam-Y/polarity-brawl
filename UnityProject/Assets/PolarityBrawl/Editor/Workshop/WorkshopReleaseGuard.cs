using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    public sealed class WorkshopReleaseGuard:IProcessSceneWithReport
    {
        public int callbackOrder=>-1000;
        public void OnProcessScene(Scene scene,BuildReport report)
        {
            if(report==null)return;
            ValidateSceneReferences(scene);
        }
        public static void ValidateSceneReferences(Scene scene)
        {
            if(scene.path.Contains("/Editor/")||scene.path.Contains("/__Tests/")||scene.path.Contains("/Transactions/"))
                throw new BuildFailedException("Editor-only scene in Player: "+scene.path);
            foreach(string dependency in AssetDatabase.GetDependencies(scene.path,true))
                if(IsRejectedDependency(dependency))
                    throw new BuildFailedException("Editor/draft dependency in Player scene: "+dependency);
            foreach(var root in scene.GetRootGameObjects())foreach(var component in root.GetComponentsInChildren<Component>(true))
            {
                if(component==null)throw new BuildFailedException("Missing script in "+scene.path);
                if(component.GetType().Namespace?.StartsWith("PolarityBrawl.Workshop.Editor",StringComparison.Ordinal)==true)
                    throw new BuildFailedException("Workshop UI component in Player scene: "+component.GetType().Name);
            }
        }

        // URP writes an AssetVersion tracking sub-asset into materials
        // (UnityEditor.Rendering.Universal.AssetVersion, a ScriptableObject holding
        // only an int). Its script lives in the package Editor folder, so the
        // dependency scan would otherwise reject every scene that references an
        // upgraded material. Only this exact package path is exempt; project
        // Editor assets and all other package editor scripts stay rejected.
        public static bool IsRejectedDependency(string dependency)
        {
            if(dependency=="Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs")return false;
            return dependency.Contains("/Editor/")||dependency.StartsWith("UserSettings/",StringComparison.Ordinal);
        }
    }
}
