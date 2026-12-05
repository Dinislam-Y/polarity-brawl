using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>Source-derived decoration and measured layouts, never complete UI screenshots.</summary>
    internal static class ApprovedUiLayout
    {
        [Serializable] internal sealed class Pack { public Variant[] variants; }
        [Serializable] internal sealed class Variant
        {
            public string id;
            public float width, height;
            public Element[] elements;
            public Copy[] texts;
            public Element Element(string key) => elements?.FirstOrDefault(e => e.id == key);
            public Copy Text(string key) => texts?.FirstOrDefault(e => e.id == key);
        }
        [Serializable] internal sealed class Element
        {
            public string id, sprite, offSprite;
            public float[] rect;
        }
        [Serializable] internal sealed class Copy
        {
            public string id, text, alignment;
            public float[] rect, color;
            public float fontSize;
            public bool baseline;
            public bool bold;
            public float lineAdvance;
        }

        private static Pack pack;
        private static TMP_FontAsset font;
        private static Material pauseTextMaterial;
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        internal static Variant Select(float width, float height, string locale)
        {
            if (pack == null)
            {
                var file = Resources.Load<TextAsset>("ApprovedUI/layout");
                if (file == null) return null;
                pack = JsonUtility.FromJson<Pack>(file.text);
            }
            var device = width > height ? "desktop" : width >= 700 ? "tablet" : "phone";
            var language = locale != null && locale.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
            return pack.variants.FirstOrDefault(v => v.id == device + "-" + language);
        }

        internal static Sprite Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (!Sprites.TryGetValue(path, out var sprite) || sprite == null)
            {
                sprite = Resources.Load<Sprite>("ApprovedUI/" + path);
                Sprites[path] = sprite;
            }
            return sprite;
        }

        internal static TMP_FontAsset Font
        {
            get
            {
                if (font != null) return font;
                var scalable = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
                var source = Resources.Load<Font>("ApprovedUIFont/PTSansBold");
                if (source == null) throw new InvalidOperationException("Approved UI source font is missing.");
                font = TMP_FontAsset.CreateFontAsset(source, 90, 9,
                    UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024,
                    AtlasPopulationMode.Dynamic, true);
                font.name = "ApprovedUiDynamicFont";
                if (scalable != null)
                {
                    var fallback = font;
                    font = UnityEngine.Object.Instantiate(scalable);
                    // TMP owns and destroys the resources of a cloned font. A shallow clone
                    // must not destroy the persisted atlas/material when Play Mode ends.
                    var sourceAtlases = scalable.atlasTextures;
                    var ownedAtlases = new Texture2D[sourceAtlases.Length];
                    for (var index = 0; index < sourceAtlases.Length; index++)
                        if (sourceAtlases[index] != null)
                            ownedAtlases[index] = UnityEngine.Object.Instantiate(sourceAtlases[index]);
                    font.atlasTextures = ownedAtlases;
                    font.material = new Material(scalable.material);
                    if (ownedAtlases.Length > 0) font.material.mainTexture = ownedAtlases[0];
                    font.fallbackFontAssetTable = new List<TMP_FontAsset> { fallback };
                }
                font.boldSpacing = 0;
                return font;
            }
        }

        internal static RectTransform Root(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(.5f, .5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        internal static void Place(RectTransform rect, float[] box, Variant variant,
            float width, float height, float unit)
        {
            var scale = Mathf.Min(width / variant.width, height / variant.height);
            var ox = (width - variant.width * scale) * .5f;
            var oy = (height - variant.height * scale) * .5f;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2((ox + box[0] * scale) * unit,
                -(oy + box[1] * scale) * unit);
            rect.sizeDelta = new Vector2(box[2] * scale * unit, box[3] * scale * unit);
            rect.localScale = Vector3.one;
        }

        internal static UnityEngine.UI.Image Image(string name, Transform parent)
        {
            var image = Root(name, parent).gameObject.AddComponent<UnityEngine.UI.Image>();
            image.raycastTarget = false;
            image.color = Color.white;
            return image;
        }

        internal static TextMeshProUGUI Label(string name, Transform parent)
        {
            var text = Root(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = Font;
            text.raycastTarget = false;
            text.richText = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.margin = Vector4.zero;
            return text;
        }

        internal static void Apply(TextMeshProUGUI label, Copy copy, Variant variant,
            float width, float height, float unit)
        {
            Place(label.rectTransform, copy.rect, variant, width, height, unit);
            label.text = copy.text;
            label.fontSize = copy.fontSize * Mathf.Min(width / variant.width, height / variant.height) * unit;
            label.enableAutoSizing = false;
            label.fontStyle = copy.bold ? FontStyles.Bold : FontStyles.Normal;
            label.characterSpacing = 0;
            label.lineSpacing = 0;
            label.alignment = copy.baseline
                ? (copy.alignment == "left" ? TextAlignmentOptions.BaselineLeft : TextAlignmentOptions.Baseline)
                : (copy.alignment == "left" ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline);
            var divisor = copy.color != null && copy.color.Any(v => v > 1f) ? 255f : 1f;
            label.color = copy.color != null && copy.color.Length >= 3
                ? new Color(copy.color[0] / divisor, copy.color[1] / divisor, copy.color[2] / divisor,
                    copy.color.Length > 3 ? copy.color[3] / divisor : 1f)
                : new Color32(15, 25, 85, 255);
            label.font = Font;
            label.fontSharedMaterial = Font.material;
            if (copy.bold && copy.id.StartsWith("pause-", StringComparison.Ordinal))
            {
                if (pauseTextMaterial == null)
                {
                    pauseTextMaterial = new Material(Font.material);
                    pauseTextMaterial.SetFloat(ShaderUtilities.ID_WeightBold, .75f);
                }
                label.fontSharedMaterial = pauseTextMaterial;
            }
            if (copy.lineAdvance > 0)
                label.lineSpacing = 100f * (copy.lineAdvance / copy.fontSize - Font.faceInfo.lineHeight / Font.faceInfo.pointSize);
        }
    }
}
