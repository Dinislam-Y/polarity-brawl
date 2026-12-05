using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PolarityBrawl.Runtime;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [InitializeOnLoad]
    public static class MapEditorAdminM1Controller
    {
        public const string WriterOwner = "visual-map-admin-m1";
        public static int DebugPointerDownCount { get; private set; }
        public static Vector2 DebugLastPointerScreen { get; private set; }
        public static string DebugLastPickedName { get; private set; }
        static Camera mapCamera;
        static GameObject target;
        static Canvas adminCanvas;
        static EventSystem adminEventSystem;
        static TMP_Text objectLabel, coordsLabel, statusLabel, hashLabel;
        static Button undoButton, redoButton, saveButton, retryButton, legacyButton;
        static readonly List<MoveRecord> Moves = new();
        static int cursor;
        static bool dragging, active, initializing;
        static Vector3 dragStart, dragOffset;
        static Plane dragPlane;
        static LineRenderer ring;
        static MapAdminVisualState state;
        static Canvas[] suppressedCanvases = Array.Empty<Canvas>();
        static Camera[] suppressedCameras = Array.Empty<Camera>();
        static EventSystem[] suppressedEventSystems = Array.Empty<EventSystem>();

        struct MoveRecord
        {
            public Vector3 before, after;
            public MoveRecord(Vector3 b, Vector3 a) { before = b; after = a; }
        }

        static MapEditorAdminM1Controller()
        {
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorApplication.update += Update;
            if (EditorApplication.isPlaying)
                EditorApplication.delayCall += InitializePlaySession;
        }

        public static void Arm()
        {
            if (EditorApplication.isPlaying)
                EditorApplication.delayCall += InitializePlaySession;
        }

        static void PlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
                EditorApplication.delayCall += InitializePlaySession;
            else if (change == PlayModeStateChange.ExitingPlayMode)
            {
                active = false;
                MapEditorAdminM5Controller.Unbind();
                MapEditorAdminM4Controller.Unbind();
                MapEditorAdminM3Controller.Unbind();
                MapEditorAdminM2Catalog.Unbind();
                Application.onBeforeRender -= EnforceVisualIsolation;
            }
        }

        static void InitializePlaySession()
        {
            if (!EditorApplication.isPlaying) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != MapEditorAdminM1Bootstrap.ScenePath) return;
            state = MapEditorAdminM1State.LoadVisual();
            if (state == null || string.IsNullOrEmpty(state.targetId))
            {
                active = false;
                return;
            }
            target = FindTarget(state.targetId) ?? throw new InvalidOperationException("M1 target is missing in the visual scene.");
            mapCamera = GameObject.Find("Visual Admin Camera")?.GetComponent<Camera>() ?? throw new InvalidOperationException("M1 camera is missing.");
            adminCanvas = GameObject.Find("Visual Admin Canvas")?.GetComponent<Canvas>() ?? throw new InvalidOperationException("M1 canvas is missing.");
            adminEventSystem = GameObject.Find("Visual Admin EventSystem")?.GetComponent<EventSystem>() ?? throw new InvalidOperationException("M1 event system is missing.");
            BindUi();
            bool trialPresentation = MapEditorAdminM5State.TrialPresentation;
            MapEditorAdminM2Catalog.Bind();
            if (trialPresentation) PrepareTrialPresentation();
            else FreezeGameplay();
            Application.onBeforeRender -= EnforceVisualIsolation;
            Application.onBeforeRender += EnforceVisualIsolation;
            if (state.dirty && !trialPresentation) target.transform.position = state.desiredPosition;
            Moves.Clear(); cursor = 0; dragging = false;
            CreateRing();
            MapEditorAdminM2Catalog.SetMapSelection(target);
            InstallPointerEvents();
            if (!trialPresentation)
            {
                MapEditorAdminM3Controller.Bind(mapCamera);
                MapEditorAdminM4Controller.Bind(mapCamera);
            }
            MapEditorAdminM5Controller.Bind(mapCamera);
            MapEditorAdminM6BUi.Bind();
            active = true;
            RefreshUi();
            ShowSavedResult();
        }

        static void BindUi()
        {
            objectLabel = FindText("M1 Object Label");
            coordsLabel = FindText("M1 Coordinates");
            statusLabel = FindText("M1 Status");
            hashLabel = FindText("M1 Hash");
            undoButton = FindButton("M1 Undo");
            redoButton = FindButton("M1 Redo");
            saveButton = FindButton("M1 Save");
            retryButton = FindButton("M1 Retry");
            legacyButton = FindButton("M1 Legacy");
            undoButton.onClick.RemoveAllListeners(); undoButton.onClick.AddListener(UndoMove);
            redoButton.onClick.RemoveAllListeners(); redoButton.onClick.AddListener(RedoMove);
            saveButton.onClick.RemoveAllListeners(); saveButton.onClick.AddListener(RequestSave);
            retryButton.onClick.RemoveAllListeners(); retryButton.onClick.AddListener(RetryConflict);
            legacyButton.onClick.RemoveAllListeners(); legacyButton.onClick.AddListener(ReturnLegacy);
        }

        static TMP_Text FindText(string name) => Resources.FindObjectsOfTypeAll<TMP_Text>()
            .FirstOrDefault(x => x != null && x.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name == name)
            ?? throw new InvalidOperationException(name + " is missing.");
        static Button FindButton(string name) => Resources.FindObjectsOfTypeAll<Button>()
            .FirstOrDefault(x => x != null && x.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name == name)
            ?? throw new InvalidOperationException(name + " is missing.");

        static void FreezeGameplay()
        {
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            suppressedCanvases = roots.SelectMany(r => r.GetComponentsInChildren<Canvas>(true)).Where(c => c != adminCanvas).ToArray();
            suppressedEventSystems = roots.SelectMany(r => r.GetComponentsInChildren<EventSystem>(true)).Where(e => e != adminEventSystem).ToArray();
            suppressedCameras = roots.SelectMany(r => r.GetComponentsInChildren<Camera>(true)).Where(c => c != mapCamera).ToArray();
            EnforceVisualIsolation();
            foreach (var s in WorkshopWorld.InScene<PolarityArenaSession>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())) s.enabled = false;
            foreach (var a in WorkshopWorld.InScene<LivingTrafficAgent>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())) a.enabled = false;
            foreach (var c in WorkshopWorld.InScene<LivingTrafficCoordinator>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())) c.enabled = false;
            foreach (var menu in WorkshopWorld.InScene<FriendlyPauseMenuController>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())) menu.enabled = false;
            foreach (var rb in WorkshopWorld.InScene<Rigidbody>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()))
            {
                if (rb.isKinematic) continue;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.isKinematic = true;
            }
        }

        static void PrepareTrialPresentation()
        {
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            suppressedCanvases = roots.SelectMany(r => r.GetComponentsInChildren<Canvas>(true)).Where(c => c != adminCanvas).ToArray();
            suppressedEventSystems = roots.SelectMany(r => r.GetComponentsInChildren<EventSystem>(true)).Where(e => e != adminEventSystem).ToArray();
            suppressedCameras = roots.SelectMany(r => r.GetComponentsInChildren<Camera>(true)).Where(c => c != mapCamera).ToArray();
            EnforceVisualIsolation();
        }

        static void EnforceVisualIsolation()
        {
            foreach (var c in suppressedCanvases) if (c != null && c.enabled) c.enabled = false;
            foreach (var e in suppressedEventSystems) if (e != null && e.enabled) e.enabled = false;
            foreach (var c in suppressedCameras) if (c != null && c.enabled) c.enabled = false;
            if (adminCanvas != null && !adminCanvas.enabled) adminCanvas.enabled = true;
            if (adminEventSystem != null && !adminEventSystem.enabled) adminEventSystem.enabled = true;
            if (mapCamera != null && !mapCamera.enabled) mapCamera.enabled = true;
        }

        static void InstallPointerEvents()
        {
            var surface = GameObject.Find("Map Input") ?? throw new InvalidOperationException("M1 map input surface is missing.");
            var trigger = surface.GetComponent<EventTrigger>() ?? surface.AddComponent<EventTrigger>();
            trigger.triggers = new List<EventTrigger.Entry>();
            AddTrigger(trigger, EventTriggerType.PointerDown, data => BeginMapDrag(((PointerEventData)data).position));
            AddTrigger(trigger, EventTriggerType.Drag, data => DragMap(((PointerEventData)data).position));
            AddTrigger(trigger, EventTriggerType.PointerUp, data => EndMapDrag());
        }

        static void AddTrigger(EventTrigger trigger, EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> action)
        {
            var entry = new EventTrigger.Entry { eventID = type, callback = new EventTrigger.TriggerEvent() };
            entry.callback.AddListener(action);
            trigger.triggers.Add(entry);
        }

        static void BeginMapDrag(Vector2 screen)
        {
            if (MapEditorAdminM5Controller.ConsumesMapInput) return;
            DebugPointerDownCount++;
            DebugLastPointerScreen = screen;
            var picked = MapEditorAdminM2Catalog.FindMapTarget(screen, mapCamera);
            DebugLastPickedName = picked != null ? picked.name : null;
            if (picked != null && picked != target)
            {
                if (state.dirty)
                {
                    statusLabel.text = "Сохраните или отмените текущую правку перед выбором другого объекта.";
                    return;
                }
                SelectTarget(picked);
            }
            if (!HitTarget(screen)) return;
            dragging = true;
            dragStart = target.transform.position;
            dragPlane = new Plane(Vector3.up, dragStart);
            if (WorldPoint(screen, out var p)) dragOffset = dragStart - p;
            else dragOffset = Vector3.zero;
            statusLabel.text = "Перемещение: отпустите мышь, чтобы записать одну команду";
        }

        static void DragMap(Vector2 screen)
        {
            if (MapEditorAdminM5Controller.ConsumesMapInput) return;
            if (!dragging || !WorldPoint(screen, out var p)) return;
            target.transform.position = new Vector3(p.x + dragOffset.x, dragStart.y, p.z + dragOffset.z);
            RefreshUi(false);
        }

        static void EndMapDrag()
        {
            if (!dragging) return;
            dragging = false;
            var after = target.transform.position;
            if ((after - dragStart).sqrMagnitude < .000001f)
            {
                target.transform.position = dragStart;
                RefreshUi();
                return;
            }
            if (cursor < Moves.Count) Moves.RemoveRange(cursor, Moves.Count - cursor);
            Moves.Add(new MoveRecord(dragStart, after));
            cursor = Moves.Count;
            state.desiredPosition = after;
            state.dirty = true;
            state.revision++;
            MapEditorAdminM1State.SaveVisual(state);
            RefreshUi();
            statusLabel.text = "Есть несохранённая авторская правка";
        }

        static void SelectTarget(GameObject picked)
        {
            if (picked == null) return;
            string id = picked.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId ??
                        picked.GetComponent<WorkshopObjectAuthoring>()?.authoringId;
            if (string.IsNullOrEmpty(id)) return;
            target = picked;
            Moves.Clear(); cursor = 0; dragging = false;
            state.targetId = id; state.targetName = picked.name;
            state.desiredPosition = picked.transform.position;
            state.sourceHash = MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceHash
                : WorkshopPaths.FileHash(state.scenePath);
            state.dirty = false; state.revision++;
            MapEditorAdminM1State.SaveVisual(state);
            CreateRing();
            MapEditorAdminM2Catalog.SetMapSelection(target);
            MapEditorAdminM5Controller.OnMapSelectionChanged(target);
            RefreshUi();
            statusLabel.text = "Выбран объект на карте";
        }

        static bool HitTarget(Vector2 screen)
        {
            var ray = mapCamera.ScreenPointToRay(screen);
            return Physics.RaycastAll(ray, 1000, ~0, QueryTriggerInteraction.Ignore)
                .Any(h => WorkshopObjects.Root(h.collider.gameObject) == target);
        }

        static bool WorldPoint(Vector2 screen, out Vector3 point)
        {
            var ray = mapCamera.ScreenPointToRay(screen);
            if (dragPlane.Raycast(ray, out var distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }

        static void UndoMove()
        {
            if (cursor <= 0) return;
            cursor--;
            target.transform.position = Moves[cursor].before;
            SyncStateFromTarget();
            statusLabel.text = "Отменено";
        }

        static void RedoMove()
        {
            if (cursor >= Moves.Count) return;
            target.transform.position = Moves[cursor].after;
            cursor++;
            SyncStateFromTarget();
            statusLabel.text = "Повторено";
        }

        static void SyncStateFromTarget()
        {
            state.desiredPosition = target.transform.position;
            state.dirty = (state.desiredPosition - InitialPosition()).sqrMagnitude > .000001f;
            state.revision++;
            MapEditorAdminM1State.SaveVisual(state);
            RefreshUi();
        }

        static Vector3 InitialPosition() => Moves.Count == 0 ? state.desiredPosition : Moves[0].before;

        static void RequestSave()
        {
            MapEditorAdminM6BCoordinator.RequestSaveFromPlay("m1-topbar");
        }

        static void RetryConflict()
        {
            state.sourceHash = MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceHash
                : WorkshopPaths.FileHash(state.scenePath);
            MapEditorAdminM1State.SaveVisual(state);
            RequestSave();
        }

        static void ReturnLegacy()
        {
            if (state.dirty)
            {
                statusLabel.text = "Сначала сохраните правку или отмените её — технический редактор не должен стать вторым writer.";
                return;
            }
            MapEditorAdminM1State.RequestLegacy(MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceScenePath
                : state.scenePath);
            EditorApplication.ExitPlaymode();
        }

        static void ShowSavedResult()
        {
            var result = MapEditorAdminM1State.LoadResult();
            if (result == null || string.IsNullOrEmpty(result.status)) return;
            statusLabel.text = result.status == "SAVED"
                ? "Сохранено и проверено после открытия"
                : result.status == "CONFLICT"
                    ? "Источник изменился. Правка сохранена в черновике — обновите и повторите."
                    : result.message;
            retryButton.gameObject.SetActive(result.status == "CONFLICT");
        }

        static void RefreshUi(bool buttons = true)
        {
            objectLabel.text = "ВЫБРАНО  ·  " + WorkshopCatalogue.DisplayName(target.name);
            var p = target.transform.position;
            coordsLabel.text = $"X {p.x:F2}    Z {p.z:F2}";
            string shortHash = state?.sourceHash?.Length >= 10 ? state.sourceHash.Substring(0, 10) : "—";
            hashLabel.text = "Источник  " + shortHash + (state != null && state.dirty ? "   •   НЕ СОХРАНЕНО" : "");
            if (!buttons) return;
            undoButton.interactable = cursor > 0;
            redoButton.interactable = cursor < Moves.Count;
            saveButton.interactable = state != null && state.dirty;
        }

        static void CreateRing()
        {
            if (ring != null) UnityEngine.Object.Destroy(ring.gameObject);
            var go = new GameObject("M1 Selection Ring");
            ring = go.AddComponent<LineRenderer>();
            ring.useWorldSpace = true;
            ring.loop = true;
            ring.widthMultiplier = .055f;
            ring.positionCount = 64;
            ring.material = new Material(Shader.Find("Sprites/Default"));
            ring.startColor = ring.endColor = new Color(.12f, .9f, 1, .95f);
        }

        static void Update()
        {
            var recoverableState = MapEditorAdminM1State.LoadVisual();
            if (EditorApplication.isPlaying && !active && !initializing &&
                recoverableState != null && !string.IsNullOrEmpty(recoverableState.targetId) &&
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == MapEditorAdminM1Bootstrap.ScenePath)
            {
                initializing = true;
                try { InitializePlaySession(); }
                finally { initializing = false; }
            }
            if (!active || !EditorApplication.isPlaying) return;
            EnforceVisualIsolation();
            if (MapEditorAdminM6BCoordinator.IsHandoffActive) return;
            if (!MapEditorAdminM5State.TrialPresentation)
            {
                MapEditorAdminM2Catalog.Tick();
                MapEditorAdminM3Controller.Tick();
                MapEditorAdminM4Controller.Tick();
            }
            MapEditorAdminM5Controller.Tick();
            if (ring == null || target == null) return;
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            Bounds b = renderers.Length > 0 ? renderers[0].bounds : new Bounds(target.transform.position, Vector3.one);
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            float radius = Mathf.Max(b.extents.x, b.extents.z) * 1.15f;
            for (int i = 0; i < 64; i++)
            {
                float a = i * Mathf.PI * 2 / 64;
                ring.SetPosition(i, new Vector3(b.center.x + Mathf.Cos(a) * radius, b.min.y + .06f, b.center.z + Mathf.Sin(a) * radius));
            }
            if (coordsLabel != null) RefreshUi(false);
        }

        static GameObject FindTarget(string id)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (id == MapEditorAdminM1Bootstrap.EmptyAnchorId)
                return scene.GetRootGameObjects().FirstOrDefault(x => x.name == MapEditorAdminM1Bootstrap.EmptyAnchorName);
            var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).FirstOrDefault(b => b.StableInstanceId == id);
            if (body != null) return body.gameObject;
            var author = WorkshopWorld.InScene<PolarityBrawl.Authoring.WorkshopObjectAuthoring>(scene).FirstOrDefault(a => a.authoringId == id);
            return author != null ? author.gameObject : null;
        }
    }
}
