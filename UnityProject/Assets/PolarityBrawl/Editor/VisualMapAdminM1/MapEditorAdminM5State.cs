using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public enum MapAdminM5Tab
    {
        Physics,
        Collider,
        Bones,
        Trials,
        Results
    }

    [Serializable]
    public sealed class MapAdminM5SourceSnapshot
    {
        public string id;
        public string displayName;
        public string sourceScenePath;
        public string sourceSceneHash;
        public string objectFingerprint;
        public string physicsOwner;
        public string cacheOwner;
        public string cacheRevision;
        public int cacheGeneration;
        public bool captureCacheMaterialized;
        public bool colliderCacheMaterialized;
        public string captureReadSource;
        public bool physicsAvailable;
        public WorkshopPhysicsDescriptor physics;
        public List<WorkshopColliderDescriptor> colliders = new();
        public bool manualColliders;
        public int profileRevision;
        public Vector3 authoredDimensions;
        public float placementRadius;
        public float captureDiameter;
        public float projectedDiameter;
        public string animationRoot;
        public List<string> bonePaths = new();
        public string sourceClipPath;
        public string sourceClipHash;
        public string sourceClipName;
        public bool animationOverrideEnabled;
        public bool fixedPose;
        public float fixedTime;
        public bool loop = true;
        public float speed = 1f;
    }

    [Serializable]
    public sealed class MapAdminM5SourceCatalogue
    {
        public string sourceScenePath;
        public string sourceSceneHash;
        public string workingScenePath;
        public string capturedUtc;
        public int revision;
        public List<MapAdminM5SourceSnapshot> objects = new();

        public MapAdminM5SourceSnapshot Find(string id) =>
            objects?.FirstOrDefault(x => string.Equals(x.id, id, StringComparison.Ordinal));
    }

    [Serializable]
    public sealed class MapAdminM5Plan
    {
        public string operationId;
        public string sourceScenePath;
        public string sourceHash;
        public string targetId;
        public string targetName;
        public bool active;
        public MapAdminM5Tab tab;
        public int revision;
        public bool dirty;

        public WorkshopPhysicsDescriptor physicsDraft;
        public bool physicsDirty;

        public int colliderIndex;
        public WorkshopColliderDescriptor colliderDraft;
        public WorkshopColliderDescriptor colliderPreviewBaseline;
        public bool colliderPreviewWasDirty;
        public bool colliderDirty;
        public bool colliderPreview;
        public bool colliderAutofit;
        public bool colliderMouseResize;
        public bool confirmManualReplacement;

        public bool overlayVisual = true;
        public bool overlayCollider = true;
        public bool overlayCapture = true;
        public bool overlaySupport = true;
        public bool overlayCenterOfMass = true;
        public bool overlaySection = true;

        public WorkshopClipData animationClip;
        public string sourceClipPath;
        public string sourceClipHash;
        public string selectedBonePath;
        public float timelineTime;
        public float timelineDuration = 1f;
        public float copiedKeyTime = -1f;
        public bool animationDirty;
        public bool boneMouseMove;
        public bool boneMouseRotate;
        public bool fixedPose;
        public float fixedTime;
        public bool loop = true;
        public float speed = 1f;
        public List<WorkshopSavedPose> poses = new();
        public int poseIndex;

        public int scenarioIndex;
        public List<string> selectedScenarios = new();
        public bool trialBatchSelected;
        public bool trialIsolated = true;
        public int trialSeed = 1729;
        public float trialLimit = 8f;
        public float trialOpeningOverride;
        public int resultIndex;
    }

    [Serializable]
    public sealed class MapAdminM5SaveResult
    {
        public string operationId;
        public string status;
        public string message;
        public string savedHash;
        public string targetId;
        public string objectFingerprint;
        public string cacheRevision;
        public string clipPath;
        public int profileRevision;
    }

    [Serializable]
    public sealed class MapAdminM5TrialRequest
    {
        public string operationId;
        public string action;
        public string sourceScenePath;
        public string sourceHash;
        public string targetId;
        public List<string> targetIds = new();
        public List<string> scenarios = new();
        public bool isolated;
        public int seed;
        public float limit;
        public float openingOverride;
        public bool fixedPose;
        public float fixedTime;
        public int replayResultIndex = -1;
    }

    public static class MapEditorAdminM5State
    {
        const string PlanKey = "PolarityBrawl.VisualAdminM5.Plan";
        const string PendingKey = "PolarityBrawl.VisualAdminM5.Pending";
        const string ResultKey = "PolarityBrawl.VisualAdminM5.Result";
        const string CatalogueKey = "PolarityBrawl.VisualAdminM5.SourceCatalogue";
        const string TrialKey = "PolarityBrawl.VisualAdminM5.TrialRequest";
        const string TrialPresentationKey = "PolarityBrawl.VisualAdminM5.TrialPresentation";
        const string VisualSceneOverrideKey = "PolarityBrawl.VisualAdminM5.VisualSceneOverride";

        static T Get<T>(string key) where T : class
        {
            string raw = SessionState.GetString(key, "");
            return string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<T>(raw);
        }

        static void Set<T>(string key, T value) where T : class
        {
            if (value == null) SessionState.EraseString(key);
            else SessionState.SetString(key, JsonUtility.ToJson(value));
        }

        public static MapAdminM5Plan LoadPlan() => Get<MapAdminM5Plan>(PlanKey);
        public static void SavePlan(MapAdminM5Plan value) => Set(PlanKey, value);
        public static void ClearPlan() => SessionState.EraseString(PlanKey);

        public static MapAdminM5Plan LoadPending() => Get<MapAdminM5Plan>(PendingKey);
        public static void SavePending(MapAdminM5Plan value) => Set(PendingKey, value);
        public static void ClearPending() => SessionState.EraseString(PendingKey);

        public static MapAdminM5SaveResult LoadResult() => Get<MapAdminM5SaveResult>(ResultKey);
        public static void SaveResult(MapAdminM5SaveResult value) => Set(ResultKey, value);
        public static void ClearResult() => SessionState.EraseString(ResultKey);

        public static MapAdminM5SourceCatalogue LoadCatalogue() => Get<MapAdminM5SourceCatalogue>(CatalogueKey);
        public static void SaveCatalogue(MapAdminM5SourceCatalogue value) => Set(CatalogueKey, value);
        public static void ClearCatalogue() => SessionState.EraseString(CatalogueKey);

        public static MapAdminM5TrialRequest LoadTrialRequest() => Get<MapAdminM5TrialRequest>(TrialKey);
        public static void SaveTrialRequest(MapAdminM5TrialRequest value) => Set(TrialKey, value);
        public static void ClearTrialRequest() => SessionState.EraseString(TrialKey);

        public static bool TrialPresentation
        {
            get => SessionState.GetBool(TrialPresentationKey, false);
            set => SessionState.SetBool(TrialPresentationKey, value);
        }

        public static string VisualSceneOverride
        {
            get => SessionState.GetString(VisualSceneOverrideKey, "");
            set
            {
                if (string.IsNullOrEmpty(value)) SessionState.EraseString(VisualSceneOverrideKey);
                else SessionState.SetString(VisualSceneOverrideKey, value);
            }
        }

        public static void ClearAll()
        {
            ClearPlan();
            ClearPending();
            ClearResult();
            ClearCatalogue();
            ClearTrialRequest();
            TrialPresentation = false;
            VisualSceneOverride = null;
        }
    }
}
