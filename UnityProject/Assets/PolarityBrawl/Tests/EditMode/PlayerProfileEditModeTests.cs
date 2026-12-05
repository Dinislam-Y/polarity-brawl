using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>Unified v2 player profile: migration, merge, corruption, offline behavior.</summary>
    public sealed class PlayerProfileEditModeTests
    {
        private sealed class MemoryStore : ILocalSettingsStore
        {
            public readonly Dictionary<string, string> Strings = new Dictionary<string, string>();
            public readonly Dictionary<string, float> Floats = new Dictionary<string, float>();
            public bool ThrowOnWrite;
            public bool HasKey(string key) => Strings.ContainsKey(key) || Floats.ContainsKey(key);
            public string ReadString(string key) => Strings.TryGetValue(key, out var v) ? v : string.Empty;
            public float ReadFloat(string key) => Floats.TryGetValue(key, out var v) ? v : 1f;
            public void WriteString(string key, string value)
            {
                if (ThrowOnWrite) throw new System.InvalidOperationException("store-full");
                Strings[key] = value;
            }
            public void DeleteKey(string key) { Strings.Remove(key); Floats.Remove(key); }
            public void Flush() { }
        }

        private MemoryStore store;

        [SetUp]
        public void SetUp()
        {
            store = new MemoryStore();
            PlayerProfileService.ResetForTests(store);
        }

        [TearDown]
        public void TearDown() => PlayerProfileService.ResetForTests(new PlayerPrefsLocalSettingsStore());

        [Test]
        public void FreshProfileGetsDefaultsAndPersistsV2()
        {
            var profile = PlayerProfileService.Profile;
            Assert.That(profile.version, Is.EqualTo(2));
            Assert.That(profile.selectedMode, Is.EqualTo(PlayerProfileModel.SoloModeValue));
            Assert.That(PlayerProfileService.LoadStatus, Is.EqualTo(PlayerProfileLoadStatus.DefaultsCreated));
            Assert.That(store.Strings.ContainsKey(PlayerProfileService.StorageKey), Is.True);
        }

        [Test]
        public void LegacyKeysMigrateThenAreRemoved()
        {
            store.Floats[GhostBattleFlowController.LocalBestScoreKey] = 42f;
            store.Floats[HomeModeSelector.PreferenceKey] = 1f;
            store.Floats[FirstMatchTutorialPresentation.CompletionKey] = 1f;
            store.Strings[UiLocalizationController.SavedLocaleKey] = "ru";
            PlayerProfileService.ResetForTests(store);

            var profile = PlayerProfileService.Profile;
            Assert.That(PlayerProfileService.LoadStatus, Is.EqualTo(PlayerProfileLoadStatus.MigratedLegacy));
            Assert.That(profile.bestScoreHalfUnits, Is.EqualTo(42));
            Assert.That(profile.selectedMode, Is.EqualTo(PlayerProfileModel.GhostModeValue));
            Assert.That(profile.tutorialCompleted, Is.True);
            Assert.That(profile.locale, Is.EqualTo("ru"));
            Assert.That(store.HasKey(GhostBattleFlowController.LocalBestScoreKey), Is.False);
            Assert.That(store.HasKey(HomeModeSelector.PreferenceKey), Is.False);
            Assert.That(store.HasKey(UiLocalizationController.SavedLocaleKey), Is.False);
            Assert.That(store.HasKey(FirstMatchTutorialPresentation.CompletionKey), Is.False);
        }

        [Test]
        public void CorruptPayloadIsQuarantinedAndDefaultsApply()
        {
            store.Strings[PlayerProfileService.StorageKey] = "{not-json";
            PlayerProfileService.ResetForTests(store);
            var profile = PlayerProfileService.Profile;
            Assert.That(PlayerProfileService.LoadStatus,
                Is.EqualTo(PlayerProfileLoadStatus.RecoveredCorruptPayload));
            Assert.That(profile.version, Is.EqualTo(2));
            Assert.That(store.Strings[PlayerProfileService.CorruptQuarantineKey],
                Is.EqualTo("{not-json"));
            Assert.That(store.Strings[PlayerProfileService.StorageKey], Does.Contain("\"version\":2"));
        }

        [Test]
        public void UnknownVersionIsQuarantinedNotLoaded()
        {
            store.Strings[PlayerProfileService.StorageKey] =
                "{\"version\":99,\"name\":\"x\",\"bestScoreHalfUnits\":9}";
            PlayerProfileService.ResetForTests(store);
            var profile = PlayerProfileService.Profile;
            Assert.That(PlayerProfileService.LoadStatus,
                Is.EqualTo(PlayerProfileLoadStatus.RecoveredUnknownVersion));
            Assert.That(profile.bestScoreHalfUnits, Is.EqualTo(0));
            Assert.That(store.Strings[PlayerProfileService.CorruptQuarantineKey], Does.Contain("99"));
        }

        [Test]
        public void MergeIsMonotonicAndLastWriterWins()
        {
            var local = PlayerProfileModel.CreateDefault();
            local.bestScoreHalfUnits = 100;
            local.tutorialCompleted = true;
            local.name = "old"; local.nameUpdatedAt = 10;
            local.locale = "ru"; local.localeUpdatedAt = 5;
            local.selectedArena = "arena-a"; local.selectedMode = 0; local.selectionUpdatedAt = 3;
            local.grants = new[] { new PublicationGrant { id = "g1", placement = "appearance",
                itemId = "look-1", consumedBy = "" } };

            var remote = PlayerProfileModel.CreateDefault();
            remote.bestScoreHalfUnits = 60;
            remote.tutorialCompleted = false;
            remote.name = "new"; remote.nameUpdatedAt = 20;
            remote.locale = "en"; remote.localeUpdatedAt = 4;
            remote.selectedArena = "arena-b"; remote.selectedMode = 1; remote.selectionUpdatedAt = 9;
            remote.grants = new[] { new PublicationGrant { id = "g2", placement = "stronger-start",
                itemId = "boost", consumedBy = "" } };

            var merged = PlayerProfileModel.Merge(local, remote);
            Assert.That(merged.bestScoreHalfUnits, Is.EqualTo(100));
            Assert.That(merged.tutorialCompleted, Is.True);
            Assert.That(merged.name, Is.EqualTo("new"));
            Assert.That(merged.locale, Is.EqualTo("ru"));
            Assert.That(merged.selectedArena, Is.EqualTo("arena-b"));
            Assert.That(merged.selectedMode, Is.EqualTo(1));
            Assert.That(merged.grants.Length, Is.EqualTo(2));
        }

        [Test]
        public void MergeRejectsConflictingGrantReceipts()
        {
            var local = PlayerProfileModel.CreateDefault();
            local.grants = new[] { new PublicationGrant { id = "g1", placement = "appearance",
                itemId = "look-1", consumedBy = "" } };
            var remote = PlayerProfileModel.CreateDefault();
            remote.grants = new[] { new PublicationGrant { id = "g1", placement = "arena",
                itemId = "other", consumedBy = "" } };
            Assert.That(PlayerProfileModel.Merge(local, remote), Is.Null);
        }

        [Test]
        public void MergeKeepsRemoteProgressWhenLocalIsInvalid()
        {
            var remote = PlayerProfileModel.CreateDefault();
            remote.bestScoreHalfUnits = 7;
            var merged = PlayerProfileModel.Merge(null, remote);
            Assert.That(merged.bestScoreHalfUnits, Is.EqualTo(7));
        }

        [Test]
        public void MutatorsPersistAndStampMonotonically()
        {
            PlayerProfileService.SetPlayerName("  Тест  ");
            PlayerProfileService.SetLocale("ru");
            PlayerProfileService.SetMode(FrontendMatchMode.GhostBattle);
            PlayerProfileService.SetSelection("look-1", "arena-1");
            PlayerProfileService.RecordBestScore(50);
            PlayerProfileService.RecordBestScore(30);
            PlayerProfileService.CompleteTutorial();

            var profile = PlayerProfileService.Profile;
            Assert.That(profile.name, Is.EqualTo("Тест"));
            Assert.That(profile.locale, Is.EqualTo("ru"));
            Assert.That(profile.selectedMode, Is.EqualTo(1));
            Assert.That(profile.selectedAppearance, Is.EqualTo("look-1"));
            Assert.That(profile.selectedArena, Is.EqualTo("arena-1"));
            Assert.That(profile.bestScoreHalfUnits, Is.EqualTo(50));
            Assert.That(profile.tutorialCompleted, Is.True);
            Assert.That(profile.nameUpdatedAt, Is.GreaterThan(0));
            Assert.That(profile.selectionUpdatedAt, Is.GreaterThan(0));
            Assert.That(profile.localeUpdatedAt, Is.GreaterThan(0));

            // Persisted payload must survive a cold reload with identical content.
            PlayerProfileService.ResetForTests(store);
            var reloaded = PlayerProfileService.Profile;
            Assert.That(PlayerProfileModel.Equivalent(reloaded, profile), Is.True);
        }

        [Test]
        public void V1LocalPayloadMigratesToV2()
        {
            var legacy = new PublicationProfileV1
            {
                version = 1, name = "oldie", nameUpdatedAt = 11,
                selectedAppearance = "look-9", selectedArena = "arena-9", selectionUpdatedAt = 7,
                bestScoreHalfUnits = 33,
                grants = new[] { new PublicationGrant { id = "g1", placement = "appearance",
                    itemId = "look-9", consumedBy = "" } }
            };
            store.Strings[PlayerProfileService.StorageKey] = JsonUtility.ToJson(legacy);
            PlayerProfileService.ResetForTests(store);
            var profile = PlayerProfileService.Profile;
            Assert.That(PlayerProfileService.LoadStatus, Is.EqualTo(PlayerProfileLoadStatus.MigratedLegacy));
            Assert.That(profile.version, Is.EqualTo(2));
            Assert.That(profile.name, Is.EqualTo("oldie"));
            Assert.That(profile.selectedArena, Is.EqualTo("arena-9"));
            Assert.That(profile.bestScoreHalfUnits, Is.EqualTo(33));
            Assert.That(profile.grants.Length, Is.EqualTo(1));
        }

        [Test]
        public void StorageFailureKeepsDefaultsWithoutThrowing()
        {
            store.ThrowOnWrite = true;
            PlayerProfileService.ResetForTests(store);
            var profile = PlayerProfileService.Profile;
            Assert.That(profile, Is.Not.Null);
            Assert.That(PlayerProfileService.StorageAvailable, Is.False);
            Assert.DoesNotThrow(() => PlayerProfileService.RecordBestScore(5));
            Assert.That(PlayerProfileService.Profile.bestScoreHalfUnits, Is.EqualTo(5));
        }

        [Test]
        public void RemotePublicationSnapshotMergesIntoLocalProfile()
        {
            var remote = PlayerProfileModel.CreateDefault();
            remote.name = "cloud"; remote.nameUpdatedAt = 500;
            remote.bestScoreHalfUnits = 999;
            remote.tutorialCompleted = true;
            var snapshot = new PublicationSnapshot { profile = PlayerProfileService.ToPublication(remote) };
            var json = JsonUtility.ToJson(snapshot);

            var target = new GameObject("ps").AddComponent<PublicationServices>();
            try
            {
                // EditMode never runs Awake; attach explicitly as the runtime bootstrap does.
                PlayerProfileService.AttachPublication(target);
                target.OnPublicationChanged(json);
                var profile = PlayerProfileService.Profile;
                Assert.That(profile.name, Is.EqualTo("cloud"));
                Assert.That(profile.bestScoreHalfUnits, Is.EqualTo(999));
                Assert.That(profile.tutorialCompleted, Is.True);
                // The merged result is also durably local now.
                Assert.That(store.Strings[PlayerProfileService.StorageKey], Does.Contain("\"cloud\""));
            }
            finally { Object.DestroyImmediate(target.gameObject); }
        }
    }
}
