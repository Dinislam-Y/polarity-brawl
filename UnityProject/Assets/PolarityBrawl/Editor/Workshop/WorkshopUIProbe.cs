using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    // Optional, Editor-only UI test telemetry. It measures actual rendered controls, not a parallel interface.
    public static class WorkshopUIProbe
    {
        public static bool Enabled;
        public static Vector3 ScenePoint;
        public static readonly Dictionary<string,Rect> Local=new();
        public static readonly Dictionary<string,Rect> Screen=new();
        public static void Mark(string id,Rect rect)
        {
            if(!Enabled||Event.current.type!=EventType.Repaint)return;
            Local[id]=rect;Screen[id]=new Rect(GUIUtility.GUIToScreenPoint(rect.position),rect.size);
        }
        public static bool Toggle(bool value,string text)
        {bool result=GUILayout.Toggle(value,text);Mark(text,GUILayoutUtility.GetLastRect());return result;}
        public static bool Button(string text,GUIStyle style,params GUILayoutOption[] options)
        {bool result=GUILayout.Button(text,style,options);Mark(text,GUILayoutUtility.GetLastRect());return result;}
        public static bool Button(string text,params GUILayoutOption[] options)
        {bool result=GUILayout.Button(text,options);Mark(text,GUILayoutUtility.GetLastRect());return result;}
    }
}
