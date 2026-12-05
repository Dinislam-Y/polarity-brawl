using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using PolarityBrawl.Core.GhostBattle;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class GhostRecordingEditModeTests
    {
        [Test]
        public void FullCodecIsDeterministicVersionedAndRoundTripsEveryChannel()
        {
            var recording = new GhostRecording(new[]
            {
                new GhostSample(0f, -4.1254f, 8.2514f, 1.5f, 0, false),
                new GhostSample(0.125f, -3.5f, 9f, 1.75f, 12, true),
                new GhostSample(1.25f, 7.125f, -2.375f, 3.25f, 91, false)
            });

            var first = GhostRecordingCodec.Serialize(recording);
            var second = GhostRecordingCodec.Serialize(recording);

            Assert.That(first.Payload, Does.StartWith(GhostRecordingCodec.RecordingPrefix));
            Assert.That(first.Payload, Is.EqualTo(second.Payload));
            Assert.That(first.WasDegraded, Is.False);
            Assert.That(first.Utf8ByteCount, Is.LessThan(GhostRecordingLimits.MaximumUtf8PayloadBytes));

            var decoded = GhostRecordingCodec.Deserialize(first.Payload);
            Assert.That(decoded.Version, Is.EqualTo(GhostRecording.CurrentVersion));
            Assert.That(decoded.SampleCount, Is.EqualTo(recording.SampleCount));
            for (var i = 0; i < decoded.SampleCount; i++)
            {
                Assert.That(decoded.Samples[i].TimeSeconds,
                    Is.EqualTo(recording.Samples[i].TimeSeconds).Within(0.001f));
                Assert.That(decoded.Samples[i].X,
                    Is.EqualTo(recording.Samples[i].X).Within(0.001f));
                Assert.That(decoded.Samples[i].Z,
                    Is.EqualTo(recording.Samples[i].Z).Within(0.001f));
                Assert.That(decoded.Samples[i].Diameter,
                    Is.EqualTo(recording.Samples[i].Diameter).Within(0.001f));
                Assert.That(decoded.Samples[i].Score, Is.EqualTo(recording.Samples[i].Score));
                Assert.That(decoded.Samples[i].Turbo, Is.EqualTo(recording.Samples[i].Turbo));
            }
        }

        [Test]
        public void TransactionCodecIsCompactAndCanUseAuthoritativeSdkTime()
        {
            var source = new GhostSample(14.2f, -51.25f, 26.75f, 7.125f, 4200, true);

            var payload = GhostRecordingCodec.SerializeSample(source);

            Assert.That(payload, Does.StartWith(GhostRecordingCodec.SamplePrefix));
            Assert.That(Encoding.UTF8.GetByteCount(payload),
                Is.LessThan(GhostRecordingCodec.MaximumSampleUtf8PayloadBytes));
            Assert.That(GhostRecordingCodec.SerializeSample(source), Is.EqualTo(payload));
            Assert.That(GhostRecordingCodec.TryDeserializeSample(payload, out var decoded), Is.True);
            Assert.That(decoded.TimeSeconds, Is.EqualTo(source.TimeSeconds).Within(0.001f));
            Assert.That(decoded.X, Is.EqualTo(source.X).Within(0.001f));
            Assert.That(decoded.Z, Is.EqualTo(source.Z).Within(0.001f));
            Assert.That(decoded.Diameter, Is.EqualTo(source.Diameter).Within(0.001f));
            Assert.That(decoded.Score, Is.EqualTo(source.Score));
            Assert.That(decoded.Turbo, Is.True);

            Assert.That(GhostRecordingCodec.TryDeserializeSample(payload, 2.75f, out var sdkTimed), Is.True);
            Assert.That(sdkTimed.TimeSeconds, Is.EqualTo(2.75f));
            Assert.That(sdkTimed.X, Is.EqualTo(decoded.X));
        }

        [Test]
        public void NinetySecondTenHertzTimelineKeepsLargeBudgetMargin()
        {
            var samples = new List<GhostSample>(901);
            var transactionBytes = 0;
            for (var index = 0; index <= 900; index++)
            {
                var time = index / 10f;
                var sample = new GhostSample(
                    time,
                    (float)Math.Sin(time) * 45f,
                    (float)Math.Cos(time) * 45f,
                    1.5f + index * 0.0025f,
                    index * 7,
                    index % 37 < 8);
                samples.Add(sample);
                transactionBytes += Encoding.UTF8.GetByteCount(GhostRecordingCodec.SerializeSample(sample));
            }

            var result = GhostRecordingCodec.Serialize(new GhostRecording(samples));

            Assert.That(result.WasDegraded, Is.False);
            Assert.That(result.Utf8ByteCount, Is.LessThan(32 * 1024));
            Assert.That(transactionBytes, Is.LessThan(100 * 1024));
        }

        [Test]
        public void OversizedTimelineIsDeterministicallyDegradedToRequestedBudget()
        {
            var samples = new List<GhostSample>(5000);
            for (var index = 0; index < 5000; index++)
            {
                var direction = index % 2 == 0 ? 1f : -1f;
                samples.Add(new GhostSample(
                    index * 0.01f,
                    direction * 99999f,
                    -direction * 99998f,
                    2f + index % 100,
                    index * 101,
                    index % 2 == 0));
            }

            var recording = new GhostRecording(samples);
            var first = GhostRecordingCodec.Serialize(recording, 1024);
            var second = GhostRecordingCodec.Serialize(recording, 1024);

            Assert.That(first.Utf8ByteCount, Is.LessThanOrEqualTo(1024));
            Assert.That(first.WasDegraded, Is.True);
            Assert.That(first.SerializedSampleCount, Is.LessThan(first.SourceSampleCount));
            Assert.That(first.Payload, Is.EqualTo(second.Payload));

            var decoded = GhostRecordingCodec.Deserialize(first.Payload);
            Assert.That(decoded.Samples[0].TimeSeconds,
                Is.EqualTo(recording.Samples[0].TimeSeconds).Within(0.001f));
            Assert.That(decoded.Samples[decoded.SampleCount - 1].TimeSeconds,
                Is.EqualTo(recording.Samples[recording.SampleCount - 1].TimeSeconds).Within(0.001f));
            Assert.That(decoded.FinalScore, Is.EqualTo(recording.FinalScore));
        }

        [Test]
        public void DeserializerRejectsCorruptionWrongMarkerAndUtf8Overflow()
        {
            var valid = GhostRecordingCodec.Serialize(new GhostRecording(new[]
            {
                new GhostSample(0f, 0f, 0f, 1.5f, 0, false),
                new GhostSample(0.1f, 1f, 2f, 1.6f, 1, true)
            })).Payload;
            var corrupt = valid.Substring(0, valid.Length - 2) +
                          (valid[valid.Length - 2] == 'A' ? "B" : "A") +
                          valid[valid.Length - 1];

            Assert.That(GhostRecordingCodec.TryDeserialize(corrupt, out _), Is.False);
            Assert.That(GhostRecordingCodec.TryDeserialize("PBGR2:" + valid, out _), Is.False);

            var oversized = GhostRecordingCodec.RecordingPrefix +
                            new string('A', GhostRecordingLimits.MaximumUtf8PayloadBytes);
            Assert.That(GhostRecordingCodec.TryDeserialize(oversized, out _), Is.False);
        }

        [Test]
        public void SamplerUsesFixedCadenceAndPreservesTheFinalSnapshot()
        {
            var sampler = new GhostRecordingSampler(10, 32);
            sampler.Capture(0f, 0f, 0f, 1f, 0, false);
            sampler.Capture(0.26f, 2.6f, -5.2f, 2.3f, 10, true);

            var recording = sampler.Complete();

            Assert.That(recording.SampleCount, Is.EqualTo(4));
            Assert.That(recording.Samples[0].TimeSeconds, Is.EqualTo(0f));
            Assert.That(recording.Samples[1].TimeSeconds, Is.EqualTo(0.1f));
            Assert.That(recording.Samples[1].X, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(recording.Samples[2].TimeSeconds, Is.EqualTo(0.2f));
            Assert.That(recording.Samples[2].X, Is.EqualTo(2f).Within(0.0001f));
            Assert.That(recording.Samples[2].Score, Is.Zero);
            Assert.That(recording.Samples[2].Turbo, Is.False);
            Assert.That(recording.Samples[3].TimeSeconds, Is.EqualTo(0.26f));
            Assert.That(recording.Samples[3].Score, Is.EqualTo(10));
            Assert.That(recording.Samples[3].Turbo, Is.True);
        }

        [Test]
        public void ReplaySetInterpolatesMultipleTracksAndStepsDiscreteState()
        {
            var alpha = new GhostReplayTrack("alpha", new GhostRecording(new[]
            {
                new GhostSample(0f, 0f, 0f, 2f, 3, false),
                new GhostSample(1f, 10f, -4f, 4f, 9, true)
            }));
            var beta = new GhostReplayTrack("beta", new GhostRecording(new[]
            {
                new GhostSample(0f, -10f, 8f, 3f, 5, true),
                new GhostSample(2f, 10f, 4f, 5f, 15, false)
            }));
            var replaySet = new GhostReplaySet(new[] { alpha, beta });
            var frames = new List<GhostReplayTrackFrame>();

            replaySet.EvaluateAll(0.5f, frames);

            Assert.That(frames, Has.Count.EqualTo(2));
            Assert.That(frames[0].TrackId, Is.EqualTo("alpha"));
            Assert.That(frames[0].Frame.X, Is.EqualTo(5f).Within(0.0001f));
            Assert.That(frames[0].Frame.Z, Is.EqualTo(-2f).Within(0.0001f));
            Assert.That(frames[0].Frame.Diameter, Is.EqualTo(3f).Within(0.0001f));
            Assert.That(frames[0].Frame.Score, Is.EqualTo(3));
            Assert.That(frames[0].Frame.Turbo, Is.False);
            Assert.That(frames[1].Frame.X, Is.EqualTo(-5f).Within(0.0001f));
            Assert.That(frames[1].Frame.Turbo, Is.True);

            Assert.That(replaySet.TryEvaluate("alpha", 1f, out var finished), Is.True);
            Assert.That(finished.Score, Is.EqualTo(9));
            Assert.That(finished.Turbo, Is.True);
            Assert.That(finished.IsFinished, Is.True);
            Assert.That(replaySet.TryEvaluate("missing", 1f, out _), Is.False);
        }
    }
}
