using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable]
    public sealed class MapAdminM4RoadDraft
    {
        public string token;
        public string sourceRoadId;
        public string displayName = "Улица";
        public Vector3[] points = Array.Empty<Vector3>();
        public float width = 6f;
        public bool twoWay = true;
        public bool majorRoad;
        public bool deleted;
    }

    [Serializable]
    public sealed class MapAdminM4TurnDraft
    {
        public string incoming;
        public string outgoing;
        public bool allowed = true;
        public bool deleted;
    }

    [Serializable]
    public sealed class MapAdminM4RouteDraft
    {
        public string vehicleId;
        public string[] edges = Array.Empty<string>();
        public bool loop;
        public bool assigned;
    }

    [Serializable]
    public sealed class MapAdminM4ReplenishmentDraft
    {
        public string clusterId;
        public bool enabled;
    }

    [Serializable]
    public sealed class MapAdminM4MapDraft
    {
        public bool changed;
        public Vector2 spawn;
        public bool customCamera = true;
        public float cameraSize = 15f;
        public Vector3 cameraAngles = new Vector3(40f, 60f, 0f);
        public Vector3 cameraOffset = new Vector3(-30f, 29.862f, -18f);
        public float cameraDamping = .2f;
        public List<MapAdminM4ReplenishmentDraft> replenishments = new();
    }

    [Serializable]
    public sealed class MapAdminM4ActionRequest
    {
        public string operationId;
        public string action;
        public string sourceScenePath;
        public string sourceHash;
        public string targetPath;
        public List<string> selectedIds = new();
        public string roadId;
    }

    [Serializable]
    public sealed class MapAdminM4ActionResult
    {
        public string operationId;
        public string action;
        public string status;
        public string message;
        public string path;
        public string savedHash;
        public string mapId;
        public string blockId;
        public int ports;
        public int internalTurns;
    }

    [Serializable]
    public sealed class MapAdminM4Plan
    {
        public string operationId;
        public string sourceScenePath;
        public string sourceHash;
        public List<MapAdminM4RoadDraft> roads = new();
        public List<MapAdminM4TurnDraft> turns = new();
        public List<MapAdminM4RouteDraft> routes = new();
        public MapAdminM4MapDraft map = new();
        public string selectedRoadToken;
        public string selectedIncomingEdge;
        public string selectedOutgoingEdge;
        public string selectedVehicleId;
        public string selectedRouteEdge;
        public bool dirty;
        public bool roadMode;
        public bool mapMode;
        public bool drawing;
        public List<Vector3> drawPoints = new();
        public float drawWidth = 6f;
        public bool drawTwoWay = true;
        public bool drawMajor;
        public bool grid = true;
        public float gridSize = 1f;
        public int revision;
    }

    [Serializable]
    public sealed class MapAdminM4RoadMapping
    {
        public string token;
        public string roadId;
    }

    [Serializable]
    public sealed class MapAdminM4SaveResult
    {
        public string operationId;
        public string status;
        public string message;
        public string savedHash;
        public string selectedRoadId;
        public List<MapAdminM4RoadMapping> roads = new();
    }

    public static class MapEditorAdminM4State
    {
        const string DraftKey = "PolarityBrawl.VisualAdminM4.Draft";
        const string PendingKey = "PolarityBrawl.VisualAdminM4.Pending";
        const string ResultKey = "PolarityBrawl.VisualAdminM4.Result";
        const string ActionKey = "PolarityBrawl.VisualAdminM4.Action";
        const string ActionResultKey = "PolarityBrawl.VisualAdminM4.ActionResult";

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

        public static MapAdminM4Plan LoadDraft() => Get<MapAdminM4Plan>(DraftKey);
        public static void SaveDraft(MapAdminM4Plan value) => Set(DraftKey, value);
        public static void ClearDraft() => SessionState.EraseString(DraftKey);
        public static MapAdminM4Plan LoadPending() => Get<MapAdminM4Plan>(PendingKey);
        public static void SavePending(MapAdminM4Plan value) => Set(PendingKey, value);
        public static void ClearPending() => SessionState.EraseString(PendingKey);
        public static MapAdminM4SaveResult LoadResult() => Get<MapAdminM4SaveResult>(ResultKey);
        public static void SaveResult(MapAdminM4SaveResult value) => Set(ResultKey, value);
        public static void ClearResult() => SessionState.EraseString(ResultKey);
        public static MapAdminM4ActionRequest LoadAction() => Get<MapAdminM4ActionRequest>(ActionKey);
        public static void SaveAction(MapAdminM4ActionRequest value) => Set(ActionKey, value);
        public static void ClearAction() => SessionState.EraseString(ActionKey);
        public static MapAdminM4ActionResult LoadActionResult() => Get<MapAdminM4ActionResult>(ActionResultKey);
        public static void SaveActionResult(MapAdminM4ActionResult value) => Set(ActionResultKey, value);
        public static void ClearActionResult() => SessionState.EraseString(ActionResultKey);

        public static void ClearAll()
        {
            ClearDraft();
            ClearPending();
            ClearResult();
            ClearAction();
            ClearActionResult();
        }
    }
}
