using System;
using System.Globalization;
using System.Text;
using PolarityBrawl.Core.GhostBattle;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;

namespace PolarityBrawl.Runtime.GhostBattle
{
    /// <summary>The SDK transaction timestamps completion; recording contains the gameplay clock.</summary>
    [Serializable]
    public sealed class ArenaReplayPayload
    {
        public const int Version = 2;
        public const int RulesRevision = 1;
        public const int MaximumBytes = 180 * 1024;
        public int v;
        public int map;
        public int rules;
        public string recording;

        public static int MapKey(string scenePath)
        {
            if (scenePath == CityMapSceneCatalog.OriginalScenePath) return 1;
            if (scenePath == CityMapSceneCatalog.DowntownScenePath) return 2;
            if (scenePath == CityMapSceneCatalog.GrandDistrictsScenePath) return 3;
            if (scenePath == CityMapSceneCatalog.HarborScenePath) return 4;
            if (scenePath == CityMapSceneCatalog.GardensScenePath) return 5;
            return 0;
        }

        public static int CompatibilityKey => Version * 1000 + RulesRevision;
        [Serializable] private sealed class Range { public int min; public int max; }
        [Serializable] private sealed class Selection { public Range meta2; public Range meta3; }
        public static string SelectionMeta(int mapKey) => JsonUtility.ToJson(new Selection
        {
            meta2 = new Range { min = mapKey, max = mapKey },
            meta3 = new Range { min = CompatibilityKey, max = CompatibilityKey }
        });
        public static string SaveMeta(int mapKey, int score) => string.Format(CultureInfo.InvariantCulture,
            "{{\"meta1\":{0},\"meta2\":{1},\"meta3\":{2}}}", score, mapKey, CompatibilityKey);

        public static string Encode(int mapKey, GhostRecording source)
        {
            if (mapKey < 1 || mapKey > 5) throw new ArgumentOutOfRangeException(nameof(mapKey));
            var compact = GhostRecordingCodec.Serialize(source, MaximumBytes - 1024);
            var json = JsonUtility.ToJson(new ArenaReplayPayload
            { v = Version, map = mapKey, rules = RulesRevision, recording = compact.Payload });
            if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new InvalidOperationException("Replay exceeds budget.");
            return json;
        }

        public static bool TryDecode(string json, int mapKey, float maximumDuration, out GhostRecording result)
        {
            result = null;
            if (string.IsNullOrEmpty(json) || json.Length > MaximumBytes || Encoding.UTF8.GetByteCount(json) > MaximumBytes) return false;
            try
            {
                var payload = JsonUtility.FromJson<ArenaReplayPayload>(json);
                if (payload == null || payload.v != Version || payload.rules != RulesRevision ||
                    payload.map != mapKey || mapKey == 0 ||
                    !GhostRecordingCodec.TryDeserialize(payload.recording, out var decoded)) return false;
                if (decoded.Samples.Count < 2 || decoded.Samples.Count > 3000 ||
                    decoded.Samples[0].TimeSeconds > .001f || decoded.DurationSeconds > maximumDuration + .1f ||
                    decoded.DurationSeconds <= 0f) return false;
                result = decoded;
                return true;
            }
            catch (ArgumentException) { return false; }
        }
    }
}
