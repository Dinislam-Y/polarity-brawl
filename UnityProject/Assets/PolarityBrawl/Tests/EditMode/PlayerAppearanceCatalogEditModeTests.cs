using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Appearance;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>Appearance catalog contract: roster integrity, fail-closed lookup, unlock policy.</summary>
    public sealed class PlayerAppearanceCatalogEditModeTests
    {
        [Test]
        public void DefinitionsAreUniqueValidAndCategorized()
        {
            var ids = new HashSet<string>();
            var categories = new HashSet<string>();
            foreach (var category in PlayerAppearanceCatalog.Categories)
                Assert.That(categories.Add(category.Id), Is.True,
                    "Duplicate category id: " + category.Id);
            Assert.That(PlayerAppearanceCatalog.Categories.Count, Is.GreaterThanOrEqualTo(2),
                "The appearance catalog must provide multiple categories.");

            var freeCount = 0;
            var lockedCount = 0;
            foreach (var definition in PlayerAppearanceCatalog.Appearances)
            {
                Assert.That(ids.Add(definition.Id), Is.True,
                    "Duplicate appearance id: " + definition.Id);
                Assert.That(PlayerProfileModel.ValidId(definition.Id), Is.True,
                    "Appearance id must satisfy the profile id contract: " + definition.Id);
                Assert.That(categories.Contains(definition.CategoryId), Is.True,
                    "Appearance belongs to an unknown category: " + definition.Id);
                Assert.That(definition.RussianName, Is.Not.Empty);
                Assert.That(definition.EnglishName, Is.Not.Empty);
                if (definition.RewardLocked) lockedCount++;
                else freeCount++;
            }
            Assert.That(freeCount, Is.GreaterThanOrEqualTo(1),
                "At least one usable appearance must stay free.");
            Assert.That(lockedCount, Is.GreaterThanOrEqualTo(1),
                "The catalog must include a reward-locked state.");
        }

        [Test]
        public void DefaultIsFreeAndResolvable()
        {
            var fallback = PlayerAppearanceCatalog.FindById(PlayerAppearanceCatalog.DefaultId);
            Assert.That(fallback, Is.Not.Null);
            Assert.That(fallback.RewardLocked, Is.False);
            Assert.That(PlayerAppearanceCatalog.Resolve(PlayerAppearanceCatalog.DefaultId).Id,
                Is.EqualTo(PlayerAppearanceCatalog.DefaultId));
        }

        [Test]
        public void ResolveFailsClosedToDefault()
        {
            Assert.That(PlayerAppearanceCatalog.Resolve(null).Id,
                Is.EqualTo(PlayerAppearanceCatalog.DefaultId));
            Assert.That(PlayerAppearanceCatalog.Resolve("").Id,
                Is.EqualTo(PlayerAppearanceCatalog.DefaultId));
            Assert.That(PlayerAppearanceCatalog.Resolve("no-such-look").Id,
                Is.EqualTo(PlayerAppearanceCatalog.DefaultId));
        }

        [Test]
        public void UnlockPolicyHonorsGrants()
        {
            var free = PlayerAppearanceCatalog.FindById("mint");
            var locked = PlayerAppearanceCatalog.FindById("aurora");
            Assert.That(free, Is.Not.Null);
            Assert.That(locked, Is.Not.Null);
            Assert.That(locked.RewardLocked, Is.True);

            var profile = PlayerProfileModel.CreateDefault();
            Assert.That(PlayerAppearanceCatalog.IsUnlocked(free, profile), Is.True);
            Assert.That(PlayerAppearanceCatalog.IsUnlocked(locked, profile), Is.False);
            Assert.That(PlayerAppearanceCatalog.IsUnlocked(locked, null), Is.False);

            // A grant under a different placement or item must not unlock the look.
            profile.grants = new[]
            {
                new PublicationGrant { id = "g1", placement = "arena", itemId = "aurora",
                    consumedBy = "" },
                new PublicationGrant { id = "g2", placement = "appearance", itemId = "solar",
                    consumedBy = "" }
            };
            Assert.That(PlayerAppearanceCatalog.IsUnlocked(locked, profile), Is.False);

            profile.grants = new[]
            {
                new PublicationGrant { id = "g3", placement = "appearance", itemId = "aurora",
                    consumedBy = "" }
            };
            Assert.That(PlayerAppearanceCatalog.IsUnlocked(locked, profile), Is.True);
        }
    }
}
