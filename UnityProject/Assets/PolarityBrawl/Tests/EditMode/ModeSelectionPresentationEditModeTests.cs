using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ModeSelectionPresentationEditModeTests
    {
        private const string HudPath = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private GameObject instance;
        private HomeSurfaceView view;

        [SetUp]
        public void SetUp()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HudPath);
            Assert.That(prefab, Is.Not.Null);
            instance = Object.Instantiate(prefab);
            view = instance.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(view, Is.Not.Null);
        }

        [TearDown]
        public void TearDown()
        {
            if (instance != null) Object.DestroyImmediate(instance);
        }

        [Test]
        public void SavedHomeContainsOnlyCurrentLiveControls()
        {
            Assert.That(view.NameInput, Is.Not.Null);
            Assert.That(view.StartButton, Is.Not.Null);
            var names = view.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToArray();
            foreach (var obsolete in new[] { "Hero", "BestCard", "WinsCard", "SoloButton", "GhostButton", "ConfirmButton", "RevertButton", "RotatePanel" })
                Assert.That(names, Does.Not.Contain(obsolete));
        }

        [Test]
        public void SavedProductionUiContainsNoRemovedFocusRingLayers()
        {
            Assert.That(File.Exists(
                "Assets/PolarityBrawl/Art/Project/UI/WarmPaper/Components/PB_UI_WarmFocus64.png"),
                Is.False);
            var paths = new[]
            {
                HudPath,
                "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity",
                "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity",
                "Assets/PolarityBrawl/Scenes/CityMaps/CityGardens.unity",
                "Assets/PolarityBrawl/Scenes/CityMaps/CityHarbor.unity"
            };
            var removedNames = new[]
            {
                "m_Name: Focus", "m_Name: WarmFocus", "m_Name: WarmSliderFocus",
                "m_Name: WarmPauseFocus", "m_Name: AccessibilityFocusOutline",
                "m_Name: UnifiedFocusOutline", "m_Name: UnifiedSliderFocusOutline",
                "m_Name: UnifiedSliderFocusInner"
            };

            foreach (var path in paths)
            {
                var yaml = File.ReadAllText(path);
                Assert.That(removedNames.All(name => !yaml.Contains(name)), Is.True, path);
            }
        }

    }
}
