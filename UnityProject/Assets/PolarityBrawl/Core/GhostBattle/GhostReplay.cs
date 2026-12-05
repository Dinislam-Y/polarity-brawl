using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace PolarityBrawl.Core.GhostBattle
{
    public readonly struct GhostReplayFrame
    {
        public GhostReplayFrame(
            float playbackTimeSeconds,
            float x,
            float z,
            float diameter,
            int score,
            bool turbo,
            bool isFinished)
        {
            PlaybackTimeSeconds = playbackTimeSeconds;
            X = x;
            Z = z;
            Diameter = diameter;
            Score = score;
            Turbo = turbo;
            IsFinished = isFinished;
        }

        public float PlaybackTimeSeconds { get; }
        public float X { get; }
        public float Z { get; }
        public float Diameter { get; }
        public int Score { get; }
        public bool Turbo { get; }
        public bool IsFinished { get; }
    }

    /// <summary>
    /// Allocation-free interpolation query for one immutable ghost timeline.
    /// Continuous values interpolate linearly; score and turbo change on their sample boundary.
    /// </summary>
    public sealed class GhostReplayTrack
    {
        private readonly IReadOnlyList<GhostSample> samples;

        public GhostReplayTrack(string id, GhostRecording recording)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Ghost track id is required.", nameof(id));
            Recording = recording ?? throw new ArgumentNullException(nameof(recording));
            Id = id;
            samples = recording.Samples;
        }

        public string Id { get; }
        public GhostRecording Recording { get; }
        public float DurationSeconds => Recording.DurationSeconds;

        public GhostReplayFrame Evaluate(float playbackTimeSeconds)
        {
            if (!float.IsFinite(playbackTimeSeconds))
                throw new ArgumentOutOfRangeException(nameof(playbackTimeSeconds));

            var first = samples[0];
            if (playbackTimeSeconds <= first.TimeSeconds)
                return FromSample(first, playbackTimeSeconds, false);

            var last = samples[samples.Count - 1];
            if (playbackTimeSeconds >= last.TimeSeconds)
                return FromSample(last, playbackTimeSeconds, true);

            var lower = 0;
            var upper = samples.Count - 1;
            while (upper - lower > 1)
            {
                var middle = lower + (upper - lower) / 2;
                if (samples[middle].TimeSeconds <= playbackTimeSeconds)
                    lower = middle;
                else
                    upper = middle;
            }

            var from = samples[lower];
            var to = samples[upper];
            var alpha = (playbackTimeSeconds - from.TimeSeconds) /
                        (to.TimeSeconds - from.TimeSeconds);
            return new GhostReplayFrame(
                playbackTimeSeconds,
                Lerp(from.X, to.X, alpha),
                Lerp(from.Z, to.Z, alpha),
                Lerp(from.Diameter, to.Diameter, alpha),
                from.Score,
                from.Turbo,
                false);
        }

        private static GhostReplayFrame FromSample(
            GhostSample sample,
            float playbackTimeSeconds,
            bool isFinished)
        {
            return new GhostReplayFrame(
                playbackTimeSeconds,
                sample.X,
                sample.Z,
                sample.Diameter,
                sample.Score,
                sample.Turbo,
                isFinished);
        }

        private static float Lerp(float from, float to, float alpha)
        {
            return from + (to - from) * alpha;
        }
    }

    public readonly struct GhostReplayTrackFrame
    {
        public GhostReplayTrackFrame(string trackId, GhostReplayFrame frame)
        {
            TrackId = trackId ?? throw new ArgumentNullException(nameof(trackId));
            Frame = frame;
        }

        public string TrackId { get; }
        public GhostReplayFrame Frame { get; }
    }

    /// <summary>
    /// Stable insertion-ordered collection used to replay any number of opponents at one match time.
    /// </summary>
    public sealed class GhostReplaySet
    {
        private readonly ReadOnlyCollection<GhostReplayTrack> tracks;
        private readonly Dictionary<string, GhostReplayTrack> tracksById;

        public GhostReplaySet(IEnumerable<GhostReplayTrack> tracks)
        {
            if (tracks == null) throw new ArgumentNullException(nameof(tracks));

            var copy = new List<GhostReplayTrack>();
            tracksById = new Dictionary<string, GhostReplayTrack>(StringComparer.Ordinal);
            foreach (var track in tracks)
            {
                if (track == null) throw new ArgumentException("Ghost replay set cannot contain a null track.", nameof(tracks));
                if (tracksById.ContainsKey(track.Id))
                    throw new ArgumentException($"Duplicate ghost track id '{track.Id}'.", nameof(tracks));
                tracksById.Add(track.Id, track);
                copy.Add(track);
            }

            this.tracks = copy.AsReadOnly();
        }

        public IReadOnlyList<GhostReplayTrack> Tracks => tracks;
        public int Count => tracks.Count;

        public bool TryEvaluate(
            string trackId,
            float playbackTimeSeconds,
            out GhostReplayFrame frame)
        {
            if (trackId != null && tracksById.TryGetValue(trackId, out var track))
            {
                frame = track.Evaluate(playbackTimeSeconds);
                return true;
            }

            frame = default;
            return false;
        }

        /// <summary>
        /// Clears and reuses the caller-owned list, avoiding a per-frame result allocation.
        /// </summary>
        public int EvaluateAll(
            float playbackTimeSeconds,
            IList<GhostReplayTrackFrame> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            for (var i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];
                destination.Add(new GhostReplayTrackFrame(track.Id, track.Evaluate(playbackTimeSeconds)));
            }
            return tracks.Count;
        }
    }
}
