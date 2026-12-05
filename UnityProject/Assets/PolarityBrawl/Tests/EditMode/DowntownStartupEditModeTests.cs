using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>Canonical four-map release roster and honest loading progress.</summary>
    public sealed class DowntownStartupEditModeTests
    {
        [Test]
        public void ReleaseSelectionPolicyOffersAllFourCities()
        {
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.DowntownScenePath, false), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.GrandDistrictsScenePath, false), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.HarborScenePath, false), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.GardensScenePath, false), Is.True);
        }

        [Test]
        public void ReleaseTreatsTheOriginalArenaAsSupportOnly()
        {
            // Menu/frontend host stays in the build and in the catalog identity but cannot be started.
            Assert.That(CityMapSceneCatalog.IsCatalogScene(CityMapSceneCatalog.OriginalScenePath), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.OriginalScenePath, false), Is.False);
        }

        [Test]
        public void ExtendedContextAddsOnlyTheOriginalArenaDiagnostic()
        {
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.OriginalScenePath, true), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.DowntownScenePath, true), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.GrandDistrictsScenePath, true), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.HarborScenePath, true), Is.True);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.GardensScenePath, true), Is.True);
        }

        [Test]
        public void CatalogCardsOfferEveryVisibleMapInEveryContext()
        {
            foreach (var map in CityMapSceneCatalog.Maps)
                Assert.That(CityMapSceneCatalog.IsCardOffered(map),
                    Is.EqualTo(map.IsVisibleInCatalog), map.Id);
        }

        [Test]
        public void ReleaseRosterIsLoadingOriginalAndFourCitiesInOrder()
        {
            Assert.That(CityMapSceneCatalog.ReleaseBuildScenePaths, Is.EqualTo(new[]
            {
                CityMapSceneCatalog.LoadingScenePath,
                CityMapSceneCatalog.OriginalScenePath,
                CityMapSceneCatalog.DowntownScenePath,
                CityMapSceneCatalog.HarborScenePath,
                CityMapSceneCatalog.GardensScenePath,
                CityMapSceneCatalog.GrandDistrictsScenePath
            }));
            Assert.That(CityMapSceneCatalog.ReleaseBuildScenePaths.Distinct().Count(),
                Is.EqualTo(CityMapSceneCatalog.ReleaseBuildScenePaths.Length));
        }

        [Test]
        public void DefaultStartFollowsTheContext()
        {
            Assert.That(CityMapSceneCatalog.DefaultStartScenePathFor(false),
                Is.EqualTo(CityMapSceneCatalog.DowntownScenePath));
            Assert.That(CityMapSceneCatalog.DefaultStartScenePathFor(true),
                Is.EqualTo(CityMapSceneCatalog.GrandDistrictsScenePath));
        }

        [Test]
        public void SmoothAdvanceCannotJumpToNinetyAfterALongFrame()
        {
            // Activation hitches produce large unscaled deltas; the bar must still sweep.
            foreach (var dt in new[] { .2f, 1f, 10f })
            {
                var next = LoadingScreenPresentation.SmoothAdvance(0f, .9f, dt);
                Assert.That(next, Is.EqualTo(.12f).Within(.0001f), $"dt={dt}");
            }
            // Consecutive hitch frames stay monotonic and never overshoot the target.
            var value = 0f;
            for (var i = 0; i < 30; i++)
            {
                var next = LoadingScreenPresentation.SmoothAdvance(value, .9f, .5f);
                Assert.That(next, Is.GreaterThanOrEqualTo(value));
                Assert.That(next, Is.LessThanOrEqualTo(.9f));
                value = next;
            }
            Assert.That(value, Is.EqualTo(.9f).Within(.0001f));
        }

        [Test]
        public void SmoothAdvanceIsMonotonicBoundedAndHonest()
        {
            // Never decreases, never exceeds the measured target.
            Assert.That(LoadingScreenPresentation.SmoothAdvance(0f, .9f, 0f), Is.EqualTo(0f));
            Assert.That(LoadingScreenPresentation.SmoothAdvance(.5f, .4f, .016f), Is.EqualTo(.5f));
            Assert.That(LoadingScreenPresentation.SmoothAdvance(.9f, .9f, .016f), Is.EqualTo(.9f));
            var value = 0f;
            for (var i = 0; i < 120; i++)
            {
                var next = LoadingScreenPresentation.SmoothAdvance(value, .9f, 1f / 60f);
                Assert.That(next, Is.GreaterThanOrEqualTo(value));
                Assert.That(next, Is.LessThanOrEqualTo(.9f));
                value = next;
            }
            Assert.That(value, Is.EqualTo(.9f).Within(.0001f));
        }
    }
}
