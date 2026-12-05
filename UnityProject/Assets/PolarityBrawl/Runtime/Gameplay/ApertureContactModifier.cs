using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using PolarityBrawl.Core;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class ApertureContactModifier : MonoBehaviour
    {
        [SerializeField] private Collider supportCollider;

        private volatile float centerX;
        private volatile float centerZ;
        private volatile float radiusSquared;
        private int supportColliderId;
        private bool subscribed;
        private int ignoredContactCount;
        private int retainedContactCount;
        private int nonApertureRetainedContactCount;
        private int observedSupportContactCount;
        private int[] physicalApertureColliderIds = Array.Empty<int>();
        private int[] stadiumColliderIds = Array.Empty<int>();
        private int stadiumSeamContactCount;
        public int StadiumSeamContactCount => stadiumSeamContactCount;
        private int[] captureProtectedColliderIds = Array.Empty<int>();
        private readonly List<int> captureProtectedColliderIdScratch = new List<int>(128);
        private int[] minimumSupportColliderIds = Array.Empty<int>();
        private readonly List<int> minimumSupportColliderIdScratch = new List<int>(32);
        private int[] releasedCaptureColliderIds = Array.Empty<int>();
        private readonly List<int> releasedCaptureColliderIdScratch = new List<int>(32);
        private int configuredBodyCount = -1;
        private int physicalApertureColliderSignature;
        public readonly struct SurfaceSupport
        {
            public readonly int colliderId;
            public readonly CaptureSurfaceContacts points;
            public readonly bool centreOnSolidGround;
            public readonly bool releaseFloorGrip;
            public SurfaceSupport(int colliderId, CaptureSurfaceContact[] points, bool centreOnSolidGround, bool releaseFloorGrip = false)
                : this(colliderId, new CaptureSurfaceContacts(points), centreOnSolidGround, releaseFloorGrip) { }
            public SurfaceSupport(int colliderId, CaptureSurfaceContacts points, bool centreOnSolidGround, bool releaseFloorGrip = false)
            { this.colliderId = colliderId; this.points = points; this.centreOnSolidGround = centreOnSolidGround; this.releaseFloorGrip = releaseFloorGrip; }
            public bool Matches(SurfaceSupport other) => colliderId == other.colliderId &&
                centreOnSolidGround == other.centreOnSolidGround && releaseFloorGrip == other.releaseFloorGrip && points.Equals(other.points);
        }
        private SurfaceSupport[] surfaceSupports = Array.Empty<SurfaceSupport>();

        public void SetSurfaceSupports(List<SurfaceSupport> supports)
        {
            supports.Sort(static (a, b) => a.colliderId.CompareTo(b.colliderId));
            var previous = Volatile.Read(ref surfaceSupports);
            var unchanged = previous.Length == supports.Count;
            for (var i = 0; unchanged && i < supports.Count; i++) unchanged = previous[i].Matches(supports[i]);
            if (unchanged) return;
            Volatile.Write(ref surfaceSupports, supports.Count == 0 ? Array.Empty<SurfaceSupport>() : supports.ToArray());
        }

        public readonly struct ColliderCircle
        {
            public readonly int Id;
            public readonly float X, Z, RadiusSquared;
            public ColliderCircle(int id, Vector3 position, float radius)
            { Id = id; X = position.x; Z = position.z; RadiusSquared = radius * radius; }
        }
        private ColliderCircle[] opponentCircles = Array.Empty<ColliderCircle>();
        public void SetOpponentCircles(List<ColliderCircle> circles)
        {
            circles.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            var previous = Volatile.Read(ref opponentCircles);
            var unchanged = previous.Length == circles.Count;
            for (var i = 0; unchanged && i < circles.Count; i++)
            {
                var a = previous[i]; var b = circles[i];
                unchanged = a.Id == b.Id && a.X.Equals(b.X) && a.Z.Equals(b.Z) && a.RadiusSquared.Equals(b.RadiusSquared);
            }
            if (unchanged) return;
            Volatile.Write(ref opponentCircles, circles.Count == 0 ? Array.Empty<ColliderCircle>() : circles.ToArray());
        }

        public Collider SupportCollider => supportCollider;
        public int IgnoredContactCount => ignoredContactCount;
        public int RetainedContactCount => retainedContactCount;
        public int NonApertureRetainedContactCount => nonApertureRetainedContactCount;
        public int ObservedSupportContactCount => observedSupportContactCount;
        public int PhysicalApertureColliderCount => Volatile.Read(ref physicalApertureColliderIds).Length;
        public int CaptureProtectedColliderCount => Volatile.Read(ref captureProtectedColliderIds).Length;
        public int ActiveSubscriptionCount => subscribed ? 2 : 0;
        public Vector3 ContactCircleCenter => new Vector3(centerX, 0f, centerZ);
        public float ContactCircleRadius => Mathf.Sqrt(radiusSquared);

        private void OnEnable()
        {
            if (!Application.isPlaying || supportCollider == null) return;
            PrepareSupportCollider();
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        public void Configure(Collider support)
        {
            if (subscribed) Unsubscribe();
            supportCollider = support;
            if (!Application.isPlaying || supportCollider == null) return;
            PrepareSupportCollider();
            if (isActiveAndEnabled) Subscribe();
        }

        // Unity does not persist Collider.hasModifiableContacts in scene YAML. It must be
        // applied to the saved support reference each time the physics world is created.
        public void PrepareSupportCollider()
        {
            if (supportCollider == null)
                throw new System.InvalidOperationException("ApertureContactModifier requires a serialized support collider.");
            supportCollider.hasModifiableContacts = true;
        }

        public void SetContactCircle(Vector3 center, float radius)
        {
            centerX = center.x;
            centerZ = center.z;
            radiusSquared = radius * radius;
        }

        public void SetPhysicalApertureBodies(IReadOnlyList<RuntimeCollectibleBody> collectibleBodies)
        {
            if (collectibleBodies == null) throw new ArgumentNullException(nameof(collectibleBodies));

            var colliderCount = 0;
            var signature = 17;
            for (var bodyIndex = 0; bodyIndex < collectibleBodies.Count; bodyIndex++)
            {
                var collectibleBody = collectibleBodies[bodyIndex];
                if (collectibleBody == null ||
                    collectibleBody.CapturePolicy != CapturePolicy.PhysicalAperture) continue;
                for (var colliderIndex = 0; colliderIndex < collectibleBody.CachedColliderCount; colliderIndex++)
                {
                    var collider = collectibleBody.CachedColliderAt(colliderIndex);
                    if (collider == null) continue;
                    colliderCount++;
                    signature = unchecked(signature * 31 + collider.GetInstanceID());
                }
            }

            if (configuredBodyCount == collectibleBodies.Count &&
                Volatile.Read(ref physicalApertureColliderIds).Length == colliderCount &&
                physicalApertureColliderSignature == signature) return;

            var snapshot = new int[colliderCount];
            var stadiumIds = new List<int>(16);
            var nextColliderIndex = 0;
            for (var bodyIndex = 0; bodyIndex < collectibleBodies.Count; bodyIndex++)
            {
                var collectibleBody = collectibleBodies[bodyIndex];
                if (collectibleBody == null ||
                    collectibleBody.CapturePolicy != CapturePolicy.PhysicalAperture) continue;
                for (var colliderIndex = 0; colliderIndex < collectibleBody.CachedColliderCount; colliderIndex++)
                {
                    var collider = collectibleBody.CachedColliderAt(colliderIndex);
                    if (collider == null) continue;
                    snapshot[nextColliderIndex++] = collider.GetInstanceID();
                    if (collectibleBody.IsIndependentStadiumSection)
                    {
                        collider.hasModifiableContacts = true;
                        stadiumIds.Add(collider.GetInstanceID());
                    }
                }
            }

            Array.Sort(snapshot);
            stadiumIds.Sort();
            Volatile.Write(ref stadiumColliderIds, stadiumIds.ToArray());
            Volatile.Write(ref physicalApertureColliderIds, snapshot);
            configuredBodyCount = collectibleBodies.Count;
            physicalApertureColliderSignature = signature;
        }

        /// <summary>
        /// Publishes an immutable collider snapshot whose arena-floor contacts must remain intact.
        /// Living traffic uses this while grounded until a current visual passage transfers
        /// ownership to capture; turbo does not participate in that decision.
        /// The scratch list is reused; a new snapshot is allocated only when membership changes.
        /// </summary>
        public void SetCaptureProtectedBodies(IReadOnlyList<RuntimeCollectibleBody> protectedBodies)
        {
            if (protectedBodies == null) throw new ArgumentNullException(nameof(protectedBodies));

            captureProtectedColliderIdScratch.Clear();
            for (var bodyIndex = 0; bodyIndex < protectedBodies.Count; bodyIndex++)
            {
                var collectibleBody = protectedBodies[bodyIndex];
                if (collectibleBody == null) continue;
                for (var colliderIndex = 0; colliderIndex < collectibleBody.CachedColliderCount; colliderIndex++)
                {
                    var collider = collectibleBody.CachedColliderAt(colliderIndex);
                    if (collider != null) captureProtectedColliderIdScratch.Add(collider.GetInstanceID());
                }
            }
            captureProtectedColliderIdScratch.Sort();

            var current = Volatile.Read(ref captureProtectedColliderIds);
            if (current.Length == captureProtectedColliderIdScratch.Count)
            {
                var unchanged = true;
                for (var index = 0; index < current.Length; index++)
                {
                    if (current[index] == captureProtectedColliderIdScratch[index]) continue;
                    unchanged = false;
                    break;
                }
                if (unchanged) return;
            }

            var snapshot = new int[captureProtectedColliderIdScratch.Count];
            captureProtectedColliderIdScratch.CopyTo(snapshot);
            Volatile.Write(ref captureProtectedColliderIds, snapshot);
        }

        // Ineligible sizes keep a real pivot contact while other points enter the opening.
        // Publish only on membership changes, as for living capture protection above.
        public void SetMinimumSupportBodies(IReadOnlyList<RuntimeCollectibleBody> protectedBodies)
        {
            if (protectedBodies == null) throw new ArgumentNullException(nameof(protectedBodies));

            minimumSupportColliderIdScratch.Clear();
            for (var bodyIndex = 0; bodyIndex < protectedBodies.Count; bodyIndex++)
            {
                var collectibleBody = protectedBodies[bodyIndex];
                if (collectibleBody == null) continue;
                for (var colliderIndex = 0; colliderIndex < collectibleBody.CachedColliderCount; colliderIndex++)
                {
                    var collider = collectibleBody.CachedColliderAt(colliderIndex);
                    if (collider != null) minimumSupportColliderIdScratch.Add(collider.GetInstanceID());
                }
            }
            minimumSupportColliderIdScratch.Sort();

            var current = Volatile.Read(ref minimumSupportColliderIds);
            if (current.Length == minimumSupportColliderIdScratch.Count)
            {
                var unchanged = true;
                for (var index = 0; index < current.Length; index++)
                {
                    if (current[index] == minimumSupportColliderIdScratch[index]) continue;
                    unchanged = false;
                    break;
                }
                if (unchanged) return;
            }

            var snapshot = new int[minimumSupportColliderIdScratch.Count];
            minimumSupportColliderIdScratch.CopyTo(snapshot);
            Volatile.Write(ref minimumSupportColliderIds, snapshot);
        }

        public void ResetDiagnostics()
        {
            ignoredContactCount = 0;
            retainedContactCount = 0;
            nonApertureRetainedContactCount = 0;
            observedSupportContactCount = 0;
            stadiumSeamContactCount = 0;
        }

        /// <summary>Release only the floor for bodies that have already entered the hole.
        /// The immutable snapshot is safe for both discrete and CCD contact workers.</summary>
        public void SetReleasedCaptureBodies(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            releasedCaptureColliderIdScratch.Clear();
            for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
            {
                var body = bodies[bodyIndex];
                if (body == null || !body.gameObject.activeInHierarchy ||
                    body.State == CaptureLifecycleState.Grounded || body.State == CaptureLifecycleState.Pooled) continue;
                for (var colliderIndex = 0; colliderIndex < body.CachedColliderCount; colliderIndex++)
                {
                    var collider = body.CachedColliderAt(colliderIndex);
                    if (collider != null) releasedCaptureColliderIdScratch.Add(collider.GetInstanceID());
                }
            }
            releasedCaptureColliderIdScratch.Sort();
            var current = Volatile.Read(ref releasedCaptureColliderIds);
            if (current.Length == releasedCaptureColliderIdScratch.Count)
            {
                var unchanged = true;
                for (var index = 0; index < current.Length; index++)
                    if (current[index] != releasedCaptureColliderIdScratch[index]) { unchanged = false; break; }
                if (unchanged) return;
            }
            Volatile.Write(ref releasedCaptureColliderIds, releasedCaptureColliderIdScratch.ToArray());
        }

        public void ValidateOrThrow()
        {
            if (supportCollider == null)
                throw new System.InvalidOperationException("ApertureContactModifier requires a serialized support collider.");
            if (Application.isPlaying && !supportCollider.hasModifiableContacts)
                throw new System.InvalidOperationException("Arena support collider must have modifiable contacts enabled.");
        }

        private void Subscribe()
        {
            if (subscribed) return;
            PrepareSupportCollider();
            ValidateOrThrow();
            supportColliderId = supportCollider.GetInstanceID();
            Physics.ContactModifyEvent += ModifyContacts;
            Physics.ContactModifyEventCCD += ModifyCcdContacts;
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed) return;
            Physics.ContactModifyEvent -= ModifyContacts;
            Physics.ContactModifyEventCCD -= ModifyCcdContacts;
            subscribed = false;
        }

        private void ModifyContacts(PhysicsScene physicsScene, NativeArray<ModifiableContactPair> pairs) =>
            ModifyContacts(pairs, false);

        private void ModifyCcdContacts(PhysicsScene physicsScene, NativeArray<ModifiableContactPair> pairs) =>
            ModifyContacts(pairs, true);

        internal static int FindSurfaceSupport(SurfaceSupport[] supports, int colliderId)
        {
            var low = 0; var high = supports.Length - 1;
            while (low <= high)
            {
                var mid = low + (high - low) / 2;
                var id = supports[mid].colliderId;
                if (id == colliderId) return mid;
                if (id < colliderId) low = mid + 1; else high = mid - 1;
            }
            return -1;
        }

        private void ModifyContacts(NativeArray<ModifiableContactPair> pairs, bool ccd)
        {
            var localX = centerX;
            var localZ = centerZ;
            var localRadiusSquared = radiusSquared;
            var ignored = 0;
            var retained = 0;
            var nonApertureRetained = 0;
            var observed = 0;
            var physicalApertureSnapshot = Volatile.Read(ref physicalApertureColliderIds);
            var stadiumSnapshot = Volatile.Read(ref stadiumColliderIds);
            var captureProtectedSnapshot = Volatile.Read(ref captureProtectedColliderIds);
            var minimumSupportSnapshot = Volatile.Read(ref minimumSupportColliderIds);
            var releasedCaptureSnapshot = Volatile.Read(ref releasedCaptureColliderIds);
            var supportSnapshot = Volatile.Read(ref surfaceSupports);
            var circleSnapshot = Volatile.Read(ref opponentCircles);
            for (var pairIndex = 0; pairIndex < pairs.Length; pairIndex++)
            {
                var pair = pairs[pairIndex];
                if (pair.colliderInstanceID != supportColliderId && pair.otherColliderInstanceID != supportColliderId)
                {
                    // Cut faces have no shear bond. Preserve normal collision and
                    // top support, without friction-clamping a descending section.
                    // Floor and unrelated props keep their original contact policy.
                    if (Array.BinarySearch(stadiumSnapshot, pair.colliderInstanceID) >= 0 &&
                        Array.BinarySearch(stadiumSnapshot, pair.otherColliderInstanceID) >= 0)
                    {
                        var changed = 0;
                        for (var i = 0; i < pair.contactCount; i++)
                        {
                            if (Mathf.Abs(pair.GetNormal(i).y) >= .5f) continue;
                            pair.SetStaticFriction(i, 0f);
                            pair.SetDynamicFriction(i, 0f);
                            changed++;
                        }
                        if (changed > 0) Interlocked.Add(ref stadiumSeamContactCount, changed);
                    }
                    continue;
                }
                var collectibleColliderId = pair.colliderInstanceID == supportColliderId
                    ? pair.otherColliderInstanceID
                    : pair.colliderInstanceID;
                localX = centerX; localZ = centerZ; localRadiusSquared = radiusSquared;
                var low = 0; var high = circleSnapshot.Length - 1;
                while (low <= high)
                {
                    var mid = low + (high - low) / 2;
                    var circle = circleSnapshot[mid];
                    if (circle.Id == collectibleColliderId)
                    { localX = circle.X; localZ = circle.Z; localRadiusSquared = circle.RadiusSquared; break; }
                    if (circle.Id < collectibleColliderId) low = mid + 1; else high = mid - 1;
                }
                if (Array.BinarySearch(physicalApertureSnapshot, collectibleColliderId) < 0)
                {
                    observed += pair.contactCount;
                    retained += pair.contactCount;
                    nonApertureRetained += pair.contactCount;
                    continue;
                }
                if (Array.BinarySearch(captureProtectedSnapshot, collectibleColliderId) >= 0)
                {
                    observed += pair.contactCount;
                    retained += pair.contactCount;
                    continue;
                }
                if (Array.BinarySearch(releasedCaptureSnapshot, collectibleColliderId) >= 0)
                {
                    for (var contactIndex = 0; contactIndex < pair.contactCount; contactIndex++)
                        pair.IgnoreContact(contactIndex);
                    observed += pair.contactCount;
                    ignored += pair.contactCount;
                    continue;
                }
                var supportIndex = FindSurfaceSupport(supportSnapshot, collectibleColliderId);
                var centreOnSolidGround = supportIndex >= 0 && supportSnapshot[supportIndex].centreOnSolidGround;
                if (supportIndex >= 0)
                {
                    var rimPoints = supportSnapshot[supportIndex].points;
                    var releaseFloorGrip = supportSnapshot[supportIndex].releaseFloorGrip;
                    for (var contactIndex = 0; contactIndex < pair.contactCount; contactIndex++)
                    {
                        if (rimPoints.Count == 0) { pair.IgnoreContact(contactIndex); ignored++; continue; }
                        var point = rimPoints[contactIndex % rimPoints.Count];
                        // The floor box can report its underside after deep entry;
                        // use the real top surface, with Unity's inverted CCD convention.
                        var normal = pair.colliderInstanceID == supportColliderId ? -point.normal : point.normal;
                        if (ccd) normal = -normal;
                        pair.SetPoint(contactIndex, point.point);
                        pair.SetNormal(contactIndex, normal);
                        pair.SetSeparation(contactIndex, point.separation);
                        if (point.normal.y < .5f || releaseFloorGrip)
                        {
                            // Road grip must not turn the floor/wall contact couple into
                            // a clamp after the centre of mass loses its real support.
                            // Supported bodies retain their ordinary floor friction.
                            pair.SetStaticFriction(contactIndex, 0f);
                            pair.SetDynamicFriction(contactIndex, 0f);
                        }
                        retained++;
                    }
                    observed += pair.contactCount;
                    continue;
                }
                var pivotContact = -1;
                if (Array.BinarySearch(minimumSupportSnapshot, collectibleColliderId) >= 0)
                {
                    var farthest = -1f;
                    for (var index = 0; index < pair.contactCount; index++)
                    {
                        var candidate = pair.GetPoint(index);
                        var x = candidate.x - localX; var z = candidate.z - localZ;
                        var distance = x*x + z*z;
                        if (distance <= farthest) continue;
                        farthest = distance; pivotContact = index;
                    }
                }
                for (var contactIndex = 0; contactIndex < pair.contactCount; contactIndex++)
                {
                    observed++;
                    var point = pair.GetPoint(contactIndex);
                    var dx = point.x - localX;
                    var dz = point.z - localZ;
                    if (contactIndex == pivotContact || dx * dx + dz * dz > localRadiusSquared)
                    {
                        retained++;
                        continue;
                    }
                    // Clipping a flat resting manifold must retain the new edge
                    // of support at the hole rim. Keeping only its far corners
                    // invents an unsupported centre of mass on otherwise solid land.
                    if (centreOnSolidGround && pair.GetSeparation(contactIndex) > -.035f &&
                        TryClipToRim(pair, contactIndex, point, localX, localZ, localRadiusSquared, out var rimPoint))
                    {
                        pair.SetPoint(contactIndex, rimPoint);
                        retained++;
                        continue;
                    }
                    pair.IgnoreContact(contactIndex);
                    ignored++;
                }
            }
            if (ignored > 0) System.Threading.Interlocked.Add(ref ignoredContactCount, ignored);
            if (retained > 0) System.Threading.Interlocked.Add(ref retainedContactCount, retained);
            if (nonApertureRetained > 0)
                System.Threading.Interlocked.Add(ref nonApertureRetainedContactCount, nonApertureRetained);
            if (observed > 0) System.Threading.Interlocked.Add(ref observedSupportContactCount, observed);
        }

        private static bool TryClipToRim(ModifiableContactPair pair, int insideIndex, Vector3 inside,
            float x, float z, float radiusSquared, out Vector3 rimPoint)
        {
            rimPoint = default;
            var nearestDistance = float.PositiveInfinity;
            var found = false;
            for (var i = 0; i < pair.contactCount; i++)
            {
                if (i == insideIndex) continue;
                var outside = pair.GetPoint(i);
                var ox = outside.x - x; var oz = outside.z - z;
                if (ox * ox + oz * oz <= radiusSquared + .000001f) continue;
                var distance = (outside - inside).sqrMagnitude;
                if (distance >= nearestDistance) continue;
                var dx = inside.x - outside.x; var dz = inside.z - outside.z;
                var a = dx * dx + dz * dz;
                if (a < .000001f) continue;
                var b = 2f * (ox * dx + oz * dz);
                var c = ox * ox + oz * oz - radiusSquared;
                var discriminant = b * b - 4f * a * c;
                if (discriminant < 0f) continue;
                var t = (-b - Mathf.Sqrt(discriminant)) / (2f * a);
                rimPoint = Vector3.LerpUnclamped(outside, inside, Mathf.Clamp01(t));
                nearestDistance = distance;
                found = true;
            }
            return found;
        }
    }
}
