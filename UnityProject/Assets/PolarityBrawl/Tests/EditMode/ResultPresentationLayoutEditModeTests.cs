using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ResultPresentationLayoutEditModeTests
    {
        private GameObject rootObject;
        private RectTransform card;
        private Text title, summary, best;
        private Button primary, secondary;
        private ApprovedGhostResultPresentation presentation;

        [SetUp]
        public void SetUp()
        {
            rootObject = new GameObject("GhostResultPanel", typeof(RectTransform));
            card = new GameObject("ResultCard", typeof(RectTransform), typeof(Image))
                .transform as RectTransform;
            card.SetParent(rootObject.transform, false);
            title = CreateText("ResultTitle");
            summary = CreateText("ResultSummary");
            best = CreateText("BestScore");
            primary = CreateButton("PlayAgainButton");
            secondary = CreateButton("HomeButton");
            presentation = rootObject.AddComponent<ApprovedGhostResultPresentation>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(ApprovedGhostResultPresentation);
            type.GetField("root", flags).SetValue(presentation, rootObject.transform);
            type.GetField("card", flags).SetValue(presentation, card);
            type.GetField("title", flags).SetValue(presentation, title);
            type.GetField("summary", flags).SetValue(presentation, summary);
            type.GetField("best", flags).SetValue(presentation, best);
            type.GetField("primary", flags).SetValue(presentation, primary);
            type.GetField("secondary", flags).SetValue(presentation, secondary);
            type.GetField("initialized", flags).SetValue(presentation, true);
        }

        [TearDown]
        public void TearDown()
        {
            if (rootObject != null) Object.DestroyImmediate(rootObject);
        }

        [TestCase(844f, 390f, 700f, 366f, 36f)]
        [TestCase(390f, 844f, 366f, 520f, 28f)]
        [TestCase(1440f, 900f, 550f, 500f, 36f)]
        [TestCase(1024f, 1366f, 620f, 560f, 36f)]
        public void Apply_KeepsContentInsideCardWithEvenSpacing(float cssWidth,
            float cssHeight, float expectedCardWidth, float expectedCardHeight,
            float minInset)
        {
            presentation.Apply(cssWidth, cssHeight, 1f);
            Assert.That(card.rect.width, Is.EqualTo(expectedCardWidth).Within(0.01f));
            Assert.That(card.rect.height, Is.EqualTo(expectedCardHeight).Within(0.01f));
            Assert.That(card.rect.width,
                Is.LessThanOrEqualTo(cssWidth - 24f + 0.01f));
            Assert.That(card.rect.height,
                Is.LessThanOrEqualTo(cssHeight - 24f + 0.01f));

            var titleRect = (RectTransform)title.transform;
            var summaryRect = (RectTransform)summary.transform;
            var bestRect = (RectTransform)best.transform;
            var primaryRect = (RectTransform)primary.transform;
            var secondaryRect = (RectTransform)secondary.transform;
            foreach (var element in new[] { titleRect, summaryRect, bestRect,
                         primaryRect, secondaryRect })
                Assert.That(element.sizeDelta.x,
                    Is.LessThanOrEqualTo(card.rect.width - minInset * 2f + 0.01f),
                    element.name + " exceeds the horizontal content inset");

            var titleTop = -titleRect.anchoredPosition.y;
            var summaryTop = -summaryRect.anchoredPosition.y;
            var bestTop = -bestRect.anchoredPosition.y;
            var secondaryBottom = secondaryRect.anchoredPosition.y;
            var primaryBottom = primaryRect.anchoredPosition.y;
            var summaryBottom = summaryTop + summaryRect.sizeDelta.y;
            var bestBottom = bestTop + bestRect.sizeDelta.y;
            var secondaryTop = secondaryBottom + secondaryRect.sizeDelta.y;
            var primaryTopFromTop = card.rect.height - primaryBottom -
                                    primaryRect.sizeDelta.y;

            Assert.That(titleTop, Is.GreaterThanOrEqualTo(26f));
            Assert.That(summaryTop - (titleTop + titleRect.sizeDelta.y),
                Is.GreaterThanOrEqualTo(10f));
            Assert.That(bestTop - summaryBottom, Is.GreaterThanOrEqualTo(10f));
            Assert.That(primaryTopFromTop - bestBottom, Is.GreaterThanOrEqualTo(10f));
            Assert.That(primaryBottom - secondaryTop, Is.GreaterThanOrEqualTo(12f));
            Assert.That(secondaryBottom, Is.GreaterThanOrEqualTo(24f));
            Assert.That(primaryRect.sizeDelta.y, Is.GreaterThanOrEqualTo(44f));
            Assert.That(secondaryRect.sizeDelta.y, Is.GreaterThanOrEqualTo(44f));
        }

        [TestCase(0.2737705f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(2f)]
        public void Apply_NormalizesSlicedSpriteScaleToCss(float logicalPerCss)
        {
            presentation.Apply(1440f, 900f, logicalPerCss);
            var expected = 1f / logicalPerCss;
            Assert.That(card.GetComponent<Image>().pixelsPerUnitMultiplier,
                Is.EqualTo(expected).Within(0.001f));
            foreach (var action in new[] { primary, secondary })
                Assert.That(((Image)action.targetGraphic).pixelsPerUnitMultiplier,
                    Is.EqualTo(expected).Within(0.001f), action.name);
            Assert.That(card.rect.width,
                Is.EqualTo(550f * logicalPerCss).Within(0.01f));
            Assert.That(((RectTransform)primary.transform).sizeDelta.x,
                Is.EqualTo((550f - 80f) * logicalPerCss).Within(0.01f));
        }

        [Test]
        public void Apply_AfterResize_SizesContentToCurrentCardBox()
        {
            presentation.Apply(1440f, 900f, 1f);
            presentation.Apply(844f, 390f, 1f);
            Assert.That(card.rect.width, Is.EqualTo(700f).Within(0.01f));
            Assert.That(card.rect.height, Is.EqualTo(366f).Within(0.01f));
            Assert.That(((RectTransform)primary.transform).sizeDelta.x,
                Is.EqualTo(card.rect.width - 80f).Within(0.01f));
        }

        private static Text CreateText(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            return go.GetComponent<Text>();
        }

        private static Button CreateButton(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Button));
            var face = new GameObject("ApprovedWindowFace",
                typeof(RectTransform), typeof(Image));
            face.transform.SetParent(go.transform, false);
            new GameObject("Label", typeof(RectTransform), typeof(Text))
                .transform.SetParent(go.transform, false);
            var button = go.GetComponent<Button>();
            button.targetGraphic = face.GetComponent<Image>();
            return button;
        }
    }
}
