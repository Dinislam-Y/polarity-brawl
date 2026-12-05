using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    // Presentation only: the original confirmation controls retain route ownership and listeners.
    internal sealed class ApprovedExitPresentation : MonoBehaviour
    {
        private readonly Dictionary<Text, TextMeshProUGUI> labels =
            new Dictionary<Text, TextMeshProUGUI>();

        internal void Initialize(RectTransform card, Text title, Text body,
            Button cancel, Button confirm)
        {
            ApprovedWindowChrome.SkinPanel(card.GetComponent<Image>());
            ApprovedWindowChrome.SkinButton(cancel, ApprovedActionKind.Secondary);
            ApprovedWindowChrome.SkinButton(confirm, ApprovedActionKind.Danger);

            Label(title, ApprovedWindowChrome.Navy, TextAlignmentOptions.MidlineLeft);
            Label(body, ApprovedWindowChrome.Navy, TextAlignmentOptions.MidlineLeft);
            Label(cancel.GetComponentInChildren<Text>(true), ApprovedWindowChrome.Navy,
                TextAlignmentOptions.Midline);
            Label(confirm.GetComponentInChildren<Text>(true), Color.white,
                TextAlignmentOptions.Midline);
        }

        private void Label(Text original, Color color, TextAlignmentOptions alignment)
        {
            if (original == null || labels.ContainsKey(original)) return;
            var go = new GameObject("ApprovedExitLabel",
                typeof(RectTransform), typeof(TextMeshProUGUI));
            go.layer = original.gameObject.layer;
            go.transform.SetParent(original.transform, false);
            var rect = (RectTransform)go.transform;
            ApprovedUiLayout.Stretch(rect);
            var label = go.GetComponent<TextMeshProUGUI>();
            label.font = ApprovedUiLayout.Font;
            label.fontSharedMaterial = ApprovedUiLayout.Font.material;
            label.color = color;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.richText = false;
            label.enableAutoSizing = true;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Truncate;
            label.margin = new Vector4(2f, 1f, 2f, 1f);
            labels.Add(original, label);
            original.enabled = false;
        }

        private void LateUpdate()
        {
            foreach (var pair in labels)
            {
                var original = pair.Key;
                var label = pair.Value;
                if (original == null || label == null) continue;
                original.enabled = false;
                label.text = original.text;
                label.fontSizeMax = Mathf.Max(1f, original.fontSize);
                label.fontSizeMin = Mathf.Max(9f, original.fontSize * .62f);
            }
        }
    }
}
