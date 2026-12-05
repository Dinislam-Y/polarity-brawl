using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Scripting;

namespace PolarityBrawl.Runtime.GhostBattle
{
    [Preserve]
    [DisallowMultipleComponent]
    public sealed class GhostSessionBridge : MonoBehaviour
    {
        public const int MaximumOpponentCount = 10;
        public const int MaximumRecordedSessionBytes = 200 * 1024;
        public const int MaximumSinglePayloadBytes = 196 * 1024;

        private const int MaximumMetaBytes = 16 * 1024;
        private const int MaximumReadyCallbackBytes = 8 * 1024 * 1024;
        private const int MaximumTransactionCallbackBytes = 1024 * 1024;
        private const int MaximumSmallCallbackBytes = 16 * 1024;
        private const int MaximumTimelineEntries = 8192;
        private const int EstimatedTransactionOverheadBytes = 48;
        private const int EstimatedPushOverheadBytes = 256;

        [SerializeField, Min(1f)] private float operationTimeoutSeconds = 8f;
        [SerializeField, Range(64 * 1024, MaximumRecordedSessionBytes)]
        private int sessionByteBudget = MaximumRecordedSessionBytes;

        private readonly Dictionary<string, PendingOperation> pendingOperations =
            new Dictionary<string, PendingOperation>(StringComparer.Ordinal);
        private readonly List<string> timeoutBuffer = new List<string>(8);

        private IGhostSessionAdapter adapter;
        private int requestSequence;
        private int committedSessionBytes;
        private string activeSessionRequestId = string.Empty;
        private string provider = "uninitialized";
        private bool isReady;
        private bool pushStarted;

        public event Action<GhostSessionOperationResult> Ready;
        public event Action<GhostSessionOperationResult> OperationCompleted;
        public event Action<GhostSessionTransactionBatch> TransactionReceived;
        public event Action<GhostSessionFinishInfo> OpponentFinished;
        public event Action<GhostSessionErrorInfo> Error;

        public bool IsReady => isReady;
        public string Provider => provider;
        public int CommittedSessionBytes => committedSessionBytes;
        public int RemainingSessionBytes => Math.Max(0, sessionByteBudget - committedSessionBytes);

        public Task<GhostSessionOperationResult> Init(GhostSessionInitOptions options = null) => InitAsync(options);
        public Task<GhostSessionOperationResult> Commit(string payloadJson) => CommitAsync(payloadJson);
        public Task<GhostSessionOperationResult> Push(string metaJson) => PushAsync(metaJson);

        // External-call receipts: each counter increments only when a request is actually handed
        // to the session adapter, so tests can prove an abandoned run dispatched nothing.
        internal int InitDispatchCount { get; private set; }
        internal int CommitDispatchCount { get; private set; }
        internal int PushDispatchCount { get; private set; }

        public Task<GhostSessionOperationResult> InitAsync(GhostSessionInitOptions options = null)
        {
            EnsureAdapter();
            var sanitized = SanitizeOptions(options ?? new GhostSessionInitOptions());
            var requestId = NextRequestId(GhostSessionOperation.Init);

            if (HasPendingInit())
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Init, "init-already-pending",
                    "A multiplayer initialization request is already pending.");
            }

            committedSessionBytes = 0;
            pushStarted = false;
            activeSessionRequestId = string.Empty;
            provider = "pending";
            isReady = false;

            var request = new InitRequest
            {
                requestId = requestId,
                count = sanitized.OpponentCount,
                isEventBased = sanitized.EventBased,
                maxOpponentTurnTime = sanitized.MaxOpponentTurnTimeMs,
                metaJson = sanitized.MetaJson,
                forceLocalMock = sanitized.ForceLocalMock,
                mockSeed = sanitized.MockSeed,
                timeoutMs = JavaScriptTimeoutMs()
            };

            var pending = RegisterPending(requestId, GhostSessionOperation.Init, sanitized);
            try
            {
                InitDispatchCount++;
                adapter.Init(gameObject.name, JsonUtility.ToJson(request));
            }
            catch (Exception exception)
            {
                CompleteDispatchFailure(pending, "init-dispatch-failed", exception.Message);
            }

            return pending.Completion.Task;
        }

        public Task<GhostSessionOperationResult> CommitAsync(string payloadJson)
        {
            EnsureAdapter();
            var requestId = NextRequestId(GhostSessionOperation.Commit);
            if (!isReady)
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Commit, "not-ready",
                    "Commit was ignored because the ghost session is not ready.");
            }

            if (!TryNormalizeJson(payloadJson, MaximumSinglePayloadBytes, true, out var normalized,
                    out var payloadBytes))
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Commit, "invalid-payload",
                    "Commit requires a valid JSON object within the per-payload byte limit.");
            }

            var estimatedBytes = payloadBytes + EstimatedTransactionOverheadBytes;
            if (estimatedBytes > RemainingSessionBytes)
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Commit, "session-budget-exceeded",
                    "Commit was ignored to keep the recorded session within the 200 KB platform limit.");
            }

            committedSessionBytes += estimatedBytes;
            var request = new PayloadRequest
            {
                requestId = requestId,
                payloadJson = normalized,
                sessionRequestId = activeSessionRequestId,
                timeoutMs = JavaScriptTimeoutMs()
            };
            var pending = RegisterPending(requestId, GhostSessionOperation.Commit, null);
            try
            {
                CommitDispatchCount++;
                adapter.Commit(gameObject.name, JsonUtility.ToJson(request));
            }
            catch (Exception exception)
            {
                CompleteDispatchFailure(pending, "commit-dispatch-failed", exception.Message);
            }

            return pending.Completion.Task;
        }

        public Task<GhostSessionOperationResult> PushAsync(string metaJson)
        {
            EnsureAdapter();
            var requestId = NextRequestId(GhostSessionOperation.Push);
            if (!isReady)
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Push, "not-ready",
                    "Push was ignored because the ghost session is not ready.");
            }

            if (!TryNormalizeJson(metaJson, MaximumMetaBytes, true, out var normalized, out var metaBytes))
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Push, "invalid-meta",
                    "Push requires a valid JSON metadata object within the metadata byte limit.");
            }

            if (committedSessionBytes + metaBytes + EstimatedPushOverheadBytes > sessionByteBudget)
            {
                return ImmediateFailure(requestId, GhostSessionOperation.Push, "session-budget-exceeded",
                    "Push was ignored because payload and metadata would exceed the 200 KB platform limit.");
            }

            if (pushStarted) return ImmediateFailure(requestId, GhostSessionOperation.Push,
                "already-pushed", "This session already has a push attempt.");
            pushStarted = true;

            var request = new MetaRequest
            {
                requestId = requestId,
                metaJson = normalized,
                sessionRequestId = activeSessionRequestId,
                timeoutMs = JavaScriptTimeoutMs()
            };
            var pending = RegisterPending(requestId, GhostSessionOperation.Push, null);
            try
            {
                PushDispatchCount++;
                adapter.Push(gameObject.name, JsonUtility.ToJson(request));
            }
            catch (Exception exception)
            {
                CompleteDispatchFailure(pending, "push-dispatch-failed", exception.Message);
            }

            return pending.Completion.Task;
        }

        private void Awake()
        {
            EnsureAdapter();
        }

        private void Update()
        {
            var now = Time.realtimeSinceStartupAsDouble;
            adapter?.Tick(now);
            if (pendingOperations.Count == 0) return;

            timeoutBuffer.Clear();
            foreach (var pair in pendingOperations)
                if (now >= pair.Value.Deadline)
                    timeoutBuffer.Add(pair.Key);

            for (var index = 0; index < timeoutBuffer.Count; index++)
                if (pendingOperations.TryGetValue(timeoutBuffer[index], out var pending))
                    CompleteTimeout(pending);
        }

        private void OnDestroy() => CancelSession();

        public void CancelSession()
        {
            adapter?.Dispose();
            adapter = null;
            isReady = false;
            activeSessionRequestId = string.Empty;
            var cancelled = new List<PendingOperation>(pendingOperations.Values);
            pendingOperations.Clear();
            foreach (var pending in cancelled)
                pending.Completion.TrySetResult(new GhostSessionOperationResult(pending.RequestId,
                    pending.Operation, false, "cancelled", true, "Session cancelled.", Array.Empty<GhostSessionOpponent>()));
        }

        [Preserve]
        public void OnAsyncGhostBridgeReady(string callbackJson)
        {
            if (!TryParseCallback(callbackJson, MaximumReadyCallbackBytes, out GhostSessionOperationResult raw))
            {
                EmitError(new GhostSessionErrorInfo(string.Empty, GhostSessionOperation.Init,
                    "invalid-ready-callback", "The bridge rejected an invalid or oversized ready callback.", true));
                return;
            }

            var result = SanitizeOperationResult(raw, GhostSessionOperation.Init);
            CompleteOperation(result, true);
        }

        [Preserve]
        public void OnAsyncGhostBridgeOperationCompleted(string callbackJson)
        {
            if (!TryParseCallback(callbackJson, MaximumSmallCallbackBytes, out GhostSessionOperationResult raw))
            {
                EmitError(new GhostSessionErrorInfo(string.Empty, GhostSessionOperation.Unknown,
                    "invalid-operation-callback", "The bridge rejected an invalid operation callback.", true));
                return;
            }

            var result = SanitizeOperationResult(raw, raw.Operation);
            CompleteOperation(result, false);
        }

        [Preserve]
        public void OnAsyncGhostBridgeTransaction(string callbackJson)
        {
            if (!TryParseCallback(callbackJson, MaximumTransactionCallbackBytes,
                    out GhostSessionTransactionBatch raw))
            {
                EmitError(new GhostSessionErrorInfo(activeSessionRequestId, GhostSessionOperation.Init,
                    "invalid-transaction-callback",
                    "The bridge rejected an invalid or oversized transaction callback.", true));
                return;
            }

            if (!MatchesActiveSession(raw.RequestId)) return;
            var transactions = SanitizeTimeline(raw.Transactions, MaximumTimelineEntries);
            if (transactions.Length == 0) return;
            SafeInvoke(TransactionReceived,
                new GhostSessionTransactionBatch(raw.RequestId, Limit(raw.OpponentId, 256), transactions));
        }

        [Preserve]
        public void OnAsyncGhostBridgeFinish(string callbackJson)
        {
            if (!TryParseCallback(callbackJson, MaximumSmallCallbackBytes, out GhostSessionFinishInfo raw))
            {
                EmitError(new GhostSessionErrorInfo(activeSessionRequestId, GhostSessionOperation.Init,
                    "invalid-finish-callback", "The bridge rejected an invalid finish callback.", true));
                return;
            }

            if (!MatchesActiveSession(raw.RequestId)) return;
            SafeInvoke(OpponentFinished,
                new GhostSessionFinishInfo(raw.RequestId, Limit(raw.OpponentId, 256)));
        }

        [Preserve]
        public void OnAsyncGhostBridgeError(string callbackJson)
        {
            if (!TryParseCallback(callbackJson, MaximumSmallCallbackBytes, out GhostSessionErrorInfo raw))
            {
                EmitError(new GhostSessionErrorInfo(string.Empty, GhostSessionOperation.Unknown,
                    "invalid-error-callback", "The bridge rejected an invalid error callback.", true));
                return;
            }

            // An error is request-scoped: it must name the active session or a pending operation,
            // otherwise it is a stale/foreign callback and is dropped before reaching subscribers.
            var requestId = Limit(raw.RequestId, 128);
            if (!MatchesActiveSession(requestId) && !pendingOperations.ContainsKey(requestId)) return;

            EmitError(new GhostSessionErrorInfo(
                requestId,
                raw.Operation,
                Limit(raw.Code, 128),
                Limit(raw.Message, 1024),
                raw.Recoverable));
        }

        private void CompleteOperation(GhostSessionOperationResult result, bool readyCallback)
        {
            if (result == null || string.IsNullOrEmpty(result.RequestId)) return;
            if (!pendingOperations.TryGetValue(result.RequestId, out var pending)) return;
            if (pending.Operation != result.Operation || (readyCallback && pending.Operation != GhostSessionOperation.Init))
            {
                EmitError(new GhostSessionErrorInfo(result.RequestId, pending.Operation,
                    "operation-mismatch", "A callback did not match its pending operation.", true));
                return;
            }

            pendingOperations.Remove(result.RequestId);
            if (pending.Operation == GhostSessionOperation.Init)
            {
                isReady = result.Success;
                provider = string.IsNullOrEmpty(result.Provider) ? "fallback" : result.Provider;
                activeSessionRequestId = result.RequestId;
                SafeInvoke(Ready, result);
            }
            else
            {
                SafeInvoke(OperationCompleted, result);
            }
            pending.Completion.TrySetResult(result);
        }

        private void CompleteTimeout(PendingOperation pending)
        {
            pendingOperations.Remove(pending.RequestId);
            EmitError(new GhostSessionErrorInfo(pending.RequestId, pending.Operation, "operation-timeout",
                $"{GhostSessionContractUtility.ToWireName(pending.Operation)} did not complete within the configured timeout.",
                true));

            GhostSessionOperationResult result;
            if (pending.Operation == GhostSessionOperation.Init)
            {
                result = GhostSessionMockFactory.CreateReadyResult(
                    pending.RequestId,
                    pending.InitOptions ?? new GhostSessionInitOptions(),
                    "operation-timeout");
                isReady = true;
                provider = result.Provider;
                activeSessionRequestId = pending.RequestId;
                if (pending.InitOptions == null || pending.InitOptions.EventBased)
                    adapter = ReplaceWithLocalPlayback(adapter, result);
                SafeInvoke(Ready, result);
            }
            else
            {
                result = new GhostSessionOperationResult(pending.RequestId, pending.Operation, false,
                    "local-noop", true, "operation-timeout", Array.Empty<GhostSessionOpponent>());
                SafeInvoke(OperationCompleted, result);
            }

            pending.Completion.TrySetResult(result);
        }

        private void CompleteDispatchFailure(PendingOperation pending, string code, string message)
        {
            if (!pendingOperations.Remove(pending.RequestId)) return;
            EmitError(new GhostSessionErrorInfo(pending.RequestId, pending.Operation, code, Limit(message, 1024), true));

            GhostSessionOperationResult result;
            if (pending.Operation == GhostSessionOperation.Init)
            {
                result = GhostSessionMockFactory.CreateReadyResult(
                    pending.RequestId,
                    pending.InitOptions ?? new GhostSessionInitOptions(),
                    code);
                isReady = true;
                provider = result.Provider;
                activeSessionRequestId = pending.RequestId;
                if (pending.InitOptions == null || pending.InitOptions.EventBased)
                    adapter = ReplaceWithLocalPlayback(adapter, result);
                SafeInvoke(Ready, result);
            }
            else
            {
                result = new GhostSessionOperationResult(pending.RequestId, pending.Operation, false,
                    "local-noop", true, code, Array.Empty<GhostSessionOpponent>());
                SafeInvoke(OperationCompleted, result);
            }
            pending.Completion.TrySetResult(result);
        }

        private IGhostSessionAdapter ReplaceWithLocalPlayback(IGhostSessionAdapter previous,
            GhostSessionOperationResult readyResult)
        {
            previous?.Dispose();
            var local = new LocalMockGhostSessionAdapter(this);
            local.StartPlayback(activeSessionRequestId, readyResult.Opponents, Time.realtimeSinceStartupAsDouble);
            return local;
        }

        private Task<GhostSessionOperationResult> ImmediateFailure(string requestId,
            GhostSessionOperation operation, string code, string message)
        {
            EmitError(new GhostSessionErrorInfo(requestId, operation, code, message, true));
            var result = new GhostSessionOperationResult(requestId, operation, false,
                isReady ? provider : "local-noop", true, code, Array.Empty<GhostSessionOpponent>());
            if (operation != GhostSessionOperation.Init) SafeInvoke(OperationCompleted, result);
            return Task.FromResult(result);
        }

        private PendingOperation RegisterPending(string requestId, GhostSessionOperation operation,
            GhostSessionInitOptions initOptions)
        {
            var pending = new PendingOperation(
                requestId,
                operation,
                Time.realtimeSinceStartupAsDouble + Math.Max(1f, operationTimeoutSeconds),
                initOptions);
            pendingOperations.Add(requestId, pending);
            return pending;
        }

        private bool HasPendingInit()
        {
            foreach (var pair in pendingOperations)
                if (pair.Value.Operation == GhostSessionOperation.Init)
                    return true;
            return false;
        }

        private bool MatchesActiveSession(string requestId)
        {
            // An empty id never matches: session traffic must carry the id of the request that
            // opened the session, so stale/foreign callbacks can no longer ride the active slot.
            return isReady && !string.IsNullOrEmpty(requestId) &&
                   string.Equals(requestId, activeSessionRequestId, StringComparison.Ordinal);
        }

        private void EnsureAdapter()
        {
            if (adapter != null) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            adapter = new WebGlGhostSessionAdapter();
#else
            adapter = new LocalMockGhostSessionAdapter(this);
#endif
        }

        private string NextRequestId(GhostSessionOperation operation)
        {
            requestSequence++;
            if (requestSequence == int.MaxValue) requestSequence = 1;
            return $"pb-{GetInstanceID():x}-{GhostSessionContractUtility.ToWireName(operation)}-{requestSequence:x}";
        }

        private int JavaScriptTimeoutMs()
        {
            return Mathf.Clamp(Mathf.RoundToInt(Math.Max(1f, operationTimeoutSeconds) * 1000f) - 250,
                500, 120000);
        }

        private GhostSessionInitOptions SanitizeOptions(GhostSessionInitOptions source)
        {
            var meta = source.MetaJson;
            if (!TryNormalizeJson(meta, MaximumMetaBytes, true, out var normalizedMeta, out _))
                normalizedMeta = "{\"meta1\":{\"min\":0,\"max\":100000000}}";
            return new GhostSessionInitOptions
            {
                OpponentCount = Mathf.Clamp(source.OpponentCount, 0, MaximumOpponentCount),
                EventBased = source.EventBased,
                MaxOpponentTurnTimeMs = Mathf.Clamp(source.MaxOpponentTurnTimeMs, 0, 120000),
                MetaJson = normalizedMeta,
                ForceLocalMock = source.ForceLocalMock,
                MockSeed = source.MockSeed
            };
        }

        private GhostSessionOperationResult SanitizeOperationResult(GhostSessionOperationResult raw,
            GhostSessionOperation expectedOperation)
        {
            if (raw == null)
            {
                return new GhostSessionOperationResult(string.Empty, expectedOperation, false,
                    "invalid", true, "null-result", Array.Empty<GhostSessionOpponent>());
            }

            var operation = raw.Operation == GhostSessionOperation.Unknown ? expectedOperation : raw.Operation;
            var sourceOpponents = raw.Opponents;
            var opponentCount = Math.Min(MaximumOpponentCount, sourceOpponents.Length);
            var opponents = new GhostSessionOpponent[opponentCount];
            for (var index = 0; index < opponentCount; index++)
            {
                var source = sourceOpponents[index];
                if (source == null)
                {
                    opponents[index] = new GhostSessionOpponent(string.Empty, "{}",
                        new GhostSessionPlayer(string.Empty, string.Empty),
                        Array.Empty<GhostSessionTimelineEntry>());
                    continue;
                }

                var meta = TryNormalizeJson(source.MetaJson, MaximumMetaBytes, false, out var normalizedMeta, out _)
                    ? normalizedMeta
                    : "{}";
                opponents[index] = new GhostSessionOpponent(
                    Limit(source.Id, 256),
                    meta,
                    new GhostSessionPlayer(Limit(source.Player.Name, 256), Limit(source.Player.Avatar, 2048)),
                    SanitizeTimeline(source.Timeline, MaximumTimelineEntries));
            }

            return new GhostSessionOperationResult(
                Limit(raw.RequestId, 128),
                operation,
                raw.Success,
                Limit(raw.Provider, 128),
                raw.IsFallback,
                Limit(raw.Message, 1024),
                opponents);
        }

        private static GhostSessionTimelineEntry[] SanitizeTimeline(GhostSessionTimelineEntry[] source, int limit)
        {
            if (source == null || source.Length == 0) return Array.Empty<GhostSessionTimelineEntry>();
            var accepted = new List<GhostSessionTimelineEntry>(Math.Min(source.Length, limit));
            for (var index = 0; index < source.Length && accepted.Count < limit; index++)
            {
                var entry = source[index];
                if (entry == null || !TryNormalizeJson(entry.PayloadJson, MaximumSinglePayloadBytes, false,
                        out var payload, out _))
                    continue;
                accepted.Add(new GhostSessionTimelineEntry(Limit(entry.Id, 256), entry.TimeMs, payload));
            }
            return accepted.ToArray();
        }

        private static bool TryParseCallback<T>(string callbackJson, int maximumBytes, out T value)
            where T : class
        {
            value = null;
            if (string.IsNullOrWhiteSpace(callbackJson) || Utf8ByteCount(callbackJson) > maximumBytes) return false;
            try
            {
                value = JsonUtility.FromJson<T>(callbackJson);
                return value != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryNormalizeJson(string json, int maximumBytes, bool requireObject,
            out string normalized, out int byteCount)
        {
            normalized = string.IsNullOrWhiteSpace(json) ? string.Empty : json.Trim();
            byteCount = Utf8ByteCount(normalized);
            if (normalized.Length == 0 || byteCount > maximumBytes) return false;
            if (requireObject && (normalized[0] != '{' || normalized[normalized.Length - 1] != '}')) return false;
            if (!requireObject && !LooksLikeJsonValue(normalized)) return false;
            try
            {
                if (normalized[0] == '{') JsonUtility.FromJson<JsonObjectProbe>(normalized);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool LooksLikeJsonValue(string json)
        {
            var first = json[0];
            var last = json[json.Length - 1];
            if (first == '{') return last == '}';
            if (first == '[') return last == ']';
            if (first == '"') return last == '"';
            if (first == '-' || first >= '0' && first <= '9') return true;
            return string.Equals(json, "true", StringComparison.Ordinal) ||
                   string.Equals(json, "false", StringComparison.Ordinal) ||
                   string.Equals(json, "null", StringComparison.Ordinal);
        }

        private static int Utf8ByteCount(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            try { return Encoding.UTF8.GetByteCount(value); }
            catch (Exception) { return int.MaxValue; }
        }

        private static string Limit(string value, int maximumCharacters)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= maximumCharacters ? value : value.Substring(0, maximumCharacters);
        }

        private void EmitError(GhostSessionErrorInfo error)
        {
            SafeInvoke(Error, error);
        }

        private static void SafeInvoke<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            foreach (Action<T> handler in handlers.GetInvocationList())
            {
                try { handler(value); }
                catch (Exception exception) { Debug.LogException(exception); }
            }
        }

        [Serializable]
        private sealed class InitRequest
        {
            public string requestId;
            public int count;
            public bool isEventBased;
            public int maxOpponentTurnTime;
            public string metaJson;
            public bool forceLocalMock;
            public int mockSeed;
            public int timeoutMs;
        }

        [Serializable]
        private sealed class PayloadRequest
        {
            public string sessionRequestId;
            public string requestId;
            public string payloadJson;
            public int timeoutMs;
        }

        [Serializable]
        private sealed class MetaRequest
        {
            public string sessionRequestId;
            public string requestId;
            public string metaJson;
            public int timeoutMs;
        }

        [Serializable]
        private sealed class JsonObjectProbe
        {
        }

        private sealed class PendingOperation
        {
            public PendingOperation(string requestId, GhostSessionOperation operation, double deadline,
                GhostSessionInitOptions initOptions)
            {
                RequestId = requestId;
                Operation = operation;
                Deadline = deadline;
                InitOptions = initOptions;
                Completion = new TaskCompletionSource<GhostSessionOperationResult>();
            }

            public string RequestId { get; }
            public GhostSessionOperation Operation { get; }
            public double Deadline { get; }
            public GhostSessionInitOptions InitOptions { get; }
            public TaskCompletionSource<GhostSessionOperationResult> Completion { get; }
        }

        private interface IGhostSessionAdapter : IDisposable
        {
            void Init(string receiverName, string requestJson);
            void Commit(string receiverName, string requestJson);
            void Push(string receiverName, string requestJson);
            void Tick(double realtimeSeconds);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private sealed class WebGlGhostSessionAdapter : IGhostSessionAdapter
        {
            private string receiver;
            private string initId;
            public void Init(string receiverName, string requestJson)
            {
                receiver = receiverName;
                initId = JsonUtility.FromJson<InitRequest>(requestJson).requestId;
                PB_GhostBattle_Init(receiverName, requestJson);
            }
            public void Commit(string receiverName, string requestJson) => PB_GhostBattle_Commit(receiverName, requestJson);
            public void Push(string receiverName, string requestJson) => PB_GhostBattle_Push(receiverName, requestJson);
            public void Tick(double realtimeSeconds) { }
            public void Dispose()
            {
                if (!string.IsNullOrEmpty(initId)) PB_GhostBattle_Cancel(receiver, initId);
            }

            [DllImport("__Internal")]
            private static extern void PB_GhostBattle_Cancel(string receiverName, string requestId);

            [DllImport("__Internal")]
            private static extern void PB_GhostBattle_Init(string receiverName, string requestJson);

            [DllImport("__Internal")]
            private static extern void PB_GhostBattle_Commit(string receiverName, string requestJson);

            [DllImport("__Internal")]
            private static extern void PB_GhostBattle_Push(string receiverName, string requestJson);
        }
#endif

        private sealed class LocalMockGhostSessionAdapter : IGhostSessionAdapter
        {
            private readonly GhostSessionBridge owner;
            private MockPlayback playback;

            public LocalMockGhostSessionAdapter(GhostSessionBridge bridge)
            {
                owner = bridge;
            }

            public void Init(string receiverName, string requestJson)
            {
                var request = JsonUtility.FromJson<InitRequest>(requestJson);
                var options = new GhostSessionInitOptions
                {
                    OpponentCount = request.count,
                    EventBased = request.isEventBased,
                    MaxOpponentTurnTimeMs = request.maxOpponentTurnTime,
                    MetaJson = request.metaJson,
                    ForceLocalMock = true,
                    MockSeed = request.mockSeed
                };
                var result = GhostSessionMockFactory.CreateReadyResult(request.requestId, options, "local-runtime");
                playback = request.isEventBased
                    ? new MockPlayback(owner, request.requestId, result.Opponents, Time.realtimeSinceStartupAsDouble)
                    : null;
                owner.OnAsyncGhostBridgeReady(JsonUtility.ToJson(result));
            }

            public void Commit(string receiverName, string requestJson)
            {
                var request = JsonUtility.FromJson<PayloadRequest>(requestJson);
                var result = new GhostSessionOperationResult(request.requestId, GhostSessionOperation.Commit,
                    true, "local-mock", true, "stored-in-memory", Array.Empty<GhostSessionOpponent>());
                owner.OnAsyncGhostBridgeOperationCompleted(JsonUtility.ToJson(result));
            }

            public void Push(string receiverName, string requestJson)
            {
                var request = JsonUtility.FromJson<MetaRequest>(requestJson);
                var result = new GhostSessionOperationResult(request.requestId, GhostSessionOperation.Push,
                    true, "local-mock", true, "stored-in-memory", Array.Empty<GhostSessionOpponent>());
                owner.OnAsyncGhostBridgeOperationCompleted(JsonUtility.ToJson(result));
            }

            public void StartPlayback(string requestId, GhostSessionOpponent[] opponents, double startTime)
            {
                playback = new MockPlayback(owner, requestId, opponents, startTime);
            }

            public void Tick(double realtimeSeconds)
            {
                playback?.Tick(realtimeSeconds);
            }

            public void Dispose()
            {
                playback = null;
            }
        }

        private sealed class MockPlayback
        {
            private readonly GhostSessionBridge owner;
            private readonly string requestId;
            private readonly GhostSessionOpponent[] opponents;
            private readonly int[] nextEntries;
            private readonly bool[] finished;
            private readonly double startedAt;

            public MockPlayback(GhostSessionBridge bridge, string sessionRequestId,
                GhostSessionOpponent[] sessionOpponents, double startTime)
            {
                owner = bridge;
                requestId = sessionRequestId;
                opponents = sessionOpponents ?? Array.Empty<GhostSessionOpponent>();
                nextEntries = new int[opponents.Length];
                finished = new bool[opponents.Length];
                startedAt = startTime;
            }

            public void Tick(double realtimeSeconds)
            {
                var elapsedMs = Math.Max(0L, (long)Math.Round((realtimeSeconds - startedAt) * 1000d));
                for (var opponentIndex = 0; opponentIndex < opponents.Length; opponentIndex++)
                {
                    if (finished[opponentIndex]) continue;
                    var opponent = opponents[opponentIndex];
                    var timeline = opponent.Timeline;
                    var due = new List<GhostSessionTimelineEntry>();
                    while (nextEntries[opponentIndex] < timeline.Length &&
                           timeline[nextEntries[opponentIndex]].TimeMs <= elapsedMs)
                    {
                        due.Add(timeline[nextEntries[opponentIndex]]);
                        nextEntries[opponentIndex]++;
                    }

                    if (due.Count > 0)
                    {
                        var batch = new GhostSessionTransactionBatch(requestId, opponent.Id, due.ToArray());
                        owner.OnAsyncGhostBridgeTransaction(JsonUtility.ToJson(batch));
                    }

                    if (nextEntries[opponentIndex] < timeline.Length) continue;
                    finished[opponentIndex] = true;
                    owner.OnAsyncGhostBridgeFinish(JsonUtility.ToJson(
                        new GhostSessionFinishInfo(requestId, opponent.Id)));
                }
            }
        }
    }

    internal static class GhostSessionMockFactory
    {
        private const int SampleCount = 91;
        private const int SampleIntervalMs = 1000;

        public static GhostSessionOperationResult CreateReadyResult(string requestId,
            GhostSessionInitOptions options, string reason)
        {
            var count = Mathf.Clamp(options?.OpponentCount ?? 0, 0, GhostSessionBridge.MaximumOpponentCount);
            var seed = options?.MockSeed ?? 173;
            var opponents = new GhostSessionOpponent[count];
            for (var opponentIndex = 0; opponentIndex < count; opponentIndex++)
            {
                var timeline = new GhostSessionTimelineEntry[SampleCount];
                var finalScore = 0;
                for (var sampleIndex = 0; sampleIndex < SampleCount; sampleIndex++)
                {
                    var timeMs = sampleIndex * SampleIntervalMs;
                    var phase = (seed % 997) * 0.001f + opponentIndex * 1.71f + sampleIndex * 0.24f;
                    finalScore = sampleIndex * (14 + opponentIndex * 3);
                    var payload = new MockStatePayload
                    {
                        v = 1,
                        t = timeMs,
                        x = (float)Math.Round(Math.Sin(phase) * (6.5f + opponentIndex), 3),
                        z = (float)Math.Round(Math.Cos(phase * 0.83f) * (5.5f + opponentIndex * 0.75f), 3),
                        size = (float)Math.Round(1.1f + sampleIndex * 0.025f + opponentIndex * 0.08f, 3),
                        score = finalScore,
                        turbo = sampleIndex % (7 + opponentIndex) == 0
                    };
                    timeline[sampleIndex] = new GhostSessionTimelineEntry(
                        $"mock-{opponentIndex + 1}-{sampleIndex + 1}",
                        timeMs,
                        JsonUtility.ToJson(payload));
                }

                opponents[opponentIndex] = new GhostSessionOpponent(
                    $"mock-opponent-{opponentIndex + 1}",
                    $"{{\"meta1\":{finalScore},\"meta2\":1}}",
                    new GhostSessionPlayer($"Mock Rival {opponentIndex + 1}", string.Empty),
                    timeline);
            }

            return new GhostSessionOperationResult(requestId, GhostSessionOperation.Init, true,
                "local-mock", true, reason ?? "local-runtime", opponents);
        }

        [Serializable]
        private sealed class MockStatePayload
        {
            public int v;
            public int t;
            public float x;
            public float z;
            public float size;
            public int score;
            public bool turbo;
        }
    }
}
