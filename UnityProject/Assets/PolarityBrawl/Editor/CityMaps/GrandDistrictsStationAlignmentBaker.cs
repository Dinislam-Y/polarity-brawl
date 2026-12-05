using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsStationAlignmentBaker
    {
        [Serializable] private class Quad { public float x, z, width, depth; }
        [Serializable] private class Plan { public int revision; public Quad[] quads; }

        public static string Bake(string path)
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.isDirty || scene.path != "Assets/PolarityBrawl/Scenes/CityMaps/CityGrandDistricts.unity")
                throw new InvalidOperationException("Require the clean saved Grand Districts scene outside Play Mode.");
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(path));
            if (plan == null || plan.revision != 42 || plan.quads == null || plan.quads.Length != 8)
                throw new InvalidOperationException("Unexpected station alignment plan.");
            var transforms = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            var platforms = transforms.Where(t => t.name == "StationPlatform").ToArray();
            if (platforms.Length != 4 || transforms.Any(t => t.name.StartsWith("StationPlatformExtension_", StringComparison.Ordinal))
                || scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<RuntimeCollectibleBody>(true)).Count() != 3438)
                throw new InvalidOperationException("Unexpected station/platform roster.");
            foreach (var q in plan.quads)
            {
                if (!float.IsFinite(q.x) || !float.IsFinite(q.z)
                    || !((q.width == 10 && q.depth == 13.7f) || (q.width == 13.7f && q.depth == 10)))
                    throw new InvalidOperationException("Invalid extension dimensions.");
                var platform = platforms.OrderBy(t => Vector3.SqrMagnitude(t.position - new Vector3(q.x, .145f, q.z))).First();
                var b = platform.GetComponent<Renderer>().bounds;
                if (platform.GetComponentsInChildren<Collider>().Length != 0 || platform.GetComponent<Renderer>().sharedMaterial == null
                    || Mathf.Abs(Mathf.Max(b.size.x, b.size.z) - 25.8f) > .02f
                    || Mathf.Abs(Mathf.Min(b.size.x, b.size.z) - 13.7f) > .02f
                    || Mathf.Abs(Vector2.Distance(new Vector2(b.center.x, b.center.z), new Vector2(q.x, q.z)) - 17.9f) > .02f)
                    throw new InvalidOperationException("Source platform geometry changed.");
            }
            for (var i = 0; i < plan.quads.Length; i++)
            {
                var q = plan.quads[i];
                var platform = platforms.OrderBy(t => Vector3.SqrMagnitude(t.position - new Vector3(q.x, .145f, q.z))).First();
                P.Surface(platform.parent, "StationPlatformExtension_" + i, new Vector2(q.x, q.z),
                    new Vector2(q.width, q.depth), .145f, platform.GetComponent<Renderer>().sharedMaterial);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save station extensions.");
            return "Saved eight station extension surfaces; preserved 3438 bodies.";
        }
    }
}
