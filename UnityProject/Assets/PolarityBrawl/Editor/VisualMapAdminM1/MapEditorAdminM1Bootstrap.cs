using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static class MapEditorAdminM1Bootstrap
    {
        public const string DefaultScenePath = "Assets/PolarityBrawl/Editor/VisualMapAdminM1/MapEditorAdmin_M1.unity";
        public const string EmptyAnchorId = "__visual_admin_empty_anchor__";
        public const string EmptyAnchorName = "[Visual Map Admin Empty Anchor]";
        public static string ScenePath
        {
            get
            {
                string replay = MapEditorAdminM5State.VisualSceneOverride;
                return !string.IsNullOrEmpty(replay)
                    ? replay
                    : MapEditorAdminM4Workspace.ActiveWorkingScenePath ?? DefaultScenePath;
            }
        }
        const string BaseScene = "Assets/PolarityBrawl/WorkshopContent/Starter/World_Workshop_Starter.unity";
        const string HousePath = "Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Landmark_HouseSmall_Tier05.prefab";

        [MenuItem("Polarity Brawl/Visual Map Admin/Open M1")]
        public static void OpenM1()
        {
            WorkshopWorld.RequireEdit();
            MapEditorAdminM2Catalog.PrepareCatalogue();
            if (MapEditorAdminM4Workspace.Active)
            {
                MapEditorAdminM4Workspace.RequireSourceUnchanged();
                if (!File.Exists(ScenePath)) MapEditorAdminM4Workspace.RebuildWorkingCopy();
                else EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            else
            {
                if (!File.Exists(ScenePath)) RebuildScene();
                else EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            EnsureM5CatalogueForOpenScene();
            EnsureVisualState();
            string leasePath = MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceScenePath
                : ScenePath;
            if (!WorkshopWriteLease.Claim(MapEditorAdminM1Controller.WriterOwner, leasePath, out var reason))
                throw new InvalidOperationException(reason);
            MapEditorAdminM1Controller.Arm();
            EditorApplication.EnterPlaymode();
        }

        internal static MapAdminM5SourceCatalogue EnsureM5CatalogueForOpenScene()
        {
            WorkshopWorld.RequireEdit();
            var openScene = SceneManager.GetActiveScene();
            if (!openScene.IsValid() || !openScene.isLoaded || string.IsNullOrEmpty(openScene.path))
                throw new InvalidOperationException("Visual Admin has no loaded scene for M5 source capture.");

            if (!MapEditorAdminM4Workspace.Active)
            {
                string sourcePath = openScene.path;
                string sourceHash = WorkshopPaths.FileHash(sourcePath);
                return EnsureM5Catalogue(openScene, sourcePath, sourceHash, sourcePath);
            }

            var workspace = MapEditorAdminM4Workspace.Load()
                ?? throw new InvalidOperationException("M4 workspace state disappeared before M5 source capture.");
            string workingPath = string.IsNullOrEmpty(workspace.workingScenePath)
                ? MapEditorAdminM4Workspace.WorkingScenePath
                : workspace.workingScenePath;
            string sourcePathM4 = workspace.sourceScenePath;
            string sourceHashM4 = WorkshopPaths.FileHash(sourcePathM4);
            var existing = MapEditorAdminM5State.LoadCatalogue();
            if (CatalogueMatches(existing, sourcePathM4, sourceHashM4, workingPath))
                return existing;

            if (openScene.isDirty)
                throw new InvalidOperationException("Visual Admin working scene has unsaved changes; M5 will not replace it while rebuilding source catalogue.");

            var sourceScene = EditorSceneManager.OpenScene(sourcePathM4, OpenSceneMode.Single);
            var captured = EnsureM5Catalogue(sourceScene, sourcePathM4, sourceHashM4, workingPath);
            EditorSceneManager.OpenScene(workingPath, OpenSceneMode.Single);
            return captured;
        }

        static MapAdminM5SourceCatalogue EnsureM5Catalogue(Scene scene, string sourcePath,
            string sourceHash, string workingPath)
        {
            var existing = MapEditorAdminM5State.LoadCatalogue();
            if (CatalogueMatches(existing, sourcePath, sourceHash, workingPath))
                return existing;

            var captured = MapEditorAdminM5SourceScanner.Capture(scene, sourcePath, sourceHash, workingPath);
            MapEditorAdminM5State.SaveCatalogue(captured);
            return captured;
        }

        static bool CatalogueMatches(MapAdminM5SourceCatalogue catalogue, string sourcePath,
            string sourceHash, string workingPath) =>
            catalogue != null &&
            catalogue.objects != null &&
            catalogue.objects.Count > 0 &&
            string.Equals(catalogue.sourceScenePath, sourcePath, StringComparison.Ordinal) &&
            string.Equals(catalogue.sourceSceneHash, sourceHash, StringComparison.Ordinal) &&
            string.Equals(catalogue.workingScenePath, workingPath, StringComparison.Ordinal);

        static MapAdminVisualState EnsureVisualState()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            var current = MapEditorAdminM1State.LoadVisual();
            GameObject target = null;
            if (current != null && !string.IsNullOrEmpty(current.targetId))
            {
                if (current.targetId == EmptyAnchorId)
                    target = scene.GetRootGameObjects().FirstOrDefault(x => x.name == EmptyAnchorName);
                var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                    .FirstOrDefault(x => x.StableInstanceId == current.targetId);
                if (target == null) target = body != null ? body.gameObject : null;
                if (target == null)
                {
                    var author = WorkshopWorld.InScene<PolarityBrawl.Authoring.WorkshopObjectAuthoring>(scene)
                        .FirstOrDefault(x => x.authoringId == current.targetId);
                    target = author != null ? author.gameObject : null;
                }
            }

            if (target == null)
                target = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                    .Select(x => x.gameObject)
                    .FirstOrDefault(x => x.name.IndexOf("House", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Select(x => x.gameObject).FirstOrDefault();

            if (target == null)
                throw new InvalidOperationException("Visual Admin scene has no editable target.");

            var runtimeBody = target.GetComponent<RuntimeCollectibleBody>();
            var authoring = target.GetComponent<PolarityBrawl.Authoring.WorkshopObjectAuthoring>();
            string id = target.name == EmptyAnchorName
                ? EmptyAnchorId
                : runtimeBody != null ? runtimeBody.StableInstanceId : authoring?.authoringId;
            if (string.IsNullOrEmpty(id))
                throw new InvalidOperationException("Visual Admin target has no stable ID.");

            var rebuilt = new MapAdminVisualState
            {
                scenePath = ScenePath,
                targetId = id,
                targetName = target.name,
                sourceHash = MapEditorAdminM4Workspace.Active
                    ? MapEditorAdminM4Workspace.AuthoringSourceHash
                    : WorkshopPaths.FileHash(ScenePath),
                desiredPosition = target.transform.position,
                dirty = false,
                revision = current?.revision ?? 0
            };
            MapEditorAdminM1State.SaveVisual(rebuilt);
            return rebuilt;
        }

        public static GameObject PrepareWorkingScene(Scene scene, string preferredTargetId = null)
        {
            WorkshopWorld.RequireEdit();
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
                throw new InvalidOperationException("Working scene is invalid.");
            var session = WorkshopWorld.Session(scene) ??
                throw new InvalidOperationException("Working scene has no arena session.");
            if (string.Equals(MapEditorAdminM5State.VisualSceneOverride, scene.path, StringComparison.Ordinal))
            {
                string replayHash = WorkshopPaths.FileHash(scene.path);
                MapEditorAdminM5State.SaveCatalogue(MapEditorAdminM5SourceScanner.Capture(
                    scene, scene.path, replayHash, scene.path));
            }
            WorkshopWorld.Contract(scene);

            GameObject target = null;
            if (!string.IsNullOrEmpty(preferredTargetId))
            {
                target = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                    .FirstOrDefault(x => x.StableInstanceId == preferredTargetId)?.gameObject;
                target ??= WorkshopWorld.InScene<PolarityBrawl.Authoring.WorkshopObjectAuthoring>(scene)
                    .FirstOrDefault(x => x.authoringId == preferredTargetId)?.gameObject;
            }
            target ??= WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .Select(x => x.gameObject)
                .FirstOrDefault(x => x.name.IndexOf("House", StringComparison.OrdinalIgnoreCase) >= 0);
            target ??= WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .Select(x => x.gameObject).FirstOrDefault();
            if (target == null)
            {
                target = scene.GetRootGameObjects().FirstOrDefault(x => x.name == EmptyAnchorName);
                if (target == null)
                {
                    target = new GameObject(EmptyAnchorName);
                    SceneManager.MoveGameObjectToScene(target, scene);
                    target.transform.position = new Vector3(session.SpawnXZ.x, session.WorkshopSupportY, session.SpawnXZ.y);
                }
            }

            foreach (var old in scene.GetRootGameObjects().Where(g => g.name == "[Visual Map Admin M1]").ToArray())
                UnityEngine.Object.DestroyImmediate(old);

            var presentationRoots = scene.GetRootGameObjects();
            foreach (var gameplayCanvas in presentationRoots.SelectMany(r => r.GetComponentsInChildren<Canvas>(true)))
                gameplayCanvas.enabled = false;
            foreach (var gameplayEventSystem in presentationRoots.SelectMany(r => r.GetComponentsInChildren<EventSystem>(true)))
            {
                gameplayEventSystem.enabled = false;
                gameplayEventSystem.gameObject.SetActive(false);
            }
            foreach (var gameplayCamera in presentationRoots.SelectMany(r => r.GetComponentsInChildren<Camera>(true)))
                gameplayCamera.enabled = false;

            var root = new GameObject("[Visual Map Admin M1]");
            SceneManager.MoveGameObjectToScene(root, scene);
            var camera = CreateCamera(root.transform, target);
            var canvas = CreateCanvas(root.transform);
            var eventSystem = CreateEventSystem(root.transform);
            BuildUi(root.transform, camera, target, canvas, eventSystem);
            WorkshopWorld.PrepareSave(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("Working scene was not saved.");

            var body = target.GetComponent<RuntimeCollectibleBody>();
            string targetId = target.name == EmptyAnchorName
                ? EmptyAnchorId
                : body != null
                    ? body.StableInstanceId
                    : target.GetComponent<PolarityBrawl.Authoring.WorkshopObjectAuthoring>()?.authoringId;
            var current = MapEditorAdminM1State.LoadVisual();
            MapEditorAdminM1State.SaveVisual(new MapAdminVisualState
            {
                scenePath = scene.path,
                targetId = targetId,
                targetName = target.name,
                sourceHash = MapEditorAdminM4Workspace.Active
                    ? MapEditorAdminM4Workspace.AuthoringSourceHash
                    : WorkshopPaths.FileHash(scene.path),
                desiredPosition = target.transform.position,
                dirty = false,
                revision = (current?.revision ?? 0) + 1
            });
            Selection.activeGameObject = target;
            Debug.Log("VISUAL_ADMIN_WORKING_SCENE_READY " + scene.path + " target=" + target.name);
            return target;
        }

        [MenuItem("Polarity Brawl/Visual Map Admin/Rebuild M1 Scene")]
        public static void RebuildScene()
        {
            WorkshopWorld.RequireEdit();
            if (MapEditorAdminM4Workspace.Active)
            {
                MapEditorAdminM4Workspace.RebuildWorkingCopy();
                return;
            }
            MapEditorAdminM2Catalog.PrepareCatalogue();
            WorkshopPaths.EnsureFolder("Assets/PolarityBrawl/Editor/VisualMapAdminM1");
            if (!File.Exists(BaseScene)) throw new FileNotFoundException("Workshop starter scene is missing.", BaseScene);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                if (!AssetDatabase.CopyAsset(BaseScene, ScenePath))
                    throw new InvalidOperationException("Unity did not copy the starter scene.");
            }
            else
            {
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                    ?? throw new InvalidOperationException("Unity project root is unavailable.");
                File.Copy(Path.Combine(projectRoot, BaseScene), Path.Combine(projectRoot, ScenePath), true);
            }
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var session = WorkshopWorld.Session(scene) ?? throw new InvalidOperationException("Starter scene has no arena session.");

            var target = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .Select(b => b.gameObject)
                .FirstOrDefault(g => g.name.IndexOf("House", StringComparison.OrdinalIgnoreCase) >= 0);
            if (target == null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HousePath) ?? throw new InvalidOperationException("M1 house prefab is missing.");
                target = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                WorkshopObjects.NewIds(target);
                WorkshopObjects.Author(target);
                var contract = WorkshopWorld.Contract(scene);
                target.transform.SetParent(contract.contentRoot, true);
                target.transform.position = new Vector3(0, session.WorkshopSupportY + 3, 0);
                WorkshopWorld.SnapToGround(target, session.WorkshopSupportY);
                WorkshopWorld.RebuildRegistries(scene);
            }

            foreach (var old in scene.GetRootGameObjects().Where(g => g.name == "[Visual Map Admin M1]").ToArray())
                UnityEngine.Object.DestroyImmediate(old);

            // This is an Editor-only authoring copy. Disable the gameplay presentation before
            // saving so Play Mode never starts with two cameras/EventSystems or flashes the HUD.
            var presentationRoots = scene.GetRootGameObjects();
            foreach (var gameplayCanvas in presentationRoots.SelectMany(r => r.GetComponentsInChildren<Canvas>(true))) gameplayCanvas.enabled = false;
            foreach (var gameplayEventSystem in presentationRoots.SelectMany(r => r.GetComponentsInChildren<EventSystem>(true)))
            {
                gameplayEventSystem.enabled = false;
                gameplayEventSystem.gameObject.SetActive(false);
            }
            foreach (var gameplayCamera in presentationRoots.SelectMany(r => r.GetComponentsInChildren<Camera>(true))) gameplayCamera.enabled = false;

            var root = new GameObject("[Visual Map Admin M1]");
            SceneManager.MoveGameObjectToScene(root, scene);
            var camera = CreateCamera(root.transform, target);
            var canvas = CreateCanvas(root.transform);
            var eventSystem = CreateEventSystem(root.transform);
            BuildUi(root.transform, camera, target, canvas, eventSystem);
            WorkshopWorld.PrepareSave(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("M1 scene was not saved.");
            string m5SourceHash = WorkshopPaths.FileHash(ScenePath);
            MapEditorAdminM5State.SaveCatalogue(MapEditorAdminM5SourceScanner.Capture(
                scene, ScenePath, m5SourceHash, ScenePath));
            var body = target.GetComponent<RuntimeCollectibleBody>();
            MapEditorAdminM1State.ClearAll();
            MapEditorAdminM1State.SaveVisual(new MapAdminVisualState
            {
                scenePath = ScenePath,
                targetId = body != null ? body.StableInstanceId : target.GetComponent<PolarityBrawl.Authoring.WorkshopObjectAuthoring>()?.authoringId,
                targetName = target.name,
                sourceHash = WorkshopPaths.FileHash(ScenePath),
                desiredPosition = target.transform.position,
                dirty = false
            });
            WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
            Selection.activeGameObject = target;
            Debug.Log("VISUAL_ADMIN_M1_SCENE_READY " + ScenePath + " target=" + target.name);
        }

        static Camera CreateCamera(Transform parent, GameObject target)
        {
            var go = new GameObject("Visual Admin Camera");
            go.transform.SetParent(parent, false);
            go.tag = "MainCamera";
            var camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 42;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 500;
            var focus = target.transform.position + Vector3.up * 1.5f;
            go.transform.position = focus + new Vector3(15, 18, -20);
            go.transform.rotation = Quaternion.LookRotation(focus - go.transform.position, Vector3.up);
            return camera;
        }

        static Canvas CreateCanvas(Transform parent)
        {
            var go = new GameObject("Visual Admin Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1440, 900);
            scaler.matchWidthOrHeight = .5f;
            return canvas;
        }

        static EventSystem CreateEventSystem(Transform parent)
        {
            var go = new GameObject("Visual Admin EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            go.transform.SetParent(parent, false);
            return go.GetComponent<EventSystem>();
        }

        static void BuildUi(Transform parent, Camera camera, GameObject target, Canvas canvas, EventSystem eventSystem)
        {
            var font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            if (font == null) throw new InvalidOperationException("Approved UI font is missing.");
            var canvasRoot = (RectTransform)canvas.transform;

            var surface = Panel("Map Input", canvasRoot, new Color(0, 0, 0, .001f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            surface.GetComponent<Image>().raycastTarget = true;

            var top = Panel("Top Bar", canvasRoot, new Color(.035f, .045f, .065f, .94f), new Vector2(0, 1), Vector2.one, new Vector2(0, -66), Vector2.zero);
            Text(top, font, "POLARITY BRAWL   /   МАСТЕРСКАЯ КАРТ", 23, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(0, 0), new Vector2(.56f, 1), new Vector2(28, 0), new Vector2(-8, 0), new Color(.94f, .97f, 1));
            var mode = Text(top, font, "КАТАЛОГ", 16, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(.56f, .18f), new Vector2(.7f, .82f), Vector2.zero, Vector2.zero, new Color(.15f, .92f, 1));
            mode.gameObject.AddComponent<LayoutElement>();

            var undo = Button(top, font, "ОТМЕНИТЬ", new Vector2(.70f, .16f), new Vector2(.77f, .84f), new Color(.13f, .16f, .22f, 1)); undo.gameObject.name = "M1 Undo";
            var redo = Button(top, font, "ПОВТОРИТЬ", new Vector2(.775f, .16f), new Vector2(.85f, .84f), new Color(.13f, .16f, .22f, 1)); redo.gameObject.name = "M1 Redo";
            var legacy = Button(top, font, "ТЕХ. РЕЖИМ", new Vector2(.855f, .16f), new Vector2(.925f, .84f), new Color(.13f, .16f, .22f, 1)); legacy.gameObject.name = "M1 Legacy";
            var save = Button(top, font, "СОХРАНИТЬ", new Vector2(.93f, .16f), new Vector2(.99f, .84f), new Color(.05f, .65f, .72f, 1)); save.gameObject.name = "M1 Save";

            var card = Panel("Selected Card", canvasRoot, new Color(.035f, .045f, .065f, .9f), new Vector2(.675f, .615f), new Vector2(.985f, .91f), Vector2.zero, Vector2.zero);
            Text(card, font, "M1 · ПЕРЕМЕЩЕНИЕ", 13, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f, .7f), new Vector2(.95f, .94f), Vector2.zero, Vector2.zero, new Color(.15f, .92f, 1));
            var objectLabel = Text(card, font, target.name, 19, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f, .41f), new Vector2(.95f, .7f), Vector2.zero, Vector2.zero, Color.white);
            objectLabel.gameObject.name = "M1 Object Label";
            var coords = Text(card, font, "X 0.00    Z 0.00", 16, FontStyles.Normal, TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f, .18f), new Vector2(.95f, .43f), Vector2.zero, Vector2.zero, new Color(.76f, .82f, .9f));
            coords.gameObject.name = "M1 Coordinates";

            var hint = Panel("Hint", canvasRoot, new Color(.035f, .045f, .065f, .82f), new Vector2(.35f, .315f), new Vector2(.65f, .36f), Vector2.zero, Vector2.zero);
            Text(hint, font, "ТЯНИ ВЫДЕЛЕННЫЙ ОБЪЕКТ МЫШЬЮ ПО КАРТЕ", 14, FontStyles.Bold, TextAlignmentOptions.Center,
                Vector2.zero, Vector2.one, new Vector2(12, 0), new Vector2(-12, 0), new Color(.88f, .92f, .97f));

            var statusCard = Panel("Status Card", canvasRoot, new Color(.035f, .045f, .065f, .9f), new Vector2(.675f, .37f), new Vector2(.985f, .595f), Vector2.zero, Vector2.zero);
            var status = Text(statusCard, font, "Готово к авторской правке", 15, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(.06f, .43f), new Vector2(.94f, .9f), Vector2.zero, Vector2.zero, new Color(.88f, .92f, .97f));
            status.gameObject.name = "M1 Status";
            var hash = Text(statusCard, font, "Источник", 12, FontStyles.Normal, TextAlignmentOptions.BottomLeft,
                new Vector2(.06f, .15f), new Vector2(.94f, .43f), Vector2.zero, Vector2.zero, new Color(.55f, .64f, .75f));
            hash.gameObject.name = "M1 Hash";
            var retry = Button(statusCard, font, "ОБНОВИТЬ И ПОВТОРИТЬ", new Vector2(.06f, .03f), new Vector2(.94f, .28f), new Color(.65f, .36f, .08f, 1));
            retry.gameObject.name = "M1 Retry";
            retry.gameObject.SetActive(false);
            MapEditorAdminM2Catalog.BuildUi(canvasRoot, font);
            MapEditorAdminM3Controller.BuildUi(canvasRoot, font);
            MapEditorAdminM4Controller.BuildUi(canvasRoot, font);
            MapEditorAdminM5Controller.BuildUi(canvasRoot, font);
        }

        static RectTransform Panel(string name, RectTransform parent, Color color, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
            var image = go.GetComponent<Image>(); image.color = color; image.raycastTarget = false;
            return rect;
        }

        static TextMeshProUGUI Text(RectTransform parent, TMP_FontAsset font, string value, float size, FontStyles style,
            TextAlignmentOptions alignment, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax, Color color)
        {
            var go = new GameObject("Text " + value, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = font; text.text = value; text.fontSize = size; text.fontStyle = style; text.alignment = alignment;
            text.color = color; text.raycastTarget = false; text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }

        static Button Button(RectTransform parent, TMP_FontAsset font, string label, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject("Button " + label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>(); image.color = color;
            var button = go.GetComponent<Button>();
            var colors = button.colors; colors.highlightedColor = Color.Lerp(color, Color.white, .15f); colors.pressedColor = Color.Lerp(color, Color.black, .15f); button.colors = colors;
            var labelText = Text(rect, font, label, 14, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, new Vector2(5, 0), new Vector2(-5, 0), Color.white);
            labelText.enableAutoSizing = true;
            labelText.fontSizeMin = 6;
            labelText.fontSizeMax = 14;
            labelText.textWrappingMode = TextWrappingModes.NoWrap;
            labelText.overflowMode = TextOverflowModes.Ellipsis;
            return button;
        }
    }
}
