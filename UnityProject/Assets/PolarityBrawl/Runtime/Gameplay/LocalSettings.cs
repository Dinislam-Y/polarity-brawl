using System;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum RuntimeQualityProfile
    {
        Performance = 0,
        Balanced = 1,
        Quality = 2
    }

    public enum LocalSettingsLoadStatus
    {
        NotLoaded = 0,
        DefaultsCreated = 1,
        Loaded = 2,
        MigratedLegacyVolume = 3,
        RecoveredCorruptData = 4,
        RecoveredUnknownVersion = 5,
        RecoveredInvalidValues = 6,
        StorageUnavailable = 7,
        PreviewDefaults = 8
    }

    public readonly struct LocalSettingsSnapshot : IEquatable<LocalSettingsSnapshot>
    {
        public LocalSettingsSnapshot(int schemaVersion, float masterVolume, float lastAudibleVolume,
            bool muted, RuntimeQualityProfile qualityProfile)
        {
            SchemaVersion = schemaVersion;
            MasterVolume = masterVolume;
            LastAudibleVolume = lastAudibleVolume;
            Muted = muted;
            QualityProfile = qualityProfile;
        }

        public int SchemaVersion { get; }
        public float MasterVolume { get; }
        public float LastAudibleVolume { get; }
        public bool Muted { get; }
        public RuntimeQualityProfile QualityProfile { get; }

        public bool Equals(LocalSettingsSnapshot other)
        {
            return SchemaVersion == other.SchemaVersion &&
                   MasterVolume.Equals(other.MasterVolume) &&
                   LastAudibleVolume.Equals(other.LastAudibleVolume) &&
                   Muted == other.Muted && QualityProfile == other.QualityProfile;
        }

        public override bool Equals(object obj) => obj is LocalSettingsSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = SchemaVersion;
                hash = hash * 397 ^ MasterVolume.GetHashCode();
                hash = hash * 397 ^ LastAudibleVolume.GetHashCode();
                hash = hash * 397 ^ Muted.GetHashCode();
                hash = hash * 397 ^ (int)QualityProfile;
                return hash;
            }
        }
    }

    public interface ILocalSettingsStore
    {
        bool HasKey(string key);
        string ReadString(string key);
        float ReadFloat(string key);
        void WriteString(string key, string value);
        void DeleteKey(string key);
        void Flush();
    }

    public sealed class PlayerPrefsLocalSettingsStore : ILocalSettingsStore
    {
        public bool HasKey(string key) => PlayerPrefs.HasKey(key);
        public string ReadString(string key) => PlayerPrefs.GetString(key, string.Empty);
        public float ReadFloat(string key) => PlayerPrefs.GetFloat(key, 1f);
        public void WriteString(string key, string value) => PlayerPrefs.SetString(key, value);
        public void DeleteKey(string key) => PlayerPrefs.DeleteKey(key);
        public void Flush() => PlayerPrefs.Save();
    }

    public static class RuntimeQualityProfileMap
    {
        public static int Resolve(RuntimeQualityProfile profile, string[] qualityNames)
        {
            if (qualityNames == null || qualityNames.Length == 0) return -1;
            var preferredName = profile switch
            {
                RuntimeQualityProfile.Performance => "Low",
                RuntimeQualityProfile.Balanced => "High",
                RuntimeQualityProfile.Quality => "Ultra",
                _ => "Ultra"
            };
            for (var index = 0; index < qualityNames.Length; index++)
                if (string.Equals(qualityNames[index], preferredName, StringComparison.OrdinalIgnoreCase))
                    return index;

            return profile switch
            {
                RuntimeQualityProfile.Performance => Mathf.Clamp(
                    Mathf.RoundToInt((qualityNames.Length - 1) * 0.2f), 0, qualityNames.Length - 1),
                RuntimeQualityProfile.Balanced => Mathf.Clamp(
                    Mathf.RoundToInt((qualityNames.Length - 1) * 0.6f), 0, qualityNames.Length - 1),
                _ => qualityNames.Length - 1
            };
        }
    }

    public sealed class LocalSettingsService
    {
        public const int CurrentSchemaVersion = 1;
        public const string SettingsKey = "polarity-brawl.settings.v1";
        public const string LegacyMasterVolumeKey = "polarity-brawl.master-volume";
        public const float MinimumAudibleVolume = 0.05f;
        private const int RequiredPayloadFieldMask = 0x1F;

        [Serializable]
        private sealed class Payload
        {
            public int schemaVersion;
            public int fieldMask;
            public float masterVolume;
            public float lastAudibleVolume;
            public bool muted;
            public int qualityProfile;
        }

        private readonly ILocalSettingsStore store;
        private LocalSettingsSnapshot current = Defaults;
        private bool loaded;

        public LocalSettingsService(ILocalSettingsStore settingsStore)
        {
            store = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        }

        public static LocalSettingsSnapshot Defaults => new LocalSettingsSnapshot(
            CurrentSchemaVersion, 1f, 1f, false, RuntimeQualityProfile.Quality);

        public LocalSettingsSnapshot Current => current;
        public bool IsLoaded => loaded;
        public bool StorageAvailable { get; private set; } = true;
        public LocalSettingsLoadStatus LoadStatus { get; private set; } = LocalSettingsLoadStatus.NotLoaded;
        public int Revision { get; private set; }
        public int PersistCount { get; private set; }

        public LocalSettingsSnapshot Load()
        {
            if (loaded) return current;
            loaded = true;
            try
            {
                if (store.HasKey(SettingsKey))
                {
                    LoadCurrentPayload(store.ReadString(SettingsKey));
                    RemoveLegacyKeyIfPresent();
                    return current;
                }

                if (store.HasKey(LegacyMasterVolumeKey))
                {
                    var legacyVolume = store.ReadFloat(LegacyMasterVolumeKey);
                    current = Defaults;
                    if (IsFinite(legacyVolume))
                    {
                        var volume = Mathf.Clamp01(legacyVolume);
                        current = new LocalSettingsSnapshot(CurrentSchemaVersion, volume,
                            volume >= MinimumAudibleVolume ? volume : 1f, false,
                            RuntimeQualityProfile.Quality);
                    }
                    LoadStatus = LocalSettingsLoadStatus.MigratedLegacyVolume;
                    Persist(true);
                    return current;
                }

                current = Defaults;
                LoadStatus = LocalSettingsLoadStatus.DefaultsCreated;
                Persist(false);
            }
            catch
            {
                current = Defaults;
                StorageAvailable = false;
                LoadStatus = LocalSettingsLoadStatus.StorageUnavailable;
            }
            return current;
        }

        public void UsePreviewDefaults()
        {
            if (loaded) return;
            loaded = true;
            current = Defaults;
            LoadStatus = LocalSettingsLoadStatus.PreviewDefaults;
        }

        public LocalSettingsSnapshot SetMasterVolume(float value)
        {
            return SetMasterVolume(value, true);
        }

        public LocalSettingsSnapshot SetMasterVolume(float value, bool persist)
        {
            EnsureLoaded();
            var volume = IsFinite(value) ? Mathf.Clamp01(value) : Defaults.MasterVolume;
            var lastAudible = volume >= MinimumAudibleVolume ? volume : current.LastAudibleVolume;
            return Commit(new LocalSettingsSnapshot(CurrentSchemaVersion, volume, lastAudible,
                current.Muted, current.QualityProfile), persist);
        }

        public LocalSettingsSnapshot SetMuted(bool muted)
        {
            EnsureLoaded();
            var volume = current.MasterVolume;
            var lastAudible = current.LastAudibleVolume;
            if (muted && volume >= MinimumAudibleVolume)
                lastAudible = volume;
            else if (!muted && volume < MinimumAudibleVolume)
                volume = Mathf.Clamp(lastAudible, MinimumAudibleVolume, 1f);
            return Commit(new LocalSettingsSnapshot(CurrentSchemaVersion, volume, lastAudible,
                muted, current.QualityProfile), true);
        }

        public LocalSettingsSnapshot ToggleMuted()
        {
            EnsureLoaded();
            return SetMuted(!current.Muted);
        }

        public LocalSettingsSnapshot SetQualityProfile(RuntimeQualityProfile profile)
        {
            EnsureLoaded();
            if (!Enum.IsDefined(typeof(RuntimeQualityProfile), profile))
                profile = RuntimeQualityProfile.Quality;
            return Commit(new LocalSettingsSnapshot(CurrentSchemaVersion, current.MasterVolume,
                current.LastAudibleVolume, current.Muted, profile), true);
        }

        public LocalSettingsSnapshot CycleQualityProfile()
        {
            EnsureLoaded();
            var next = current.QualityProfile switch
            {
                RuntimeQualityProfile.Quality => RuntimeQualityProfile.Balanced,
                RuntimeQualityProfile.Balanced => RuntimeQualityProfile.Performance,
                _ => RuntimeQualityProfile.Quality
            };
            return SetQualityProfile(next);
        }

        public void PersistCurrent()
        {
            EnsureLoaded();
            Persist(true);
        }

        private void LoadCurrentPayload(string json)
        {
            Payload payload;
            var serialized = string.IsNullOrWhiteSpace(json) ? null : json.Trim();
            try
            {
                payload = serialized == null ? null : JsonUtility.FromJson<Payload>(serialized);
            }
            catch (Exception)
            {
                payload = null;
            }

            if (payload == null)
            {
                current = Defaults;
                LoadStatus = LocalSettingsLoadStatus.RecoveredCorruptData;
                Persist(false);
                return;
            }
            if (payload.schemaVersion != CurrentSchemaVersion)
            {
                current = Defaults;
                LoadStatus = LocalSettingsLoadStatus.RecoveredUnknownVersion;
                Persist(false);
                return;
            }
            // This service writes compact JsonUtility output only. An exact round trip proves that
            // every declared field was present; JsonUtility otherwise silently fills omissions with
            // zero/false, even when a corrupt payload retains the completeness mask.
            if (!string.Equals(serialized, JsonUtility.ToJson(payload), StringComparison.Ordinal))
            {
                current = Defaults;
                LoadStatus = LocalSettingsLoadStatus.RecoveredInvalidValues;
                Persist(false);
                return;
            }

            current = Sanitize(payload, out var changed);
            LoadStatus = changed
                ? LocalSettingsLoadStatus.RecoveredInvalidValues
                : LocalSettingsLoadStatus.Loaded;
            if (changed) Persist(false);
        }

        private static LocalSettingsSnapshot Sanitize(Payload payload, out bool changed)
        {
            if (payload.fieldMask != RequiredPayloadFieldMask)
            {
                changed = true;
                return Defaults;
            }

            changed = false;
            var volume = payload.masterVolume;
            if (!IsFinite(volume))
            {
                volume = Defaults.MasterVolume;
                changed = true;
            }
            var clampedVolume = Mathf.Clamp01(volume);
            changed |= !Mathf.Approximately(clampedVolume, volume);
            volume = clampedVolume;

            var lastAudible = payload.lastAudibleVolume;
            if (!IsFinite(lastAudible) || lastAudible < MinimumAudibleVolume || lastAudible > 1f)
            {
                lastAudible = volume >= MinimumAudibleVolume ? volume : Defaults.LastAudibleVolume;
                changed = true;
            }
            if (volume >= MinimumAudibleVolume && !Mathf.Approximately(lastAudible, volume))
            {
                lastAudible = volume;
                changed = true;
            }

            var quality = Enum.IsDefined(typeof(RuntimeQualityProfile), payload.qualityProfile)
                ? (RuntimeQualityProfile)payload.qualityProfile
                : RuntimeQualityProfile.Quality;
            changed |= !Enum.IsDefined(typeof(RuntimeQualityProfile), payload.qualityProfile);
            return new LocalSettingsSnapshot(CurrentSchemaVersion, volume, lastAudible,
                payload.muted, quality);
        }

        private LocalSettingsSnapshot Commit(LocalSettingsSnapshot next, bool persist)
        {
            if (current.Equals(next)) return current;
            current = next;
            Revision++;
            if (persist) Persist(true);
            return current;
        }

        private void Persist(bool removeLegacy)
        {
            try
            {
                var payload = new Payload
                {
                    schemaVersion = CurrentSchemaVersion,
                    fieldMask = RequiredPayloadFieldMask,
                    masterVolume = current.MasterVolume,
                    lastAudibleVolume = current.LastAudibleVolume,
                    muted = current.Muted,
                    qualityProfile = (int)current.QualityProfile
                };
                store.WriteString(SettingsKey, JsonUtility.ToJson(payload));
                store.Flush();
                if (removeLegacy && store.HasKey(LegacyMasterVolumeKey))
                {
                    store.DeleteKey(LegacyMasterVolumeKey);
                    store.Flush();
                }
                PersistCount++;
                StorageAvailable = true;
            }
            catch
            {
                StorageAvailable = false;
                LoadStatus = LocalSettingsLoadStatus.StorageUnavailable;
            }
        }

        private void RemoveLegacyKeyIfPresent()
        {
            try
            {
                if (!store.HasKey(LegacyMasterVolumeKey)) return;
                store.DeleteKey(LegacyMasterVolumeKey);
                store.Flush();
            }
            catch
            {
                // Cleanup failure must not discard a valid current-schema payload already read.
                StorageAvailable = false;
            }
        }

        private void EnsureLoaded()
        {
            if (!loaded) Load();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
