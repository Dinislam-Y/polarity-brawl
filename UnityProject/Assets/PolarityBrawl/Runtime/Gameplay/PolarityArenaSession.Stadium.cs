using System;
using System.Collections.Generic;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    public sealed partial class PolarityArenaSession
    {
        private int[] stadiumSupportOwners = new int[4];
        private readonly List<CaptureSurfaceContact> stadiumSupportSubsetScratch = new List<CaptureSurfaceContact>(4);
        private void AddCaptureSurfaceSupports(RuntimeCollectibleBody target, CaptureSurfaceContacts points, bool releaseGrip)
        {
            var count = target.CachedColliderCount;
            if (!target.IsIndependentStadiumSection || count == 1)
            {
                for (var i = 0; i < count; i++)
                    surfaceSupportScratch.Add(new ApertureContactModifier.SurfaceSupport(
                        target.CachedColliderAt(i).GetInstanceID(), points, false, releaseGrip));
                return;
            }
            // A support sample belongs to one physical shape. Broadcasting the
            // complete body manifold to every convex island duplicates support
            // and applies impulses at points belonging to a different island.
            if (stadiumSupportOwners.Length < points.Count) Array.Resize(ref stadiumSupportOwners, points.Count);
            for (var p = 0; p < points.Count; p++)
            {
                var best = float.PositiveInfinity; var owner = 0;
                for (var i = 0; i < count; i++)
                {
                    var collider = target.CachedColliderAt(i);
                    var distance = (collider.ClosestPoint(points[p].point) - points[p].point).sqrMagnitude;
                    if (distance < best) { best = distance; owner = i; }
                }
                stadiumSupportOwners[p] = owner;
            }
            for (var i = 0; i < count; i++)
            {
                stadiumSupportSubsetScratch.Clear();
                for (var p = 0; p < points.Count; p++)
                    if (stadiumSupportOwners[p] == i) stadiumSupportSubsetScratch.Add(points[p]);
                surfaceSupportScratch.Add(new ApertureContactModifier.SurfaceSupport(
                    target.CachedColliderAt(i).GetInstanceID(),
                    stadiumSupportSubsetScratch.Count == 0 ? default : new CaptureSurfaceContacts(stadiumSupportSubsetScratch),
                    false, releaseGrip));
            }
        }
    }
}
