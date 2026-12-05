using System;
using System.Collections.Generic;

namespace PolarityBrawl.Core
{
    public enum CaptureLifecycleState
    {
        Grounded = 0,
        RimContact = 1,
        Falling = 2,
        CaptureCommitted = 3,
        Pooled = 4
    }

    public enum CapturePolicy
    {
        PhysicalAperture = 0,
        RetainAtCurb = 1,
        NeverCapture = 2
    }

    public readonly struct Float2 : IEquatable<Float2>
    {
        public float X { get; }
        public float Y { get; }

        public Float2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public float SqrMagnitude => X * X + Y * Y;
        public float Magnitude => (float)Math.Sqrt(SqrMagnitude);

        public bool Equals(Float2 other) => Math.Abs(X - other.X) <= 0.000001f && Math.Abs(Y - other.Y) <= 0.000001f;
        public override bool Equals(object obj) => obj is Float2 other && Equals(other);
        public override int GetHashCode() => (X.GetHashCode() * 397) ^ Y.GetHashCode();
        public override string ToString() => $"({X:F3},{Y:F3})";

        public static Float2 operator +(Float2 left, Float2 right) => new Float2(left.X + right.X, left.Y + right.Y);
        public static Float2 operator -(Float2 left, Float2 right) => new Float2(left.X - right.X, left.Y - right.Y);
        public static Float2 operator *(Float2 value, float scalar) => new Float2(value.X * scalar, value.Y * scalar);
        public static Float2 operator /(Float2 value, float scalar) => new Float2(value.X / scalar, value.Y / scalar);
    }

    public static class MoveIntentMath
    {
        public const float DefaultDeadZone = 0.12f;

        public static Float2 Normalize(float x, float y, float deadZone = DefaultDeadZone)
        {
            if (deadZone < 0f || deadZone >= 1f) throw new ArgumentOutOfRangeException(nameof(deadZone));
            var raw = new Float2(x, y);
            var magnitude = raw.Magnitude;
            if (magnitude <= deadZone) return new Float2(0f, 0f);
            if (magnitude <= 1f) return raw;
            return raw / magnitude;
        }
    }

    public readonly struct BoundaryMotionResult
    {
        public Float2 Position { get; }
        public Float2 Velocity { get; }
        public bool TouchedBoundary { get; }

        public BoundaryMotionResult(Float2 position, Float2 velocity, bool touchedBoundary)
        {
            Position = position;
            Velocity = velocity;
            TouchedBoundary = touchedBoundary;
        }
    }

    public sealed class ConvexArenaBoundary
    {
        private const float Epsilon = 0.00001f;
        private readonly Float2[] vertices;

        public ConvexArenaBoundary(IEnumerable<Float2> orderedCounterClockwiseVertices)
        {
            if (orderedCounterClockwiseVertices == null) throw new ArgumentNullException(nameof(orderedCounterClockwiseVertices));
            vertices = new List<Float2>(orderedCounterClockwiseVertices).ToArray();
            if (vertices.Length < 3) throw new ArgumentException("A convex arena requires at least three vertices.");

            var twiceArea = 0f;
            for (var i = 0; i < vertices.Length; i++)
            {
                var next = vertices[(i + 1) % vertices.Length];
                twiceArea += vertices[i].X * next.Y - next.X * vertices[i].Y;
            }
            if (twiceArea <= Epsilon) throw new ArgumentException("Arena vertices must be non-degenerate and counter-clockwise.");

            for (var i = 0; i < vertices.Length; i++)
            {
                var a = vertices[i];
                var b = vertices[(i + 1) % vertices.Length];
                var c = vertices[(i + 2) % vertices.Length];
                if (Cross(b - a, c - b) < -Epsilon)
                    throw new ArgumentException("Arena vertices must describe a convex polygon.");
            }
        }

        public IReadOnlyList<Float2> Vertices => vertices;

        public bool Contains(Float2 point, float tolerance = 0f) => SignedDistance(point) >= -tolerance;

        public float SignedDistance(Float2 point)
        {
            var distance = float.PositiveInfinity;
            for (var i = 0; i < vertices.Length; i++)
            {
                var a = vertices[i];
                var edge = vertices[(i + 1) % vertices.Length] - a;
                var length = edge.Magnitude;
                if (length <= Epsilon) continue;
                var inward = new Float2(-edge.Y / length, edge.X / length);
                distance = Math.Min(distance, Dot(inward, point - a));
            }
            return distance;
        }

        public Float2 Clamp(Float2 point)
        {
            return Clamp(point, 0f);
        }

        /// <summary>
        /// Clamps a circle centre to the polygon while retaining the requested clearance from every edge.
        /// The inset polygon is rebuilt from the authored convex half-planes so corners retain the same
        /// deterministic slide behaviour as the zero-radius contract.
        /// </summary>
        public Float2 Clamp(Float2 point, float inset)
        {
            if (inset < 0f || !float.IsFinite(inset))
                throw new ArgumentOutOfRangeException(nameof(inset));
            if (inset <= Epsilon && Contains(point)) return point;

            var insetVertices = inset <= Epsilon ? vertices : BuildInsetVertices(inset);
            if (ContainsInset(point, inset)) return point;
            var closest = insetVertices[0];
            var closestDistance = float.PositiveInfinity;
            for (var i = 0; i < insetVertices.Length; i++)
            {
                var a = insetVertices[i];
                var b = insetVertices[(i + 1) % insetVertices.Length];
                var edge = b - a;
                var denominator = edge.SqrMagnitude;
                var t = denominator <= Epsilon ? 0f : Clamp01(Dot(point - a, edge) / denominator);
                var candidate = a + edge * t;
                var sqrDistance = (candidate - point).SqrMagnitude;
                if (sqrDistance >= closestDistance) continue;
                closestDistance = sqrDistance;
                closest = candidate;
            }
            return closest;
        }

        public BoundaryMotionResult ResolveMotion(Float2 position, Float2 desiredVelocity, float deltaTime)
        {
            return ResolveMotion(position, desiredVelocity, deltaTime, 0f);
        }

        public BoundaryMotionResult ResolveMotion(
            Float2 position,
            Float2 desiredVelocity,
            float deltaTime,
            float inset)
        {
            if (deltaTime <= 0f) throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (inset < 0f || !float.IsFinite(inset))
                throw new ArgumentOutOfRangeException(nameof(inset));
            var start = Clamp(position, inset);
            var current = start;
            var remaining = desiredVelocity * deltaTime;
            var touched = !start.Equals(position);

            for (var iteration = 0; iteration < vertices.Length && remaining.SqrMagnitude > Epsilon * Epsilon; iteration++)
            {
                var earliest = 1f;
                var blockingEdge = -1;
                for (var i = 0; i < vertices.Length; i++)
                {
                    var a = vertices[i];
                    var edge = vertices[(i + 1) % vertices.Length] - a;
                    var length = edge.Magnitude;
                    if (length <= Epsilon) continue;
                    var inward = new Float2(-edge.Y / length, edge.X / length);
                    var distance = Dot(inward, current - a) - inset;
                    var travel = Dot(inward, remaining);
                    if (travel >= -Epsilon || distance + travel >= -Epsilon) continue;
                    var crossing = Math.Max(0f, Math.Min(1f, distance / -travel));
                    if (crossing >= earliest) continue;
                    earliest = crossing;
                    blockingEdge = i;
                }

                if (blockingEdge < 0)
                {
                    current += remaining;
                    remaining = new Float2(0f, 0f);
                    break;
                }

                touched = true;
                current += remaining * Math.Max(0f, earliest - Epsilon);
                var unconsumed = remaining * (1f - earliest);
                var boundaryEdge = vertices[(blockingEdge + 1) % vertices.Length] - vertices[blockingEdge];
                var tangent = boundaryEdge / boundaryEdge.Magnitude;
                remaining = tangent * Dot(unconsumed, tangent);
            }

            current = Clamp(current, inset);
            return new BoundaryMotionResult(current, (current - start) / deltaTime, touched);
        }

        private bool ContainsInset(Float2 point, float inset)
        {
            for (var i = 0; i < vertices.Length; i++)
            {
                var a = vertices[i];
                var edge = vertices[(i + 1) % vertices.Length] - a;
                var length = edge.Magnitude;
                if (length <= Epsilon) continue;
                var inward = new Float2(-edge.Y / length, edge.X / length);
                if (Dot(inward, point - a) < inset - Epsilon) return false;
            }
            return true;
        }

        private Float2[] BuildInsetVertices(float inset)
        {
            var result = new Float2[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
            {
                var previous = (i + vertices.Length - 1) % vertices.Length;
                var previousA = vertices[previous];
                var previousEdge = vertices[i] - previousA;
                var currentA = vertices[i];
                var currentEdge = vertices[(i + 1) % vertices.Length] - currentA;
                var previousLength = previousEdge.Magnitude;
                var currentLength = currentEdge.Magnitude;
                if (previousLength <= Epsilon || currentLength <= Epsilon)
                    throw new InvalidOperationException("Arena boundary contains a degenerate edge.");

                var previousNormal = new Float2(-previousEdge.Y / previousLength, previousEdge.X / previousLength);
                var currentNormal = new Float2(-currentEdge.Y / currentLength, currentEdge.X / currentLength);
                var previousOffset = Dot(previousNormal, previousA) + inset;
                var currentOffset = Dot(currentNormal, currentA) + inset;
                var determinant = previousNormal.X * currentNormal.Y - previousNormal.Y * currentNormal.X;
                if (Math.Abs(determinant) <= Epsilon)
                    throw new InvalidOperationException("Arena inset cannot resolve parallel adjacent edges.");
                result[i] = new Float2(
                    (previousOffset * currentNormal.Y - previousNormal.Y * currentOffset) / determinant,
                    (previousNormal.X * currentOffset - previousOffset * currentNormal.X) / determinant);
            }
            return result;
        }

        private static float Dot(Float2 left, Float2 right) => left.X * right.X + left.Y * right.Y;
        private static float Cross(Float2 left, Float2 right) => left.X * right.Y - left.Y * right.X;
        private static float Clamp01(float value) => Math.Max(0f, Math.Min(1f, value));
    }

    public enum GrowthProfileId
    {
        Classic = 0,
        City = 1,
        GrandDistricts = 2,
        SourceCampaign = 3
    }

    public static class GrowthCurve
    {
        private static readonly int[] Thresholds = { 0, 60, 150, 270, 420, 600 };
        private static readonly float[] Ratios =
        {
            1.357142857f,
            1.785714286f,
            2.392857143f,
            3.178571429f,
            4.142857143f,
            5.285714286f
        };
        private static readonly int[] CityThresholds = CreateCityThresholds();
        private static readonly int[] GrandDistrictsThresholds = CreateGrandDistrictsThresholds();
        private static readonly float[] CityLateDiameters = { 9.2f, 11.5f, 14.5f, 18f, 24f };
        private static readonly float[] GrandDistrictsLateDiameters = { 32f, 44f, 60f, 84f, 112f };
        private static readonly IReadOnlyList<int> ClassicThresholdView = Array.AsReadOnly(Thresholds);
        private static readonly IReadOnlyList<int> CityThresholdView = Array.AsReadOnly(CityThresholds);
        private static readonly IReadOnlyList<int> GrandDistrictsThresholdView = Array.AsReadOnly(GrandDistrictsThresholds);
        // Source sample reconstruction; legacy profiles and vehicle balance are unchanged.
        private static readonly IReadOnlyList<int> SourceThresholdView = Array.AsReadOnly(new[]
            { 0, 20, 40, 80, 140, 220, 340, 500, 700, 880, 1000 });
        private static readonly float[] SourceDiameters =
            { 1.9f, 2.5f, 3.35f, 4.5f, 6f, 8f, 10f, 13f, 16f, 20f, 24f };

        // Calibration diameter of the authored aperture mesh, not the playable start size.
        public const float BaseDiameter = 1.40f;
        public const float TweenDuration = 0.35f;
        public static IReadOnlyList<int> ThresholdHalfUnits => Thresholds;
        public static IReadOnlyList<float> DiameterRatios => Ratios;

        public static IReadOnlyList<int> ThresholdHalfUnitsFor(GrowthProfileId profile)
        {
            return profile switch
            {
                GrowthProfileId.Classic => ClassicThresholdView,
                GrowthProfileId.City => CityThresholdView,
                GrowthProfileId.GrandDistricts => GrandDistrictsThresholdView,
                GrowthProfileId.SourceCampaign => SourceThresholdView,
                _ => throw new ArgumentOutOfRangeException(nameof(profile))
            };
        }

        public static int LevelFor(int scoreHalfUnits) => LevelFor(scoreHalfUnits, GrowthProfileId.Classic);

        public static int LevelFor(int scoreHalfUnits, GrowthProfileId profile)
        {
            if (scoreHalfUnits < 0) throw new ArgumentOutOfRangeException(nameof(scoreHalfUnits));
            var thresholds = ThresholdHalfUnitsFor(profile);
            var index = 0;
            while (index + 1 < thresholds.Count && scoreHalfUnits >= thresholds[index + 1]) index++;
            return index + 1;
        }

        public static float DiameterForLevel(int level)
        {
            if (level < 1 || level > Ratios.Length) throw new ArgumentOutOfRangeException(nameof(level));
            return BaseDiameter * Ratios[level - 1];
        }

        public static float DiameterForLevel(int level, GrowthProfileId profile)
        {
            var thresholds = ThresholdHalfUnitsFor(profile);
            if (level < 1 || level > thresholds.Count) throw new ArgumentOutOfRangeException(nameof(level));
            if (profile == GrowthProfileId.SourceCampaign) return SourceDiameters[level - 1];
            if (level <= Ratios.Length) return DiameterForLevel(level);
            if (level <= CityThresholds.Length) return CityLateDiameters[level - Ratios.Length - 1];
            return GrandDistrictsLateDiameters[level - CityThresholds.Length - 1];
        }

        // Collectible tiers are persisted reward/fit metadata from the authored ladder.
        // Removing a player level must not renumber them or change existing rewards.
        public static float DiameterForAuthoredTier(int tier, GrowthProfileId profile = GrowthProfileId.Classic)
        {
            var count = ThresholdHalfUnitsFor(profile).Count + 1;
            if (tier < 1 || tier > count) throw new ArgumentOutOfRangeException(nameof(tier));
            return tier == 1 ? BaseDiameter : DiameterForLevel(tier - 1, profile);
        }

        public static float Progress01(int scoreHalfUnits) => Progress01(scoreHalfUnits, GrowthProfileId.Classic);

        public static float Progress01(int scoreHalfUnits, GrowthProfileId profile)
        {
            var level = LevelFor(scoreHalfUnits, profile);
            var thresholds = ThresholdHalfUnitsFor(profile);
            if (level >= thresholds.Count) return 1f;
            var start = thresholds[level - 1];
            var end = thresholds[level];
            return Math.Max(0f, Math.Min(1f, (scoreHalfUnits - start) / (float)(end - start)));
        }

        private static int[] CreateCityThresholds()
        {
            var lateThresholds = new[] { 820, 1090, 1430, 1870, 2450 };
            var result = new int[Thresholds.Length + lateThresholds.Length];
            Array.Copy(Thresholds, result, Thresholds.Length);
            Array.Copy(lateThresholds, 0, result, Thresholds.Length, lateThresholds.Length);
            return result;
        }

        private static int[] CreateGrandDistrictsThresholds()
        {
            var lateThresholds = new[] { 3200, 4300, 5800, 7900, 10800 };
            var result = new int[CityThresholds.Length + lateThresholds.Length];
            Array.Copy(CityThresholds, result, CityThresholds.Length);
            Array.Copy(lateThresholds, 0, result, CityThresholds.Length, lateThresholds.Length);
            return result;
        }
    }

    public readonly struct GameplaySnapshot
    {
        public readonly int scoreHalfUnits;
        public readonly float rawScore;
        public readonly int displayScore;
        public readonly int level;
        public readonly float levelProgress01;
        public readonly float visualDiameter;
        public readonly float captureDiameter;

        public GameplaySnapshot(int scoreHalfUnits, float visualDiameter, float captureDiameter,
            GrowthProfileId profile = GrowthProfileId.Classic)
        {
            if (scoreHalfUnits < 0) throw new ArgumentOutOfRangeException(nameof(scoreHalfUnits));
            if (visualDiameter <= 0f) throw new ArgumentOutOfRangeException(nameof(visualDiameter));
            if (captureDiameter <= 0f) throw new ArgumentOutOfRangeException(nameof(captureDiameter));
            this.scoreHalfUnits = scoreHalfUnits;
            rawScore = scoreHalfUnits * 0.5f;
            displayScore = scoreHalfUnits / 2;
            level = GrowthCurve.LevelFor(scoreHalfUnits, profile);
            levelProgress01 = GrowthCurve.Progress01(scoreHalfUnits, profile);
            this.visualDiameter = visualDiameter;
            this.captureDiameter = captureDiameter;
        }
    }

    public sealed class ScoreLedger
    {
        private readonly Dictionary<string, int> lastCommittedGenerationByStableId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private int successfulCommitCount;

        public int ScoreHalfUnits { get; private set; }
        public int UniqueCommitCount => successfulCommitCount;
        public int RetainedIdentityCount => lastCommittedGenerationByStableId.Count;

        public bool TryCommit(string stableInstanceId, int valueHalfUnits)
        {
            return TryCommit(stableInstanceId, 0, valueHalfUnits);
        }

        public bool TryCommit(string stableInstanceId, int generation, int valueHalfUnits)
        {
            if (string.IsNullOrWhiteSpace(stableInstanceId)) throw new ArgumentException("Stable instance id is required.", nameof(stableInstanceId));
            if (generation < 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (valueHalfUnits <= 0) throw new ArgumentOutOfRangeException(nameof(valueHalfUnits));
            if (lastCommittedGenerationByStableId.TryGetValue(stableInstanceId, out var lastGeneration) &&
                generation <= lastGeneration) return false;

            int nextScore;
            int nextSuccessfulCommitCount;
            checked
            {
                nextScore = ScoreHalfUnits + valueHalfUnits;
                nextSuccessfulCommitCount = successfulCommitCount + 1;
            }
            lastCommittedGenerationByStableId[stableInstanceId] = generation;
            ScoreHalfUnits = nextScore;
            successfulCommitCount = nextSuccessfulCommitCount;
            return true;
        }

        public void Restart()
        {
            lastCommittedGenerationByStableId.Clear();
            ScoreHalfUnits = 0;
            successfulCommitCount = 0;
        }
    }
}
