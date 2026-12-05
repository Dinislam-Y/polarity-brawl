using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [Serializable]
    public sealed class PublicationGrant
    {
        public string id;
        public string placement;
        public string itemId;
        // The wire contract stores an empty string until a Solo run consumes the receipt.
        public string consumedBy = "";
    }

    /// <summary>Wire shape of schema-v2 plus the versioned Campaign extension.</summary>
    [Serializable]
    public sealed class PublicationProfile
    {
        public int version = 2;
        public string name = "";
        public double nameUpdatedAt;
        public string locale = "";
        public double localeUpdatedAt;
        public int selectedMode;
        public string selectedAppearance = "";
        public string selectedArena = "";
        public double selectionUpdatedAt;
        public int bestScoreHalfUnits;
        public bool tutorialCompleted;
        public PublicationGrant[] grants = Array.Empty<PublicationGrant>();
        public CampaignProfileState campaign = CampaignProfileModel.CreateDefault();
    }

    [Serializable]
    public sealed class PublicationStatus
    {
        public bool initialized;
        public string storage;
        public string cloud;
        public string ad;
        public string error;
    }

    [Serializable]
    public sealed class PublicationSnapshot
    {
        public PublicationStatus status = new PublicationStatus();
        public PublicationProfile profile = new PublicationProfile();
    }

    [Serializable]
    public sealed class PublicationRewardResult
    {
        public string requestId;
        public string state;
        public string transactionId;
        public string error;
        public bool Succeeded => state == "success";
    }

    /// <summary>Non-UI API. Catalogs own explicit CTA/consent and presentation of these results.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class PublicationServices : MonoBehaviour
    {
        // The provider quarantines an opened ad for up to 120 s; the local watchdog keeps a
        // wider bound so a permanently lost callback can never wedge a CTA wait forever.
        private const float RewardRequestTimeoutSeconds = 150f;

        private sealed class PendingReward
        {
            public string RequestId;
            public TaskCompletionSource<PublicationRewardResult> Completion;
            public double Deadline;
        }

        public static PublicationServices Instance { get; private set; }
        public PublicationSnapshot Current { get; private set; } = new PublicationSnapshot();
        public event Action<PublicationSnapshot> Changed;
        private readonly Dictionary<string, PendingReward> pending =
            new Dictionary<string, PendingReward>(StringComparer.Ordinal);
        private int pendingBestScore;
        private float nextBestSyncAttempt;
        private bool destroyed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance == null) new GameObject("PB_PublicationServices").AddComponent<PublicationServices>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            PlayerProfileService.AttachPublication(this);
#if UNITY_WEBGL && !UNITY_EDITOR
            try { PB_Publication_Initialize(gameObject.name); }
            catch (Exception) { SetUnavailable("bridge-unavailable"); }
#else
            // Editor never simulates a successful ad or authenticated cloud provider.
            SetUnavailable("webgl-provider-required");
#endif
        }

        private void SetUnavailable(string error)
        {
            Current.status = new PublicationStatus { initialized = true, storage = "unavailable",
                cloud = "unavailable", ad = "unavailable", error = error };
        }

        [UnityEngine.Scripting.Preserve]
        public void OnPublicationChanged(string json)
        {
            PublicationSnapshot next;
            try { next = JsonUtility.FromJson<PublicationSnapshot>(json); }
            catch (Exception) { return; }
            if (next?.status == null || next.profile == null ||
                next.profile.version != PlayerProfileModel.CurrentVersion ||
                CampaignProfileModel.Validate(next.profile.campaign) == null) return;
            Current = next;
            Changed?.Invoke(next);
        }

        private void Update()
        {
            ExpirePendingRewards();
            if (Time.unscaledTime < nextBestSyncAttempt) return;
            nextBestSyncAttempt = Time.unscaledTime + 5f;
            RecordBestScore(pendingBestScore);
        }

        private void ExpirePendingRewards()
        {
            if (pending.Count == 0) return;
            var now = Time.realtimeSinceStartupAsDouble;
            List<PendingReward> expired = null;
            foreach (var pair in pending)
                if (now >= pair.Value.Deadline)
                    (expired ??= new List<PendingReward>(1)).Add(pair.Value);
            if (expired == null) return;
            foreach (var reward in expired)
            {
                pending.Remove(reward.RequestId);
                reward.Completion.TrySetResult(new PublicationRewardResult
                {
                    requestId = reward.RequestId,
                    state = "failed",
                    error = "callback-timeout"
                });
            }
        }

        public Task<PublicationRewardResult> RequestRewardAsync(string placement, string itemId, bool userConfirmed)
        {
            if (destroyed || !userConfirmed || pending.Count != 0 || !Current.status.initialized ||
                Current.status.storage != "local" ||
                (placement != "stronger-start" && placement != "appearance" && placement != "arena") ||
                string.IsNullOrWhiteSpace(itemId))
                return Task.FromResult(new PublicationRewardResult { state = "unavailable", error = "request-rejected" });
            var requestId = Guid.NewGuid().ToString("N");
            var completion = new TaskCompletionSource<PublicationRewardResult>();
            var deadline = Time.realtimeSinceStartupAsDouble +
#if UNITY_EDITOR
                (RewardRequestTimeoutOverrideForTests > 0f
                    ? RewardRequestTimeoutOverrideForTests
                    : RewardRequestTimeoutSeconds);
#else
                RewardRequestTimeoutSeconds;
#endif
            var reward = new PendingReward { RequestId = requestId, Completion = completion, Deadline = deadline };
            pending.Add(requestId, reward);
#if UNITY_WEBGL && !UNITY_EDITOR
            try { PB_Publication_RequestReward(gameObject.name, requestId, placement, itemId); }
            catch (Exception)
            {
                pending.Remove(requestId);
                completion.TrySetResult(new PublicationRewardResult { requestId = requestId,
                    state = "failed", error = "bridge-unavailable" });
            }
#elif UNITY_EDITOR
            // Editor seam: tests dispatch the provider request themselves and answer through
            // OnPublicationReward exactly like the jslib would. No seam means no provider.
            if (RequestRewardDispatchForTests == null)
            {
                pending.Remove(requestId);
                return Task.FromResult(new PublicationRewardResult { state = "unavailable",
                    error = "webgl-provider-required" });
            }
            try { RequestRewardDispatchForTests(gameObject.name, requestId, placement, itemId); }
            catch (Exception)
            {
                pending.Remove(requestId);
                completion.TrySetResult(new PublicationRewardResult { requestId = requestId,
                    state = "failed", error = "bridge-unavailable" });
            }
#else
            pending.Remove(requestId);
            return Task.FromResult(new PublicationRewardResult { state = "unavailable", error = "webgl-provider-required" });
#endif
            return completion.Task;
        }

        [UnityEngine.Scripting.Preserve]
        public void OnPublicationReward(string json)
        {
            PublicationRewardResult result;
            try { result = JsonUtility.FromJson<PublicationRewardResult>(json); }
            catch (Exception) { return; }
            if (result == null || string.IsNullOrEmpty(result.requestId) ||
                !pending.TryGetValue(result.requestId, out var reward)) return;
            pending.Remove(result.requestId);
            reward.Completion.TrySetResult(result);
        }

        public bool Owns(string placement, string itemId)
        {
            foreach (var grant in Current.profile.grants ?? Array.Empty<PublicationGrant>())
                if (grant.placement == placement && grant.itemId == itemId) return true;
            return false;
        }

        public void RecordBestScore(int scoreHalfUnits)
        {
            pendingBestScore = Math.Max(pendingBestScore, Math.Max(0, scoreHalfUnits));
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!Current.status.initialized || Current.status.storage != "local" ||
                pendingBestScore <= Current.profile.bestScoreHalfUnits) return;
            try { PB_Publication_RecordBest(pendingBestScore); }
            catch (Exception) { /* Existing PlayerPrefs best remains the local fallback. */ }
#endif
        }

        /// <summary>
        /// Pushes the canonical profile into the provider store (localStorage + cloud sync).
        /// The single write channel — field-level saves are deprecated.
        /// </summary>
        public bool SaveProfileJson(string profileJson)
        {
            if (string.IsNullOrWhiteSpace(profileJson)) return false;
#if UNITY_WEBGL && !UNITY_EDITOR
            try { return PB_Publication_SaveProfile(profileJson) == 1; }
            catch (Exception) { return false; }
#else
            return false;
#endif
        }

        public bool TryConsumeStrongerStart(string runId)
        {
#if UNITY_EDITOR
            // Editor test double for the provider-side durable consume. Player builds never
            // consult this hook.
            if (ConsumeStrongerStartForTests != null) return ConsumeStrongerStartForTests(runId);
#endif
#if UNITY_WEBGL && !UNITY_EDITOR
            try { return PB_Publication_ConsumeStrongerStart(runId) == 1; }
            catch (Exception) { return false; }
#else
            return false;
#endif
        }

#if UNITY_EDITOR
        internal static Func<string, bool> ConsumeStrongerStartForTests;
        /// <summary>PlayMode seam: dispatches the provider request in place of the jslib.</summary>
        internal static Action<string, string, string, string> RequestRewardDispatchForTests;
        /// <summary>PlayMode seam: shrinks the watchdog window; <= 0 keeps the production bound.</summary>
        internal static float RewardRequestTimeoutOverrideForTests = -1f;
#endif

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            destroyed = true;
            PlayerProfileService.DetachPublication(this);
            // Task completion can synchronously invoke callers; detach requests before notifying them.
            var rewards = new PendingReward[pending.Count];
            pending.Values.CopyTo(rewards, 0);
            pending.Clear();
            Changed = null;
            foreach (var reward in rewards)
                reward.Completion.TrySetResult(new PublicationRewardResult { requestId = reward.RequestId,
                    state = "failed", error = "runtime-destroyed" });
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void PB_Publication_Initialize(string receiver);
        [DllImport("__Internal")] private static extern void PB_Publication_RequestReward(string receiver,
            string requestId, string placement, string itemId);
        [DllImport("__Internal")] private static extern void PB_Publication_RecordBest(int score);
        [DllImport("__Internal")] private static extern int PB_Publication_SaveProfile(string profileJson);
        [DllImport("__Internal")] private static extern int PB_Publication_ConsumeStrongerStart(string runId);
#endif
    }
}
