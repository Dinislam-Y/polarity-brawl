using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    internal enum ApprovedActionKind
    {
        Primary = 0,
        Secondary = 1,
        Danger = 2,
        Selected = 3,
        Disabled = 4
    }

    /// <summary>Shared live chrome for modal/result surfaces outside the frozen Home/Pause/Settings layouts.</summary>
    internal static class ApprovedWindowChrome
    {
        internal static readonly Color32 Navy = new Color32(9, 10, 71, 255);
        internal static readonly Color32 MutedNavy = new Color32(82, 94, 128, 255);
        internal static readonly Color32 Dim = new Color32(12, 22, 54, 168);
        internal static readonly Color32 Danger = new Color32(221, 112, 96, 255);
        internal static readonly Color32 Selected = new Color32(214, 244, 255, 255);
        internal static readonly Color32 Disabled = new Color32(229, 233, 240, 255);
        private static readonly Dictionary<string, Sprite> Slices = new Dictionary<string, Sprite>();
        private static Font legacyFont;
        internal static Font LegacyFont
        {
            get
            {
                if (legacyFont != null) return legacyFont;
                legacyFont = Resources.Load<Font>("ApprovedUIFont/PTSansBold");
                if (legacyFont == null)
                    throw new InvalidOperationException("Approved UI legacy source font is missing.");
                return legacyFont;
            }
        }

        internal static Sprite PanelSprite => Slice("ReadyModal/pause-panel-ru", 48f);
        internal static Sprite PrimarySprite => Slice("ReadyModal/pause-resume-ru", 18f);
        internal static Sprite SecondarySprite => Slice("ReadyModal/pause-settings-ru", 18f);

        private static Sprite Slice(string path, float border)
        {
            var key = path + ":" + border;
            if (Slices.TryGetValue(key, out var cached) && cached != null) return cached;
            var source = ApprovedUiLayout.Load(path);
            if (source == null) throw new InvalidOperationException("Approved UI sprite missing: " + path);
            cached = Sprite.Create(source.texture, source.rect, new Vector2(.5f, .5f),
                source.pixelsPerUnit, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            cached.name = "ApprovedWindow_" + source.name;
            Slices[key] = cached;
            return cached;
        }
        internal static void SkinPanel(Image image, bool raycast = false)
        {
            if (image == null) return;
            image.sprite = PanelSprite;
            image.type = Image.Type.Sliced;
            image.color = Color.white;
            image.raycastTarget = raycast;
            foreach (var shadow in image.GetComponents<Shadow>()) shadow.enabled = false;
        }

        internal static Image SkinButton(Button button, ApprovedActionKind kind)
        {
            if (button == null) return null;
            var rect = button.transform as RectTransform;
            var face = button.transform.Find("ApprovedWindowFace")?.GetComponent<Image>();
            if (face == null)
            {
                var faceRect = ApprovedUiLayout.Root("ApprovedWindowFace", button.transform);
                ApprovedUiLayout.Stretch(faceRect);
                face = faceRect.gameObject.AddComponent<Image>();
                face.transform.SetAsFirstSibling();
            }

            foreach (var image in button.GetComponentsInChildren<Image>(true))
            {
                if (image == face) continue;
                image.enabled = false;
            }
            face.enabled = true;
            face.raycastTarget = true;
            button.targetGraphic = face;
            button.transition = Selectable.Transition.ColorTint;
            ApplyButtonKind(button, kind);
            if (rect != null) rect.localScale = Vector3.one;
            return face;
        }

        internal static void ApplyButtonKind(Button button, ApprovedActionKind kind)
        {
            if (button == null) return;
            var face = button.transform.Find("ApprovedWindowFace")?.GetComponent<Image>() ??
                       SkinButton(button, kind);
            var primary = kind == ApprovedActionKind.Primary;
            face.sprite = primary ? PrimarySprite : SecondarySprite;
            face.type = Image.Type.Sliced;
            face.color = kind switch
            {
                ApprovedActionKind.Danger => Danger,
                ApprovedActionKind.Selected => Selected,
                ApprovedActionKind.Disabled => Disabled,
                _ => Color.white
            };

            Color labelColor = primary || kind == ApprovedActionKind.Danger
                ? Color.white
                : kind == ApprovedActionKind.Disabled ? (Color)MutedNavy : (Color)Navy;
            foreach (var label in button.GetComponentsInChildren<Text>(true))
            {
                StyleText(label, labelColor, 18f, 12f, 1f, TextAnchor.MiddleCenter);
                StretchLabel(label.rectTransform, 14f);
            }
            var colors = ColorBlock.defaultColorBlock;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(.96f, .99f, 1f, 1f);
            colors.selectedColor = new Color(.90f, .97f, 1f, 1f);
            colors.pressedColor = new Color(.84f, .89f, .94f, 1f);
            colors.disabledColor = new Color(1f, 1f, 1f, .62f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = .075f;
            button.colors = colors;
        }

        internal static void StyleText(Text label, Color color, float cssSize,
            float minimumCss, float logicalPerCss, TextAnchor alignment)
        {
            if (label == null) return;
            label.font = LegacyFont;
            label.fontStyle = FontStyle.Normal;
            label.color = color;
            label.alignment = alignment;
            label.supportRichText = false;
            label.resizeTextForBestFit = true;
            label.fontSize = Mathf.Max(1, Mathf.RoundToInt(cssSize * logicalPerCss));
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(minimumCss * logicalPerCss));
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }
        internal static void StretchLabel(RectTransform rect, float inset)
        {
            if (rect == null) return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, .5f);
            rect.offsetMin = new Vector2(inset, inset * .35f);
            rect.offsetMax = new Vector2(-inset, -inset * .35f);
            rect.localScale = Vector3.one;
        }

        internal static void SetCentered(RectTransform rect, float width, float height)
        {
            if (rect == null) return;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }

        internal static void SetTop(RectTransform rect, float top, float width, float height)
        {
            if (rect == null) return;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -top);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }

        internal static void SetBottom(RectTransform rect, float bottom, float width, float height)
        {
            if (rect == null) return;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, bottom);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }
    }
}
