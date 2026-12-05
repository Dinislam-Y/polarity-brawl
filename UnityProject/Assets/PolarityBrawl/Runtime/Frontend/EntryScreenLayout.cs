using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    internal static class EntryScreenLayout
    {
        internal static readonly Color Ink = new Color32(8, 22, 85, 255);
        internal static readonly Color MutedInk = new Color32(115, 137, 177, 255);

        internal static Vector2 Prepare(Canvas canvas, RectTransform root)
        {
            var ratio = Mathf.Max(1f, GameplayHudPresenter.BrowserDevicePixelRatio());
            var size = new Vector2(Screen.width, Screen.height) / ratio;
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0, 1);
            root.anchoredPosition = Vector2.zero;
            root.sizeDelta = size;
            root.localScale = Vector3.one / Mathf.Max(.0001f, canvas.rootCanvas.scaleFactor / ratio);
            return size;
        }

        internal static Rect SafeArea(Vector2 size)
        {
            var ratio = Mathf.Max(1f, GameplayHudPresenter.BrowserDevicePixelRatio());
            var area = Screen.safeArea;
            if (area.width <= 0 || area.height <= 0) return new Rect(Vector2.zero, size);
            return new Rect(area.x / ratio, size.y - area.yMax / ratio, area.width / ratio, area.height / ratio);
        }

        internal static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(Mathf.Max(0, width), Mathf.Max(0, height));
            rect.localScale = Vector3.one;
        }

        internal static void Cover(UnityEngine.UI.Image image, Vector2 size)
        {
            var aspect = image.sprite == null ? 1f : image.sprite.rect.width / image.sprite.rect.height;
            var width = Mathf.Max(size.x, size.y * aspect);
            var height = width / aspect;
            Place(image.rectTransform, (size.x - width) / 2, (size.y - height) / 2, width, height);
        }

        internal static void Label(TMP_Text text, string value, float size, Color color, bool wrap = false)
        {
            text.text = value;
            text.font = ApprovedUiLayout.Font;
            text.fontSize = size;
            text.enableAutoSizing = true;
            text.fontSizeMin = size * .78f;
            text.fontSizeMax = size;
            text.fontStyle = FontStyles.Normal;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = wrap;
            text.overflowMode = TextOverflowModes.Truncate;
            text.richText = false;
            text.raycastTarget = false;
        }
    }
}
