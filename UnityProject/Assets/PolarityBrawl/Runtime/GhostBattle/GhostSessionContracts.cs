using System;
using UnityEngine;

namespace PolarityBrawl.Runtime.GhostBattle
{
    public enum GhostSessionOperation
    {
        Unknown = 0,
        Init = 1,
        Commit = 2,
        Push = 3
    }

    public sealed class GhostSessionInitOptions
    {
        public int OpponentCount { get; set; } = 3;
        public bool EventBased { get; set; } = true;
        public int MaxOpponentTurnTimeMs { get; set; } = 200;
        public string MetaJson { get; set; } = "{\"meta1\":{\"min\":0,\"max\":100000000}}";
        public bool ForceLocalMock { get; set; }
        public int MockSeed { get; set; } = 173;
    }

    [Serializable]
    public sealed class GhostSessionPlayer
    {
        [SerializeField] private string name = string.Empty;
        [SerializeField] private string avatar = string.Empty;

        public string Name => name ?? string.Empty;
        public string Avatar => avatar ?? string.Empty;

        internal GhostSessionPlayer(string playerName, string playerAvatar)
        {
            name = playerName ?? string.Empty;
            avatar = playerAvatar ?? string.Empty;
        }

        private GhostSessionPlayer()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionTimelineEntry
    {
        [SerializeField] private string id = string.Empty;
        [SerializeField] private long time;
        [SerializeField] private string payloadJson = "null";

        public string Id => id ?? string.Empty;
        public long TimeMs => Math.Max(0L, time);
        public string PayloadJson => string.IsNullOrEmpty(payloadJson) ? "null" : payloadJson;

        internal GhostSessionTimelineEntry(string transactionId, long transactionTimeMs, string transactionPayloadJson)
        {
            id = transactionId ?? string.Empty;
            time = Math.Max(0L, transactionTimeMs);
            payloadJson = string.IsNullOrEmpty(transactionPayloadJson) ? "null" : transactionPayloadJson;
        }

        private GhostSessionTimelineEntry()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionOpponent
    {
        [SerializeField] private string id = string.Empty;
        [SerializeField] private string metaJson = "{}";
        [SerializeField] private GhostSessionPlayer player;
        [SerializeField] private GhostSessionTimelineEntry[] timeline = Array.Empty<GhostSessionTimelineEntry>();

        public string Id => id ?? string.Empty;
        public string MetaJson => string.IsNullOrEmpty(metaJson) ? "{}" : metaJson;
        public GhostSessionPlayer Player => player ?? EmptyPlayer;
        public GhostSessionTimelineEntry[] Timeline => timeline ?? Array.Empty<GhostSessionTimelineEntry>();

        private static readonly GhostSessionPlayer EmptyPlayer = new GhostSessionPlayer(string.Empty, string.Empty);

        internal GhostSessionOpponent(string opponentId, string opponentMetaJson, GhostSessionPlayer opponentPlayer,
            GhostSessionTimelineEntry[] opponentTimeline)
        {
            id = opponentId ?? string.Empty;
            metaJson = string.IsNullOrEmpty(opponentMetaJson) ? "{}" : opponentMetaJson;
            player = opponentPlayer ?? EmptyPlayer;
            timeline = opponentTimeline ?? Array.Empty<GhostSessionTimelineEntry>();
        }

        private GhostSessionOpponent()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionOperationResult
    {
        [SerializeField] private string requestId = string.Empty;
        [SerializeField] private string operation = string.Empty;
        [SerializeField] private bool success;
        [SerializeField] private string provider = string.Empty;
        [SerializeField] private bool isFallback;
        [SerializeField] private string message = string.Empty;
        [SerializeField] private GhostSessionOpponent[] opponents = Array.Empty<GhostSessionOpponent>();

        public string RequestId => requestId ?? string.Empty;
        public GhostSessionOperation Operation => GhostSessionContractUtility.ParseOperation(operation);
        public bool Success => success;
        public string Provider => provider ?? string.Empty;
        public bool IsFallback => isFallback;
        public string Message => message ?? string.Empty;
        public GhostSessionOpponent[] Opponents => opponents ?? Array.Empty<GhostSessionOpponent>();

        internal GhostSessionOperationResult(string operationRequestId, GhostSessionOperation operationKind,
            bool operationSucceeded, string operationProvider, bool fallback, string operationMessage,
            GhostSessionOpponent[] loadedOpponents)
        {
            requestId = operationRequestId ?? string.Empty;
            operation = GhostSessionContractUtility.ToWireName(operationKind);
            success = operationSucceeded;
            provider = operationProvider ?? string.Empty;
            isFallback = fallback;
            message = operationMessage ?? string.Empty;
            opponents = loadedOpponents ?? Array.Empty<GhostSessionOpponent>();
        }

        private GhostSessionOperationResult()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionTransactionBatch
    {
        [SerializeField] private string requestId = string.Empty;
        [SerializeField] private string opponentId = string.Empty;
        [SerializeField] private GhostSessionTimelineEntry[] transactions = Array.Empty<GhostSessionTimelineEntry>();

        public string RequestId => requestId ?? string.Empty;
        public string OpponentId => opponentId ?? string.Empty;
        public GhostSessionTimelineEntry[] Transactions => transactions ?? Array.Empty<GhostSessionTimelineEntry>();

        internal GhostSessionTransactionBatch(string sessionRequestId, string sessionOpponentId,
            GhostSessionTimelineEntry[] sessionTransactions)
        {
            requestId = sessionRequestId ?? string.Empty;
            opponentId = sessionOpponentId ?? string.Empty;
            transactions = sessionTransactions ?? Array.Empty<GhostSessionTimelineEntry>();
        }

        private GhostSessionTransactionBatch()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionFinishInfo
    {
        [SerializeField] private string requestId = string.Empty;
        [SerializeField] private string opponentId = string.Empty;

        public string RequestId => requestId ?? string.Empty;
        public string OpponentId => opponentId ?? string.Empty;

        internal GhostSessionFinishInfo(string sessionRequestId, string sessionOpponentId)
        {
            requestId = sessionRequestId ?? string.Empty;
            opponentId = sessionOpponentId ?? string.Empty;
        }

        private GhostSessionFinishInfo()
        {
        }
    }

    [Serializable]
    public sealed class GhostSessionErrorInfo
    {
        [SerializeField] private string requestId = string.Empty;
        [SerializeField] private string operation = string.Empty;
        [SerializeField] private string code = string.Empty;
        [SerializeField] private string message = string.Empty;
        [SerializeField] private bool recoverable = true;

        public string RequestId => requestId ?? string.Empty;
        public GhostSessionOperation Operation => GhostSessionContractUtility.ParseOperation(operation);
        public string Code => code ?? string.Empty;
        public string Message => message ?? string.Empty;
        public bool Recoverable => recoverable;

        internal GhostSessionErrorInfo(string operationRequestId, GhostSessionOperation operationKind,
            string errorCode, string errorMessage, bool canRecover)
        {
            requestId = operationRequestId ?? string.Empty;
            operation = GhostSessionContractUtility.ToWireName(operationKind);
            code = errorCode ?? string.Empty;
            message = errorMessage ?? string.Empty;
            recoverable = canRecover;
        }

        private GhostSessionErrorInfo()
        {
        }
    }

    internal static class GhostSessionContractUtility
    {
        public static GhostSessionOperation ParseOperation(string operation)
        {
            switch (operation)
            {
                case "init": return GhostSessionOperation.Init;
                case "commit": return GhostSessionOperation.Commit;
                case "push": return GhostSessionOperation.Push;
                default: return GhostSessionOperation.Unknown;
            }
        }

        public static string ToWireName(GhostSessionOperation operation)
        {
            switch (operation)
            {
                case GhostSessionOperation.Init: return "init";
                case GhostSessionOperation.Commit: return "commit";
                case GhostSessionOperation.Push: return "push";
                default: return "unknown";
            }
        }
    }
}
