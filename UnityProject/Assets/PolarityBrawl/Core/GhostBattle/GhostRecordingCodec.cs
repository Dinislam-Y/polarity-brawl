using System;
using System.Collections.Generic;
using System.Text;

namespace PolarityBrawl.Core.GhostBattle
{
    public readonly struct GhostRecordingSerializationResult
    {
        public GhostRecordingSerializationResult(
            string payload,
            int utf8ByteCount,
            int sourceSampleCount,
            int serializedSampleCount)
        {
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            Utf8ByteCount = utf8ByteCount;
            SourceSampleCount = sourceSampleCount;
            SerializedSampleCount = serializedSampleCount;
        }

        public string Payload { get; }
        public int Utf8ByteCount { get; }
        public int SourceSampleCount { get; }
        public int SerializedSampleCount { get; }
        public bool WasDegraded => SerializedSampleCount < SourceSampleCount;
    }

    /// <summary>
    /// Compact deterministic wire formats for complete fallback recordings (PBGR1) and
    /// individual multiplayer transaction snapshots (PBGS1). Both formats use fixed-point
    /// values, varint encoding and a CRC, then wrap the binary body in platform-safe Base64.
    /// </summary>
    public static class GhostRecordingCodec
    {
        public const string RecordingPrefix = "PBGR1:";
        public const string SampleVersionMarker = "PBGS1:";
        public const string SamplePrefix = "{\"g\":\"PBGS1:";
        public const int PositionUnitsPerMetre = 1000;
        public const int TimeUnitsPerSecond = 1000;
        public const int MaximumSampleUtf8PayloadBytes = 512;

        private const byte WireVersion = GhostRecording.CurrentVersion;
        private const int ChecksumByteCount = 4;
        private const string SampleSuffix = "\"}";

        public static GhostRecordingSerializationResult Serialize(GhostRecording recording)
        {
            return Serialize(recording, GhostRecordingLimits.MaximumUtf8PayloadBytes);
        }

        /// <summary>
        /// Serializes within the requested budget. If necessary, samples are selected evenly
        /// from the original timeline, always retaining both endpoints while two slots fit.
        /// </summary>
        public static GhostRecordingSerializationResult Serialize(
            GhostRecording recording,
            int maximumUtf8Bytes)
        {
            if (recording == null) throw new ArgumentNullException(nameof(recording));
            if (recording.Version != GhostRecording.CurrentVersion)
                throw new NotSupportedException($"Ghost recording version {recording.Version} is not supported.");
            if (maximumUtf8Bytes < 64 || maximumUtf8Bytes > GhostRecordingLimits.MaximumUtf8PayloadBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumUtf8Bytes));

            var allSamples = QuantizeTimeline(recording.Samples);
            var selectedSamples = allSamples;
            var payload = BuildRecordingPayload(selectedSamples);

            while (Encoding.UTF8.GetByteCount(payload) > maximumUtf8Bytes)
            {
                if (selectedSamples.Count == 1)
                    throw new InvalidOperationException("The requested UTF-8 budget is too small for one ghost sample.");

                var ratio = (double)(maximumUtf8Bytes - RecordingPrefix.Length) / payload.Length;
                var targetCount = (int)Math.Floor(selectedSamples.Count * ratio * 0.9d);
                var minimumCount = selectedSamples.Count > 1 ? 2 : 1;
                targetCount = Math.Max(minimumCount, Math.Min(selectedSamples.Count - 1, targetCount));
                if (selectedSamples.Count == 2 && targetCount == 2)
                    targetCount = 1;

                selectedSamples = SelectEvenly(allSamples, targetCount);
                payload = BuildRecordingPayload(selectedSamples);
            }

            var byteCount = Encoding.UTF8.GetByteCount(payload);
            if (byteCount > GhostRecordingLimits.MaximumUtf8PayloadBytes)
                throw new InvalidOperationException("Serialized ghost recording exceeded the hard payload limit.");

            return new GhostRecordingSerializationResult(
                payload,
                byteCount,
                recording.SampleCount,
                selectedSamples.Count);
        }

        /// <summary>
        /// Serializes one transaction value. At production values this is normally under 60 bytes,
        /// allowing a 90 second / 10 Hz timeline to remain well below the session's 200 KB budget.
        /// </summary>
        public static string SerializeSample(GhostSample sample)
        {
            var quantized = Quantize(sample);
            var writer = new WireWriter(32);
            writer.WriteByte(WireVersion);
            writer.WriteVarUInt((ulong)quantized.TimeMilliseconds);
            writer.WriteVarInt(quantized.X);
            writer.WriteVarInt(quantized.Z);
            writer.WriteVarUInt((ulong)quantized.Diameter);
            writer.WriteVarUInt((ulong)quantized.Score);
            writer.WriteByte(quantized.Turbo ? (byte)1 : (byte)0);

            var payload = SamplePrefix + Convert.ToBase64String(WithChecksum(writer.ToArray())) + SampleSuffix;
            if (Encoding.UTF8.GetByteCount(payload) > MaximumSampleUtf8PayloadBytes)
                throw new InvalidOperationException("Serialized ghost sample exceeded its transaction safety limit.");
            return payload;
        }

        public static GhostRecording Deserialize(string payload)
        {
            if (TryDeserialize(payload, out var recording, out var error)) return recording;
            throw new FormatException(error);
        }

        public static bool TryDeserialize(string payload, out GhostRecording recording)
        {
            return TryDeserialize(payload, out recording, out _);
        }

        public static bool TryDeserialize(
            string payload,
            out GhostRecording recording,
            out string error)
        {
            recording = null;
            if (!TryReadPayload(
                    payload,
                    RecordingPrefix,
                    string.Empty,
                    GhostRecordingLimits.MaximumUtf8PayloadBytes,
                    out var bytes,
                    out var bodyLength,
                    out error))
            {
                return false;
            }

            try
            {
                var reader = new WireReader(bytes, bodyLength);
                var version = reader.ReadByte();
                if (version != WireVersion)
                    throw new FormatException($"Unsupported ghost recording wire version {version}.");

                var countValue = reader.ReadVarUInt();
                if (countValue == 0 || countValue > GhostRecordingLimits.MaximumDecodedSamples)
                    throw new FormatException("Ghost recording sample count is outside the safety limits.");
                var count = (int)countValue;
                var decoded = new GhostSample[count];

                long time = 0;
                long x = 0;
                long z = 0;
                long diameter = 0;
                long score = 0;
                for (var i = 0; i < count; i++)
                {
                    var timeDelta = reader.ReadVarUInt();
                    if (i > 0 && timeDelta == 0)
                        throw new FormatException("Ghost recording contains duplicate sample time.");

                    time = CheckedAdd(time, CheckedUnsignedToLong(timeDelta));
                    x = CheckedAdd(x, reader.ReadVarInt());
                    z = CheckedAdd(z, reader.ReadVarInt());
                    diameter = CheckedAdd(diameter, reader.ReadVarInt());
                    score = CheckedAdd(score, reader.ReadVarInt());
                    var flags = reader.ReadByte();
                    if ((flags & ~1) != 0)
                        throw new FormatException("Ghost recording contains unsupported sample flags.");

                    decoded[i] = Dequantize(time, x, z, diameter, score, (flags & 1) != 0);
                }

                if (!reader.IsAtEnd)
                    throw new FormatException("Ghost recording contains trailing data.");

                recording = new GhostRecording(version, decoded);
                error = null;
                return true;
            }
            catch (Exception exception) when (IsWireDataException(exception))
            {
                error = exception.Message;
                return false;
            }
        }

        public static bool TryDeserializeSample(string payload, out GhostSample sample)
        {
            return TryDeserializeSample(payload, out sample, out _);
        }

        /// <summary>
        /// Deserializes a transaction and replaces its captured time with the authoritative SDK
        /// timeline time returned by session init/push history.
        /// </summary>
        public static bool TryDeserializeSample(
            string payload,
            float sdkTimelineTimeSeconds,
            out GhostSample sample)
        {
            if (!TryDeserializeSample(payload, out sample, out _)) return false;
            try
            {
                sample = sample.WithTime(sdkTimelineTimeSeconds);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                sample = default;
                return false;
            }
        }

        public static bool TryDeserializeSample(
            string payload,
            out GhostSample sample,
            out string error)
        {
            sample = default;
            if (!TryReadPayload(
                    payload,
                    SamplePrefix,
                    SampleSuffix,
                    MaximumSampleUtf8PayloadBytes,
                    out var bytes,
                    out var bodyLength,
                    out error))
            {
                return false;
            }

            try
            {
                var reader = new WireReader(bytes, bodyLength);
                var version = reader.ReadByte();
                if (version != WireVersion)
                    throw new FormatException($"Unsupported ghost sample wire version {version}.");

                var time = CheckedUnsignedToLong(reader.ReadVarUInt());
                var x = reader.ReadVarInt();
                var z = reader.ReadVarInt();
                var diameterValue = reader.ReadVarUInt();
                var scoreValue = reader.ReadVarUInt();
                var flags = reader.ReadByte();
                if ((flags & ~1) != 0)
                    throw new FormatException("Ghost sample contains unsupported flags.");
                if (!reader.IsAtEnd)
                    throw new FormatException("Ghost sample contains trailing data.");

                sample = Dequantize(
                    time,
                    x,
                    z,
                    CheckedUnsignedToLong(diameterValue),
                    CheckedUnsignedToLong(scoreValue),
                    (flags & 1) != 0);
                error = null;
                return true;
            }
            catch (Exception exception) when (IsWireDataException(exception))
            {
                error = exception.Message;
                return false;
            }
        }

        private static List<QuantizedSample> QuantizeTimeline(IReadOnlyList<GhostSample> samples)
        {
            var result = new List<QuantizedSample>(samples.Count);
            for (var i = 0; i < samples.Count; i++)
            {
                var quantized = Quantize(samples[i]);
                if (result.Count > 0 && result[result.Count - 1].TimeMilliseconds == quantized.TimeMilliseconds)
                    result[result.Count - 1] = quantized;
                else
                    result.Add(quantized);
            }
            return result;
        }

        private static QuantizedSample Quantize(GhostSample sample)
        {
            GhostRecordingValidation.ValidateSample(
                sample.TimeSeconds,
                sample.X,
                sample.Z,
                sample.Diameter,
                sample.Score);

            var time = CheckedRoundToInt((double)sample.TimeSeconds * TimeUnitsPerSecond);
            var x = CheckedRoundToInt((double)sample.X * PositionUnitsPerMetre);
            var z = CheckedRoundToInt((double)sample.Z * PositionUnitsPerMetre);
            var diameter = Math.Max(1, CheckedRoundToInt((double)sample.Diameter * PositionUnitsPerMetre));
            return new QuantizedSample(time, x, z, diameter, sample.Score, sample.Turbo);
        }

        private static GhostSample Dequantize(
            long time,
            long x,
            long z,
            long diameter,
            long score,
            bool turbo)
        {
            if (time < 0 || time > int.MaxValue ||
                x < int.MinValue || x > int.MaxValue ||
                z < int.MinValue || z > int.MaxValue ||
                diameter <= 0 || diameter > int.MaxValue ||
                score < 0 || score > int.MaxValue)
            {
                throw new FormatException("Ghost sample fixed-point values are outside supported bounds.");
            }

            return new GhostSample(
                (float)time / TimeUnitsPerSecond,
                (float)x / PositionUnitsPerMetre,
                (float)z / PositionUnitsPerMetre,
                (float)diameter / PositionUnitsPerMetre,
                (int)score,
                turbo);
        }

        private static string BuildRecordingPayload(IReadOnlyList<QuantizedSample> samples)
        {
            var writer = new WireWriter(Math.Max(32, samples.Count * 8));
            writer.WriteByte(WireVersion);
            writer.WriteVarUInt((ulong)samples.Count);

            long priorTime = 0;
            long priorX = 0;
            long priorZ = 0;
            long priorDiameter = 0;
            long priorScore = 0;
            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                writer.WriteVarUInt((ulong)(sample.TimeMilliseconds - priorTime));
                writer.WriteVarInt(sample.X - priorX);
                writer.WriteVarInt(sample.Z - priorZ);
                writer.WriteVarInt(sample.Diameter - priorDiameter);
                writer.WriteVarInt(sample.Score - priorScore);
                writer.WriteByte(sample.Turbo ? (byte)1 : (byte)0);

                priorTime = sample.TimeMilliseconds;
                priorX = sample.X;
                priorZ = sample.Z;
                priorDiameter = sample.Diameter;
                priorScore = sample.Score;
            }

            return RecordingPrefix + Convert.ToBase64String(WithChecksum(writer.ToArray()));
        }

        private static List<QuantizedSample> SelectEvenly(
            IReadOnlyList<QuantizedSample> source,
            int targetCount)
        {
            if (targetCount <= 0 || targetCount > source.Count)
                throw new ArgumentOutOfRangeException(nameof(targetCount));
            if (targetCount == source.Count) return new List<QuantizedSample>(source);
            if (targetCount == 1) return new List<QuantizedSample> { source[source.Count - 1] };

            var result = new List<QuantizedSample>(targetCount);
            for (var i = 0; i < targetCount; i++)
            {
                var index = (int)((long)i * (source.Count - 1) / (targetCount - 1));
                result.Add(source[index]);
            }
            return result;
        }

        private static bool TryReadPayload(
            string payload,
            string expectedPrefix,
            string expectedSuffix,
            int maximumUtf8Bytes,
            out byte[] bytes,
            out int bodyLength,
            out string error)
        {
            bytes = null;
            bodyLength = 0;
            if (string.IsNullOrEmpty(payload))
            {
                error = "Ghost payload is empty.";
                return false;
            }
            if (Encoding.UTF8.GetByteCount(payload) > maximumUtf8Bytes)
            {
                error = "Ghost payload exceeds its UTF-8 byte limit.";
                return false;
            }
            if (!payload.StartsWith(expectedPrefix, StringComparison.Ordinal))
            {
                error = "Ghost payload has an unsupported version marker.";
                return false;
            }
            if (!string.IsNullOrEmpty(expectedSuffix) &&
                !payload.EndsWith(expectedSuffix, StringComparison.Ordinal))
            {
                error = "Ghost payload has an invalid JSON envelope.";
                return false;
            }

            try
            {
                var encodedLength = payload.Length - expectedPrefix.Length - expectedSuffix.Length;
                if (encodedLength <= 0)
                {
                    error = "Ghost payload body is empty.";
                    return false;
                }
                bytes = Convert.FromBase64String(payload.Substring(expectedPrefix.Length, encodedLength));
            }
            catch (FormatException)
            {
                error = "Ghost payload is not valid Base64.";
                return false;
            }

            if (bytes.Length <= ChecksumByteCount)
            {
                error = "Ghost payload body is truncated.";
                return false;
            }

            bodyLength = bytes.Length - ChecksumByteCount;
            var expectedChecksum = ReadUInt32LittleEndian(bytes, bodyLength);
            var actualChecksum = ComputeCrc32(bytes, bodyLength);
            if (actualChecksum != expectedChecksum)
            {
                error = "Ghost payload checksum is invalid.";
                return false;
            }

            error = null;
            return true;
        }

        private static byte[] WithChecksum(byte[] body)
        {
            var checksum = ComputeCrc32(body, body.Length);
            var result = new byte[body.Length + ChecksumByteCount];
            Buffer.BlockCopy(body, 0, result, 0, body.Length);
            result[body.Length] = (byte)checksum;
            result[body.Length + 1] = (byte)(checksum >> 8);
            result[body.Length + 2] = (byte)(checksum >> 16);
            result[body.Length + 3] = (byte)(checksum >> 24);
            return result;
        }

        private static uint ReadUInt32LittleEndian(byte[] bytes, int offset)
        {
            return (uint)(bytes[offset] |
                          bytes[offset + 1] << 8 |
                          bytes[offset + 2] << 16 |
                          bytes[offset + 3] << 24);
        }

        private static uint ComputeCrc32(byte[] bytes, int length)
        {
            var crc = uint.MaxValue;
            for (var i = 0; i < length; i++)
            {
                crc ^= bytes[i];
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
            }
            return ~crc;
        }

        private static int CheckedRoundToInt(double value)
        {
            var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
            if (rounded < int.MinValue || rounded > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(value));
            return (int)rounded;
        }

        private static long CheckedUnsignedToLong(ulong value)
        {
            if (value > long.MaxValue)
                throw new FormatException("Ghost payload integer overflow.");
            return (long)value;
        }

        private static long CheckedAdd(long left, long right)
        {
            try
            {
                return checked(left + right);
            }
            catch (OverflowException)
            {
                throw new FormatException("Ghost payload integer overflow.");
            }
        }

        private static bool IsWireDataException(Exception exception)
        {
            return exception is FormatException ||
                   exception is ArgumentException ||
                   exception is OverflowException ||
                   exception is IndexOutOfRangeException;
        }

        private readonly struct QuantizedSample
        {
            public QuantizedSample(int timeMilliseconds, int x, int z, int diameter, int score, bool turbo)
            {
                TimeMilliseconds = timeMilliseconds;
                X = x;
                Z = z;
                Diameter = diameter;
                Score = score;
                Turbo = turbo;
            }

            public int TimeMilliseconds { get; }
            public int X { get; }
            public int Z { get; }
            public int Diameter { get; }
            public int Score { get; }
            public bool Turbo { get; }
        }

        private sealed class WireWriter
        {
            private readonly List<byte> bytes;

            public WireWriter(int capacity)
            {
                bytes = new List<byte>(capacity);
            }

            public void WriteByte(byte value) => bytes.Add(value);

            public void WriteVarUInt(ulong value)
            {
                while (value >= 0x80)
                {
                    bytes.Add((byte)(value | 0x80));
                    value >>= 7;
                }
                bytes.Add((byte)value);
            }

            public void WriteVarInt(long value)
            {
                var zigZag = unchecked(((ulong)value << 1) ^ (ulong)(value >> 63));
                WriteVarUInt(zigZag);
            }

            public byte[] ToArray() => bytes.ToArray();
        }

        private sealed class WireReader
        {
            private readonly byte[] bytes;
            private readonly int length;
            private int offset;

            public WireReader(byte[] bytes, int length)
            {
                this.bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
                if (length < 0 || length > bytes.Length) throw new ArgumentOutOfRangeException(nameof(length));
                this.length = length;
            }

            public bool IsAtEnd => offset == length;

            public byte ReadByte()
            {
                if (offset >= length) throw new FormatException("Ghost payload body is truncated.");
                return bytes[offset++];
            }

            public ulong ReadVarUInt()
            {
                ulong result = 0;
                for (var index = 0; index < 10; index++)
                {
                    var value = ReadByte();
                    if (index == 9 && (value & 0xfe) != 0)
                        throw new FormatException("Ghost payload varint is too large.");
                    result |= (ulong)(value & 0x7f) << (index * 7);
                    if ((value & 0x80) == 0) return result;
                }
                throw new FormatException("Ghost payload varint is too long.");
            }

            public long ReadVarInt()
            {
                var value = ReadVarUInt();
                return unchecked((long)(value >> 1) ^ -((long)value & 1));
            }
        }
    }
}
