using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

namespace PolarityBrawl.Runtime
{
    public readonly struct CaptureSurfaceContact
    {
        public readonly Vector3 point;
        public readonly Vector3 normal;
        public readonly float separation;
        public CaptureSurfaceContact(Vector3 point, Vector3 normal, float separation)
        { this.point = point; this.normal = normal; this.separation = separation; }
    }

    // Capture uses the painted mesh, not the empty corners of its locomotion proxy.
    // Static mesh data is shared; deformed skins are sampled only for nearby candidates.
    internal sealed class CollectibleCaptureGeometry : IDisposable
    {
        private sealed class MeshData
        {
            public Vector3[] vertices;
            public int[] triangles;
            public int[] edges;
        }

        private sealed class Source
        {
            public Renderer renderer;
            public Transform transform;
            public MeshData data;
            public SkinnedMeshRenderer skin;
            public Mesh baked;
            public readonly List<Vector3> deformed = new();
            public Vector3[] deformedCopy;
            public Vector3[] world;
            public Matrix4x4 matrix;
            public bool wasActive;
        }

        private static readonly Dictionary<Mesh, MeshData> SharedMeshes = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearSharedMeshes() => SharedMeshes.Clear();
        private static readonly ProfilerMarker GeometryUpdateMarker = new("PB.Capture.GeometryUpdate");
        private readonly Rigidbody body;
        private List<CaptureSurfaceContact> supportPoints;
        private List<CaptureSurfaceContact> selectedPoints;
        private List<Vector2> floorPoints;
        private List<Vector2> uniqueFloorPoints;
        private List<Vector2> supportHull;
        private static readonly ProfilerMarker SupportMarker = new("PB.Capture.Support");
        private readonly List<Source> sources = new();
        private int frame = -1;
        private float fixedTime = float.NaN;
        private Bounds worldBounds;
        private float projectedDiameter = float.PositiveInfinity;
        private bool hasGeometry;

        public CollectibleCaptureGeometry(RuntimeCollectibleBody owner)
        {
            body = owner.Body;
            foreach (var filter in owner.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.GetComponentInParent<RuntimeCollectibleBody>() != owner) continue;
                var renderer = filter.GetComponent<Renderer>();
                if (renderer == null || filter.sharedMesh == null) continue;
                sources.Add(new Source { renderer = renderer, transform = filter.transform,
                    data = ReadMesh(filter.sharedMesh, owner.MapCaptureGeometry) });
            }
            foreach (var skin in owner.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.GetComponentInParent<RuntimeCollectibleBody>() != owner || skin.sharedMesh == null) continue;
                sources.Add(new Source { renderer = skin, transform = skin.transform,
                    data = ReadMesh(skin.sharedMesh, owner.MapCaptureGeometry), skin = skin,
                    baked = new Mesh { name = "Capture pose (transient)", hideFlags = HideFlags.DontSave } });
            }
        }

        private static MeshData ReadMesh(Mesh mesh, CaptureGeometryLibrary mapLibrary)
        {
            if (SharedMeshes.TryGetValue(mesh, out var data)) return data;
            CaptureGeometryLibrary.Entry entry;
            if (mapLibrary != null && mapLibrary.TryGetEntry(mesh, out entry))
                data = new MeshData { vertices = entry.vertices, triangles = entry.triangles };
            else if (CaptureGeometryLibrary.TryGet(mesh, out entry))
                data = new MeshData { vertices = entry.vertices, triangles = entry.triangles };
            else if (mesh.isReadable)
                data = new MeshData { vertices = mesh.vertices, triangles = mesh.triangles };
            else
                throw new InvalidOperationException("Capture geometry library is missing mesh: " + mesh.name);
            // Preserve first occurrence/orientation; shared triangle edges need only
            // one exact intersection evaluation. Vertices are not decimated.
            var edges = new List<int>();
            var seen = new HashSet<ulong>();
            for (var i = 0; i + 2 < data.triangles.Length; i += 3)
            {
                AddEdge(data.triangles[i], data.triangles[i + 1]);
                AddEdge(data.triangles[i + 1], data.triangles[i + 2]);
                AddEdge(data.triangles[i + 2], data.triangles[i]);
            }
            data.edges = edges.ToArray();
            void AddEdge(int a, int b)
            {
                var key = ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
                if (seen.Add(key)) { edges.Add(a); edges.Add(b); }
            }
            SharedMeshes.Add(mesh, data);
            return data;
        }

        public Bounds WorldBounds { get { Update(); return worldBounds; } }
        public bool HasGeometry { get { Update(); return hasGeometry; } }
        public float ProjectedDiameter { get { Update(); ComputeProjectedDiameter(); return projectedDiameter; } }

        // Eligibility needs a yes/no, not the exact diameter. The world XZ
        // diagonal of the bounds encloses every vertex, so when it fits the
        // capture diameter the exact pass is unnecessary. Otherwise the
        // original exact value decides — identical results, cheaper acceptance.
        public bool IsDiameterWithin(float diameter)
        {
            Update();
            if (hasGeometry && diameter > 0f)
            {
                var extents = worldBounds.extents;
                if (extents.x * extents.x + extents.z * extents.z <= diameter * diameter * .25f)
                    return true;
            }
            return ProjectedDiameter <= diameter;
        }

        private bool diameterComputed;

        private void ComputeProjectedDiameter()
        {
            if (diameterComputed) return;
            diameterComputed = true;
            // Kept inside the same marker so geometry accounting still covers
            // every vertex pass — the work is deferred, not hidden.
            using var sample = GeometryUpdateMarker.Auto();
            // The whole current silhouette must fit; a narrow end or trunk is
            // no longer an alternative admission path for an oversized body.
            var radiusSquared = 0f;
            foreach (var source in sources)
            {
                if (!source.wasActive || source.world == null) continue;
                foreach (var world in source.world)
                {
                    var p = world - worldBounds.center;
                    radiusSquared = Mathf.Max(radiusSquared, p.x * p.x + p.z * p.z);
                }
            }
            projectedDiameter = hasGeometry ? 2f * Mathf.Sqrt(radiusSquared) : float.PositiveInfinity;
        }

        private bool Active(Source source) => source.renderer != null && source.renderer.enabled &&
            source.renderer.gameObject.activeInHierarchy;

        private void Update()
        {
            // Rigid meshes keep the same exact envelope while their source poses do
            // not change. Frame/fixed-step changes invalidate animated skins only.
            // Inspect each child source: the root alone misses moving wheels/parts
            // and renderer changes made within the same rendered frame.
            var nextFrame = Time.frameCount;
            var nextFixedTime = Time.fixedTime;
            var newStep = frame != nextFrame || fixedTime != nextFixedTime;
            // An explicit InvalidateWorkshopPose() (or first update) forces a full
            // recompute even when every source pose happens to compare equal.
            var changed = frame < 0;
            foreach (var source in sources)
            {
                var active = Active(source);
                var matrix = active ? source.transform.localToWorldMatrix : default;
                changed |= active != source.wasActive || active &&
                    (source.world == null || !source.matrix.Equals(matrix) || source.skin != null && newStep);
                source.wasActive = active;
                source.matrix = matrix;
            }
            frame = nextFrame;
            fixedTime = nextFixedTime;
            if (!changed) return;
            using var sample = GeometryUpdateMarker.Auto();
            // Typed array loops + scalar min/max replace the per-vertex
            // interface indexer and per-point Encapsulate calls that dominated
            // this pass. SetMinMax applies the same min/max compares and one
            // center/extents derivation as the final Encapsulate state — equal
            // by construction, not formally proven bit-identical.
            hasGeometry = false;
            var corrupt = false;
            var mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var source in sources)
            {
                if (!source.wasActive) continue;
                Vector3[] vertices;
                int vertexCount;
                if (source.skin != null)
                {
                    source.skin.BakeMesh(source.baked, true);
                    source.baked.GetVertices(source.deformed);
                    vertexCount = source.deformed.Count;
                    if (source.deformedCopy == null || source.deformedCopy.Length < vertexCount)
                        source.deformedCopy = new Vector3[vertexCount];
                    source.deformed.CopyTo(source.deformedCopy);
                    vertices = source.deformedCopy;
                }
                else
                {
                    vertices = source.data.vertices;
                    vertexCount = vertices.Length;
                }
                if (source.world == null || source.world.Length != vertexCount)
                    source.world = new Vector3[vertexCount];
                var world = source.world;
                var toWorld = source.matrix;
                for (var index = 0; index < vertexCount; index++)
                {
                    var w = toWorld.MultiplyPoint3x4(vertices[index]);
                    world[index] = w;
                    // A non-finite component (NaN compares false everywhere,
                    // ±inf poisons extents) must fail admission outright rather
                    // than silently shrink the bounds around corrupted data.
                    if (!(w.x > float.NegativeInfinity && w.x < float.PositiveInfinity &&
                          w.y > float.NegativeInfinity && w.y < float.PositiveInfinity &&
                          w.z > float.NegativeInfinity && w.z < float.PositiveInfinity))
                        corrupt = true;
                    if (w.x < mn.x) mn.x = w.x;
                    if (w.y < mn.y) mn.y = w.y;
                    if (w.z < mn.z) mn.z = w.z;
                    if (w.x > mx.x) mx.x = w.x;
                    if (w.y > mx.y) mx.y = w.y;
                    if (w.z > mx.z) mx.z = w.z;
                }
                hasGeometry |= vertexCount > 0;
            }
            if (corrupt) hasGeometry = false;
            if (hasGeometry) worldBounds.SetMinMax(mn, mx);
            // The exact projected diameter is computed on demand
            // (ComputeProjectedDiameter) — bounds alone often answer
            // eligibility without a second vertex pass.
            diameterComputed = false;
        }

        public bool FitsInside(Vector3 center, float radius)
        {
            Update();
            if (!hasGeometry || radius <= 0f) return false;
            var radiusSquared = radius * radius;
            foreach (var source in sources)
            {
                if (!source.wasActive) continue;
                foreach (var point in source.world)
                    if (!Inside(point, center, radiusSquared)) return false;
            }
            return true;
        }

        // Contacts are generated before visible vertices cross the floor: PhysX's
        // contact offset must not become an invisible ledge under tyres or a trunk.
        public bool SurfaceSectionFits(Vector3 center, float radius, float surfaceY)
        {
            Update();
            if (!hasGeometry || worldBounds.min.y > surfaceY + .04f || worldBounds.max.y < surfaceY)
                return false;
            // Speculative contacts within the solver margin are not solid geometry.
            // At rest the collision proxy may leave a small visible gap, so sample
            // its near-floor band. Once entering, use the real ground plane exactly.
            var planeY = worldBounds.min.y > surfaceY ? surfaceY + .04f : surfaceY;
            var radiusSquared = radius * radius;
            foreach (var source in sources)
            {
                if (!source.wasActive) continue;
                foreach (var point in source.world)
                    if (point.y <= planeY && !Inside(point, center, radiusSquared)) return false;
                var edges = source.data.edges;
                for (var i = 0; i < edges.Length; i += 2)
                    if (!EdgeFits(source.world[edges[i]], source.world[edges[i + 1]])) return false;
            }
            return true;

            bool EdgeFits(Vector3 a, Vector3 b)
            {
                if ((a.y <= planeY) == (b.y <= planeY)) return true;
                return Inside(a + (b - a) * ((planeY - a.y) / (b.y - a.y)), center, radiusSquared);
            }
        }

        public CaptureSurfaceContact[] SurfaceSupportPoints(Vector3 center, float radius, float surfaceY, out bool centreSupported) =>
            SurfaceSupport(center, radius, surfaceY, out centreSupported).ToArray();

        public CaptureSurfaceContacts SurfaceSupport(Vector3 center, float radius, float surfaceY, out bool centreSupported)
        {
            using var sample = SupportMarker.Auto();
            Update();
            // No geometry (empty, disabled, or non-finite verts): the loops
            // below would emit contacts from absent or corrupt world data.
            if (!hasGeometry)
            {
                centreSupported = false;
                return default;
            }
            var points = supportPoints ??= new List<CaptureSurfaceContact>(128);
            points.Clear();
            var radiusSquared = radius * radius;
            foreach (var source in sources)
            {
                if (!source.wasActive) continue;
                foreach (var p in source.world)
                    AddPoint(p);
                var edges = source.data.edges;
                for (var i = 0; i < edges.Length; i += 2)
                    AddRimIntersections(source.world[edges[i]], source.world[edges[i + 1]]);
            }
            centreSupported = CentreSupported(points, body.worldCenterOfMass);
            if (points.Count == 0) return default;
            // Keep the deepest point and a spread of real support locations. Preserve
            // their height: replacing penetration with a constant lets bodies tunnel.
            var first = points[0];
            foreach (var p in points) if (p.separation < first.separation) first = p;
            var result = selectedPoints ??= new List<CaptureSurfaceContact>(4);
            result.Clear();
            result.Add(first);
            while (result.Count < 4)
            {
                var farthest = first; var best = .000001f;
                foreach (var p in points)
                {
                    var distance = float.PositiveInfinity;
                    foreach (var q in result)
                        distance = Mathf.Min(distance, (p.point - q.point).sqrMagnitude);
                    if (distance > best) { best = distance; farthest = p; }
                }
                if (best <= .000001f) break;
                result.Add(farthest);
            }
            return new CaptureSurfaceContacts(result);

            void AddPoint(Vector3 p)
            {
                // Height rejects most verts before the radius math costs a sqrt;
                // thresholds and the produced contact are unchanged.
                var vertical = p.y - surfaceY;
                if (vertical > .04f) return;
                var delta = new Vector3(p.x - center.x, 0f, p.z - center.z);
                var distance = delta.magnitude;
                var radial = radius - distance;
                // Solid ground is outside the cylinder AND below its top. Select
                // the nearest real boundary, including the wall below the lip.
                if (radial > .04f) return;
                var floor = vertical >= radial;
                var normal = floor ? Vector3.up : (distance > .000001f ? -delta / distance : Vector3.up);
                points.Add(new CaptureSurfaceContact(p, normal, Mathf.Max(vertical, radial)));
            }
            void AddRimIntersections(Vector3 a, Vector3 b)
            {
                var delta = b - a;
                if (Mathf.Abs(delta.y) > .000001f)
                {
                    var planeT = (surfaceY - a.y) / delta.y;
                    if (planeT >= 0f && planeT <= 1f) AddPoint(a + delta * planeT);
                }
                var x = a.x - center.x; var z = a.z - center.z;
                var aa = delta.x * delta.x + delta.z * delta.z;
                if (aa < .0000001f) return;
                var bb = 2f * (x * delta.x + z * delta.z);
                var cc = x * x + z * z - radiusSquared;
                var discriminant = bb * bb - 4f * aa * cc;
                if (discriminant < 0f) return;
                var root = Mathf.Sqrt(discriminant);
                AddRoot((-bb - root) / (2f * aa));
                AddRoot((-bb + root) / (2f * aa));
                void AddRoot(float t)
                {
                    if (t >= 0f && t <= 1f) AddPoint(a + delta * t);
                }
            }
        }

        private bool CentreSupported(List<CaptureSurfaceContact> contacts, Vector3 centre)
        {
            var floor = floorPoints ??= new List<Vector2>(128);
            floor.Clear();
            foreach (var contact in contacts)
                if (contact.normal.y > .5f) floor.Add(new Vector2(contact.point.x, contact.point.z));
            if (floor.Count == 0) return false;
            floor.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var unique = uniqueFloorPoints ??= new List<Vector2>(128);
            unique.Clear();
            foreach (var point in floor)
                if (unique.Count == 0 || (point - unique[unique.Count - 1]).sqrMagnitude > .00000001f)
                    unique.Add(point);
            var hull = supportHull ??= new List<Vector2>(128);
            hull.Clear();
            foreach (var point in unique)
            {
                while (hull.Count >= 2 && Cross(hull[hull.Count - 1] - hull[hull.Count - 2], point - hull[hull.Count - 1]) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(point);
            }
            var lower = hull.Count;
            for (var i = unique.Count - 2; i >= 0; i--)
            {
                var point = unique[i];
                while (hull.Count > lower && Cross(hull[hull.Count - 1] - hull[hull.Count - 2], point - hull[hull.Count - 1]) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(point);
            }
            if (hull.Count > 1) hull.RemoveAt(hull.Count - 1);
            var c = new Vector2(centre.x, centre.z);
            if (hull.Count == 1) return (hull[0] - c).sqrMagnitude <= .0004f;
            var inside = hull.Count >= 3;
            for (var i = 0; i < hull.Count; i++)
            {
                var a = hull[i]; var edge = hull[(i + 1) % hull.Count] - a;
                if (Cross(edge, c - a) < 0f) inside = false;
                if (edge.sqrMagnitude > .00000001f &&
                    (c - (a + edge * Mathf.Clamp01(Vector2.Dot(c - a, edge) / edge.sqrMagnitude))).sqrMagnitude <= .0004f)
                    return true;
            }
            return inside;
            static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        }

        private static bool Inside(Vector3 point, Vector3 center, float radiusSquared)
        {
            var x = point.x - center.x;
            var z = point.z - center.z;
            return x * x + z * z <= radiusSquared + 0.000001f;
        }

#if UNITY_EDITOR
        public void InvalidateWorkshopPose() => frame = -1;
        public float CopyWorkshopSection(float surfaceY,List<Vector3> segments)
        {
            Update();segments.Clear();
            float plane=worldBounds.min.y>surfaceY?surfaceY+.04f:surfaceY;
            foreach(var source in sources)
            {
                if(!Active(source)||source.world==null)continue;
                var triangles=source.data.triangles;
                for(int index=0;index+2<triangles.Length;index+=3)
                {
                    var a=source.world[triangles[index]];var b=source.world[triangles[index+1]];var c=source.world[triangles[index+2]];
                    Vector3 first=default,second=default;int count=0;Cross(a,b);Cross(b,c);Cross(c,a);
                    if(count>=2){segments.Add(first);segments.Add(second);}
                    void Cross(Vector3 p,Vector3 q)
                    {
                        if((p.y<=plane)==(q.y<=plane))return;
                        var value=p+(q-p)*((plane-p.y)/(q.y-p.y));
                        if(count++==0)first=value;else second=value;
                    }
                }
            }
            return plane;
        }
        public void CopyWorkshopVertices(List<Vector3> target)
        {
            Update(); target.Clear();
            foreach(var source in sources)
                if(Active(source) && source.world!=null) target.AddRange(source.world);
        }
#endif
        public void Dispose()
        {
            foreach (var source in sources)
                if (source.baked != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(source.baked);
                    else UnityEngine.Object.DestroyImmediate(source.baked);
                }
        }
    }
}
