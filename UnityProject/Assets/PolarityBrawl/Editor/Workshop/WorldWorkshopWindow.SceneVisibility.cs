using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        readonly List<(GameObject target,bool hidden,bool picking)> priorVisibility=new();
        int visibilityScene;
        void WorkspaceSceneClosing(Scene scene,bool removingScene)
        {if(scene.handle==visibilityScene)RestoreWorkspaceVisibility();}
        void RefreshWorkspaceVisibility()
        {
            var scene=SceneManager.GetActiveScene();if(!scene.IsValid()||visibilityScene==scene.handle&&priorVisibility.Any(p=>p.target!=null))return;
            RestoreWorkspaceVisibility();visibilityScene=scene.handle;
            var visibility=SceneVisibilityManager.instance;
            foreach(var bindings in WorkshopWorld.InScene<PolarityBrawl.Runtime.ArenaSceneBindings>(scene))
            {
                if(bindings.canvas==null)continue;
                foreach(var transform in bindings.canvas.GetComponentsInChildren<Transform>(true))
                {
                    var go=transform.gameObject;priorVisibility.Add((go,visibility.IsHidden(go,false),visibility.IsPickingDisabled(go,false)));
                }
                visibility.Hide(bindings.canvas.gameObject,true);visibility.DisablePicking(bindings.canvas.gameObject,true);
            }
        }
        void RestoreWorkspaceVisibility()
        {
            var visibility=SceneVisibilityManager.instance;
            foreach(var state in priorVisibility)if(state.target!=null)
            {
                if(state.hidden)visibility.Hide(state.target,false);else visibility.Show(state.target,false);
                if(state.picking)visibility.DisablePicking(state.target,false);else visibility.EnablePicking(state.target,false);
            }
            priorVisibility.Clear();visibilityScene=0;
        }
    }
}
