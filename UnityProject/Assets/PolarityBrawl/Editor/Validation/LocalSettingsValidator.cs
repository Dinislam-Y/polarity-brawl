using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    public static class LocalSettingsValidator
    {
        private const string EvidenceRelativePath =
            "../../docs/release-candidate/evidence/local-settings/Local_Settings_Validation.txt";
        private const string WebGlTemplatePath =
            "Assets/WebGLTemplates/PolarityBrawlResponsive/index.html";

        private sealed class MemoryStore : ILocalSettingsStore
        {
            private readonly Dictionary<string, string> strings = new Dictionary<string, string>();
            private readonly Dictionary<string, float> floats = new Dictionary<string, float>();

            public int FlushCount { get; private set; }
            public bool HasKey(string key) => strings.ContainsKey(key) || floats.ContainsKey(key);
            public string ReadString(string key) => strings.TryGetValue(key, out var value) ? value : string.Empty;
            public float ReadFloat(string key) => floats.TryGetValue(key, out var value) ? value : 1f;
            public void WriteString(string key, string value) => strings[key] = value;
            public void DeleteKey(string key)
            {
                strings.Remove(key);
                floats.Remove(key);
            }
            public void Flush() => FlushCount++;
            public void SeedString(string key, string value) => strings[key] = value;
            public void SeedFloat(string key, float value) => floats[key] = value;
        }

        private sealed class UnavailableStore : ILocalSettingsStore
        {
            private static Exception Failure() => new InvalidOperationException("simulated unavailable storage");
            public bool HasKey(string key) => throw Failure();
            public string ReadString(string key) => throw Failure();
            public float ReadFloat(string key) => throw Failure();
            public void WriteString(string key, string value) => throw Failure();
            public void DeleteKey(string key) => throw Failure();
            public void Flush() => throw Failure();
        }

        [MenuItem("Polarity Brawl/Validation/Validate Local Settings")]
        public static void Run()
        {
            ValidateAndWrite();
        }

        public static void ValidateAndWrite(ICollection<string> releaseEvidence = null)
        {
            var lines = new List<string>
            {
                "schema=pb-local-settings-v1",
                "status=RUNNING",
                "generatedUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                "unityVersion=" + Application.unityVersion
            };
            WriteEvidence(lines);
            try
            {
                ValidateDefaults();
                ValidateLegacyMigrationAndMuteRestore();
                ValidateRecovery();
                ValidateUnavailableStorage();
                ValidateQualityMapping();
                ValidateWebGlPersistenceTemplate();

                lines.Add("settingsKey=" + LocalSettingsService.SettingsKey);
                lines.Add("schemaVersion=" + LocalSettingsService.CurrentSchemaVersion);
                lines.Add("legacyVolumeMigration=PASS");
                lines.Add("corruptAndUnknownRecovery=PASS");
                lines.Add("partialPayloadRecovery=PASS");
                lines.Add("unavailableStorageFallback=PASS");
                lines.Add("muteRestoresPriorNonZeroVolume=PASS");
                lines.Add("volumePersistenceDebounced=PASS");
                lines.Add("qualityProfiles=Performance,Balanced,Quality");
                lines.Add("webGlAutoSyncPersistentDataPath=PASS");
                lines[1] = "status=PASS";
                releaseEvidence?.Add("localSettings.status=PASS");
                releaseEvidence?.Add("localSettings.schemaVersion=" +
                                     LocalSettingsService.CurrentSchemaVersion);
                Debug.Log("PB LOCAL SETTINGS VALIDATION PASS\n" + string.Join("\n", lines));
            }
            catch (Exception exception)
            {
                lines[1] = "status=FAIL";
                lines.Add("fatal=" + exception.GetType().Name + ":" + ReceiptValue(exception.Message));
                throw;
            }
            finally
            {
                WriteEvidence(lines);
            }
        }

        private static void ValidateDefaults()
        {
            var store = new MemoryStore();
            var service = new LocalSettingsService(store);
            var snapshot = service.Load();
            Require(snapshot.Equals(LocalSettingsService.Defaults), "First load did not use safe defaults.");
            Require(service.LoadStatus == LocalSettingsLoadStatus.DefaultsCreated && service.PersistCount == 1 &&
                    store.HasKey(LocalSettingsService.SettingsKey),
                "First load did not create exactly one versioned settings payload.");
            var persistCount = service.PersistCount;
            _ = service.Current;
            _ = service.Current;
            Require(service.PersistCount == persistCount, "Reading settings caused an unexpected save.");

            service.SetMasterVolume(0.82f, false);
            service.SetMasterVolume(0.64f, false);
            Require(service.PersistCount == persistCount,
                "Transient slider updates performed synchronous persistence.");
            service.PersistCurrent();
            Require(service.PersistCount == persistCount + 1,
                "Debounced volume persistence did not collapse transient updates into one save.");

            var persisted = service.Current;
            var reloaded = new LocalSettingsService(store);
            Require(reloaded.Load().Equals(persisted) &&
                    reloaded.LoadStatus == LocalSettingsLoadStatus.Loaded,
                "A complete payload written by the service did not round-trip unchanged.");
        }

        private static void ValidateLegacyMigrationAndMuteRestore()
        {
            var store = new MemoryStore();
            store.SeedFloat(LocalSettingsService.LegacyMasterVolumeKey, 0.37f);
            var service = new LocalSettingsService(store);
            var migrated = service.Load();
            Require(service.LoadStatus == LocalSettingsLoadStatus.MigratedLegacyVolume &&
                    Mathf.Approximately(migrated.MasterVolume, 0.37f) &&
                    store.HasKey(LocalSettingsService.SettingsKey) &&
                    !store.HasKey(LocalSettingsService.LegacyMasterVolumeKey),
                "Legacy master volume did not migrate atomically to the versioned payload.");

            service.SetMuted(true);
            var unmuted = service.SetMuted(false);
            Require(!unmuted.Muted && Mathf.Approximately(unmuted.MasterVolume, 0.37f),
                "Mute did not restore the migrated non-zero volume.");

            service.SetMasterVolume(0.44f);
            service.SetMasterVolume(0f);
            service.SetMuted(true);
            unmuted = service.SetMuted(false);
            Require(Mathf.Approximately(unmuted.MasterVolume, 0.44f),
                "Unmuting from zero did not restore the last audible volume.");
        }

        private static void ValidateRecovery()
        {
            var corruptStore = new MemoryStore();
            corruptStore.SeedString(LocalSettingsService.SettingsKey, "{");
            var corrupt = new LocalSettingsService(corruptStore);
            Require(corrupt.Load().Equals(LocalSettingsService.Defaults) &&
                    corrupt.LoadStatus == LocalSettingsLoadStatus.RecoveredCorruptData,
                "Corrupt settings did not recover to defaults.");

            var unknownStore = new MemoryStore();
            unknownStore.SeedString(LocalSettingsService.SettingsKey,
                "{\"schemaVersion\":99,\"masterVolume\":0.5,\"lastAudibleVolume\":0.5," +
                "\"muted\":true,\"qualityProfile\":0}");
            var unknown = new LocalSettingsService(unknownStore);
            Require(unknown.Load().Equals(LocalSettingsService.Defaults) &&
                    unknown.LoadStatus == LocalSettingsLoadStatus.RecoveredUnknownVersion,
                "Unknown settings schema did not recover to current defaults.");

            var invalidStore = new MemoryStore();
            invalidStore.SeedString(LocalSettingsService.SettingsKey,
                "{\"schemaVersion\":1,\"fieldMask\":31,\"masterVolume\":2.5," +
                "\"lastAudibleVolume\":-4," +
                "\"muted\":false,\"qualityProfile\":99}");
            var invalid = new LocalSettingsService(invalidStore);
            var sanitized = invalid.Load();
            Require(invalid.LoadStatus == LocalSettingsLoadStatus.RecoveredInvalidValues &&
                    Mathf.Approximately(sanitized.MasterVolume, 1f) &&
                    sanitized.QualityProfile == RuntimeQualityProfile.Quality,
                "Invalid settings values were not clamped and rewritten deterministically.");

            ValidatePartialPayloadRecovery("{\"schemaVersion\":1}", "missing completeness mask");
            ValidatePartialPayloadRecovery(
                "{\"schemaVersion\":1,\"fieldMask\":31}",
                "completeness mask without value fields");
        }

        private static void ValidatePartialPayloadRecovery(string json, string caseName)
        {
            var store = new MemoryStore();
            store.SeedString(LocalSettingsService.SettingsKey, json);
            var service = new LocalSettingsService(store);
            Require(service.Load().Equals(LocalSettingsService.Defaults) &&
                    service.LoadStatus == LocalSettingsLoadStatus.RecoveredInvalidValues &&
                    store.ReadString(LocalSettingsService.SettingsKey).Contains(
                        "\"fieldMask\":31", StringComparison.Ordinal),
                "Partial current-schema settings did not recover safe defaults: " + caseName + ".");
        }

        private static void ValidateUnavailableStorage()
        {
            var service = new LocalSettingsService(new UnavailableStore());
            var snapshot = service.Load();
            Require(snapshot.Equals(LocalSettingsService.Defaults) && !service.StorageAvailable &&
                    service.LoadStatus == LocalSettingsLoadStatus.StorageUnavailable,
                "Unavailable storage did not produce deterministic in-memory defaults.");
            snapshot = service.SetMuted(true);
            Require(snapshot.Muted && !service.StorageAvailable,
                "Runtime settings stopped working when persistence was unavailable.");
        }

        private static void ValidateQualityMapping()
        {
            var names = QualitySettings.names;
            var performance = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Performance, names);
            var balanced = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Balanced, names);
            var quality = RuntimeQualityProfileMap.Resolve(RuntimeQualityProfile.Quality, names);
            Require(names.Length >= 3 && performance >= 0 && balanced > performance && quality > balanced &&
                    quality < names.Length,
                "Saved QualitySettings do not provide three ordered runtime profiles.");
        }

        private static void ValidateWebGlPersistenceTemplate()
        {
            var templatePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", WebGlTemplatePath));
            Require(File.Exists(templatePath) &&
                    File.ReadAllText(templatePath).Contains(
                        "autoSyncPersistentDataPath: true", StringComparison.Ordinal),
                "Responsive WebGL template must enable automatic persistent-data synchronization.");
        }

        private static string ReceiptValue(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? "empty"
                : value.Replace('\r', ' ').Replace('\n', ' ').Replace('=', ':');
        }

        private static void WriteEvidence(IEnumerable<string> lines)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, EvidenceRelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException(
                "Local settings evidence directory is unavailable."));
            File.WriteAllLines(path, lines);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
