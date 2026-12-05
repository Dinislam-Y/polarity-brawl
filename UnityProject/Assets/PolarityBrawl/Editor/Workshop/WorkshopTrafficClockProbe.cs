using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    // Read-only diagnostic for the verification harness clock; does not alter the game or verdict.
    [InitializeOnLoad] static class WorkshopTrafficClockProbe
    {
        static WorkshopTrafficClockProbe(){Application.logMessageReceived+=Observe;}
        static void Observe(string message,string stack,LogType type)
        {
            if(!message.StartsWith("WORKSHOP TRAFFIC FAIL Runtime reaches",StringComparison.Ordinal))return;
            var field=typeof(WorkshopTrafficVerification).GetField("began",BindingFlags.Static|BindingFlags.NonPublic);
            float start=field!=null?(float)field.GetValue(null):float.NaN;
            Debug.Log("TRAFFIC_CLOCK_DIAGNOSTIC start="+start.ToString("R")+" current="+Time.fixedTime.ToString("R")+
                " elapsed="+(Time.fixedTime-start).ToString("R")+" scale="+Time.timeScale.ToString("R")+
                " playing="+EditorApplication.isPlaying);
        }
    }
}
