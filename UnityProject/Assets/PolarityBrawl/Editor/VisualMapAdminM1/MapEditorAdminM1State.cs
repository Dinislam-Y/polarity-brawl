using System;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable] public sealed class MapAdminVisualState
    {
        public string scenePath,targetId,targetName,sourceHash; public Vector3 desiredPosition; public bool dirty; public int revision;
    }
    [Serializable] public sealed class MapAdminPendingCommit
    {
        public string operationId,scenePath,targetId,sourceHash; public Vector3 desiredPosition;
    }
    [Serializable] public sealed class MapAdminSaveResult
    {
        public string operationId,status,message,savedHash,targetId; public Vector3 position;
    }
    public static class MapEditorAdminM1State
    {
        const string Visual="PolarityBrawl.VisualAdminM1.Visual",Pending="PolarityBrawl.VisualAdminM1.Pending",Result="PolarityBrawl.VisualAdminM1.Result",Legacy="PolarityBrawl.VisualAdminM1.Legacy";
        static T Get<T>(string key) where T:class {var raw=SessionState.GetString(key,"");return string.IsNullOrEmpty(raw)?null:JsonUtility.FromJson<T>(raw);}
        static void Set<T>(string key,T value) where T:class {if(value==null)SessionState.EraseString(key);else SessionState.SetString(key,JsonUtility.ToJson(value));}
        public static MapAdminVisualState LoadVisual()=>Get<MapAdminVisualState>(Visual); public static void SaveVisual(MapAdminVisualState v)=>Set(Visual,v);
        public static MapAdminPendingCommit LoadPending()=>Get<MapAdminPendingCommit>(Pending); public static void SavePending(MapAdminPendingCommit p)=>Set(Pending,p); public static void ClearPending()=>SessionState.EraseString(Pending);
        public static MapAdminSaveResult LoadResult()=>Get<MapAdminSaveResult>(Result); public static void SaveResult(MapAdminSaveResult r)=>Set(Result,r);
        public static void RequestLegacy(string scenePath)=>SessionState.SetString(Legacy,scenePath); public static string PeekLegacy()=>SessionState.GetString(Legacy,""); public static string ConsumeLegacy(){var v=PeekLegacy();SessionState.EraseString(Legacy);return v;}
        public static void ClearAll(){SessionState.EraseString(Visual);SessionState.EraseString(Pending);SessionState.EraseString(Result);SessionState.EraseString(Legacy);}
    }
}
