using PolarityBrawl.Runtime;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.EditorTools
{
    public static class HomeModeSelectorBaker
    {
        public static void Bake()
        {
            const string path = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                AddTo(root.GetComponentInChildren<HomeSurfaceView>(true));
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
        }

        public static void AddTo(HomeSurfaceView home)
        {
            var existing = home.GetComponentInChildren<HomeModeSelector>(true);
            if (existing != null) { ApplyCards(existing); return; }
            var root = Node("MatchMode", home.Content);
            var selector = root.gameObject.AddComponent<HomeModeSelector>();
            selector.SoloButton = Button("FreePlay", root, out var solo);
            selector.OpponentsButton = Button("Opponents", root, out var opponents);
            selector.SoloLabel = solo;
            selector.OpponentsLabel = opponents;
            var description = Node("Description", root);
            var card = description.gameObject.AddComponent<UnityEngine.UI.Image>();
            card.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/PolarityBrawl/Resources/EntryUI/Art/hud-mode.png");
            card.type = UnityEngine.UI.Image.Type.Sliced;
            card.raycastTarget = false;
            selector.Description = Label("Caption", description);
            // Keep the description container for responsive text layout.
            var text = selector.Description.rectTransform;
            text.anchorMin = Vector2.zero; text.anchorMax = Vector2.one;
            text.offsetMin = text.offsetMax = Vector2.zero;
            ApplyCards(selector);
        }

        private static void ApplyCards(HomeModeSelector selector)
        {
            foreach (var image in selector.GetComponentsInChildren<UnityEngine.UI.Image>(true))
            {
                image.enabled = true;
                if (image.transform == selector.Description.transform.parent)
                {
                    image.sprite = null;
                    image.type = UnityEngine.UI.Image.Type.Simple;
                    image.color = new Color32(16, 23, 34, 155);
                    image.raycastTarget = false;
                    continue;
                }
                image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                    "Assets/PolarityBrawl/Resources/EntryUI/Art/loading-card.png");
                image.type = UnityEngine.UI.Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 8;
            }
        }

        private static RectTransform Node(string name, Transform parent)
        {
            var node = new GameObject(name, typeof(RectTransform));
            node.layer = parent.gameObject.layer;
            var rect = (RectTransform)node.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static TMP_Text Label(string name, Transform parent)
        {
            var label = Node(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/PolarityBrawl/Resources/ApprovedUIFont/Scalable.asset");
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6, 0); rect.offsetMax = new Vector2(-6, 0);
            return label;
        }

        private static UnityEngine.UI.Button Button(string name, Transform parent, out TMP_Text label)
        {
            var rect = Node(name, parent);
            var face = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            face.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/PolarityBrawl/Resources/EntryUI/Art/hud-mode.png");
            face.type = UnityEngine.UI.Image.Type.Sliced;
            face.raycastTarget = true;
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = face;
            button.transition = UnityEngine.UI.Selectable.Transition.None;
            label = Label("Caption", rect);
            return button;
        }
    }
}
