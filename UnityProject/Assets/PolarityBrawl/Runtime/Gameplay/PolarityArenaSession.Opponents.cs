using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.GhostBattle;
using Unity.Profiling;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Capture-source receipt. Identity fields make an in-flight capture attributable across a
    /// local defeat: RunValue = the owning MatchRunId (0 without a run), ParticipantSlot = 0 for
    /// the local player, LifeId = the domain life that owned the capture when it started.
    /// </summary>
    public readonly struct ArenaCaptureSource
    {
        public readonly string Id;
        public readonly int ParticipantSlot;
        public readonly string LifeId;
        public readonly long RunValue;
        public readonly Vector3 Position;
        public readonly float Diameter;
        public readonly bool Boost;
        public readonly bool Active;
        public bool IsLocal => ParticipantSlot == 0;
        public ArenaCaptureSource(string id, Vector3 position, float diameter, bool boost,
            bool active = true)
            : this(id, -1, null, 0, position, diameter, boost, active) { }
        public ArenaCaptureSource(string id, int participantSlot, string lifeId, long runValue,
            Vector3 position, float diameter, bool boost, bool active)
        {
            Id = id; ParticipantSlot = participantSlot; LifeId = lifeId; RunValue = runValue;
            Position = position; Diameter = diameter; Boost = boost; Active = active;
        }
        public float Radius => Active ? ApertureVisualContract.OuterRadius * Diameter / GrowthCurve.BaseDiameter : 0;
        /// <summary>
        /// Ownership continuation rule: a local capture resumes under the same run's new life
        /// (RunValue + IsLocal), an opponent capture only under the same actor id (its life id).
        /// </summary>
        public static bool Resumes(in ArenaCaptureSource source, in ArenaCaptureSource owner)
        {
            if (source.IsLocal != owner.IsLocal) return false;
            if (source.IsLocal) return source.RunValue == owner.RunValue;
            return source.Id == owner.Id;
        }
        /// <summary>Same receipt without capture power — used when no live source resumes it.</summary>
        public ArenaCaptureSource Suspended()
            => new ArenaCaptureSource(Id, ParticipantSlot, LifeId, RunValue, Position, Diameter, false, false);
    }

    public sealed partial class PolarityArenaSession
    {
        private readonly List<ArenaCaptureSource> captureSources = new List<ArenaCaptureSource>(30);
        private readonly Dictionary<RuntimeCollectibleBody, ArenaCaptureSource> captureOwners = new Dictionary<RuntimeCollectibleBody, ArenaCaptureSource>();
        private readonly Dictionary<RuntimeCollectibleBody, int> capturedGenerations = new Dictionary<RuntimeCollectibleBody, int>();
        private readonly List<RuntimeCollectibleBody> allCaptureCandidates = new List<RuntimeCollectibleBody>(512);
        private readonly HashSet<SpatialCell> captureCandidateCells = new();
        private readonly HashSet<RuntimeCollectibleBody> uniqueCaptureCandidates = new HashSet<RuntimeCollectibleBody>();
        private readonly List<ApertureContactModifier.ColliderCircle> opponentContactCircles = new List<ApertureContactModifier.ColliderCircle>();

        public bool HasOpponentCaptures(string id)
        {
            foreach (var entry in captureOwners)
                if (entry.Value.Id == id && entry.Key != null && entry.Key.State != CaptureLifecycleState.Pooled) return true;
            return false;
        }

        public bool IsArenaPosition(Vector2 position) => boundary != null && boundary.Contains(new Float2(position.x, position.y), .1f);
        public Vector3 ClampOpponentPosition(Vector3 position, float diameter)
        {
            var point = boundary.Clamp(new Float2(position.x, position.z), diameter * .5f + .08f);
            return new Vector3(point.X, apertureBody.position.y, point.Y);
        }

        public Vector3 BotSpawn(int slot, float diameter)
        {
            // Spread slots over the authored population without generating a second arena layout.
            for (var n = 0; n < collectibleBodies.Count; n++)
            {
                var body = collectibleBodies[(slot * 127 + n) % collectibleBodies.Count];
                if (body == null || !body.gameObject.activeSelf || body.IsTransportCarried ||
                    !body.IsCaptureEligible(diameter * ApertureVisualContract.OuterRadius * 2 / GrowthCurve.BaseDiameter)) continue;
                var position = body.Body.position;
                position.x += 2f + (slot % 3); position.z += 2f;
                var candidate = ClampOpponentPosition(position, diameter);
                if ((candidate - apertureBody.position).sqrMagnitude >= 64f) return candidate;
            }
            var angle = slot * 2.399963f;
            return ClampOpponentPosition(apertureBody.position + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (10 + slot), diameter);
        }

        public RuntimeCollectibleBody FindBotTarget(Vector3 position, float diameter, RuntimeCollectibleBody excluded = null)
        {
            RuntimeCollectibleBody best = null;
            var bestDistance = float.MaxValue;
            var opening = diameter * ApertureVisualContract.OuterRadius * 2 / GrowthCurve.BaseDiameter;
            // Most food searches are local. Reuse the authoritative grounded-body index;
            // fall back to the full population when no eligible nearby target exists.
            const float nearbyRadius = 8f;
            var minimumX = Mathf.FloorToInt((position.x - nearbyRadius) / CollectibleSpatialCellSize);
            var maximumX = Mathf.FloorToInt((position.x + nearbyRadius) / CollectibleSpatialCellSize);
            var minimumZ = Mathf.FloorToInt((position.z - nearbyRadius) / CollectibleSpatialCellSize);
            var maximumZ = Mathf.FloorToInt((position.z + nearbyRadius) / CollectibleSpatialCellSize);
            bestDistance = nearbyRadius * nearbyRadius;
            for (var x = minimumX; x <= maximumX; x++)
            for (var z = minimumZ; z <= maximumZ; z++)
            {
                if (!groundedBodiesByCell.TryGetValue(new SpatialCell(x, z), out var bodies)) continue;
                foreach (var body in bodies)
                {
                    if (body == null || body == excluded || !body.gameObject.activeSelf || body.IsTransportCarried ||
                        body.IsRevealInProgress || body.State != CaptureLifecycleState.Grounded) continue;
                    var delta = body.Body.position - position; delta.y = 0;
                    if (delta.sqrMagnitude >= bestDistance || !body.IsCaptureEligible(opening)) continue;
                    best = body; bestDistance = delta.sqrMagnitude;
                }
            }
            if (best != null) return best;
            bestDistance = float.MaxValue;
            foreach (var body in collectibleBodies)
            {
                if (body == null || body == excluded || !body.gameObject.activeSelf || body.IsTransportCarried || body.IsRevealInProgress ||
                    body.State != CaptureLifecycleState.Grounded) continue;
                var delta = body.Body.position - position; delta.y = 0;
                if (delta.sqrMagnitude >= bestDistance || !body.IsCaptureEligible(opening)) continue;
                best = body; bestDistance = delta.sqrMagnitude;
            }
            return best;
        }

        private void CollectSharedCaptureCandidates(Vector3 localPosition)
        {
            captureSources.Clear();
            var snapshot = ghostBattleFlow != null ? ghostBattleFlow.MatchSnapshot : default;
            captureSources.Add(new ArenaCaptureSource(snapshot.LocalLifeId, 0, snapshot.LocalLifeId,
                snapshot.RunId.Value, localPosition, visualDiameter, BoostActive, !localPlayerDowned));
            ghostBattleFlow?.CopyArenaApertures(captureSources);
            allCaptureCandidates.Clear();
            uniqueCaptureCandidates.Clear();
            captureCandidateCells.Clear();
            opponentContactCircles.Clear();
            foreach (var source in captureSources)
            {
                CollectLifecycleCandidates(source.Position, source.Radius, source.IsLocal, captureCandidateCells);
                foreach (var body in lifecycleCandidateScratch)
                    if (uniqueCaptureCandidates.Add(body)) allCaptureCandidates.Add(body);
            }
            lifecycleCandidateScratch.Clear();
            lifecycleCandidateScratch.AddRange(allCaptureCandidates);
        }

        private static readonly ProfilerMarker SourceAssignMarker = new("PB.Capture.SourceAssign");

        private ArenaCaptureSource CaptureSourceFor(RuntimeCollectibleBody body)
        {
            using var sample = SourceAssignMarker.Auto();
            if (body.State != CaptureLifecycleState.Grounded && captureOwners.TryGetValue(body, out var previous))
            {
                foreach (var source in captureSources)
                    if (ArenaCaptureSource.Resumes(source, previous)) { captureOwners[body] = source; return source; }
                return previous.Suspended();
            }
            captureOwners.Remove(body);
            // Body pose and capture envelope cannot change inside this loop;
            // read them once instead of ~30 native/property calls per source.
            var bodyPosition = body.Body.position;
            var broadphaseRadius = body.CaptureBroadphaseRadius;
            foreach (var source in captureSources)
            {
                var delta = bodyPosition - source.Position; delta.y = 0;
                var radius = source.Radius + broadphaseRadius;
                if (delta.sqrMagnitude > radius * radius || !body.IsCaptureEligible(source.Radius * 2)) continue;
                // A living actor that resists this participant must not reserve the object away from another eligible one.
                if (livingTrafficCoordinator != null && livingTrafficCoordinator.TryGetAgent(body, out var agent) &&
                    !agent.CanBeginCapture(source.Boost)) continue;
                return source;
            }
            return captureSources[0];
        }

        private void AddOpponentContactCircle(RuntimeCollectibleBody body, ArenaCaptureSource source)
        {
            if (source.IsLocal) return;
            for (var i = 0; i < body.CachedColliderCount; i++)
                opponentContactCircles.Add(new ApertureContactModifier.ColliderCircle(
                    body.CachedColliderAt(i).GetInstanceID(), source.Position, source.Radius));
        }
    }
}
