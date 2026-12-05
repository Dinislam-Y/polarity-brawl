using System;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsStreetHierarchyBaker
    {
        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts Edit Mode required.");
            Canvas.ForceUpdateCanvases();
            UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>().ValidateOrThrow();
            var root = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Single(t => t.name == "PermanentSurfaces");
            var surfaces = root.GetComponentsInChildren<Renderer>();
            var roads = surfaces.Where(r => r.name == "RoadSurface").ToArray();
            var walks = surfaces.Where(r => r.name == "SidewalkAndBridgeSupport").ToArray();
            float Width(Renderer r) => Mathf.Min(r.transform.localScale.x, r.transform.localScale.y);
            if (roads.Length != 234 || walks.Length != 234 || roads.Any(r => Mathf.Abs(Width(r)-11) > .01f && Mathf.Abs(Width(r)-22) > .01f))
                throw new InvalidOperationException("Unexpected road baseline; do not apply the width pass twice.");
            var local = roads.Where(r => Width(r) < 12).ToArray();
            var sidewalks = local.Select(r => walks.Single(w => (w.transform.position-r.transform.position).XZSquared() < .001f && Mathf.Abs(Width(w)-17) < .01f)).ToArray();
            var steel = surfaces.Where(r => r.name == "SteelRailX" || r.name == "SteelRailZ").ToArray();
            if (steel.Length != 8 || steel.Any(r => Mathf.Abs(Width(r)-.12f) > .001f)) throw new InvalidOperationException("Unexpected steel baseline.");
            void SetWidth(Renderer r, float width)
            {
                var s = r.transform.localScale;
                if (s.x < s.y) s.x = width; else s.y = width;
                r.transform.localScale = s;
            }
            foreach (var r in local) SetWidth(r, 7);
            foreach (var r in sidewalks) SetWidth(r, 13);
            var steelMaterial = P.SurfaceMaterial("RailSteel", new Color32(226,232,233,255));
            foreach (var r in steel) { SetWidth(r,.24f); r.sharedMaterial = steelMaterial; }
            P.SurfaceMaterial("RailBallast", new Color32(91,99,104,255));
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Scene save failed.");
            return new { localRoads=local.Length, localWidth=7, sidewalks=sidewalks.Length, sidewalkWidth=13, arterials=roads.Length-local.Length, steelRails=steel.Length };
        }

        private static float XZSquared(this Vector3 value) => value.x*value.x + value.z*value.z;
    }
}
