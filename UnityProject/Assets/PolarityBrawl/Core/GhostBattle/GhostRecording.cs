using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PolarityBrawl.Core.GhostBattle
{
    /// <summary>
    /// Shared safety limits for untrusted ghost data received from a platform session.
    /// They are deliberately wider than the production arena and match duration.
    /// </summary>
    public static class GhostRecordingLimits
    {
        public const int MaximumUtf8PayloadBytes = 200 * 1024;
        public const int MaximumDecodedSamples = 100000;
        public const float MaximumDurationSeconds = 60f * 60f;
        public const float MaximumAbsolutePositionMetres = 100000f;
        public const float MaximumDiameterMetres = 10000f;
    }

    /// <summary>
    /// One immutable snapshot of a player's state on the XZ gameplay plane.
    /// </summary>
    public readonly struct GhostSample : IEquatable<GhostSample>
    {
        public float TimeSeconds { get; }
        public float X { get; }
        public float Z { get; }
        public float Diameter { get; }
        public int Score { get; }
        public bool Turbo { get; }

        public GhostSample(
            float timeSeconds,
            float x,
            float z,
            float diameter,
            int score,
            bool turbo)
        {
            GhostRecordingValidation.ValidateSample(timeSeconds, x, z, diameter, score);
            TimeSeconds = timeSeconds;
            X = x;
            Z = z;
            Diameter = diameter;
            Score = score;
            Turbo = turbo;
        }

        public GhostSample WithTime(float timeSeconds)
        {
            return new GhostSample(timeSeconds, X, Z, Diameter, Score, Turbo);
        }

        public bool Equals(GhostSample other)
        {
            return TimeSeconds.Equals(other.TimeSeconds) &&
                   X.Equals(other.X) &&
                   Z.Equals(other.Z) &&
                   Diameter.Equals(other.Diameter) &&
                   Score == other.Score &&
                   Turbo == other.Turbo;
        }

        public override bool Equals(object obj) => obj is GhostSample other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hashCode = TimeSeconds.GetHashCode();
                hashCode = (hashCode * 397) ^ X.GetHashCode();
                hashCode = (hashCode * 397) ^ Z.GetHashCode();
                hashCode = (hashCode * 397) ^ Diameter.GetHashCode();
                hashCode = (hashCode * 397) ^ Score;
                hashCode = (hashCode * 397) ^ Turbo.GetHashCode();
                return hashCode;
            }
        }

        public override string ToString()
        {
            return $"t={TimeSeconds:F3} xz=({X:F3},{Z:F3}) d={Diameter:F3} score={Score} turbo={Turbo}";
        }
    }

    /// <summary>
    /// Versioned, immutable timeline. Samples must be strictly ordered by time.
    /// </summary>
    public sealed class GhostRecording
    {
        public const int CurrentVersion = 1;

        private readonly ReadOnlyCollection<GhostSample> samples;

        public GhostRecording(IEnumerable<GhostSample> samples)
            : this(CurrentVersion, samples)
        {
        }

        public GhostRecording(int version, IEnumerable<GhostSample> samples)
        {
            if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
            if (samples == null) throw new ArgumentNullException(nameof(samples));

            var copy = new List<GhostSample>(samples);
            GhostRecordingValidation.ValidateTimeline(copy);
            Version = version;
            this.samples = copy.AsReadOnly();
        }

        public int Version { get; }
        public IReadOnlyList<GhostSample> Samples => samples;
        public int SampleCount => samples.Count;
        public float DurationSeconds => samples[samples.Count - 1].TimeSeconds;
        public int FinalScore => samples[samples.Count - 1].Score;
    }

    /// <summary>
    /// Converts frame-rate snapshots into a fixed-rate timeline. Position and diameter are
    /// linearly resampled; score and turbo remain step values. Memory use is strictly bounded.
    /// </summary>
    public sealed class GhostRecordingSampler
    {
        public const int DefaultSamplesPerSecond = 10;
        public const int DefaultMaximumSamples = 4096;

        private const float TimeEpsilon = 0.00001f;

        private readonly int samplesPerSecond;
        private readonly int maximumSamples;
        private readonly List<GhostSample> samples;

        private bool hasRawSample;
        private GhostSample lastRawSample;
        private long nextGridTick;

        public GhostRecordingSampler(
            int samplesPerSecond = DefaultSamplesPerSecond,
            int maximumSamples = DefaultMaximumSamples)
        {
            if (samplesPerSecond <= 0 || samplesPerSecond > 120)
                throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));
            if (maximumSamples <= 0 || maximumSamples > GhostRecordingLimits.MaximumDecodedSamples)
                throw new ArgumentOutOfRangeException(nameof(maximumSamples));

            this.samplesPerSecond = samplesPerSecond;
            this.maximumSamples = maximumSamples;
            samples = new List<GhostSample>(Math.Min(maximumSamples, 1024));
        }

        public int SamplesPerSecond => samplesPerSecond;
        public int Count => samples.Count;
        public bool WasClampedToSampleLimit { get; private set; }

        public GhostSample GetSample(int index)
        {
            if (index < 0 || index >= samples.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return samples[index];
        }

        public void Capture(
            float timeSeconds,
            float x,
            float z,
            float diameter,
            int score,
            bool turbo)
        {
            Capture(new GhostSample(timeSeconds, x, z, diameter, score, turbo));
        }

        public void Capture(GhostSample current)
        {
            if (!hasRawSample)
            {
                hasRawSample = true;
                lastRawSample = current;
                Append(current);
                nextGridTick = (long)Math.Floor((double)current.TimeSeconds * samplesPerSecond) + 1L;
                return;
            }

            if (current.TimeSeconds < lastRawSample.TimeSeconds)
                throw new ArgumentException("Captured ghost sample time cannot move backwards.", nameof(current));

            if (Math.Abs(current.TimeSeconds - lastRawSample.TimeSeconds) <= TimeEpsilon)
            {
                lastRawSample = current;
                if (samples.Count > 0 &&
                    Math.Abs(samples[samples.Count - 1].TimeSeconds - current.TimeSeconds) <= TimeEpsilon)
                {
                    samples[samples.Count - 1] = current;
                }
                return;
            }

            var previous = lastRawSample;
            var currentTime = (double)current.TimeSeconds;
            while ((double)nextGridTick / samplesPerSecond <= currentTime + TimeEpsilon)
            {
                var gridTime = (float)((double)nextGridTick / samplesPerSecond);
                var alpha = (gridTime - previous.TimeSeconds) /
                            (current.TimeSeconds - previous.TimeSeconds);
                alpha = Math.Max(0f, Math.Min(1f, alpha));

                var useCurrentStepState = gridTime >= current.TimeSeconds - TimeEpsilon;
                Append(new GhostSample(
                    gridTime,
                    Lerp(previous.X, current.X, alpha),
                    Lerp(previous.Z, current.Z, alpha),
                    Lerp(previous.Diameter, current.Diameter, alpha),
                    useCurrentStepState ? current.Score : previous.Score,
                    useCurrentStepState ? current.Turbo : previous.Turbo));
                nextGridTick++;
            }

            lastRawSample = current;
        }

        public GhostRecording Complete()
        {
            if (!hasRawSample)
                throw new InvalidOperationException("Cannot complete an empty ghost recording.");

            if (samples[samples.Count - 1].TimeSeconds < lastRawSample.TimeSeconds - TimeEpsilon)
                Append(lastRawSample);
            else if (Math.Abs(samples[samples.Count - 1].TimeSeconds - lastRawSample.TimeSeconds) <= TimeEpsilon)
                samples[samples.Count - 1] = lastRawSample;

            return new GhostRecording(samples);
        }

        private void Append(GhostSample sample)
        {
            if (samples.Count > 0 && sample.TimeSeconds <= samples[samples.Count - 1].TimeSeconds)
            {
                if (Math.Abs(sample.TimeSeconds - samples[samples.Count - 1].TimeSeconds) <= TimeEpsilon)
                {
                    samples[samples.Count - 1] = sample;
                    return;
                }

                throw new InvalidOperationException("Resampling produced a non-monotonic timeline.");
            }

            if (samples.Count < maximumSamples)
            {
                samples.Add(sample);
                return;
            }

            // Preserve both the bounded memory contract and the newest state. A normal 90 second,
            // 10 Hz match uses only 900 of the default 4096 slots, so this is an emergency path.
            WasClampedToSampleLimit = true;
            samples[samples.Count - 1] = sample;
        }

        private static float Lerp(float from, float to, float alpha)
        {
            return from + (to - from) * alpha;
        }
    }

    internal static class GhostRecordingValidation
    {
        public static void ValidateTimeline(IReadOnlyList<GhostSample> samples)
        {
            if (samples.Count == 0)
                throw new ArgumentException("A ghost recording must contain at least one sample.", nameof(samples));
            if (samples.Count > GhostRecordingLimits.MaximumDecodedSamples)
                throw new ArgumentException("Ghost recording exceeds the decoded sample safety limit.", nameof(samples));

            var priorTime = -1f;
            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                ValidateSample(sample.TimeSeconds, sample.X, sample.Z, sample.Diameter, sample.Score);
                if (i > 0 && sample.TimeSeconds <= priorTime)
                    throw new ArgumentException("Ghost recording sample times must be strictly increasing.", nameof(samples));
                priorTime = sample.TimeSeconds;
            }
        }

        public static void ValidateSample(float timeSeconds, float x, float z, float diameter, int score)
        {
            if (!float.IsFinite(timeSeconds) || timeSeconds < 0f ||
                timeSeconds > GhostRecordingLimits.MaximumDurationSeconds)
                throw new ArgumentOutOfRangeException(nameof(timeSeconds));
            if (!float.IsFinite(x) || Math.Abs(x) > GhostRecordingLimits.MaximumAbsolutePositionMetres)
                throw new ArgumentOutOfRangeException(nameof(x));
            if (!float.IsFinite(z) || Math.Abs(z) > GhostRecordingLimits.MaximumAbsolutePositionMetres)
                throw new ArgumentOutOfRangeException(nameof(z));
            if (!float.IsFinite(diameter) || diameter <= 0f ||
                diameter > GhostRecordingLimits.MaximumDiameterMetres)
                throw new ArgumentOutOfRangeException(nameof(diameter));
            if (score < 0) throw new ArgumentOutOfRangeException(nameof(score));
        }
    }
}
