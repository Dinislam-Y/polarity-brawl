using System;
using System.Collections.Generic;
using System.Linq;

namespace PolarityBrawl.Core
{
    public enum CollectibleClass
    {
        Micro = 0,
        Structural = 1,
        Huge = 2
    }

    [Serializable]
    public readonly struct StableId : IEquatable<StableId>
    {
        public string Value { get; }

        public StableId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Stable id cannot be empty.", nameof(value));
            if (!value.All(c => char.IsLower(c) || char.IsDigit(c) || c == '-' || c == '_'))
                throw new ArgumentException($"Stable id '{value}' must be lowercase kebab/snake case.", nameof(value));
            Value = value;
        }

        public bool Equals(StableId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is StableId other && Equals(other);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct GridCoordinate : IEquatable<GridCoordinate>
    {
        public int X { get; }
        public int Z { get; }

        public GridCoordinate(int x, int z)
        {
            if (x < -1 || x > 1 || z < -1 || z > 1)
                throw new ArgumentOutOfRangeException(nameof(x), $"Wave 1 grid coordinate ({x},{z}) is outside -1..1.");
            X = x;
            Z = z;
        }

        public bool Equals(GridCoordinate other) => X == other.X && Z == other.Z;
        public override bool Equals(object obj) => obj is GridCoordinate other && Equals(other);
        public override int GetHashCode() => (X * 397) ^ Z;
        public override string ToString() => $"({X},{Z})";
    }

    public readonly struct DimensionsDto
    {
        public float Width { get; }
        public float Height { get; }
        public float Depth { get; }

        public DimensionsDto(float width, float height, float depth)
        {
            if (width <= 0f || height <= 0f || depth <= 0f)
                throw new ArgumentOutOfRangeException(nameof(width), "All dimensions must be positive.");
            Width = width;
            Height = height;
            Depth = depth;
        }
    }

    public readonly struct CollectibleDto
    {
        public StableId Id { get; }
        public CollectibleClass Class { get; }
        public DimensionsDto Dimensions { get; }
        public float Mass { get; }
        public int Value { get; }
        public string SemanticRole { get; }

        public CollectibleDto(StableId id, CollectibleClass collectibleClass, DimensionsDto dimensions, float mass, int value, string semanticRole)
        {
            if (mass <= 0f) throw new ArgumentOutOfRangeException(nameof(mass));
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (string.IsNullOrWhiteSpace(semanticRole)) throw new ArgumentException("Semantic role is required.", nameof(semanticRole));
            Id = id;
            Class = collectibleClass;
            Dimensions = dimensions;
            Mass = mass;
            Value = value;
            SemanticRole = semanticRole;
        }
    }

    public readonly struct ChunkDto
    {
        public StableId Id { get; }
        public GridCoordinate Coordinate { get; }
        public float Width { get; }
        public float Depth { get; }

        public ChunkDto(StableId id, GridCoordinate coordinate, float width, float depth)
        {
            if (Math.Abs(width - 30f) > 0.001f || Math.Abs(depth - 30f) > 0.001f)
                throw new ArgumentException("Wave 1 chunks must be exactly 30x30 metres.");
            Id = id;
            Coordinate = coordinate;
            Width = width;
            Depth = depth;
        }
    }

    public readonly struct SpawnEntryDto
    {
        public StableId CollectibleId { get; }
        public int Weight { get; }

        public SpawnEntryDto(StableId collectibleId, int weight)
        {
            if (weight <= 0) throw new ArgumentOutOfRangeException(nameof(weight));
            CollectibleId = collectibleId;
            Weight = weight;
        }
    }

    public static class DomainValidator
    {
        public static void RequireUniqueIds<T>(IEnumerable<T> items, Func<T, StableId> getId)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            if (getId == null) throw new ArgumentNullException(nameof(getId));
            var duplicates = items.GroupBy(getId).Where(group => group.Count() > 1).Select(group => group.Key.ToString()).ToArray();
            if (duplicates.Length > 0)
                throw new InvalidOperationException("Duplicate stable ids: " + string.Join(", ", duplicates));
        }
    }
}
