using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    // Read-only diagnostics for native editor input; never modifies selection, controls or game state.
    [InitializeOnLoad] public static class WorkshopNativeInputAudit
    {
        public static bool Enabled;
        public static Vector2 SceneInputOrigin;
        public static int SceneViewId;
        public static readonly List<string> Events=new();
        static WorkshopNativeInputAudit(){SceneView.duringSceneGui+=Observe;}
        static void Observe(SceneView view)
        {
            var e=Event.current;
            if(Enabled&&e!=null&&e.type!=EventType.Repaint&&e.type!=EventType.Layout)
            {SceneInputOrigin=GUIUtility.GUIToScreenPoint(Vector2.zero);SceneViewId=view.GetInstanceID();}
            if(!Enabled||e==null||Events.Count>=80||e.type==EventType.Layout||e.type==EventType.Repaint||e.type==EventType.MouseMove)return;
            string value=DateTime.UtcNow.ToString("O")+" view="+view.titleContent.text+" type="+e.type+" raw="+e.rawType+
                " local="+e.mousePosition+" screen="+GUIUtility.GUIToScreenPoint(e.mousePosition)+" delta="+e.delta+
                " hot="+GUIUtility.hotControl+" nearest="+HandleUtility.nearestControl;
            Events.Add(value);Debug.Log("WORKSHOP_NATIVE_INPUT "+value);
        }
    }
}
