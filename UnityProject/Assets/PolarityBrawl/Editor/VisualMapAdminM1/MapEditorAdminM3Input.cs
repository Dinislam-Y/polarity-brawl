using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM3Controller
    {
        static void BindMapInput()
        {
            var surface = GameObject.Find("Map Input") ?? throw new InvalidOperationException("Map Input is missing.");
            mapTrigger = surface.GetComponent<EventTrigger>() ?? surface.AddComponent<EventTrigger>();
            mapTrigger.triggers = new List<EventTrigger.Entry>();
            AddTrigger(EventTriggerType.PointerDown, data => PointerDown((PointerEventData)data));
            AddTrigger(EventTriggerType.Drag, data => PointerDrag((PointerEventData)data));
            AddTrigger(EventTriggerType.PointerUp, data => PointerUp((PointerEventData)data));
        }

        static void AddTrigger(EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> callback)
        {
            var entry = new EventTrigger.Entry { eventID = type, callback = new EventTrigger.TriggerEvent() };
            entry.callback.AddListener(callback);
            mapTrigger.triggers.Add(entry);
        }

        static void PointerDown(PointerEventData data)
        {
            if (MapEditorAdminM4Controller.ConsumesMapInput || MapEditorAdminM5Controller.ConsumesMapInput) return;
            if (!bound || data.button != PointerEventData.InputButton.Left) return;
            if (preview != null)
            {
                if (previewOverlap && !overlapOverride)
                {
                    SetStatus("Есть пересечение. Нажмите «РАЗРЕШИТЬ НАЛОЖЕНИЕ» либо отмените.");
                    RefreshUiState();
                    return;
                }
                CommitPreview();
                return;
            }

            string picked = PickToken(data.position);
            bool toggle = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
            if (tool == MapAdminM3Tool.Select)
            {
                if (string.IsNullOrEmpty(picked)) ClearSelection();
                else SelectToken(picked, toggle);
                return;
            }

            if (!string.IsNullOrEmpty(picked) && !plan.selectedIds.Contains(picked))
                SelectToken(picked, toggle);
            if (plan.selectedIds.Count == 0) return;

            dragPoses = CaptureSelectionPoses();
            if (dragPoses.Length == 0) return;
            dragBefore = Snapshot();
            dragScreen = data.position;
            dragPivot = Pivot();
            dragPlane = new Plane(Vector3.up, dragPivot);
            WorldPoint(data.position, dragPlane, out dragWorldStart);
            dragging = true;
            SetStatus(ToolLabel(tool) + ": тяните мышью, отпустите для одной операции.");
        }

        static void PointerDrag(PointerEventData data)
        {
            if (MapEditorAdminM4Controller.ConsumesMapInput || MapEditorAdminM5Controller.ConsumesMapInput) return;
            if (!dragging || dragPoses.Length == 0) return;
            try
            {
                switch (tool)
                {
                    case MapAdminM3Tool.Move:
                        if (WorldPoint(data.position, dragPlane, out var world))
                            ApplyMovePreview(world - dragWorldStart);
                        break;
                    case MapAdminM3Tool.Rotate:
                        ApplyRotatePreview((data.position.x - dragScreen.x) * .35f);
                        break;
                    case MapAdminM3Tool.Scale:
                        float factor = Mathf.Clamp(1f + (data.position.x - dragScreen.x) * .006f, .05f, 20f);
                        ApplyScalePreview(factor);
                        break;
                }
            }
            catch (Exception e)
            {
                RestoreDragPoses();
                dragging = false;
                SetStatus("Отказ: " + e.Message);
            }
        }

        static void PointerUp(PointerEventData data)
        {
            if (MapEditorAdminM4Controller.ConsumesMapInput || MapEditorAdminM5Controller.ConsumesMapInput) return;
            if (!dragging) return;
            dragging = false;
            bool changed = dragPoses.Any(x =>
                x.root != null && ((x.root.transform.position - x.position).sqrMagnitude > .000001f ||
                                   Quaternion.Angle(x.root.transform.rotation, x.rotation) > .001f ||
                                   (x.root.transform.localScale - x.scale).sqrMagnitude > .000001f));
            if (!changed)
            {
                RestoreDragPoses();
                RefreshVisuals();
                return;
            }

            foreach (var pose in dragPoses)
                if (pose.root != null) UpdatePlanTransform(pose.id, pose.root);
            plan.dirty = true;
            PushHistory(ToolLabel(tool) + " выделения", dragBefore);
            dragPoses = Array.Empty<RootPose>();
            RefreshVisuals();
        }

        static void ApplyMovePreview(Vector3 delta)
        {
            foreach (var pose in dragPoses)
                pose.root.transform.position = pose.position + new Vector3(delta.x, 0, delta.z);
        }

        static void ApplyRotatePreview(float degrees)
        {
            var turn = Quaternion.Euler(0, degrees, 0);
            foreach (var pose in dragPoses)
            {
                pose.root.transform.position = dragPivot + turn * (pose.position - dragPivot);
                pose.root.transform.rotation = turn * pose.rotation;
            }
        }

        static void ApplyScalePreview(float factor)
        {
            WorkshopScaleMath.RequirePositive(Vector3.one * factor, "M3 proportional scale");
            foreach (var pose in dragPoses)
            {
                pose.root.transform.position = dragPivot + (pose.position - dragPivot) * factor;
                pose.root.transform.localScale = pose.scale * factor;
                ApplyLiveBalance(pose.root);
            }
        }

        static void RestoreDragPoses()
        {
            foreach (var pose in dragPoses)
            {
                if (pose.root == null) continue;
                pose.root.transform.SetPositionAndRotation(pose.position, pose.rotation);
                pose.root.transform.localScale = pose.scale;
                ApplyLiveBalance(pose.root);
            }
        }

        static string PickToken(Vector2 screen)
        {
            if (mapCamera == null) return null;
            foreach (var hit in Physics.RaycastAll(mapCamera.ScreenPointToRay(screen), 1000, ~0, QueryTriggerInteraction.Ignore)
                         .OrderBy(x => x.distance))
            {
                foreach (var pair in LiveDrafts)
                    if (pair.Value != null && (hit.collider.transform == pair.Value.transform ||
                                              hit.collider.transform.IsChildOf(pair.Value.transform)))
                        return pair.Key;

                var root = WorkshopObjects.Root(hit.collider.gameObject);
                if (root == null || root == preview || IsDraftRoot(root)) continue;
                string id = Identity(root);
                if (!string.IsNullOrEmpty(id)) return id;
            }
            return null;
        }

        static bool WorldPoint(Vector2 screen, Plane plane, out Vector3 point)
        {
            var ray = mapCamera.ScreenPointToRay(screen);
            if (plane.Raycast(ray, out var distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }

        static bool GroundPoint(Vector2 screen, out Vector3 point)
        {
            var ray = mapCamera.ScreenPointToRay(screen);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var bindings = WorkshopWorld.InScene<ArenaSceneBindings>(scene).FirstOrDefault();
            var supportCollider = bindings != null ? bindings.supportCollider : null;
            if (supportCollider != null && supportCollider.enabled && supportCollider.Raycast(ray, out var hit, 1000f))
            {
                point = hit.point;
                return true;
            }

            float supportY = WorkshopWorld.Session(scene)?.WorkshopSupportY ?? 0f;
            return WorldPoint(screen, new Plane(Vector3.up, new Vector3(0, supportY, 0)), out point);
        }

        static bool PointerOverMap()
        {
            var es = EventSystem.current;
            if (es == null) return false;
            var data = new PointerEventData(es) { position = UnityEngine.Input.mousePosition };
            var hits = new List<RaycastResult>();
            es.RaycastAll(data, hits);
            return hits.Count == 0 || hits[0].gameObject.name == "Map Input";
        }

        static void StartPlacement()
        {
            string guid = MapEditorAdminM2Catalog.SelectedGuid;
            if (string.IsNullOrEmpty(guid))
            {
                SetStatus("Сначала выберите карточку в каталоге.");
                return;
            }
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                SetStatus("Источник prefab не найден.");
                return;
            }
            if (prefab.GetComponent<WorkshopRoadSegment>() != null)
            {
                SetStatus("Дорожные модули редактируются на этапе M4.");
                return;
            }
            bool supported = prefab.GetComponentInChildren<RuntimeCollectibleBody>(true) != null ||
                             prefab.GetComponent<WorkshopBlock>() != null;
            if (!supported)
            {
                SetStatus("Этот источник ещё не подготовлен для игрового размещения.");
                return;
            }

            DestroyPreview();
            previewGuid = guid;
            preview = UnityEngine.Object.Instantiate(prefab);
            preview.name = "[M3 Preview] " + prefab.name;
            PrepareTransient(preview, true, "preview-" + Guid.NewGuid().ToString("N"));
            previewOverlap = false;
            overlapOverride = false;
            tool = MapAdminM3Tool.Place;
            CreatePreviewLine();
            SetStatus("Размещение: наведите на карту и щёлкните. Esc — отмена.");
            RefreshUiState();
        }

        static void UpdatePreview()
        {
            if (preview == null || !PointerOverMap()) return;
            if (!GroundPoint(UnityEngine.Input.mousePosition, out var point)) return;
            if (plan.grid)
            {
                float size = Mathf.Max(.05f, plan.gridSize);
                point.x = Mathf.Round(point.x / size) * size;
                point.z = Mathf.Round(point.z / size) * size;
            }

            var prior = preview.transform.position;
            preview.transform.position = new Vector3(point.x, prior.y, point.z);
            var bounds = WorkshopGeometry.WorldBounds(preview);
            preview.transform.position += Vector3.up * (point.y - bounds.min.y);
            Physics.SyncTransforms();

            previewOverlap = WorkshopWorld.Overlapping(preview)
                .Any(x => x != null && x != preview && x.name != "[Visual Map Admin M1]");
            UpdatePreviewLine();
            RefreshUiState();
        }

        static void CommitPreview()
        {
            if (preview == null) return;
            var before = Snapshot();
            var item = new MapAdminM3DraftItem
            {
                draftId = "draft-" + Guid.NewGuid().ToString("N"),
                kind = "place",
                sourceGuid = previewGuid,
                position = preview.transform.position,
                rotation = preview.transform.rotation,
                scale = preview.transform.localScale,
                active = true,
                allowOverlap = overlapOverride
            };

            preview.name = "[M3 Draft] " + preview.name.Replace("[M3 Preview] ", "");
            PrepareTransient(preview, false, item.draftId);
            LiveDrafts[item.draftId] = preview;
            plan.drafts.Add(item);
            plan.selectedIds = new List<string> { item.draftId };
            plan.dirty = true;
            preview = null;
            previewGuid = null;
            if (previewLine != null) DestroyTransient(previewLine.gameObject);
            previewLine = null;
            previewOverlap = false;
            overlapOverride = false;
            tool = MapAdminM3Tool.Select;
            PushHistory("Разместить объект", before);
            RefreshVisuals();
        }

        static void CancelPreview()
        {
            DestroyPreview();
            tool = MapAdminM3Tool.Select;
            SetStatus("Размещение отменено. Авторские данные не изменены.");
            RefreshUiState();
        }

        static void AllowOverlap()
        {
            if (preview == null || !previewOverlap) return;
            overlapOverride = true;
            SetStatus("Наложение разрешено явно. Щёлкните по карте для размещения.");
            UpdatePreviewLine();
            RefreshUiState();
        }

        static void DestroyTransient(UnityEngine.Object value)
        {
            if (value == null) return;
            // Visual Admin lives in an Editor-only service scene. Temporary preview/outline
            // objects must disappear synchronously on Cancel/Undo so they cannot leak into
            // collision queries, registries or screenshots for the next authoring action.
            UnityEngine.Object.DestroyImmediate(value);
        }

        static void DestroyPreview()
        {
            if (preview != null) DestroyTransient(preview);
            preview = null;
            previewGuid = null;
            previewOverlap = false;
            overlapOverride = false;
            if (previewLine != null) DestroyTransient(previewLine.gameObject);
            previewLine = null;
        }

        static GameObject CreateDraftVisual(MapAdminM3DraftItem item, GameObject sourceOverride = null)
        {
            GameObject source = sourceOverride;
            if (source == null && item.kind == "place")
            {
                string path = AssetDatabase.GUIDToAssetPath(item.sourceGuid);
                source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            else if (source == null && item.kind == "duplicate")
            {
                source = FindExisting(item.sourceId);
            }
            if (source == null) throw new InvalidOperationException("Не найден источник draft: " + item.draftId);

            var clone = UnityEngine.Object.Instantiate(source);
            clone.name = "[M3 Draft] " + source.name.Replace("(Clone)", "").Trim();
            clone.transform.SetPositionAndRotation(item.position, item.rotation);
            clone.transform.localScale = item.scale;
            PrepareTransient(clone, false, item.draftId);
            clone.SetActive(item.active);
            return clone;
        }

        static void PrepareTransient(GameObject root, bool isPreview, string transientId)
        {
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                behaviour.enabled = false;
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
                animator.enabled = false;
            foreach (var rb in root.GetComponentsInChildren<Rigidbody>(true))
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                collider.enabled = !isPreview;

            int index = 0;
            foreach (var body in root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
            {
                var so = new SerializedObject(body);
                var p = so.FindProperty("stableInstanceId");
                if (p != null) { p.stringValue = "visual-" + transientId + "-" + index++; so.ApplyModifiedPropertiesWithoutUndo(); }
            }
            index = 0;
            foreach (var author in root.GetComponentsInChildren<WorkshopObjectAuthoring>(true))
                author.authoringId = "visual-" + transientId + "-a" + index++;
        }

        static void RestoreDrafts()
        {
            foreach (var key in LiveDrafts.Keys.ToArray())
                if (LiveDrafts[key] != null) DestroyTransient(LiveDrafts[key]);
            LiveDrafts.Clear();

            foreach (var item in plan.drafts)
            {
                if (!item.active) continue;
                try { LiveDrafts[item.draftId] = CreateDraftVisual(item); }
                catch (Exception e) { SetStatus("Draft не восстановлен: " + e.Message); }
            }
        }

        static void ApplyPlanToLive()
        {
            var validDraftIds = new HashSet<string>(plan.drafts.Select(x => x.draftId), StringComparer.Ordinal);
            foreach (var key in LiveDrafts.Keys.Where(x => !validDraftIds.Contains(x)).ToArray())
            {
                if (LiveDrafts[key] != null) DestroyTransient(LiveDrafts[key]);
                LiveDrafts.Remove(key);
            }

            foreach (var state in plan.existing)
            {
                var root = FindExisting(state.id);
                if (root == null) continue;
                root.SetActive(!state.deleted);
                if (state.deleted) continue;
                root.transform.SetPositionAndRotation(state.position, state.rotation);
                root.transform.localScale = state.scale;
                ApplyLiveBalance(root);
            }

            foreach (var item in plan.drafts)
            {
                if (!LiveDrafts.TryGetValue(item.draftId, out var root) || root == null)
                {
                    if (!item.active) continue;
                    root = CreateDraftVisual(item);
                    LiveDrafts[item.draftId] = root;
                }
                root.SetActive(item.active);
                if (!item.active) continue;
                root.transform.SetPositionAndRotation(item.position, item.rotation);
                root.transform.localScale = item.scale;
                ApplyLiveBalance(root);
            }

            plan.selectedIds = plan.selectedIds.Where(id =>
            {
                var root = FindLive(id);
                return root != null && root.activeSelf;
            }).Distinct().ToList();
            RefreshVisuals();
        }

        static void ApplyLiveBalance(GameObject root)
        {
            foreach (var body in root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
            {
                var profile = body.GetComponent<WorkshopObjectAuthoring>();
                if (profile == null || profile.referenceMass <= 0 || profile.referenceValueHalfUnits <= 0) continue;
                var result = WorkshopScaleMath.Evaluate(
                    profile.referenceWorldScale,
                    WorkshopScaleMath.OrthogonalWorldScale(body.transform),
                    profile.referenceMass,
                    profile.referenceValueHalfUnits);
                profile.mass = result.Mass;
                profile.rawValueHalfUnits = result.RawHalfUnits;
                profile.valueHalfUnits = result.ValueHalfUnits;
                profile.dimensions = WorkshopGeometry.WorldBounds(body.gameObject).size;
                var rb = body.GetComponent<Rigidbody>();
                if (rb != null) rb.mass = result.Mass;
            }
        }

        static void ApplyPositionNumeric()
        {
            if (plan.selectedIds.Count == 0) return;
            var pivot = Pivot();
            if (!TryNumber(posX.text, out var x) || !TryNumber(posZ.text, out var z))
            {
                SetStatus("Позиция должна быть конечным числом.");
                RefreshNumericFields();
                return;
            }
            var beforePoses = CaptureSelectionPoses();
            var before = Snapshot();
            var delta = new Vector3(x - pivot.x, 0, z - pivot.z);
            foreach (var pose in beforePoses) pose.root.transform.position = pose.position + delta;
            foreach (var pose in beforePoses) UpdatePlanTransform(pose.id, pose.root);
            plan.dirty = true;
            PushHistory("Позиция числами", before);
            RefreshVisuals();
        }

        static void ApplyRotationNumeric()
        {
            if (plan.selectedIds.Count == 0) return;
            if (!TryNumber(rotY.text, out var desired))
            {
                SetStatus("Поворот должен быть конечным числом.");
                RefreshNumericFields();
                return;
            }
            var poses = CaptureSelectionPoses();
            if (poses.Length == 0) return;
            var before = Snapshot();
            float delta = Mathf.DeltaAngle(poses[0].rotation.eulerAngles.y, desired);
            var turn = Quaternion.Euler(0, delta, 0);
            var pivot = Pivot();
            foreach (var pose in poses)
            {
                pose.root.transform.position = pivot + turn * (pose.position - pivot);
                pose.root.transform.rotation = turn * pose.rotation;
                UpdatePlanTransform(pose.id, pose.root);
            }
            plan.dirty = true;
            PushHistory("Поворот числами", before);
            RefreshVisuals();
        }

        static void ApplyUniformScaleNumeric()
        {
            if (plan.selectedIds.Count == 0) return;
            if (!TryNumber(scaleUniform.text, out var factor) || factor <= 0)
            {
                SetStatus("Коэффициент масштаба должен быть положительным конечным числом.");
                scaleUniform.SetTextWithoutNotify("1.00");
                return;
            }
            var poses = CaptureSelectionPoses();
            var before = Snapshot();
            var pivot = Pivot();
            try
            {
                WorkshopScaleMath.RequirePositive(Vector3.one * factor, "M3 scale factor");
                foreach (var pose in poses)
                {
                    pose.root.transform.position = pivot + (pose.position - pivot) * factor;
                    pose.root.transform.localScale = pose.scale * factor;
                    ApplyLiveBalance(pose.root);
                    UpdatePlanTransform(pose.id, pose.root);
                }
                plan.dirty = true;
                PushHistory("Пропорциональный размер числами", before);
            }
            catch (Exception e)
            {
                foreach (var pose in poses)
                {
                    pose.root.transform.SetPositionAndRotation(pose.position, pose.rotation);
                    pose.root.transform.localScale = pose.scale;
                    ApplyLiveBalance(pose.root);
                }
                SetStatus("Отказ масштаба: " + e.Message);
            }
            scaleUniform.SetTextWithoutNotify("1.00");
            RefreshVisuals();
        }

        static void ApplyAxisScaleNumeric()
        {
            if (plan.selectedIds.Count != 1)
            {
                SetStatus("Размер по отдельным осям для группы запрещён: используйте пропорциональный размер.");
                RefreshNumericFields();
                return;
            }
            if (!TryNumber(scaleX.text, out var x) || !TryNumber(scaleY.text, out var y) || !TryNumber(scaleZ.text, out var z))
            {
                SetStatus("Размеры должны быть конечными числами.");
                RefreshNumericFields();
                return;
            }
            var root = FindLive(plan.selectedIds[0]);
            if (root == null) return;
            var pose = CaptureSelectionPoses().First();
            var before = Snapshot();
            try
            {
                var desired = new Vector3(x, y, z);
                WorkshopScaleMath.RequirePositive(desired, "M3 per-axis scale");
                root.transform.localScale = desired;
                ApplyLiveBalance(root);
                UpdatePlanTransform(pose.id, root);
                plan.dirty = true;
                PushHistory("Размер по осям", before);
            }
            catch (Exception e)
            {
                root.transform.localScale = pose.scale;
                ApplyLiveBalance(root);
                SetStatus("Отказ масштаба: " + e.Message);
            }
            RefreshVisuals();
        }

        static void CreatePreviewLine()
        {
            var go = new GameObject("M3 Preview Outline");
            previewLine = go.AddComponent<LineRenderer>();
            previewLine.useWorldSpace = true;
            previewLine.loop = true;
            previewLine.positionCount = 4;
            previewLine.widthMultiplier = .06f;
            previewLine.material = new Material(Shader.Find("Sprites/Default"));
            UpdatePreviewLine();
        }

        static void UpdatePreviewLine()
        {
            if (preview == null || previewLine == null) return;
            var b = WorkshopGeometry.WorldBounds(preview);
            float y = b.min.y + .05f;
            previewLine.SetPosition(0, new Vector3(b.min.x, y, b.min.z));
            previewLine.SetPosition(1, new Vector3(b.max.x, y, b.min.z));
            previewLine.SetPosition(2, new Vector3(b.max.x, y, b.max.z));
            previewLine.SetPosition(3, new Vector3(b.min.x, y, b.max.z));
            Color color = previewOverlap && !overlapOverride ? new Color(1f, .2f, .15f, 1) :
                          previewOverlap ? new Color(1f, .65f, .1f, 1) :
                          new Color(.1f, .95f, 1f, 1);
            previewLine.startColor = previewLine.endColor = color;
        }

        static void HideM1Ring()
        {
            var old = GameObject.Find("M1 Selection Ring");
            if (old != null) old.SetActive(false);
        }

        static void DestroySelectionVisuals()
        {
            foreach (var line in SelectionLines)
                if (line != null) DestroyTransient(line.gameObject);
            SelectionLines.Clear();
            if (pivotLine != null) DestroyTransient(pivotLine.gameObject);
            pivotLine = null;
        }

        static void RefreshVisuals()
        {
            DestroySelectionVisuals();
            foreach (var id in plan.selectedIds)
            {
                var root = FindLive(id);
                if (root == null || !root.activeSelf) continue;
                var go = new GameObject("M3 Selection " + id);
                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.loop = true;
                line.positionCount = 48;
                line.widthMultiplier = .045f;
                line.material = new Material(Shader.Find("Sprites/Default"));
                line.startColor = line.endColor = new Color(.1f, .95f, 1f, .95f);
                SelectionLines.Add(line);
            }
            if (plan.selectedIds.Count > 0)
            {
                var go = new GameObject("M3 Group Pivot");
                pivotLine = go.AddComponent<LineRenderer>();
                pivotLine.useWorldSpace = true;
                pivotLine.loop = true;
                pivotLine.positionCount = 24;
                pivotLine.widthMultiplier = .04f;
                pivotLine.material = new Material(Shader.Find("Sprites/Default"));
                pivotLine.startColor = pivotLine.endColor = new Color(1f, .8f, .15f, .95f);
            }
            RefreshSelectionLines();
            RefreshUiState();
        }

        static void RefreshSelectionLines()
        {
            for (int index = 0; index < SelectionLines.Count && index < plan.selectedIds.Count; index++)
            {
                var root = FindLive(plan.selectedIds[index]);
                var line = SelectionLines[index];
                if (root == null || line == null) continue;
                var b = WorkshopGeometry.WorldBounds(root);
                float radius = Mathf.Max(.25f, Mathf.Max(b.extents.x, b.extents.z) * 1.12f);
                float y = b.min.y + .07f;
                for (int i = 0; i < line.positionCount; i++)
                {
                    float a = i * Mathf.PI * 2 / line.positionCount;
                    line.SetPosition(i, new Vector3(b.center.x + Mathf.Cos(a) * radius, y, b.center.z + Mathf.Sin(a) * radius));
                }
            }

            if (pivotLine != null)
            {
                var pivot = Pivot();
                float y = pivot.y + .12f;
                for (int i = 0; i < pivotLine.positionCount; i++)
                {
                    float a = i * Mathf.PI * 2 / pivotLine.positionCount;
                    pivotLine.SetPosition(i, new Vector3(pivot.x + Mathf.Cos(a) * .35f, y, pivot.z + Mathf.Sin(a) * .35f));
                }
            }
        }
    }
}
