using System;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    internal enum CampaignProfileCommitStatus
    {
        Rejected = 0,
        Committed = 1,
        RecoveryRequired = 2
    }

    /// <summary>
    /// Single writer for the canonical player profile. Owns the local durable copy
    /// (offline source of truth), migrates the legacy scattered PlayerPrefs keys once, and
    /// mirrors the merged profile to the publication/cloud store when a provider is live.
    /// Gameplay and UI never write profile fields anywhere else.
    /// </summary>
    public static class PlayerProfileService
    {
        public const string StorageKey = "pb.player-profile.v2";
        public const string CorruptQuarantineKey = "pb.player-profile.v2.corrupt";

        private static ILocalSettingsStore store = new PlayerPrefsLocalSettingsStore();
        private static PlayerProfile profile;
        private static bool loaded;
        private static PublicationServices publication;
        private static bool profileRecoveryRequired;
        private static string recoveryTransactionId = string.Empty;
        private static string recoveryPreviousSerialized = string.Empty;
        private static string recoveryCandidateSerialized = string.Empty;
        private static PlayerProfile recoveryPreviousProfile;
        private static PlayerProfile recoveryCandidateProfile;

        public static PlayerProfile Profile { get { EnsureLoaded(); return profile; } }
        public static PlayerProfileLoadStatus LoadStatus { get; private set; }
            = PlayerProfileLoadStatus.NotLoaded;
        public static bool StorageAvailable { get; private set; } = true;
        public static bool ProfileRecoveryRequired { get { EnsureLoaded(); return profileRecoveryRequired; } }
        internal static string RecoveryTransactionId => recoveryTransactionId;
        public static event Action<PlayerProfile> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            store = new PlayerPrefsLocalSettingsStore();
            profile = null;
            loaded = false;
            publication = null;
            LoadStatus = PlayerProfileLoadStatus.NotLoaded;
            StorageAvailable = true;
            ClearProfileRecovery();
            Changed = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap() => EnsureLoaded();

        /// <summary>Test seam: swap the durable store and reload from a clean slate.</summary>
        internal static void ResetForTests(ILocalSettingsStore testStore)
        {
            if (publication != null) publication.Changed -= OnPublicationSnapshot;
            publication = null;
            store = testStore ?? new PlayerPrefsLocalSettingsStore();
            profile = null;
            loaded = false;
            LoadStatus = PlayerProfileLoadStatus.NotLoaded;
            StorageAvailable = true;
            ClearProfileRecovery();
            Changed = null;
        }

        /// <summary>Test seam: replace the loaded profile through the normal validated commit path.</summary>
        internal static void ReplaceForTests(PlayerProfile payload)
        {
            EnsureLoaded();
            Commit(PlayerProfileModel.Copy(payload));
        }

        /// <summary>Called by PublicationServices when the provider-side store comes up.</summary>
        internal static void AttachPublication(PublicationServices services)
        {
            if (services == null || ReferenceEquals(publication, services)) return;
            if (publication != null) publication.Changed -= OnPublicationSnapshot;
            publication = services;
            publication.Changed += OnPublicationSnapshot;
            if (publication.Current.status.initialized)
                MergeRemoteIntoLocal(publication.Current.profile);
        }

        internal static void DetachPublication(PublicationServices services)
        {
            if (!ReferenceEquals(publication, services)) return;
            publication.Changed -= OnPublicationSnapshot;
            publication = null;
        }

        public static FrontendMatchMode RememberedMode =>
            Profile.selectedMode == PlayerProfileModel.GhostModeValue
                ? FrontendMatchMode.GhostBattle : FrontendMatchMode.Solo;

        public static void SetPlayerName(string value)
        {
            EnsureLoaded();
            var next = PlayerProfileModel.Copy(profile);
            next.name = (value ?? string.Empty).Trim();
            if (next.name.Length > PlayerProfileModel.MaxNameLength)
                next.name = next.name.Substring(0, PlayerProfileModel.MaxNameLength);
            next.nameUpdatedAt = NextStamp(profile.nameUpdatedAt);
            Commit(next);
        }

        public static void SetLocale(string value)
        {
            EnsureLoaded();
            if (!PlayerProfileModel.ValidLocale(value)) return;
            var normalized = value ?? string.Empty;
            if (profile.locale == normalized) return;
            var next = PlayerProfileModel.Copy(profile);
            next.locale = normalized;
            next.localeUpdatedAt = NextStamp(profile.localeUpdatedAt);
            Commit(next);
        }

        public static void SetMode(FrontendMatchMode mode)
        {
            EnsureLoaded();
            var value = mode == FrontendMatchMode.GhostBattle
                ? PlayerProfileModel.GhostModeValue : PlayerProfileModel.SoloModeValue;
            if (profile.selectedMode == value) return;
            var next = PlayerProfileModel.Copy(profile);
            next.selectedMode = value;
            next.selectionUpdatedAt = NextStamp(profile.selectionUpdatedAt);
            Commit(next);
        }

        public static void SetSelection(string appearanceId, string arenaId)
        {
            EnsureLoaded();
            // null keeps the stored side; an explicit empty string clears it.
            var appearance = appearanceId ?? profile.selectedAppearance;
            var arena = arenaId ?? profile.selectedArena;
            if (!PlayerProfileModel.ValidId(appearance, true) ||
                !PlayerProfileModel.ValidId(arena, true)) return;
            if (profile.selectedAppearance == appearance && profile.selectedArena == arena) return;
            var next = PlayerProfileModel.Copy(profile);
            next.selectedAppearance = appearance;
            next.selectedArena = arena;
            next.selectionUpdatedAt = NextStamp(profile.selectionUpdatedAt);
            Commit(next);
        }

        public static void RecordBestScore(int scoreHalfUnits)
        {
            EnsureLoaded();
            var clamped = Mathf.Clamp(scoreHalfUnits, 0, int.MaxValue);
            if (clamped <= profile.bestScoreHalfUnits) return;
            var next = PlayerProfileModel.Copy(profile);
            next.bestScoreHalfUnits = clamped;
            Commit(next);
        }

        public static void CompleteTutorial()
        {
            EnsureLoaded();
            if (profile.tutorialCompleted) return;
            var next = PlayerProfileModel.Copy(profile);
            next.tutorialCompleted = true;
            Commit(next);
        }

        public static bool Owns(string placement, string itemId)
        {
            EnsureLoaded();
            foreach (var grant in profile.grants ?? Array.Empty<PublicationGrant>())
                if (grant != null && grant.placement == placement && grant.itemId == itemId)
                    return true;
            return false;
        }

        private static void OnPublicationSnapshot(PublicationSnapshot snapshot) =>
            MergeRemoteIntoLocal(snapshot?.profile);

        private static void MergeRemoteIntoLocal(PublicationProfile remote)
        {
            if (remote == null) return;
            EnsureLoaded();
            if (profileRecoveryRequired) return;
            var merged = PlayerProfileModel.Merge(profile, FromPublication(remote));
            // A conflicting remote grant receipt must not damage the intact local profile.
            if (merged == null) return;
            var changed = !PlayerProfileModel.Equivalent(merged, profile);
            if (!changed) return;
            profile = merged;
            PersistLocal();
            PushToPublication();
            Changed?.Invoke(profile);
        }

        /// <summary>Publication snapshots share the v2 wire plus Campaign extension shape.</summary>
        internal static PlayerProfile FromPublication(PublicationProfile value) =>
            value == null ? null : new PlayerProfile
            {
                version = value.version,
                name = value.name,
                nameUpdatedAt = value.nameUpdatedAt,
                locale = value.locale,
                localeUpdatedAt = value.localeUpdatedAt,
                selectedMode = value.selectedMode,
                selectedAppearance = value.selectedAppearance,
                selectedArena = value.selectedArena,
                selectionUpdatedAt = value.selectionUpdatedAt,
                bestScoreHalfUnits = value.bestScoreHalfUnits,
                tutorialCompleted = value.tutorialCompleted,
                grants = value.grants,
                campaign = CampaignProfileModel.Copy(value.campaign)
            };

        internal static PublicationProfile ToPublication(PlayerProfile value) =>
            value == null ? null : new PublicationProfile
            {
                version = value.version,
                name = value.name,
                nameUpdatedAt = value.nameUpdatedAt,
                locale = value.locale,
                localeUpdatedAt = value.localeUpdatedAt,
                selectedMode = value.selectedMode,
                selectedAppearance = value.selectedAppearance,
                selectedArena = value.selectedArena,
                selectionUpdatedAt = value.selectionUpdatedAt,
                bestScoreHalfUnits = value.bestScoreHalfUnits,
                tutorialCompleted = value.tutorialCompleted,
                grants = value.grants,
                campaign = CampaignProfileModel.Copy(value.campaign)
            };

        /// <summary>
        /// Campaign-only compare-and-commit seam. A double persistence failure enters an
        /// explicit recovery gate instead of pretending that durable storage was unchanged.
        /// </summary>
        internal static CampaignProfileCommitStatus TryCommitCampaignProfile(
            PlayerProfile expectedCurrent,
            PlayerProfile next,
            string transactionId,
            out string reason)
        {
            EnsureLoaded();
            reason = string.Empty;
            if (profileRecoveryRequired)
                return TryReconcileCampaignCommit(expectedCurrent, next, transactionId, out reason);
            if (!PlayerProfileModel.Equivalent(profile, expectedCurrent))
            {
                reason = "PROFILE_CHANGED";
                return CampaignProfileCommitStatus.Rejected;
            }
            var validated = PlayerProfileModel.Validate(next);
            if (validated == null || !PlayerProfileModel.WithinSizeLimit(validated))
            {
                reason = "PROFILE_INVALID";
                return CampaignProfileCommitStatus.Rejected;
            }
            if (PlayerProfileModel.Equivalent(validated, profile))
                return CampaignProfileCommitStatus.Committed;

            var previous = PlayerProfileModel.Copy(profile);
            var previousSerialized = JsonUtility.ToJson(previous);
            var candidateSerialized = JsonUtility.ToJson(validated);
            try
            {
                store.WriteString(StorageKey, candidateSerialized);
                store.Flush();
            }
            catch (Exception)
            {
                var rollbackVerified = false;
                try
                {
                    store.WriteString(StorageKey, previousSerialized);
                    store.Flush();
                    rollbackVerified = string.Equals(
                        store.ReadString(StorageKey), previousSerialized, StringComparison.Ordinal);
                }
                catch (Exception) { /* Reconciliation owns the indeterminate state. */ }

                if (rollbackVerified)
                {
                    StorageAvailable = true;
                    reason = "LOCAL_STORE_FAILED";
                    return CampaignProfileCommitStatus.Rejected;
                }

                EnterProfileRecovery(
                    transactionId,
                    previous,
                    validated,
                    previousSerialized,
                    candidateSerialized);
                reason = "LOCAL_STORE_RECOVERY_REQUIRED";
                return CampaignProfileCommitStatus.RecoveryRequired;
            }

            AcceptCommittedProfile(validated);
            return CampaignProfileCommitStatus.Committed;
        }

        private static CampaignProfileCommitStatus TryReconcileCampaignCommit(
            PlayerProfile expectedCurrent,
            PlayerProfile next,
            string transactionId,
            out string reason)
        {
            reason = "PROFILE_RECOVERY_REQUIRED";
            if (!string.Equals(transactionId, recoveryTransactionId, StringComparison.Ordinal) ||
                !PlayerProfileModel.Equivalent(expectedCurrent, recoveryPreviousProfile) ||
                !EquivalentRecoveryCandidate(next, transactionId))
                return CampaignProfileCommitStatus.RecoveryRequired;

            string persisted;
            try
            {
                store.Flush();
                persisted = store.ReadString(StorageKey);
            }
            catch (Exception)
            {
                StorageAvailable = false;
                return CampaignProfileCommitStatus.RecoveryRequired;
            }

            if (string.Equals(persisted, recoveryPreviousSerialized, StringComparison.Ordinal))
            {
                ClearProfileRecovery();
                StorageAvailable = true;
                reason = "RECOVERED_PREVIOUS";
                return CampaignProfileCommitStatus.Rejected;
            }
            if (!string.Equals(persisted, recoveryCandidateSerialized, StringComparison.Ordinal))
            {
                StorageAvailable = false;
                return CampaignProfileCommitStatus.RecoveryRequired;
            }

            var recovered = PlayerProfileModel.Copy(recoveryCandidateProfile);
            ClearProfileRecovery();
            AcceptCommittedProfile(recovered);
            reason = "RECOVERED_CANDIDATE";
            return CampaignProfileCommitStatus.Committed;
        }

        private static bool EquivalentRecoveryCandidate(PlayerProfile next, string transactionId)
        {
            var validated = PlayerProfileModel.Validate(next);
            if (validated == null || !PlayerProfileModel.WithinSizeLimit(validated)) return false;
            var normalized = PlayerProfileModel.Copy(validated);
            var supplied = FindCampaignTransaction(normalized, transactionId);
            var retained = FindCampaignTransaction(recoveryCandidateProfile, transactionId);
            if (supplied == null || retained == null) return false;
            supplied.createdAt = retained.createdAt;
            return string.Equals(
                JsonUtility.ToJson(normalized),
                recoveryCandidateSerialized,
                StringComparison.Ordinal);
        }

        private static CampaignCoinTransaction FindCampaignTransaction(
            PlayerProfile value,
            string transactionId)
        {
            foreach (var transaction in value?.campaign?.transactions ??
                     Array.Empty<CampaignCoinTransaction>())
                if (transaction != null &&
                    string.Equals(transaction.id, transactionId, StringComparison.Ordinal))
                    return transaction;
            return null;
        }

        private static void EnterProfileRecovery(
            string transactionId,
            PlayerProfile previous,
            PlayerProfile candidate,
            string previousSerialized,
            string candidateSerialized)
        {
            profileRecoveryRequired = true;
            recoveryTransactionId = transactionId ?? string.Empty;
            recoveryPreviousSerialized = previousSerialized ?? string.Empty;
            recoveryCandidateSerialized = candidateSerialized ?? string.Empty;
            recoveryPreviousProfile = PlayerProfileModel.Copy(previous);
            recoveryCandidateProfile = PlayerProfileModel.Copy(candidate);
            StorageAvailable = false;
        }

        private static void ClearProfileRecovery()
        {
            profileRecoveryRequired = false;
            recoveryTransactionId = string.Empty;
            recoveryPreviousSerialized = string.Empty;
            recoveryCandidateSerialized = string.Empty;
            recoveryPreviousProfile = null;
            recoveryCandidateProfile = null;
        }

        private static void AcceptCommittedProfile(PlayerProfile committed)
        {
            profile = PlayerProfileModel.Copy(committed);
            StorageAvailable = true;
            RemoveLegacyKeysIfPresent();
            PushToPublication();
            NotifyProfileChanged();
        }

        private static void NotifyProfileChanged()
        {
            var handlers = Changed;
            if (handlers == null) return;
            foreach (var callback in handlers.GetInvocationList())
            {
                try { ((Action<PlayerProfile>)callback)(profile); }
                catch (Exception) { /* One subscriber cannot invalidate or stop a durable commit. */ }
            }
        }

        private static void Commit(PlayerProfile next)
        {
            if (profileRecoveryRequired) return;
            var validated = PlayerProfileModel.Validate(next);
            if (validated == null) return;
            var changed = !PlayerProfileModel.Equivalent(validated, profile);
            profile = validated;
            if (!changed) return;
            PersistLocal();
            PushToPublication();
            Changed?.Invoke(profile);
        }

        private static double NextStamp(double previous) =>
            Math.Max(PlayerProfileModel.NowMilliseconds(), previous + 1d);

        private static void PushToPublication()
        {
            if (publication == null || !publication.Current.status.initialized) return;
            try { publication.SaveProfileJson(JsonUtility.ToJson(ToPublication(profile))); }
            catch (Exception) { /* Provider failure never blocks the durable local write. */ }
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (store.HasKey(StorageKey))
                {
                    profile = LoadStoredPayload(store.ReadString(StorageKey));
                    return;
                }
                profile = MigrateLegacy();
                if (profile == null)
                {
                    profile = PlayerProfileModel.CreateDefault();
                    LoadStatus = PlayerProfileLoadStatus.DefaultsCreated;
                }
                else
                {
                    LoadStatus = PlayerProfileLoadStatus.MigratedLegacy;
                }
                PersistLocal();
            }
            catch (Exception)
            {
                profile = PlayerProfileModel.CreateDefault();
                LoadStatus = PlayerProfileLoadStatus.StorageUnavailable;
                StorageAvailable = false;
            }
        }

        private static PlayerProfile LoadStoredPayload(string json)
        {
            var serialized = string.IsNullOrWhiteSpace(json) ? null : json.Trim();
            PlayerProfile parsed = null;
            try { parsed = serialized == null ? null : JsonUtility.FromJson<PlayerProfile>(serialized); }
            catch (Exception) { parsed = null; }

            // Pre-v2 local payloads carry only the original publication fields; a validated
            // migration is immediately rewritten in the v2 shape.
            if (parsed != null && parsed.version == 1)
            {
                PublicationProfileV1 legacy = null;
                try { legacy = JsonUtility.FromJson<PublicationProfileV1>(serialized); }
                catch (Exception) { legacy = null; }
                var migrated = PlayerProfileModel.MigrateV1(legacy);
                if (migrated != null && PlayerProfileModel.WithinSizeLimit(migrated))
                {
                    LoadStatus = PlayerProfileLoadStatus.MigratedLegacy;
                    RemoveLegacyKeysIfPresent();
                    profile = migrated;
                    PersistLocal();
                    return migrated;
                }
                parsed = null;
            }
            // Pre-extension v2 payloads are valid existing profiles. Normalize them once instead
            // of treating the newly absent Campaign field as corruption.
            if (parsed != null && parsed.version == PlayerProfileModel.CurrentVersion &&
                serialized.IndexOf("\"campaign\":", StringComparison.Ordinal) < 0)
            {
                PlayerProfileV2 legacy = null;
                try { legacy = JsonUtility.FromJson<PlayerProfileV2>(serialized); }
                catch (Exception) { legacy = null; }
                var migrated = PlayerProfileModel.MigrateV2(legacy);
                if (migrated != null && PlayerProfileModel.WithinSizeLimit(migrated))
                {
                    LoadStatus = PlayerProfileLoadStatus.MigratedLegacy;
                    RemoveLegacyKeysIfPresent();
                    profile = migrated;
                    PersistLocal();
                    return migrated;
                }
                parsed = null;
            }
            // Our writer emits compact JsonUtility output; an exact round trip proves every
            // declared field survived intact instead of silently defaulting to zero.
            var valid = parsed != null && PlayerProfileModel.Validate(parsed) != null &&
                        PlayerProfileModel.WithinSizeLimit(parsed) &&
                        string.Equals(serialized, JsonUtility.ToJson(parsed), StringComparison.Ordinal);
            if (valid)
            {
                LoadStatus = PlayerProfileLoadStatus.Loaded;
                RemoveLegacyKeysIfPresent();
                return parsed;
            }
            // Fail closed: quarantine the unreadable payload, never destroy it in place, and
            // continue on defaults so the player keeps a working offline profile.
            try { store.WriteString(CorruptQuarantineKey, serialized ?? ""); }
            catch (Exception) { /* Quarantine failure must not hide the recovery path. */ }
            LoadStatus = parsed == null
                ? PlayerProfileLoadStatus.RecoveredCorruptPayload
                : PlayerProfileLoadStatus.RecoveredUnknownVersion;
            var recovered = PlayerProfileModel.CreateDefault();
            profile = recovered;
            PersistLocal();
            return recovered;
        }

        /// <summary>
        /// One-shot adoption of the scattered pre-profile keys. Legacy keys are deleted only
        /// after the v2 payload has been durably written.
        /// </summary>
        private static PlayerProfile MigrateLegacy()
        {
            var migrated = PlayerProfileModel.CreateDefault();
            var found = false;
            try
            {
                if (store.HasKey(GhostBattleFlowController.LocalBestScoreKey))
                {
                    var legacy = store.ReadFloat(GhostBattleFlowController.LocalBestScoreKey);
                    if (float.IsNaN(legacy) || float.IsInfinity(legacy) || legacy < 0f) legacy = 0f;
                    migrated.bestScoreHalfUnits = (int)Mathf.Min(legacy, int.MaxValue);
                    found = true;
                }
                if (store.HasKey(HomeModeSelector.PreferenceKey))
                {
                    migrated.selectedMode = Mathf.Approximately(store.ReadFloat(HomeModeSelector.PreferenceKey), 1f)
                        ? PlayerProfileModel.GhostModeValue : PlayerProfileModel.SoloModeValue;
                    found = true;
                }
                if (store.HasKey(UiLocalizationController.SavedLocaleKey))
                {
                    var locale = store.ReadString(UiLocalizationController.SavedLocaleKey);
                    migrated.locale = PlayerProfileModel.ValidLocale(locale) ? locale : string.Empty;
                    found = true;
                }
                if (store.HasKey(FirstMatchTutorialPresentation.CompletionKey))
                {
                    migrated.tutorialCompleted =
                        Mathf.Approximately(store.ReadFloat(FirstMatchTutorialPresentation.CompletionKey), 1f);
                    found = true;
                }
            }
            catch (Exception)
            {
                return null;
            }
            return found ? migrated : null;
        }

        private static void PersistLocal()
        {
            if (profileRecoveryRequired) return;
            try
            {
                store.WriteString(StorageKey, JsonUtility.ToJson(profile));
                store.Flush();
                StorageAvailable = true;
                RemoveLegacyKeysIfPresent();
            }
            catch (Exception)
            {
                StorageAvailable = false;
            }
        }

        private static void RemoveLegacyKeysIfPresent()
        {
            foreach (var key in new[]
                     {
                         GhostBattleFlowController.LocalBestScoreKey,
                         HomeModeSelector.PreferenceKey,
                         UiLocalizationController.SavedLocaleKey,
                         FirstMatchTutorialPresentation.CompletionKey
                     })
            {
                try
                {
                    if (!store.HasKey(key)) continue;
                    store.DeleteKey(key);
                }
                catch (Exception) { /* Legacy cleanup failure must not lose the v2 payload. */ }
            }
            try { store.Flush(); }
            catch (Exception) { /* Same. */ }
        }
    }
}
