using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Appearance;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// Appearance route vertical slice: open the catalog, select a free look, verify the profile
    /// persists it, return Home with state preserved, and confirm the rim tint reaches the session.
    /// </summary>
    public sealed class AppearanceCatalogPlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        private PlayerProfile profileBefore;

        [UnitySetUp]
        public IEnumerator LoadSupportScene()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var prepared = PlayerProfileModel.Copy(profileBefore);
            prepared.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(prepared);
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreProfile()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            yield break;
        }

        [UnityTest]
        public IEnumerator AppearanceRouteOpensSelectsPersistsAndReturnsHome()
        {
            var flow = FrontendFlowController.Active;
            Assert.That(flow, Is.Not.Null);
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home));

            flow.OpenAppearance();
            yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Appearance));

            var catalog = Object.FindFirstObjectByType<AppearanceCatalogController>();
            Assert.That(catalog, Is.Not.Null);
            Assert.That(catalog.IsVisible, Is.True);

            // Choose a free, non-default look through its ordinary card button.
            var target = PlayerAppearanceCatalog.FindById("mint");
            Assert.That(target, Is.Not.Null);
            var cardButton = FindCardButton(catalog, "mint");
            Assert.That(cardButton, Is.Not.Null, "The mint card button must exist.");
            cardButton.onClick.Invoke();
            yield return null;

            Assert.That(PlayerProfileService.Profile.selectedAppearance, Is.EqualTo("mint"));

            // Category navigation: the locked look lives under "signal".
            var signalChip = catalog.CatalogRoot.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(button => button.name == "Category_signal");
            Assert.That(signalChip, Is.Not.Null);
            signalChip.onClick.Invoke();
            yield return null;

            // Locked card stays locked and never writes the profile.
            var lockedButton = FindCardButton(catalog, "aurora");
            Assert.That(lockedButton, Is.Not.Null);
            Assert.That(lockedButton.transform.parent.gameObject.activeSelf, Is.True,
                "The signal category must show the aurora card.");
            lockedButton.onClick.Invoke();
            yield return null;
            Assert.That(PlayerProfileService.Profile.selectedAppearance, Is.EqualTo("mint"));

            // Back restores Home through the frontend-owned close path.
            var closeButton = catalog.CatalogRoot.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(button => button.name == "Close");
            Assert.That(closeButton, Is.Not.Null);
            closeButton.onClick.Invoke();
            yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home));

            // The session tint follows the persisted selection once the presentation applies.
            var session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            var deadline = Time.realtimeSinceStartup + 5f;
            while ((!session.RimTintApplied ||
                    session.AppliedRimTint != (Color)target.RimColor) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(session.RimTintApplied, Is.True);
            Assert.That(session.AppliedRimTint, Is.EqualTo((Color)target.RimColor));
        }

        [UnityTest]
        public IEnumerator UnknownStoredAppearanceFallsBackToDefault()
        {
            var broken = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            broken.selectedAppearance = "ghost-look-404";
            PlayerProfileService.ReplaceForTests(broken);
            yield return null;

            var resolved = PlayerAppearanceCatalog.Resolve(
                PlayerProfileService.Profile.selectedAppearance);
            Assert.That(resolved.Id, Is.EqualTo(PlayerAppearanceCatalog.DefaultId));

            var session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            var deadline = Time.realtimeSinceStartup + 5f;
            while ((!session.RimTintApplied ||
                    session.AppliedRimTint != (Color)PlayerAppearanceCatalog.AuthoredRimColor) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(session.AppliedRimTint,
                Is.EqualTo((Color)PlayerAppearanceCatalog.AuthoredRimColor));
        }

        private static Button FindCardButton(AppearanceCatalogController catalog, string appearanceId)
        {
            return catalog.CatalogRoot.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(button => button.name == "Select" &&
                    button.transform.parent != null &&
                    button.transform.parent.name == "Card_" + appearanceId);
        }
    }
}
