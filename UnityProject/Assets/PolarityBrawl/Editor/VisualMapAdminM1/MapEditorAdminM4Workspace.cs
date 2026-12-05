using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable]
    public sealed class MapAdminM4WorkspaceState
    {
        public string sourceScenePath;
        public string workingScenePath;
        public string sourceHash;
        public string workingHash;
        public string mapId;
        public string displayName;
        public string preferredTargetId;
        public int revision;
    }

    internal readonly struct MapAdminM4SourceIdentity
    {
        public MapAdminM4SourceIdentity(string mapId,string displayName)
        {
            MapId=mapId;
            DisplayName=displayName;
        }

        public string MapId { get; }
        public string DisplayName { get; }
    }

    public static class MapEditorAdminM4Workspace
    {
        const string StateKey = "PolarityBrawl.VisualAdminM4.Workspace";
        public const string WorkingFolder = "Assets/PolarityBrawl/Editor/VisualMapAdminM4/Working";
        public const string WorkingScenePath = WorkingFolder + "/MapEditorAdmin_Working.unity";

        public static MapAdminM4WorkspaceState Load()
        {
            string raw = SessionState.GetString(StateKey, "");
            return string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<MapAdminM4WorkspaceState>(raw);
        }

        static void Save(MapAdminM4WorkspaceState state)
        {
            if (state == null) SessionState.EraseString(StateKey);
            else SessionState.SetString(StateKey, JsonUtility.ToJson(state));
        }

        public static bool Active
        {
            get
            {
                var state = Load();
                return state != null && !string.IsNullOrEmpty(state.sourceScenePath);
            }
        }

        public static string ActiveWorkingScenePath => Active ? WorkingScenePath : null;
        public static string AuthoringSourceScenePath => Active ? Load().sourceScenePath : MapEditorAdminM1Bootstrap.DefaultScenePath;
        public static string AuthoringSourceHash => WorkshopPaths.FileHash(AuthoringSourceScenePath);

        public static void Clear()
        {
            SessionState.EraseString(StateKey);
        }

        public static MapAdminM4WorkspaceState SelectSource(string sourceScenePath, string preferredTargetId = null)
        {
            WorkshopWorld.RequireEdit();
            if (string.IsNullOrWhiteSpace(sourceScenePath))
                throw new ArgumentException("Не выбрана исходная карта.");
            if (sourceScenePath == WorkingScenePath ||
                sourceScenePath.StartsWith(WorkingFolder + "/", StringComparison.Ordinal))
                throw new InvalidOperationException("Working copy нельзя выбрать исходной картой.");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(sourceScenePath) == null)
                throw new FileNotFoundException("Исходная карта не найдена.", sourceScenePath);

            var source = EditorSceneManager.OpenScene(sourceScenePath, OpenSceneMode.Single);
            var session = WorkshopWorld.Session(source) ??
                throw new InvalidOperationException("Карта не содержит PolarityArenaSession.");
            session.ValidateOrThrow();
            var contract = session.GetComponent<WorkshopMapContract>();
            CityMapIdentity cityIdentity = null;
            if (contract == null)
            {
                var cityIdentities = WorkshopWorld.InScene<CityMapIdentity>(source);
                if (cityIdentities.Length > 1)
                    throw new InvalidOperationException("Source-карта содержит несколько CityMapIdentity.");
                cityIdentity = cityIdentities.SingleOrDefault();
                cityIdentity?.ValidateOrThrow();
            }
            var resolved = ResolveSourceIdentity(
                contract?.mapId,
                contract?.displayName,
                cityIdentity?.MapId,
                cityIdentity?.Definition?.Name(true),
                sourceScenePath,
                AssetDatabase.AssetPathToGUID(sourceScenePath));

            var state = new MapAdminM4WorkspaceState
            {
                sourceScenePath = sourceScenePath,
                workingScenePath = WorkingScenePath,
                sourceHash = WorkshopPaths.FileHash(sourceScenePath),
                mapId = resolved.MapId,
                displayName = resolved.DisplayName,
                preferredTargetId = preferredTargetId,
                revision = (Load()?.revision ?? 0) + 1
            };
            Save(state);
            RebuildWorkingCopy(preferredTargetId);
            return Load();
        }

        public static Scene RebuildWorkingCopy(string preferredTargetId = null)
        {
            WorkshopWorld.RequireEdit();
            var state = Load() ?? throw new InvalidOperationException("M4 source workspace не выбран.");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(state.sourceScenePath) == null)
                throw new FileNotFoundException("Исходная карта исчезла.", state.sourceScenePath);

            string sourceHash = WorkshopPaths.FileHash(state.sourceScenePath);
            var sourceScene = EditorSceneManager.OpenScene(state.sourceScenePath, OpenSceneMode.Single);
            MapEditorAdminM5State.SaveCatalogue(MapEditorAdminM5SourceScanner.Capture(
                sourceScene, state.sourceScenePath, sourceHash, WorkingScenePath));
            WorkshopPaths.EnsureFolder(WorkingFolder);
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("Unity project root unavailable.");
            string sourceFull = Path.Combine(projectRoot, state.sourceScenePath);
            string workingFull = Path.Combine(projectRoot, WorkingScenePath);
            Directory.CreateDirectory(Path.GetDirectoryName(workingFull)!);
            File.Copy(sourceFull, workingFull, true);
            AssetDatabase.ImportAsset(WorkingScenePath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var working = EditorSceneManager.OpenScene(WorkingScenePath, OpenSceneMode.Single);
            var workingContract = WorkshopWorld.Contract(working);
            workingContract.mapId = state.mapId;
            workingContract.displayName = state.displayName;
            workingContract.sourceSceneGuid = AssetDatabase.AssetPathToGUID(state.sourceScenePath);
            EditorUtility.SetDirty(workingContract);
            MapEditorAdminM1Bootstrap.PrepareWorkingScene(working,
                preferredTargetId ?? state.preferredTargetId);

            state.sourceHash = sourceHash;
            state.workingHash = WorkshopPaths.FileHash(WorkingScenePath);
            state.workingScenePath = WorkingScenePath;
            state.preferredTargetId = MapEditorAdminM1State.LoadVisual()?.targetId;
            state.revision++;
            Save(state);
            return working;
        }

        public static void PrepareResumeAfterSourceSave(string preferredTargetId = null)
        {
            if (!Active) return;
            var state = Load();
            state.sourceHash = WorkshopPaths.FileHash(state.sourceScenePath);
            if (!string.IsNullOrEmpty(preferredTargetId))
                state.preferredTargetId = preferredTargetId;
            state.revision++;
            Save(state);
            RebuildWorkingCopy(state.preferredTargetId);
        }

        public static void RequireSourceUnchanged()
        {
            var state = Load() ?? throw new InvalidOperationException("M4 workspace не выбран.");
            string actual = WorkshopPaths.FileHash(state.sourceScenePath);
            if (actual != state.sourceHash)
                throw new InvalidOperationException("Исходная карта изменилась вне Visual Admin.");
        }

        internal static MapAdminM4SourceIdentity ResolveSourceIdentity(
            string contractMapId,
            string contractDisplayName,
            string cityMapId,
            string cityDisplayName,
            string sourceScenePath,
            string sourceSceneGuid)
        {
            string fallbackName=Path.GetFileNameWithoutExtension(sourceScenePath);
            if(!string.IsNullOrWhiteSpace(contractMapId))
                return new MapAdminM4SourceIdentity(contractMapId.Trim(),
                    string.IsNullOrWhiteSpace(contractDisplayName)?fallbackName:contractDisplayName.Trim());
            if(!string.IsNullOrWhiteSpace(cityMapId))
                return new MapAdminM4SourceIdentity(cityMapId.Trim(),
                    string.IsNullOrWhiteSpace(cityDisplayName)?fallbackName:cityDisplayName.Trim());
            if(!string.IsNullOrWhiteSpace(sourceSceneGuid))
                return new MapAdminM4SourceIdentity("scene-"+sourceSceneGuid.Trim(),fallbackName);
            throw new InvalidOperationException("Source-карта не содержит устойчивую идентичность и asset GUID.");
        }

        public static string[] SourceStableIds()
        {
            var state = Load() ?? throw new InvalidOperationException("M4 workspace не выбран.");
            var source = EditorSceneManager.OpenScene(state.sourceScenePath, OpenSceneMode.Single);
            return WorkshopWorld.InScene<RuntimeCollectibleBody>(source)
                .Select(x => x.StableInstanceId)
                .Where(x => !string.IsNullOrEmpty(x))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
        }

        public static string[] WorkingStableIds()
        {
            var working = EditorSceneManager.OpenScene(WorkingScenePath, OpenSceneMode.Single);
            return WorkshopWorld.InScene<RuntimeCollectibleBody>(working)
                .Select(x => x.StableInstanceId)
                .Where(x => !string.IsNullOrEmpty(x))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
        }
    }
}
