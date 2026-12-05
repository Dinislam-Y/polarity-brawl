using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    [Serializable]
    public sealed class WorkshopTrialNormalized
    {
        public string scenario;
        public string expected;
        public string status;
        public string bodyId;
        public int scoreEvents;
        public int ticks;
        public int seed;
        public bool isolated;
        public float elapsed;
        public float openingDiameter;
        public float fixedDeltaTime;
        public float timeLimit;
        public bool stale;
        public bool truthfulPass;
    }

    public static partial class WorkshopTrials
    {
        public static IReadOnlyList<string> ScenarioNames => Scenarios;
        public static WorkshopTrialResult ActiveResult => active;
        public static string StatusMessage => message;
        public static bool StepPending => stepPending;
        public static Action<Scene, GameObject> VisualReplayPrepared;
        static string visualAdminSourcePath;
        static string visualAdminSourceHash;
        static Dictionary<string, string> visualAdminSourceFingerprints;

        static void SetVisualAdminTrialIdentity(string sourcePath, string sourceHash,
            IReadOnlyDictionary<string, string> sourceFingerprints)
        {
            visualAdminSourcePath = sourcePath;
            visualAdminSourceHash = sourceHash;
            visualAdminSourceFingerprints = sourceFingerprints == null
                ? null
                : sourceFingerprints.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        }

        static void ClearVisualAdminTrialIdentity()
        {
            visualAdminSourcePath = null;
            visualAdminSourceHash = null;
            visualAdminSourceFingerprints = null;
        }

        static string TrialScenePath(string fallback) =>
            string.IsNullOrEmpty(visualAdminSourcePath) ? fallback : visualAdminSourcePath;
        static string TrialSceneHash(string fallback) =>
            string.IsNullOrEmpty(visualAdminSourceHash) ? fallback : visualAdminSourceHash;
        static string TrialBodyHash(GameObject root)
        {
            string id = root?.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId;
            return !string.IsNullOrEmpty(id) && visualAdminSourceFingerprints != null &&
                   visualAdminSourceFingerprints.TryGetValue(id, out string authoritative)
                ? authoritative
                : Fingerprint(root);
        }

        public static void ConfigureVisualAdmin(IEnumerable<string> scenarios, int requestedSeed,
            float requestedLimit, float openingOverride = 0f)
        {
            var chosen = (scenarios ?? Array.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            if (chosen.Count == 0) throw new InvalidOperationException("Выберите минимум один поддерживаемый сценарий.");
            var unknown = chosen.Where(x => !Scenarios.Contains(x, StringComparer.Ordinal)).ToArray();
            if (unknown.Length > 0) throw new InvalidOperationException("Неизвестные сценарии: " + string.Join(", ", unknown));
            if (!float.IsFinite(requestedLimit) || requestedLimit < .25f || requestedLimit > 120f)
                throw new ArgumentException("Лимит испытания должен быть от 0,25 до 120 секунд.");
            if (!float.IsFinite(openingOverride) || openingOverride < 0)
                throw new ArgumentException("Диаметр отверстия должен быть нулём (авто) либо положительным конечным числом.");
            selectedScenarios = Scenarios.Select(chosen.Contains).ToArray();
            preset = Array.FindIndex(Scenarios, chosen.Contains);
            seed = requestedSeed;
            limit = requestedLimit;
            customOpening = openingOverride > 0;
            opening = openingOverride;
        }

        public static void StartVisualAdmin(GameObject[] roots, IEnumerable<string> scenarios,
            bool isolate, int requestedSeed, float requestedLimit, float openingOverride = 0f,
            string sourceScenePath = null, string sourceSceneHash = null,
            IReadOnlyDictionary<string, string> sourceFingerprints = null)
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Испытание заблокировано активной операцией M6B.");
            ConfigureVisualAdmin(scenarios, requestedSeed, requestedLimit, openingOverride);
            SetVisualAdminTrialIdentity(sourceScenePath, sourceSceneHash, sourceFingerprints);
            try { StartMany(roots, true, isolate); }
            finally { ClearVisualAdminTrialIdentity(); }
        }

        public static void ReplayVisualAdmin(WorkshopTrialResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            SetVisualAdminTrialIdentity(result.scenePath, result.sceneHash,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [result.bodyId] = result.bodyHash
                });
            try { Replay(result); }
            finally { ClearVisualAdminTrialIdentity(); }
        }

        public static void ResetVisualAdminSession()
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("Сброс требует Play Mode.");
            Cancel();
            var game = WorkshopWorld.Session(SceneManager.GetActiveScene()) ??
                throw new InvalidOperationException("Нет игровой сессии.");
            game.WorkshopClearTrialDiameter();
            game.ClearMoveIntentOverride();
            game.RestartSession();
            EditorApplication.isPaused = true;
            message = "Сессия сброшена; результат не создан и PASS не присвоен.";
        }

        public static bool IsTruthfulPass(WorkshopTrialResult result)
        {
            if (result == null || !string.Equals(result.status, "PASS", StringComparison.Ordinal)) return false;
            if (result.expected == "CAPTURE_ONCE")
                return result.scoreEvents == 1 && result.ticks > 0 && result.elapsed >= 0;
            if (result.expected == "NO_CAPTURE")
                return result.scoreEvents == 0 && result.ticks > 10 &&
                       result.timeLimit > 0 && result.elapsed + .0001f >= result.timeLimit;
            return false;
        }

        public static string EffectiveStatus(WorkshopTrialResult result)
        {
            if (result == null) return "WAITING";
            if (result.status == "PASS" && !IsTruthfulPass(result)) return "INVALID_PASS";
            return string.IsNullOrEmpty(result.status) ? "WAITING" : result.status;
        }

        public static string ProblemSummary(WorkshopTrialResult result)
        {
            if (result == null) return "Результат ещё не создан.";
            string effective = EffectiveStatus(result);
            if (effective == "PASS") return "Проблема не зафиксирована.";
            if (effective == "INVALID_PASS")
                return "Backend вернул PASS без подтверждающего predicate; Visual Admin блокирует ложный PASS.";
            string evidence = string.IsNullOrEmpty(result.screenshot) ? "снимок отсутствует" : result.screenshot;
            return effective + " · " + (string.IsNullOrEmpty(result.reason) ? "причина не указана" : result.reason) +
                   " · " + evidence;
        }

        public static WorkshopTrialNormalized Normalize(WorkshopTrialResult result, bool staleOverride = false)
        {
            if (result == null) return null;
            bool stale = staleOverride;
            if (!stale && !EditorApplication.isPlaying)
            {
                try { stale = IsStale(result); }
                catch { stale = true; }
            }
            return new WorkshopTrialNormalized
            {
                scenario = result.scenario,
                expected = result.expected,
                status = EffectiveStatus(result),
                bodyId = result.bodyId,
                scoreEvents = result.scoreEvents,
                ticks = result.ticks,
                seed = result.seed,
                isolated = result.isolated,
                elapsed = result.elapsed,
                openingDiameter = result.openingDiameter,
                fixedDeltaTime = result.fixedDeltaTime,
                timeLimit = result.timeLimit,
                stale = stale,
                truthfulPass = IsTruthfulPass(result)
            };
        }

        public static bool SameNormalizedInput(WorkshopTrialResult oldPath, WorkshopTrialResult visualPath)
        {
            var a = Normalize(oldPath);
            var b = Normalize(visualPath);
            if (a == null || b == null) return false;
            return a.scenario == b.scenario && a.expected == b.expected && a.bodyId == b.bodyId &&
                   a.seed == b.seed && a.isolated == b.isolated &&
                   Mathf.Abs(a.openingDiameter - b.openingDiameter) <= .0001f &&
                   Mathf.Abs(a.fixedDeltaTime - b.fixedDeltaTime) <= .000001f &&
                   Mathf.Abs(a.timeLimit - b.timeLimit) <= .0001f;
        }

        public static bool SameNormalizedOutcome(WorkshopTrialResult oldPath, WorkshopTrialResult visualPath)
        {
            var a = Normalize(oldPath);
            var b = Normalize(visualPath);
            if (a == null || b == null || !SameNormalizedInput(oldPath, visualPath)) return false;
            return a.status == b.status && a.scoreEvents == b.scoreEvents &&
                   a.truthfulPass == b.truthfulPass;
        }
    }
}
