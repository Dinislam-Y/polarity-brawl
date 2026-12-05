using System;
using System.Linq;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Saved, visual-only coastline outside the existing radius-aware arena boundary.</summary>
    public static class GrandDistrictsIslandQuayBaker
    {
        public const string RootName = "IslandQuay_VisualOnly";
        public const float LandEdge = 320f;
        public const float ShoreEdge = 332f;
        public const float OceanExtent = 800f;
        public const float WaterY = -.65f;
        private const string Materials = "Assets/PolarityBrawl/Art/Project/GrandDistricts/FullMap/Materials/";

        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath || scene.isDirty)
                throw new InvalidOperationException("Open saved Grand Districts in Edit Mode.");
            if (scene.GetRootGameObjects().Any(g => g.name == RootName || g.name == "CityContinuation_VisualOnly"))
                throw new InvalidOperationException("A perimeter alternative already exists.");
            var pavement = SavedMaterial("Sidewalk");
            var stone = SavedMaterial("RailBallast");
            var water = SavedMaterial("Water");
            if (water.GetFloat("_Surface") != 0)
                throw new InvalidOperationException("Exterior water must be opaque to hide the underground cavity.");
            var root = new GameObject(RootName).transform;
            var ocean = Child(root, "OpaqueExteriorWater");
            var promenade = Child(root, "StonePromenade");
            var wall = Child(root, "SeawallAndCoping");
            var joints = Child(root, "PavingJoints");
            var quayCentre = (LandEdge + ShoreEdge) * .5f;
            var oceanCentre = (ShoreEdge + OceanExtent) * .5f;
            foreach (var sign in new[] {-1, 1})
            {
                // The water is a ring, never a plane underneath the aperture.
                // Adjacent patches share edges without coplanar overlap.
                Surface(ocean, "EastWestSea", new Vector3(sign * oceanCentre, WaterY, 0),
                    new Vector2(OceanExtent - ShoreEdge, OceanExtent * 2), water);
                Surface(ocean, "NorthSouthSea", new Vector3(0, WaterY, sign * oceanCentre),
                    new Vector2(ShoreEdge * 2, OceanExtent - ShoreEdge), water);
                Surface(promenade, "EastWestWalk", new Vector3(sign * quayCentre, .121f, 0),
                    new Vector2(ShoreEdge - LandEdge, ShoreEdge * 2), pavement);
                Surface(promenade, "NorthSouthWalk", new Vector3(0, .121f, sign * quayCentre),
                    new Vector2(LandEdge * 2, ShoreEdge - LandEdge), pavement);
                Box(wall, "EastWestStoneFace", new Vector3(sign * (ShoreEdge - .4f), -1.38f, 0),
                    new Vector3(.8f, 3, ShoreEdge * 2), stone);
                Box(wall, "NorthSouthStoneFace", new Vector3(0, -1.38f, sign * (ShoreEdge - .4f)),
                    new Vector3(ShoreEdge * 2 - 1.6f, 3, .8f), stone);
                Box(wall, "EastWestCoping", new Vector3(sign * (ShoreEdge - .4f), .32f, 0),
                    new Vector3(.8f, .4f, ShoreEdge * 2), pavement);
                Box(wall, "NorthSouthCoping", new Vector3(0, .32f, sign * (ShoreEdge - .4f)),
                    new Vector3(ShoreEdge * 2 - 1.6f, .4f, .8f), pavement);
                for (var along = -320; along <= 320; along += 16)
                {
                    Surface(joints, "EastWestPavingJoint", new Vector3(sign * quayCentre, .123f, along),
                        new Vector2(11.2f, .055f), stone);
                    Surface(joints, "NorthSouthPavingJoint", new Vector3(along, .123f, sign * quayCentre),
                        new Vector2(.055f, 11.2f), stone);
                }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return new {renderers = root.GetComponentsInChildren<Renderer>().Length,
                colliders = root.GetComponentsInChildren<Collider>().Length,
                landEdge = LandEdge, shoreEdge = ShoreEdge, oceanExtent = OceanExtent, waterY = WaterY};
        }

        private static Material SavedMaterial(string name)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(Materials + name + ".mat");
            if (material == null) throw new InvalidOperationException("Missing saved material " + name);
            return material;
        }

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        private static void Surface(Transform parent, string name, Vector3 position, Vector2 size, Material material)
        {
            var t = Primitive(parent, name, PrimitiveType.Quad, material);
            t.SetPositionAndRotation(position, Quaternion.Euler(90, 0, 0));
            t.localScale = new Vector3(size.x, size.y, 1);
        }

        private static void Box(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var t = Primitive(parent, name, PrimitiveType.Cube, material);
            t.position = position;
            t.localScale = size;
        }

        private static Transform Primitive(Transform parent, string name, PrimitiveType kind, Material material)
        {
            var g = GameObject.CreatePrimitive(kind);
            g.name = name;
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            var renderer = g.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            g.isStatic = true;
            return g.transform;
        }
    }
}
