using System;
using System.Collections.Generic;

namespace PolarityBrawl.Runtime
{
    // A value snapshot of the four solver contacts. It never aliases reusable
    // geometry scratch buffers or an array retained by a physics callback.
    public readonly struct CaptureSurfaceContacts : IEquatable<CaptureSurfaceContacts>
    {
        private readonly CaptureSurfaceContact first, second, third, fourth;
        // Legacy array callers may publish more than four contacts; the tail is
        // copied once here so the snapshot stays immutable and never aliases a
        // caller-owned buffer. The normal <=4 path allocates nothing.
        private readonly CaptureSurfaceContact[] extras;
        public int Count { get; }

        public CaptureSurfaceContacts(IReadOnlyList<CaptureSurfaceContact> points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            Count = points.Count;
            first = Count > 0 ? points[0] : default;
            second = Count > 1 ? points[1] : default;
            third = Count > 2 ? points[2] : default;
            fourth = Count > 3 ? points[3] : default;
            if (Count <= 4) { extras = null; return; }
            extras = new CaptureSurfaceContact[Count - 4];
            for (var i = 4; i < Count; i++) extras[i - 4] = points[i];
        }

        public CaptureSurfaceContact this[int index] => index >= 0 && index < Count
            ? index switch { 0 => first, 1 => second, 2 => third, 3 => fourth, _ => extras[index - 4] }
            : throw new ArgumentOutOfRangeException(nameof(index));

        public CaptureSurfaceContact[] ToArray()
        {
            if (Count == 0) return Array.Empty<CaptureSurfaceContact>();
            var result = new CaptureSurfaceContact[Count];
            for (var i = 0; i < Count; i++) result[i] = this[i];
            return result;
        }

        public bool Equals(CaptureSurfaceContacts other)
        {
            if (Count != other.Count) return false;
            for (var i = 0; i < Count; i++)
            {
                var a = this[i]; var b = other[i];
                if (!a.point.Equals(b.point) || !a.normal.Equals(b.normal) || !a.separation.Equals(b.separation)) return false;
            }
            return true;
        }
    }
}
