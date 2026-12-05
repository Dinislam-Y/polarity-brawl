using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using TMPro;

namespace PolarityBrawl.Editor
{
    /// <summary>Authors the live controls decorated by the approved Home presentation.</summary>
    public static class HomeSurfaceBaker
    {
        private const string HudPath = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";

        [MenuItem("Polarity Brawl/Home/Bake Approved Home Controls")]
        public static void Bake()
        {
            var font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            if (font == null) throw new InvalidOperationException("Approved UI font is missing.");
            if (Resources.Load<TextAsset>("ApprovedUI/layout") == null)
                throw new InvalidOperationException("Approved Home layout is missing.");
            var root = PrefabUtility.LoadPrefabContents(HudPath);
            try
            {
                var hud = root.GetComponent<GameplayHudPresenter>();
                if (hud == null || hud.SafeAreaFitter == null)
                    throw new InvalidOperationException("HUD safe-area binding missing.");
                var previous = root.GetComponentInChildren<HomeSurfaceView>(true);
                if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);
                var home = Rect("Home", hud.SafeAreaFitter.transform);
                var view = home.gameObject.AddComponent<HomeSurfaceView>();
                view.Content = Rect("Content", home);
                view.ContentGroup = view.Content.gameObject.AddComponent<CanvasGroup>();
                var inputRect = Rect("NameInput", view.Content);
                view.NameInput = inputRect.gameObject.AddComponent<TMP_InputField>();
                view.NameInput.targetGraphic = inputRect.gameObject.AddComponent<UnityEngine.UI.Image>();
                var viewport = Rect("Viewport", inputRect);
                viewport.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
                view.NameInput.textComponent = Text("Text", viewport, font);
                view.NameInput.textViewport = viewport;
                view.NameInput.lineType = TMP_InputField.LineType.SingleLine;
                view.NameInput.characterLimit = 0;
                view.NameInput.contentType = TMP_InputField.ContentType.Standard;
                view.NameInput.text = "Игрок";
                view.NameInput.selectionColor = new Color32(69, 171, 194, 100);
                view.NameInput.transition = UnityEngine.UI.Selectable.Transition.None;
                view.SettingsButton = Button("Settings", view.Content);
                view.StartButton = Button("Start", view.Content);
                view.AppearanceButton = Button("Appearance", view.Content);
                view.ArenaButton = Button("Arena", view.Content);
                view.Notice = Text("RouteNotice", view.Content, font);
                view.Notice.fontSize = 17;
                view.Notice.color = new Color32(255, 250, 239, 255);
                PolarityBrawl.EditorTools.HomeModeSelectorBaker.AddTo(view);
                var missing = root.GetComponentsInChildren<Transform>(true)
                    .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
                if (missing != 0) throw new InvalidOperationException("HUD has missing scripts: " + missing);
                PrefabUtility.SaveAsPrefabAsset(root, HudPath);
                Debug.Log("PB HOME BAKE saved approved live controls; scene untouched.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // Explicit owner-authorized WebGL build, incremental and isolated in this worktree.
        public static void BuildWebGL()
        {
            var output = Environment.GetEnvironmentVariable("PB_HOME_BUILD_OUTPUT");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("PB_HOME_BUILD_OUTPUT is required.");
            Directory.CreateDirectory(output);
            var originalCompression = PlayerSettings.WebGL.compressionFormat;
            try
            {
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                    locationPathName = output,
                    target = BuildTarget.WebGL,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("Home WebGL build failed: " + report.summary.result);
                File.WriteAllText(Path.Combine(output, "home-build-receipt.json"), JsonUtility.ToJson(new Receipt
                {
                    revision = Environment.GetEnvironmentVariable("PB_HOME_CANDIDATE"),
                    unity = Application.unityVersion,
                    completedUtc = DateTime.UtcNow.ToString("O"),
                    bytes = report.summary.totalSize.ToString(),
                    seconds = report.summary.totalTime.TotalSeconds,
                    sceneSha256 = Hash("Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity"),
                    hudSha256 = Hash(HudPath)
                }, true));
                Debug.Log("PB HOME WEBGL BUILD succeeded: " + output);
            }
            finally { PlayerSettings.WebGL.compressionFormat = originalCompression; AssetDatabase.SaveAssets(); }
        }

        [Serializable] private sealed class Receipt
        {
            public string revision, unity, completedUtc, bytes, sceneSha256, hudSha256;
            public double seconds;
        }
        private static string Hash(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static TMP_Text Text(string name, Transform parent, TMP_FontAsset font)
        {
            var text = Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.text = string.Empty;
            text.font = font;
            text.richText = false;
            text.raycastTarget = false;
            text.alignment = TextAlignmentOptions.Midline;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }

        private static UnityEngine.UI.Button Button(string name, Transform parent)
        {
            var button = Rect(name, parent).gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = button.gameObject.AddComponent<UnityEngine.UI.Image>();
            button.transition = UnityEngine.UI.Selectable.Transition.None;
            return button;
        }
    }
}
