using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable]
    public sealed class MapAdminM3ExistingState
    {
        public string id;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 scale = Vector3.one;
        public bool deleted;
    }

    [Serializable]
    public sealed class MapAdminM3DraftItem
    {
        public string draftId;
        public string kind;
        public string sourceGuid;
        public string sourceId;
        public string duplicateGroupId;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public Vector3 scale = Vector3.one;
        public bool active = true;
        public bool allowOverlap;
    }

    [Serializable]
    public sealed class MapAdminM3Plan
    {
        public string operationId;
        public string scenePath;
        public string sourceHash;
        public List<MapAdminM3ExistingState> existing = new();
        public List<MapAdminM3DraftItem> drafts = new();
        public List<string> selectedIds = new();
        public bool dirty;
        public int revision;
        public bool grid = true;
        public float gridSize = 1f;
        public bool advanced;
    }

    [Serializable]
    public sealed class MapAdminM3Created
    {
        public string draftId;
        public string savedId;
        public string sourceId;
    }

    [Serializable]
    public sealed class MapAdminM3SaveResult
    {
        public string operationId;
        public string status;
        public string message;
        public string savedHash;
        public List<MapAdminM3Created> created = new();
        public List<string> selectedIds = new();
    }

    public static class MapEditorAdminM3State
    {
        const string DraftKey = "PolarityBrawl.VisualAdminM3.Draft";
        const string PendingKey = "PolarityBrawl.VisualAdminM3.Pending";
        const string ResultKey = "PolarityBrawl.VisualAdminM3.Result";

        static T Get<T>(string key) where T : class
        {
            var raw = SessionState.GetString(key, "");
            return string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<T>(raw);
        }

        static void Set<T>(string key, T value) where T : class
        {
            if (value == null) SessionState.EraseString(key);
            else SessionState.SetString(key, JsonUtility.ToJson(value));
        }

        public static MapAdminM3Plan LoadDraft() => Get<MapAdminM3Plan>(DraftKey);
        public static void SaveDraft(MapAdminM3Plan value) => Set(DraftKey, value);
        public static void ClearDraft() => SessionState.EraseString(DraftKey);

        public static MapAdminM3Plan LoadPending() => Get<MapAdminM3Plan>(PendingKey);
        public static void SavePending(MapAdminM3Plan value) => Set(PendingKey, value);
        public static void ClearPending() => SessionState.EraseString(PendingKey);

        public static MapAdminM3SaveResult LoadResult() => Get<MapAdminM3SaveResult>(ResultKey);
        public static void SaveResult(MapAdminM3SaveResult value) => Set(ResultKey, value);
        public static void ClearResult() => SessionState.EraseString(ResultKey);

        public static void ClearAll()
        {
            ClearDraft();
            ClearPending();
            ClearResult();
        }
    }
}
