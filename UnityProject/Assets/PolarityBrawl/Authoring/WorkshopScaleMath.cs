using System;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    /// <summary>Owner-approved volume mass / cube-root-volume reward. Never use the previous result as a baseline.</summary>
    public static class WorkshopScaleMath
    {
        public readonly struct Result
        {
            public readonly float Mass;
            public readonly double RawHalfUnits, VolumeRatio;
            public readonly int ValueHalfUnits;
            public Result(float mass, double raw, int rounded, double volume)
            { Mass = mass; RawHalfUnits = raw; ValueHalfUnits = rounded; VolumeRatio = volume; }
        }
        public static void RequirePositive(Vector3 value, string name)
        {
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z) ||
                value.x <= 0 || value.y <= 0 || value.z <= 0)
                throw new ArgumentOutOfRangeException(name, "Размеры должны быть положительными и конечными.");
        }
        public static Result Evaluate(Vector3 originalScale, Vector3 requestedScale, float originalMass, int originalHalfUnits)
        {
            RequirePositive(originalScale, nameof(originalScale));
            RequirePositive(requestedScale, nameof(requestedScale));
            if (!float.IsFinite(originalMass) || originalMass <= 0 || originalHalfUnits <= 0)
                throw new ArgumentOutOfRangeException(nameof(originalMass));
            double volume = ((double)requestedScale.x / originalScale.x) *
                            ((double)requestedScale.y / originalScale.y) * ((double)requestedScale.z / originalScale.z);
            double mass = originalMass * volume;
            double reward = originalHalfUnits * Math.Pow(volume, 1.0 / 3.0);
            if (double.IsNaN(mass) || double.IsInfinity(mass) || mass > float.MaxValue || mass < 1e-6 ||
                double.IsNaN(reward) || double.IsInfinity(reward) || reward > int.MaxValue - .5)
                throw new ArgumentOutOfRangeException(nameof(requestedScale), "Масса или награда вне допустимого диапазона.");
            return new Result((float)mass, reward, Math.Max(1, checked((int)Math.Round(reward, MidpointRounding.AwayFromZero))), volume);
        }
        public static Vector3 OrthogonalWorldScale(Transform t)
        {
            var m = t.localToWorldMatrix;
            Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
            var scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            RequirePositive(t.localScale, "localScale");
            RequirePositive(scale, "worldScale");
            if (m.determinant <= 0 || Mathf.Abs(Vector3.Dot(x.normalized, y.normalized)) > .0001f ||
                Mathf.Abs(Vector3.Dot(y.normalized, z.normalized)) > .0001f ||
                Mathf.Abs(Vector3.Dot(z.normalized, x.normalized)) > .0001f)
                throw new InvalidOperationException("Отражение или сдвиг осей (shear): исправьте масштаб родителей.");
            return scale;
        }
    }
}
