using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// R4 voluntary rewarded stronger-start: pending-boost predicate, fail-closed request/consume
    /// gates without a provider, grant-merge consume persistence, and localization parity.
    /// </summary>
    public sealed class StrongerStartRewardEditModeTests
    {
        private sealed class MemoryStore : ILocalSettingsStore
        {
            public readonly System.Collections.Generic.Dictionary<string, string> Strings =
                new System.Collections.Generic.Dictionary<string, string>();
            public bool HasKey(string key) => Strings.ContainsKey(key);
            public string ReadString(string key) => Strings.TryGetValue(key, out var v) ? v : string.Empty;
            public float ReadFloat(string key) => 1f;
            public void WriteString(string key, string value) => Strings[key] = value;
            public void DeleteKey(string key) => Strings.Remove(key);
            public void Flush() { }
        }

        private MemoryStore store;

        [SetUp]
        public void SetUp()
        {
            store = new MemoryStore();
            PlayerProfileService.ResetForTests(store);
            PublicationServices.ConsumeStrongerStartForTests = null;
        }

        [TearDown]
        public void TearDown()
        {
            PublicationServices.ConsumeStrongerStartForTests = null;
            PlayerProfileService.ResetForTests(new PlayerPrefsLocalSettingsStore());
        }

        private static PublicationGrant Grant(string id, string placement, string itemId,
            string consumedBy = null) =>
            new PublicationGrant
            { id = id, placement = placement, itemId = itemId, consumedBy = consumedBy };

        [Test]
        public void PendingStrongerStart_IsTrueOnlyForAnUnconsumedStrongerStartReceipt()
        {
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(null), Is.False);
            var profile = PlayerProfileModel.CreateDefault();
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(profile), Is.False);

            profile.grants = new[] { Grant("tx-app", "appearance", "aurora") };
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(profile), Is.False,
                "An appearance receipt is not a pending Solo boost.");

            profile.grants = new[] { Grant("tx-used", "stronger-start", "diameter-x2", "solo-run-7") };
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(profile), Is.False,
                "A consumed receipt must never re-arm the offer.");

            profile.grants = new[]
            {
                Grant("tx-used", "stronger-start", "diameter-x2", "solo-run-7"),
                Grant("tx-new", "stronger-start", "diameter-x2")
            };
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(profile), Is.True);
        }

        [Test]
        public void RewardRequest_RejectsUnconfirmedUnknownPlacementAndOfflineProvider()
        {
            var services = new GameObject("ps").AddComponent<PublicationServices>();
            try
            {
                var unconfirmed = services.RequestRewardAsync("stronger-start", "diameter-x2", false);
                Assert.That(unconfirmed.Result.Succeeded, Is.False);
                Assert.That(unconfirmed.Result.state, Is.EqualTo("unavailable"));

                // Without an initialized provider snapshot everything fails closed.
                var cold = services.RequestRewardAsync("stronger-start", "diameter-x2", true);
                Assert.That(cold.Result.state, Is.EqualTo("unavailable"));

                // With a writable local store the placement whitelist is the next gate.
                services.OnPublicationChanged(
                    "{\"status\":{\"initialized\":true,\"storage\":\"local\",\"cloud\":\"unavailable\"," +
                    "\"ad\":\"unavailable\",\"error\":\"\"},\"profile\":{\"version\":2}}");
                var badPlacement = services.RequestRewardAsync("iap", "coins", true);
                Assert.That(badPlacement.Result.state, Is.EqualTo("unavailable"));

                // A valid request still cannot grant in the Editor: the provider double is absent.
                var noProvider = services.RequestRewardAsync("stronger-start", "diameter-x2", true);
                Assert.That(noProvider.Result.state, Is.EqualTo("unavailable"));
                Assert.That(PlayerProfileService.Profile.grants.Length, Is.EqualTo(0),
                    "A rejected request must not create a grant.");
            }
            finally { Object.DestroyImmediate(services.gameObject); }
        }

        [Test]
        public void ConsumeStrongerStart_FailsClosedWithoutProviderHook()
        {
            var services = new GameObject("ps").AddComponent<PublicationServices>();
            try
            {
                Assert.That(services.TryConsumeStrongerStart("solo-run-1"), Is.False,
                    "No provider and no test hook must mean consume is a no-op.");
                Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                    Is.False);
            }
            finally { Object.DestroyImmediate(services.gameObject); }
        }

        [Test]
        public void MergedConsumeReceipt_DisarmsThePendingBoost()
        {
            var remote = PlayerProfileModel.CreateDefault();
            remote.grants = new[] { Grant("tx-1", "stronger-start", "diameter-x2") };
            var services = new GameObject("ps").AddComponent<PublicationServices>();
            try
            {
                PlayerProfileService.AttachPublication(services);
                services.OnPublicationChanged(JsonUtility.ToJson(new PublicationSnapshot
                { profile = PlayerProfileService.ToPublication(remote) }));
                Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                    Is.True, "The merged unconsumed receipt arms the boost.");

                remote.grants = new[] { Grant("tx-1", "stronger-start", "diameter-x2", "solo-run-3") };
                services.OnPublicationChanged(JsonUtility.ToJson(new PublicationSnapshot
                { profile = PlayerProfileService.ToPublication(remote) }));
                Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                    Is.False, "The consumed receipt must persist through the merge.");
            }
            finally { Object.DestroyImmediate(services.gameObject); }
        }

        [Test]
        public void RewardKeys_ExistInEveryLocale()
        {
            var keys = new[]
            {
                UiTextKey.RewardStrongerStartArmed,
                UiTextKey.RewardUnavailable,
                UiTextKey.RewardNotGranted,
                UiTextKey.RewardStrongerStartArmedLabel
            };
            foreach (var key in keys)
            {
                var en = UiTextCatalog.Get(UiTextCatalog.FallbackLocale, key);
                var ru = UiTextCatalog.Get(UiTextCatalog.RussianLocale, key);
                var qa = UiTextCatalog.Get(UiTextCatalog.LongQaLocale, key);
                Assert.That(en, Is.Not.Null.And.Not.Empty, key.ToString());
                Assert.That(ru, Is.Not.Null.And.Not.Empty, key.ToString());
                Assert.That(qa, Is.Not.Null.And.Not.Empty, key.ToString());
                Assert.That(ru, Is.Not.EqualTo(en), key + " must be translated.");
                Assert.That(qa, Is.Not.EqualTo(en), key + " must expand in the long-QA locale.");
            }
            Assert.DoesNotThrow(UiTextCatalog.ValidateOrThrow);
        }
    }
}
