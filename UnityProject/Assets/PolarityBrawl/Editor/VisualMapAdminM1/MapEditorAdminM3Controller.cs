using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public enum MapAdminM3Tool { Select, Place, Move, Rotate, Scale }

    public static partial class MapEditorAdminM3Controller
    {
        sealed class HistoryEntry
        {
            public string label, before, after;
        }

        struct RootPose
        {
            public string id;
            public GameObject root;
            public Vector3 position, scale;
            public Quaternion rotation;
        }

        static readonly Dictionary<string, GameObject> LiveDrafts = new(StringComparer.Ordinal);
        static readonly List<HistoryEntry> History = new();
        static readonly List<LineRenderer> SelectionLines = new();
        static MapAdminM3Plan plan;
        static Camera mapCamera;
        static EventTrigger mapTrigger;
        static GameObject preview;
        static string previewGuid;
        static LineRenderer previewLine, pivotLine;
        static bool previewOverlap, overlapOverride, dragging, bound;
        static MapAdminM3Tool tool = MapAdminM3Tool.Select;
        static int historyCursor;
        static string dragBefore;
        static Vector2 dragScreen;
        static Vector3 dragPivot, dragWorldStart;
        static RootPose[] dragPoses = Array.Empty<RootPose>();
        static Plane dragPlane;

        static Button topUndo, topRedo, topSave;
        static TMP_Text statusText, selectionText, balanceText, overlapText;
        static Button overrideButton, cancelButton, gridButton, advancedButton, retryButton;
        static TMP_InputField posX, posZ, rotY, scaleUniform, scaleX, scaleY, scaleZ;
        static GameObject advancedPanel;

        public static bool Active => bound;
        public static MapAdminM3Tool Tool => tool;
        public static int SelectionCount => plan?.selectedIds?.Count ?? 0;
        public static bool HasPreview => preview != null;
        public static bool PreviewOverlaps => previewOverlap;
        public static bool GridEnabled => plan?.grid ?? true;
        public static string[] SelectedIds => plan?.selectedIds?.ToArray() ?? Array.Empty<string>();

        public static void RestoreUiBindings()
        {
            if (!bound || !EditorApplication.isPlaying || MapEditorAdminM5Controller.Active) return;
            BindUi();
            RefreshUiState();
        }

        public static void Bind(Camera camera)
        {
            if (!EditorApplication.isPlaying) return;
            mapCamera = camera ?? throw new InvalidOperationException("M3 camera is missing.");
            MapEditorAdminM3SaveBridge.Arm();
            EnsureRuntimeUi();
            BindUi();
            EnsurePlan();
            RestoreDrafts();
            BindMapInput();
            HideM1Ring();
            ApplyPlanToLive();
            ShowSavedResult();
            bound = true;
            RefreshVisuals();
        }

        public static void Unbind()
        {
            bound = false;
            dragging = false;
            DestroyPreview();
            DestroySelectionVisuals();
            LiveDrafts.Clear();
            History.Clear();
            historyCursor = 0;
            mapCamera = null;
        }

        public static void Tick()
        {
            if (!bound || !EditorApplication.isPlaying) return;
            if (preview != null) UpdatePreview();
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                if (preview != null) CancelPreview();
                else if (plan.selectedIds.Count > 0) ClearSelection();
            }
            RefreshSelectionLines();
            RefreshUiState();
        }

        static void EnsurePlan()
        {
            string scenePath = MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceScenePath
                : MapEditorAdminM1Bootstrap.ScenePath;
            string hash = WorkshopPaths.FileHash(scenePath);
            plan = MapEditorAdminM3State.LoadDraft();
            if (plan == null || plan.scenePath != scenePath)
            {
                plan = new MapAdminM3Plan
                {
                    scenePath = scenePath,
                    sourceHash = hash,
                    grid = true,
                    gridSize = 1f
                };
                var visual = MapEditorAdminM1State.LoadVisual();
                if (visual != null && !string.IsNullOrEmpty(visual.targetId))
                    plan.selectedIds.Add(visual.targetId);
            }
            else if (!plan.dirty)
            {
                plan.sourceHash = hash;
            }

            var result = MapEditorAdminM3State.LoadResult();
            if (result != null && result.status == "SAVED" && !plan.dirty && result.selectedIds != null && result.selectedIds.Count > 0)
                plan.selectedIds = new List<string>(result.selectedIds);

            plan.existing ??= new List<MapAdminM3ExistingState>();
            plan.drafts ??= new List<MapAdminM3DraftItem>();
            plan.selectedIds ??= new List<string>();
            SaveDraft();
        }

        static void SaveDraft()
        {
            plan.revision++;
            MapEditorAdminM3State.SaveDraft(plan);
        }

        static string Snapshot() => JsonUtility.ToJson(plan);
        static MapAdminM3Plan Parse(string json) => JsonUtility.FromJson<MapAdminM3Plan>(json);

        static void PushHistory(string label, string before)
        {
            string after = Snapshot();
            if (before == after) return;
            if (historyCursor < History.Count)
                History.RemoveRange(historyCursor, History.Count - historyCursor);
            History.Add(new HistoryEntry { label = label, before = before, after = after });
            historyCursor = History.Count;
            SaveDraft();
            SetStatus(label);
        }

        static void UndoAction()
        {
            if (historyCursor <= 0) return;
            historyCursor--;
            plan = Parse(History[historyCursor].before);
            ApplyPlanToLive();
            SaveDraft();
            SetStatus("Отменено: " + History[historyCursor].label);
        }

        static void RedoAction()
        {
            if (historyCursor >= History.Count) return;
            var entry = History[historyCursor];
            historyCursor++;
            plan = Parse(entry.after);
            ApplyPlanToLive();
            SaveDraft();
            SetStatus("Повторено: " + entry.label);
        }

        static void RequestSave()
        {
            if (preview != null)
            {
                SetStatus("Сначала завершите или отмените размещение.");
                return;
            }
            MapEditorAdminM6BCoordinator.RequestSaveFromPlay("m3-topbar");
        }

        static void RetryConflict()
        {
            if (plan == null) return;
            plan.sourceHash = WorkshopPaths.FileHash(plan.scenePath);
            SaveDraft();
            RequestSave();
        }

        static void SetTool(MapAdminM3Tool value)
        {
            if (preview != null && value != MapAdminM3Tool.Place) CancelPreview();
            tool = value;
            SetStatus("Инструмент: " + ToolLabel(value));
            RefreshUiState();
        }

        static string ToolLabel(MapAdminM3Tool value) => value switch
        {
            MapAdminM3Tool.Select => "Выбор",
            MapAdminM3Tool.Place => "Размещение",
            MapAdminM3Tool.Move => "Движение",
            MapAdminM3Tool.Rotate => "Поворот",
            MapAdminM3Tool.Scale => "Размер",
            _ => value.ToString()
        };

        static GameObject FindExisting(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .FirstOrDefault(x => x.StableInstanceId == id && !IsDraftRoot(x.gameObject));
            if (body != null) return body.gameObject;
            var author = WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene)
                .FirstOrDefault(x => x.authoringId == id && !IsDraftRoot(x.gameObject));
            return author != null ? author.gameObject : null;
        }

        static GameObject FindLive(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (LiveDrafts.TryGetValue(id, out var draft) && draft != null) return draft;
            return FindExisting(id);
        }

        static string Identity(GameObject root)
        {
            if (root == null) return null;
            foreach (var pair in LiveDrafts)
                if (pair.Value == root) return pair.Key;
            return root.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId ??
                   root.GetComponent<WorkshopObjectAuthoring>()?.authoringId;
        }

        static bool IsDraftRoot(GameObject root)
        {
            if (root == null) return false;
            return LiveDrafts.Values.Any(x => x == root || (x != null && root.transform.IsChildOf(x.transform)));
        }

        static MapAdminM3ExistingState EnsureExisting(GameObject root)
        {
            string id = Identity(root);
            if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("У объекта нет устойчивого ID.");
            var state = plan.existing.FirstOrDefault(x => x.id == id);
            if (state != null) return state;
            state = new MapAdminM3ExistingState
            {
                id = id,
                position = root.transform.position,
                rotation = root.transform.rotation,
                scale = root.transform.localScale,
                deleted = false
            };
            plan.existing.Add(state);
            return state;
        }

        static void UpdatePlanTransform(string id, GameObject root)
        {
            var draft = plan.drafts.FirstOrDefault(x => x.draftId == id);
            if (draft != null)
            {
                draft.position = root.transform.position;
                draft.rotation = root.transform.rotation;
                draft.scale = root.transform.localScale;
                return;
            }
            var existing = EnsureExisting(root);
            existing.position = root.transform.position;
            existing.rotation = root.transform.rotation;
            existing.scale = root.transform.localScale;
        }

        static Vector3 Pivot()
        {
            var roots = plan.selectedIds.Select(FindLive).Where(x => x != null && x.activeSelf).ToArray();
            if (roots.Length == 0) return Vector3.zero;
            Vector3 sum = Vector3.zero;
            foreach (var root in roots) sum += root.transform.position;
            return sum / roots.Length;
        }

        static RootPose[] CaptureSelectionPoses()
        {
            return plan.selectedIds.Select(id =>
            {
                var root = FindLive(id);
                if (root == null) return default;
                if (!LiveDrafts.ContainsKey(id)) EnsureExisting(root);
                return new RootPose
                {
                    id = id,
                    root = root,
                    position = root.transform.position,
                    rotation = root.transform.rotation,
                    scale = root.transform.localScale
                };
            }).Where(x => x.root != null).ToArray();
        }

        static void SelectToken(string id, bool toggle)
        {
            if (string.IsNullOrEmpty(id)) return;
            var root = FindLive(id);
            if (root == null) return;
            if (!LiveDrafts.ContainsKey(id)) EnsureExisting(root);

            if (!toggle) plan.selectedIds.Clear();
            if (toggle && plan.selectedIds.Contains(id)) plan.selectedIds.Remove(id);
            else if (!plan.selectedIds.Contains(id)) plan.selectedIds.Add(id);
            SaveDraft();
            RefreshVisuals();
        }

        static void ClearSelection()
        {
            plan.selectedIds.Clear();
            SaveDraft();
            RefreshVisuals();
            SetStatus("Выделение очищено.");
        }

        static void DuplicateSelection()
        {
            if (preview != null || plan.selectedIds.Count == 0) return;
            var before = Snapshot();
            string duplicateGroup = "dup-" + Guid.NewGuid().ToString("N");
            var newIds = new List<string>();
            foreach (var id in plan.selectedIds.ToArray())
            {
                var source = FindLive(id);
                if (source == null) continue;
                var sourceDraft = plan.drafts.FirstOrDefault(x => x.draftId == id);
                var item = new MapAdminM3DraftItem
                {
                    draftId = "draft-" + Guid.NewGuid().ToString("N"),
                    kind = sourceDraft?.kind == "place" ? "place" : "duplicate",
                    sourceGuid = sourceDraft?.sourceGuid,
                    sourceId = sourceDraft?.kind == "duplicate" ? sourceDraft.sourceId : sourceDraft == null ? id : null,
                    duplicateGroupId = duplicateGroup,
                    position = source.transform.position + Vector3.right * Mathf.Max(.25f, plan.gridSize),
                    rotation = source.transform.rotation,
                    scale = source.transform.localScale,
                    active = true,
                    allowOverlap = true
                };
                if (sourceDraft != null && sourceDraft.kind == "place") item.sourceGuid = sourceDraft.sourceGuid;
                plan.drafts.Add(item);
                var clone = CreateDraftVisual(item, source);
                LiveDrafts[item.draftId] = clone;
                newIds.Add(item.draftId);
            }
            plan.selectedIds = newIds;
            plan.dirty = newIds.Count > 0 || plan.dirty;
            PushHistory("Дублировать выделение", before);
            RefreshVisuals();
        }

        static void DeleteSelection()
        {
            if (preview != null || plan.selectedIds.Count == 0) return;

            // Existing roots must be present in the BEFORE snapshot. Otherwise Undo can clear
            // dirty state while leaving a root inactive because there is no baseline state to
            // reactivate it during ApplyPlanToLive().
            foreach (var id in plan.selectedIds)
            {
                if (plan.drafts.Any(x => x.draftId == id)) continue;
                var root = FindExisting(id);
                if (root != null) EnsureExisting(root);
            }

            var before = Snapshot();
            foreach (var id in plan.selectedIds.ToArray())
            {
                var draft = plan.drafts.FirstOrDefault(x => x.draftId == id);
                if (draft != null)
                {
                    draft.active = false;
                    if (LiveDrafts.TryGetValue(id, out var draftRoot) && draftRoot != null) draftRoot.SetActive(false);
                    continue;
                }
                var root = FindExisting(id);
                if (root == null) continue;
                var state = EnsureExisting(root);
                state.deleted = true;
                root.SetActive(false);
            }
            plan.selectedIds.Clear();
            plan.dirty = true;
            PushHistory("Удалить выделение", before);
            RefreshVisuals();
        }

        static void ToggleGrid()
        {
            plan.grid = !plan.grid;
            SaveDraft();
            SetStatus(plan.grid ? $"Сетка {plan.gridSize:0.##} м" : "Свободное размещение");
            RefreshUiState();
        }

        static void ToggleAdvanced()
        {
            plan.advanced = !plan.advanced;
            SaveDraft();
            if (advancedPanel != null) advancedPanel.SetActive(plan.advanced);
            RefreshUiState();
        }

        static void ShowSavedResult()
        {
            var result = MapEditorAdminM3State.LoadResult();
            if (result == null || string.IsNullOrEmpty(result.status)) return;
            if (result.status == "SAVED") SetStatus("M3 сохранён и проверен после повторного открытия.");
            else if (result.status == "CONFLICT") SetStatus("Источник изменился. Draft не потерян — обновите и повторите.");
            else SetStatus(result.message);
            if (retryButton != null) retryButton.gameObject.SetActive(result.status == "CONFLICT");
        }

        static bool TryNumber(string value, out float number)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                !float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out number))
                return false;
            return float.IsFinite(number);
        }
    }
}
