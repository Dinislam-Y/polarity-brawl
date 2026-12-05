using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.EditorTools
{
    public static class LoadingTutorialBaker
    {
        private const string Art = "Assets/PolarityBrawl/Resources/EntryUI/Art/";
        private const string LoadingPrefab = "Assets/PolarityBrawl/Resources/EntryUI/PB_UI_LoadingScreen.prefab";
        private const string TutorialPrefab = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_FirstMatchTutorial.prefab";
        private const string HudPrefab = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string BootScene = "Assets/PolarityBrawl/Scenes/PolarityLoading.unity";

        public static void Bake()
        {
            if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play Mode before baking saved views.");
            ImportArt();
            BakeLoading();
            BakeTutorial();
            var hud = PrefabUtility.LoadPrefabContents(HudPrefab);
            try
            {
                var tutorial = hud.GetComponentInChildren<FirstMatchTutorialPresentation>(true);
                if (tutorial == null)
                    tutorial = ((GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(TutorialPrefab), hud.transform)).GetComponent<FirstMatchTutorialPresentation>();
                Stretch((RectTransform)tutorial.transform);
                BakeMinimalHud(hud);
                PrefabUtility.SaveAsPrefabAsset(hud, HudPrefab);
            }
            finally { PrefabUtility.UnloadPrefabContents(hud); }
            BakeBootScene();
            AssetDatabase.SaveAssets();
            Debug.Log("PB ENTRY saved Loading/Tutorial views and boot scene baked.");
        }

        private static void ImportArt()
        {
            AssetDatabase.Refresh();
            foreach (var path in Directory.GetFiles(Art, "*.png"))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.filterMode = FilterMode.Bilinear;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.spritePixelsPerUnit = 100;
                var name = Path.GetFileNameWithoutExtension(path);
                importer.spriteBorder = name == "hud-mode" ? new Vector4(110, 0, 110, 0) : name.Contains("card") ? new Vector4(115, 90, 115, 90) :
                    name.Contains("track") || name.Contains("fill") ? new Vector4(90, 0, 90, 0) : Vector4.zero;
                importer.SaveAndReimport();
            }
        }

        private static GameObject CanvasRoot(string name, int order, out Canvas canvas, out RectTransform view)
        {
            var root = Node(name, null).gameObject;
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = order;
            var scaler = root.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(360, 640);
            scaler.matchWidthOrHeight = .5f;
            root.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            view = Node("View", root.transform);
            return root;
        }

        private static void BakeLoading()
        {
            var root = CanvasRoot("PB_UI_LoadingScreen", 300, out var canvas, out var view);
            try
            {
                var controller = root.AddComponent<LoadingScreenPresentation>();
                var background = Picture("CityArtwork", view, "loading-phone"); background.raycastTarget = true;
                var logo = Picture("Logo", view, "logo");
                var card = Picture("LoadingCard", view, "loading-card", true);
                var track = Picture("ProgressTrack", card.transform, "loading-track", true);
                var fill = Picture("MeasuredProgress", track.transform, "loading-fill", true);
                var serialized = new SerializedObject(controller);
                Assign(serialized, "canvas", canvas); Assign(serialized, "viewRoot", view);
                Assign(serialized, "background", background); Assign(serialized, "phoneBackground", Sprite("loading-phone"));
                Assign(serialized, "tabletBackground", Sprite("loading-tablet")); Assign(serialized, "desktopBackground", Sprite("loading-desktop"));
                Assign(serialized, "logo", logo); Assign(serialized, "card", card); Assign(serialized, "track", track); Assign(serialized, "fill", fill);
                Assign(serialized, "title", Label("LoadingCaption", card.transform));
                Assign(serialized, "percentage", Label("MeasuredPercentage", card.transform));
                serialized.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, LoadingPrefab);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void BakeTutorial()
        {
            var root = CanvasRoot("PB_UI_FirstMatchTutorial", 250, out var canvas, out var view);
            try
            {
                var controller = root.AddComponent<FirstMatchTutorialPresentation>();
                var serialized = new SerializedObject(controller);
                Assign(serialized, "canvas", canvas); Assign(serialized, "viewRoot", view);
                Assign(serialized, "background", Picture("TutorialStreetIllustration", view, "tutorial-street"));
                Assign(serialized, "hole", Picture("MovingHoleIllustration", view, "hole"));
                Assign(serialized, "house", Picture("StationaryTargetIllustration", view, "house"));
                Assign(serialized, "trajectory", Picture("DragTrajectory", view, "trajectory"));
                Assign(serialized, "hand", Picture("AnimatedPointer", view, "hand"));
                var card = Picture("TutorialCard", view, "tutorial-card", true);
                Assign(serialized, "card", card);
                Assign(serialized, "title", Label("TutorialCaption", card.transform));
                Assign(serialized, "stepMove", Picture("MoveStep", card.transform, "house"));
                Assign(serialized, "stepHole", Picture("AbsorbOpening", card.transform, "hole"));
                Assign(serialized, "stepAbsorb", Picture("AbsorbTarget", card.transform, "house"));
                Assign(serialized, "stepGrow", Picture("GrowStep", card.transform, "grow"));
                Assign(serialized, "arrowOne", Picture("MoveToAbsorb", card.transform, "step-arrow"));
                Assign(serialized, "arrowTwo", Picture("AbsorbToGrow", card.transform, "step-arrow"));
                Assign(serialized, "startLabel", Label("StartCaption", card.transform));
                var input = Node("StartInputShield", view);
                var inputImage = input.gameObject.AddComponent<UnityEngine.UI.Image>();
                inputImage.color = Color.clear; inputImage.raycastTarget = true;
                var button = input.gameObject.AddComponent<UnityEngine.UI.Button>();
                button.targetGraphic = inputImage;
                button.transition = UnityEngine.UI.Selectable.Transition.None;
                button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                Assign(serialized, "start", button);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Stretch((RectTransform)root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, TutorialPrefab);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void BakeBootScene()
        {
            var previous = SceneManagerPath();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(LoadingPrefab));
            var serialized = new SerializedObject(root.GetComponent<LoadingScreenPresentation>());
            serialized.FindProperty("loadInitialScene").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, BootScene);
            var existing = EditorBuildSettings.scenes.Where(item => item.path != BootScene).ToList();
            existing.Insert(0, new EditorBuildSettingsScene(BootScene, true));
            EditorBuildSettings.scenes = existing.ToArray();
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
        }

        private static string SceneManagerPath() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;

        private static void Stretch(RectTransform rect)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, .5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void BakeMinimalHud(GameObject hudRoot)
        {
            var hud = hudRoot.GetComponent<GameplayHudPresenter>();
            if (hudRoot.GetComponentInChildren<MinimalGameplayHud>(true) == null)
            {
                var root = Node("MinimalGameplayHud", hudRoot.transform);
                root.SetAsFirstSibling();
                var controller = root.gameObject.AddComponent<MinimalGameplayHud>();
                var target = new SerializedObject(controller);
                var view = Node("View", root);
                Assign(target, "viewRoot", view);
                Assign(target, "modePlate", Picture("ModePlate", view, "hud-mode", true));
                Assign(target, "mode", Label("ModeCaption", view));
                Assign(target, "clock", Picture("GhostClock", view, "hud-clock"));
                Assign(target, "timer", HudLabel("GhostCountdown", view));
                Assign(target, "skull", Picture("DefeatIcon", view, "hud-skull"));
                Assign(target, "kills", HudLabel("DefeatCount", view));
                Assign(target, "scoreTitle", HudLabel("ScoreCaption", view));
                var track = Picture("GrowthTrack", view, "hud-track", true);
                track.color = new Color(1, 1, 1, .8f);
                Assign(target, "scoreTrack", track);
                Assign(target, "scoreFill", Picture("GrowthFill", track.transform, "hud-fill", true));
                Assign(target, "score", HudLabel("ScoreAndThreshold", view));
                Assign(target, "objective", HudLabel("NextSizeCaption", view));
                var group = Node("PlayerSize", view);
                Assign(target, "sizeGroup", group);
                var sizeTrack = Picture("SizeTrack", group, "hud-track", true);
                sizeTrack.color = new Color(1, 1, 1, .8f);
                Assign(target, "sizeTrack", sizeTrack);
                Assign(target, "sizeFill", Picture("SizeFill", sizeTrack.transform, "hud-fill", true));
                Assign(target, "sizeLabel", HudLabel("SizeCaption", group));
                Assign(target, "pauseSprite", Sprite("hud-pause"));
                target.ApplyModifiedPropertiesWithoutUndo();
            }
            var mobile = hud.MobileControls;
            var baseImage = mobile.JoystickBase.GetComponent<UnityEngine.UI.Image>();
            baseImage.sprite = Sprite("joystick-base"); baseImage.color = new Color(1, 1, 1, .46f);
            baseImage.type = UnityEngine.UI.Image.Type.Simple; baseImage.preserveAspect = true;
            mobile.JoystickHandleImage.sprite = Sprite("joystick-handle");
            mobile.JoystickHandleImage.color = Color.white;
            if (mobile.JoystickBase.Find("Direction0") == null)
                for (var index = 0; index < 4; index++)
                {
                    var arrow = Picture("Direction" + index, mobile.JoystickBase, "joystick-up");
                    arrow.color = new Color(1, 1, 1, .62f);
                    var rect = arrow.rectTransform;
                    var angle = index * Mathf.PI / 2;
                    var anchor = new Vector2(.5f + Mathf.Sin(angle) * .36f, .5f + Mathf.Cos(angle) * .36f);
                    rect.anchorMin = anchor - new Vector2(.07f, .06f);
                    rect.anchorMax = anchor + new Vector2(.07f, .06f);
                    rect.pivot = new Vector2(.5f, .5f); rect.offsetMin = rect.offsetMax = Vector2.zero;
                    rect.localRotation = Quaternion.Euler(0, 0, -index * 90);
                }
        }

        private static TMP_Text HudLabel(string name, Transform parent)
        {
            var label = Label(name, parent);
            var material = new Material(label.fontSharedMaterial) { name = "MinimalHudText" };
            // TMP material is saved as a dedicated shared asset below, avoiding runtime per-label clones.
            const string path = "Assets/PolarityBrawl/Resources/EntryUI/MinimalHudText.mat";
            var shared = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (shared == null)
            {
                material.SetFloat(ShaderUtilities.ID_OutlineWidth, .16f);
                material.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0, 0, 0, .65f));
                AssetDatabase.CreateAsset(material, path); shared = material;
            }
            else Object.DestroyImmediate(material);
            label.fontSharedMaterial = shared;
            return label;
        }
        private static void Assign(SerializedObject target, string field, Object value) => target.FindProperty(field).objectReferenceValue = value;
        private static Sprite Sprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");

        private static RectTransform Node(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = 5;
            if (parent != null) rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(360, 640);
            return rect;
        }

        private static UnityEngine.UI.Image Picture(string name, Transform parent, string sprite, bool sliced = false)
        {
            var image = Node(name, parent).gameObject.AddComponent<UnityEngine.UI.Image>();
            image.sprite = Sprite(sprite); image.color = Color.white; image.raycastTarget = false;
            image.type = sliced ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
            image.preserveAspect = !sliced;
            image.pixelsPerUnitMultiplier = sprite.Contains("card") ? 2.5f : 5f;
            return image;
        }

        private static TMP_Text Label(string name, Transform parent)
        {
            var text = Node(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            text.fontSize = 24;
            text.raycastTarget = false;
            return text;
        }
    }
}
