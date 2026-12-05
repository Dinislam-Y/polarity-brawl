using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// Authors original, saved district surfaces above the existing support plane.
    /// Only rendering components are created. The aperture-masked material is used
    /// for every layer, including road paint, so decoration never covers the hole.
    /// </summary>
    public static class CityMapSurfaceBuilder
    {
        private const string AssetRoot = "Assets/PolarityBrawl/Art/Project/CityMaps";
        private const string SurfaceShader = "PolarityBrawl/Aperture Masked Lit";
        private static readonly float[] DowntownAxes = { -34f, -10f, 14f, 38f };
        private static readonly float[] HarborAxes = { -32f, 0f, 32f };
        private static readonly string[] DistrictNames = { "Downtown", "Harbor", "Gardens" };

        /// <summary>
        /// Creates a new district surface root beneath parent. The caller owns
        /// replacement of an earlier root, scene saving, and AssetDatabase.SaveAssets.
        /// mapIndex: 0 = Downtown; 1 = Harbor; 2 = Gardens.
        /// </summary>
        public static Transform Build(int mapIndex, Transform parent)
        {
            ValidateMap(mapIndex);
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            var shader = Shader.Find(SurfaceShader);
            if (shader == null) throw new InvalidOperationException("City surfaces require " + SurfaceShader);

            EnsureFolder(AssetRoot + "/Materials");
            EnsureFolder(AssetRoot + "/Meshes/" + DistrictNames[mapIndex]);
            var root = new GameObject("CitySurfaces_" + DistrictNames[mapIndex]).transform;
            root.SetParent(parent, false);
            var builder = new DistrictBuilder(mapIndex, root, shader);
            switch (mapIndex)
            {
                case 0: BuildDowntown(builder); break;
                case 1: BuildHarbor(builder); break;
                default: BuildGardens(builder); break;
            }
            builder.Save();
            return root;
        }

        /// <summary>
        /// Distance in metres to the nearest authored route centreline. This is an
        /// editor placement aid, not navigation, collision, or a runtime authority.
        /// Downtown roads have half-width 3.5; Harbor roads 4; Gardens ring 3.5
        /// and cardinal spokes 3. The Gardens plaza is an additional open surface.
        /// </summary>
        public static float RoadDistance(int mapIndex, Vector2 point)
        {
            ValidateMap(mapIndex);
            var distance = float.PositiveInfinity;
            if (mapIndex == 0)
            {
                foreach (var axis in DowntownAxes)
                    distance = Mathf.Min(distance, Mathf.Abs(point.x - axis), Mathf.Abs(point.y - axis));
            }
            else if (mapIndex == 1)
            {
                foreach (var axis in HarborAxes) distance = Mathf.Min(distance, Mathf.Abs(point.x - axis));
                distance = Mathf.Min(distance, Mathf.Abs(point.y - 34f), Mathf.Abs(point.y + 34f));
            }
            else
            {
                distance = Mathf.Min(Mathf.Abs(point.magnitude - 30f), Mathf.Abs(point.x), Mathf.Abs(point.y));
            }
            return distance;
        }

        /// <summary>True on route paving (or the central Gardens plaza), inside the arena.</summary>
        public static bool IsRoad(int mapIndex, Vector2 point)
        {
            ValidateMap(mapIndex);
            if (Mathf.Abs(point.x) > 56f || Mathf.Abs(point.y) > 56f ||
                Mathf.Abs(point.x) + Mathf.Abs(point.y) > 108f) return false;
            if (mapIndex == 2)
                return point.sqrMagnitude <= 121f || Mathf.Abs(point.magnitude - 30f) <= 3.5f ||
                       Mathf.Abs(point.x) <= 3f || Mathf.Abs(point.y) <= 3f;
            return RoadDistance(mapIndex, point) <= (mapIndex == 0 ? 3.5f : 4f);
        }

        private static void BuildDowntown(DistrictBuilder b)
        {
            var basePaving = b.Layer("BlockPaving", Hex(0x8d9d9f));
            var sidewalk = b.Layer("Sidewalk", Hex(0xb1bfc0));
            var road = b.Layer("Road", Hex(0x536e80));
            var paint = b.Layer("RoadPaint", Hex(0xe7e3bf));
            var lawn = b.Layer("PocketLawn", Hex(0x6c9772));
            var plaza = b.Layer("PlazaPaving", Hex(0xc9c2aa));
            var accent = b.Layer("PlazaInlay", Hex(0x799ca6));
            basePaving.Rect(0f, 0f, 112f, 112f, .128f);

            // Every block has a light pavement edge; broad faces stay deliberately
            // quiet beneath the dense, colorful imported target silhouettes.
            var lows = new[] { -56f, -30.5f, -6.5f, 17.5f, 41.5f };
            var highs = new[] { -37.5f, -13.5f, 10.5f, 34.5f, 56f };
            for (var x = 0; x < lows.Length; x++)
            for (var z = 0; z < lows.Length; z++)
            {
                var cx = (lows[x] + highs[x]) * .5f;
                var cz = (lows[z] + highs[z]) * .5f;
                var width = highs[x] - lows[x];
                var depth = highs[z] - lows[z];
                sidewalk.Rect(cx, cz, width, depth, .141f);
                basePaving.Rect(cx, cz, width - 4.4f, depth - 4.4f, .144f);
                if ((x == 1 && z == 3) || (x == 3 && z == 1))
                {
                    lawn.Rect(cx, cz, width - 5.2f, depth - 5.2f, .147f);
                    plaza.Rect(cx, cz, 2.1f, depth - 4.4f, .15f);
                    plaza.Rect(cx, cz, width - 4.4f, 2.1f, .15f);
                }
            }

            // The central city square supports the existing spawn around (0, 2).
            plaza.Rect(2f, 2f, 12.6f, 12.6f, .15f);
            accent.Rect(2f, -3.4f, 10.8f, .3f, .153f);
            accent.Rect(2f, 7.4f, 10.8f, .3f, .153f);
            accent.Rect(-3.4f, 2f, .3f, 10.8f, .153f);
            accent.Rect(7.4f, 2f, .3f, 10.8f, .153f);

            foreach (var axis in DowntownAxes)
            {
                road.Rect(axis, 0f, 7f, 112f, .136f);
                road.Rect(0f, axis, 112f, 7f, .136f);
                for (var t = -51f; t <= 51f; t += 5f)
                {
                    // Intersection centres and their crosswalks remain unpainted.
                    if (DistanceToAxes(t, DowntownAxes) < 7.3f) continue;
                    paint.Rect(axis, t, .16f, 2.1f, .157f);
                    paint.Rect(t, axis, 2.1f, .16f, .157f);
                }
            }

            foreach (var x in DowntownAxes)
            foreach (var z in DowntownAxes)
            {
                // Four short crossings per junction, with clear unmarked asphalt
                // between them and no checkerboard texture across the road network.
                for (var stripe = -2; stripe <= 2; stripe++)
                {
                    var across = stripe * 1.1f;
                    paint.Rect(x + across, z - 5f, .66f, 1.45f, .158f);
                    paint.Rect(x + across, z + 5f, .66f, 1.45f, .158f);
                    paint.Rect(x - 5f, z + across, 1.45f, .66f, .158f);
                    paint.Rect(x + 5f, z + across, 1.45f, .66f, .158f);
                }
            }
        }

        private static void BuildHarbor(DistrictBuilder b)
        {
            var concrete = b.Layer("Concrete", Hex(0x899b9d));
            var road = b.Layer("Road", Hex(0x4c6572));
            var shoulder = b.Layer("Shoulder", Hex(0xadb8b3));
            var apron = b.Layer("WarehouseApron", Hex(0x9caeae));
            var dock = b.Layer("DockPaving", Hex(0xb69b79));
            var dockJoint = b.Layer("DockJoints", Hex(0xa38d73));
            var paint = b.Layer("RoadPaint", Hex(0xe5d5a3));
            var teal = b.Layer("ServiceInlay", Hex(0x5f9093));
            concrete.Rect(0f, 0f, 112f, 112f, .128f);

            foreach (var x in HarborAxes)
            {
                shoulder.Rect(x, 0f, 11f, 112f, .135f);
                road.Rect(x, 0f, 8f, 112f, .141f);
                for (var z = -50f; z <= 50f; z += 6f)
                {
                    if (Mathf.Abs(Mathf.Abs(z) - 34f) < 7f) continue;
                    paint.Rect(x, z, .17f, 2.8f, .156f);
                }
            }
            foreach (var z in new[] { -34f, 34f })
            {
                shoulder.Rect(0f, z, 112f, 11f, .135f);
                road.Rect(0f, z, 112f, 8f, .141f);
                for (var x = -50f; x <= 50f; x += 6f)
                {
                    if (DistanceToAxes(x, HarborAxes) < 7f) continue;
                    paint.Rect(x, z, 2.8f, .17f, .156f);
                }
            }

            // Four large courts and sparse loading-bay hatch bands define the port
            // without suggesting extra barriers or adding noisy floor decoration.
            foreach (var x in new[] { -16f, 16f })
            foreach (var z in new[] { -17f, 17f })
            {
                apron.Rect(x, z, 19f, 23f, .138f);
                teal.Rect(x, z - 10.65f, 16f, .5f, .148f);
                for (var stripe = -3; stripe <= 3; stripe++)
                    paint.Rect(x + stripe * 2f, z + 10f, .27f, 2f, .152f, 38f);
                // Parking outlines stay on one court edge, leaving broad loading room.
                for (var slot = -1; slot <= 1; slot++)
                {
                    var parkingZ = z + slot * 4.5f;
                    paint.Rect(x - 7.2f, parkingZ, 3.6f, .11f, .151f);
                }
            }

            // The eastern promenade is supported, walkable dock paving. It is not
            // represented as deceptive water that the player could drive across.
            dock.Rect(48f, 0f, 16f, 112f, .143f);
            for (var z = -48f; z <= 48f; z += 8f)
                dockJoint.Rect(48f, z, 15f, .1f, .146f);
            foreach (var x in new[] { 43f, 48f, 53f }) dockJoint.Rect(x, 0f, .08f, 110f, .146f);
            paint.Rect(54.5f, 0f, .3f, 105f, .153f);
            teal.Rect(41f, 0f, .45f, 112f, .15f);

            // Extend both road crossings onto the quay as broad service entrances.
            foreach (var z in new[] { -34f, 34f })
            {
                apron.Rect(46f, z, 12f, 8f, .149f);
                for (var stripe = -2; stripe <= 2; stripe++)
                    paint.Rect(49f, z + stripe * 1.15f, 1.5f, .6f, .158f);
            }
        }

        private static void BuildGardens(DistrictBuilder b)
        {
            var grass = b.Layer("Lawn", Hex(0x739978));
            var grassShade = b.Layer("LawnShade", Hex(0x6c9372));
            var edge = b.Layer("PathEdge", Hex(0xb3b490));
            var path = b.Layer("SandPath", Hex(0xc6bf96));
            var plaza = b.Layer("PlazaPaving", Hex(0xcbd0ba));
            var seam = b.Layer("PavingSeam", Hex(0xa8b69d));
            var coral = b.Layer("FestivalCoral", Hex(0xcb8979));
            var gold = b.Layer("FestivalGold", Hex(0xcbb56c));
            var teal = b.Layer("FestivalTeal", Hex(0x72aaa2));
            grass.Rect(0f, 0f, 112f, 112f, .128f);

            // Large soft-tone lawn panels read as park planting, not tiled terrain.
            grassShade.Rect(-39f, -36f, 20f, 27f, .131f, -8f);
            grassShade.Rect(38f, 37f, 23f, 26f, .131f, 8f);
            grassShade.Disc(new Vector2(-15f, 16f), 8f, .131f, 28);
            grassShade.Disc(new Vector2(15f, -16f), 8f, .131f, 28);

            edge.Ring(Vector2.zero, 26.15f, 33.85f, .134f, 120);
            path.Ring(Vector2.zero, 26.5f, 33.5f, .14f, 120);
            edge.Rect(0f, 0f, 6.7f, 112f, .134f);
            edge.Rect(0f, 0f, 112f, 6.7f, .134f);
            path.Rect(0f, 0f, 6f, 112f, .14f);
            path.Rect(0f, 0f, 112f, 6f, .14f);

            // A central plaza leaves the spawn and all four exits open. Inlays are
            // concentrated around its perimeter, clear of the initial player focus.
            edge.Disc(Vector2.zero, 11.4f, .141f, 80);
            plaza.Disc(Vector2.zero, 11f, .146f, 80);
            seam.Ring(Vector2.zero, 5.4f, 5.49f, .149f, 80);
            seam.Ring(Vector2.zero, 8.25f, 8.34f, .149f, 80);
            var accents = new[] { coral, gold, teal };
            for (var sector = 0; sector < 12; sector++)
                accents[sector % accents.Length].Arc(Vector2.zero, 9.1f, 10.65f,
                    sector * 30f + 5f, sector * 30f + 25f, .152f, 6);

            // Four gathering aprons make the circular route feel authored while
            // keeping the connected, broad route and escape space easy to read.
            var pockets = new[]
            {
                new Vector2(0f, 30f), new Vector2(30f, 0f),
                new Vector2(0f, -30f), new Vector2(-30f, 0f)
            };
            for (var i = 0; i < pockets.Length; i++)
            {
                var pocket = pockets[i];
                edge.Disc(pocket, 5.2f, .142f, 40);
                plaza.Disc(pocket, 4.8f, .146f, 40);
                accents[i % accents.Length].Arc(pocket, 3.8f, 4.35f,
                    i * 90f + 18f, i * 90f + 72f, .151f, 12);
            }
        }

        private static float DistanceToAxes(float value, float[] axes)
        {
            var result = float.PositiveInfinity;
            foreach (var axis in axes) result = Mathf.Min(result, Mathf.Abs(value - axis));
            return result;
        }

        private static Color Hex(int value)
        {
            return new Color(((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f,
                (value & 255) / 255f, 1f);
        }

        private static void ValidateMap(int mapIndex)
        {
            if (mapIndex < 0 || mapIndex >= DistrictNames.Length)
                throw new ArgumentOutOfRangeException(nameof(mapIndex), mapIndex, "Expected district 0, 1 or 2.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var split = path.LastIndexOf('/');
            var parent = path.Substring(0, split);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(split + 1));
        }

        private sealed class DistrictBuilder
        {
            private readonly int mapIndex;
            private readonly Transform root;
            private readonly Shader shader;
            private readonly List<SurfaceLayer> layers = new List<SurfaceLayer>();

            public DistrictBuilder(int mapIndex, Transform root, Shader shader)
            {
                this.mapIndex = mapIndex;
                this.root = root;
                this.shader = shader;
            }

            public SurfaceLayer Layer(string name, Color color)
            {
                var layer = new SurfaceLayer(name, color);
                layers.Add(layer);
                return layer;
            }

            public void Save()
            {
                foreach (var layer in layers)
                {
                    if (layer.Vertices.Count == 0) continue;
                    var assetName = "PB_CITY_" + DistrictNames[mapIndex] + "_" + layer.Name;
                    var materialPath = AssetRoot + "/Materials/" + assetName + ".mat";
                    var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                    var newMaterial = material == null;
                    if (newMaterial) material = new Material(shader);
                    material.name = assetName;
                    material.shader = shader;
                    material.SetColor("_BaseColor", layer.Color);
                    material.SetColor("_Color", layer.Color);
                    material.SetFloat("_Surface", 0f);
                    material.SetFloat("_Metallic", 0f);
                    material.SetFloat("_Smoothness", .08f);
                    material.SetFloat("_AlphaClip", 0f);
                    material.SetFloat("_ZWrite", 1f);
                    material.SetFloat("_Cull", (float)CullMode.Back);
                    material.SetOverrideTag("RenderType", "Opaque");
                    material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    material.DisableKeyword("_ALPHATEST_ON");
                    material.renderQueue = 2000;
                    material.enableInstancing = true;
                    if (newMaterial) AssetDatabase.CreateAsset(material, materialPath);
                    EditorUtility.SetDirty(material);

                    var meshPath = AssetRoot + "/Meshes/" + DistrictNames[mapIndex] + "/" + assetName + ".asset";
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    var newMesh = mesh == null;
                    if (newMesh) mesh = new Mesh();
                    mesh.Clear();
                    mesh.name = assetName;
                    mesh.indexFormat = layer.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.SetVertices(layer.Vertices);
                    mesh.SetUVs(0, layer.Uvs);
                    mesh.SetTriangles(layer.Triangles, 0, true);
                    mesh.RecalculateNormals();
                    mesh.RecalculateTangents();
                    mesh.RecalculateBounds();
                    if (newMesh) AssetDatabase.CreateAsset(mesh, meshPath);
                    EditorUtility.SetDirty(mesh);

                    var surface = new GameObject(layer.Name);
                    surface.transform.SetParent(root, false);
                    surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = surface.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = true;
                    renderer.lightProbeUsage = LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                }
            }
        }

        /// <summary>
        /// Combines convex patches by material and clips them against the exact
        /// bevelled arena footprint. No temporary primitives or colliders are used.
        /// </summary>
        private sealed class SurfaceLayer
        {
            public readonly string Name;
            public readonly Color Color;
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int> Triangles = new List<int>();

            public SurfaceLayer(string name, Color color)
            {
                Name = name;
                Color = color;
            }

            public void Rect(float x, float z, float width, float depth, float y, float angle = 0f)
            {
                var radians = angle * Mathf.Deg2Rad;
                var right = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * (width * .5f);
                var forward = new Vector2(-Mathf.Sin(radians), Mathf.Cos(radians)) * (depth * .5f);
                var centre = new Vector2(x, z);
                Polygon(new List<Vector2>
                {
                    centre - right - forward, centre + right - forward,
                    centre + right + forward, centre - right + forward
                }, y);
            }

            public void Disc(Vector2 centre, float radius, float y, int segments)
            {
                var polygon = new List<Vector2>(segments);
                for (var i = 0; i < segments; i++) polygon.Add(centre + Radial(i * 360f / segments) * radius);
                Polygon(polygon, y);
            }

            public void Ring(Vector2 centre, float inner, float outer, float y, int segments)
            {
                Arc(centre, inner, outer, 0f, 360f, y, segments);
            }

            public void Arc(Vector2 centre, float inner, float outer, float fromDegrees,
                float toDegrees, float y, int segments)
            {
                for (var i = 0; i < segments; i++)
                {
                    var a = Radial(Mathf.Lerp(fromDegrees, toDegrees, i / (float)segments));
                    var next = Radial(Mathf.Lerp(fromDegrees, toDegrees, (i + 1) / (float)segments));
                    Polygon(new List<Vector2>
                    {
                        centre + a * inner, centre + a * outer,
                        centre + next * outer, centre + next * inner
                    }, y);
                }
            }

            private static Vector2 Radial(float degrees)
            {
                var radians = degrees * Mathf.Deg2Rad;
                return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
            }

            private void Polygon(List<Vector2> polygon, float y)
            {
                // x/z bounds plus |x| + |z| <= 108 cut four-metre corners from
                // a 112-metre square. All triangles remain above support y=.12.
                polygon = Clip(polygon, Vector2.right, 56f);
                polygon = Clip(polygon, Vector2.left, 56f);
                polygon = Clip(polygon, Vector2.up, 56f);
                polygon = Clip(polygon, Vector2.down, 56f);
                polygon = Clip(polygon, new Vector2(1f, 1f), 108f);
                polygon = Clip(polygon, new Vector2(-1f, 1f), 108f);
                polygon = Clip(polygon, new Vector2(1f, -1f), 108f);
                polygon = Clip(polygon, new Vector2(-1f, -1f), 108f);
                if (polygon.Count < 3) return;
                var area = 0f;
                for (var i = 0; i < polygon.Count; i++)
                {
                    var a = polygon[i];
                    var c = polygon[(i + 1) % polygon.Count];
                    area += a.x * c.y - c.x * a.y;
                }
                if (Mathf.Abs(area) < .00001f) return;
                var start = Vertices.Count;
                foreach (var point in polygon)
                {
                    Vertices.Add(new Vector3(point.x, y, point.y));
                    Uvs.Add(point * .1f);
                }
                for (var i = 1; i < polygon.Count - 1; i++)
                {
                    Triangles.Add(start);
                    Triangles.Add(start + (area > 0f ? i + 1 : i));
                    Triangles.Add(start + (area > 0f ? i : i + 1));
                }
            }

            private static List<Vector2> Clip(List<Vector2> input, Vector2 normal, float limit)
            {
                var output = new List<Vector2>(input.Count + 2);
                if (input.Count == 0) return output;
                var previous = input[input.Count - 1];
                var previousDistance = Vector2.Dot(normal, previous) - limit;
                foreach (var current in input)
                {
                    var currentDistance = Vector2.Dot(normal, current) - limit;
                    var previousInside = previousDistance <= 0f;
                    var currentInside = currentDistance <= 0f;
                    if (previousInside != currentInside)
                    {
                        var t = previousDistance / (previousDistance - currentDistance);
                        output.Add(Vector2.Lerp(previous, current, t));
                    }
                    if (currentInside) output.Add(current);
                    previous = current;
                    previousDistance = currentDistance;
                }
                return output;
            }
        }
    }
}
