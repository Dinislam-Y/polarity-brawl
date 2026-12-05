using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsArterialBaker
    {
        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth-map Edit Mode required.");
            var bindings = UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>();
            var layout = UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            var bodies = bindings.collectibleBodies;
            if (bodies.Count != 3245 || layout.Instances.Select(i => i.sourceGuid).Distinct().Count() != 618)
                throw new InvalidOperationException("Unexpected frozen root/source baseline.");
            var surface = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Single(t => t.name == "PermanentSurfaces");
            float Width(Renderer r) => Mathf.Min(r.transform.localScale.x, r.transform.localScale.y);
            var renderers = surface.GetComponentsInChildren<Renderer>();
            var roads = renderers.Where(r => r.name == "RoadSurface" && Width(r) > 16).ToArray();
            if (roads.Length != 4 || roads.Any(r => Mathf.Abs(Width(r) - 22) > .01f))
                throw new InvalidOperationException("Expected four unchanged22m arterials; pass must run once.");
            var walks = roads.Select(r => renderers.Single(w => w.name == "SidewalkAndBridgeSupport" && Vector3.Distance(w.transform.position, r.transform.position) < .1f && Mathf.Abs(Width(w) - 28) < .01f)).ToArray();
            var agents = bodies.Select(b => b.GetComponent<LivingTrafficAgent>()).Where(a => a != null).ToArray();
            if (agents.Count(a => a.Role == LivingTrafficRole.Vehicle) != 40 || agents.Count(a => a.Role == LivingTrafficRole.Person) != 10)
                throw new InvalidOperationException("Expected40vehicles and10people.");
            var beforeRadii = new[] { 131f, 136.5f, 141.9f, 147.4f, 151.7f };
            var afterRadii = new[] { 132.45f, 136.95f, 141.45f, 145.95f, 149.7f };
            var planned = new Dictionary<RuntimeCollectibleBody, Vector3>();
            var routes = new Dictionary<GrandDistrictsTrafficZone, Vector2[]>();
            foreach (var agent in agents)
            {
                var body = agent.GetComponent<RuntimeCollectibleBody>();
                var zone = agent.GetComponent<GrandDistrictsTrafficZone>();
                var property = new SerializedObject(zone).FindProperty("pedestrianRoute");
                if (property.arraySize != 4) throw new InvalidOperationException("Unexpected route " + body.StableInstanceId);
                var old = Enumerable.Range(0,4).Select(i => property.GetArrayElementAtIndex(i).vector2Value).ToArray();
                var radius = Mathf.Abs(old[0].x);
                var index = Array.FindIndex(beforeRadii, r => Mathf.Abs(r - radius) < .02f);
                if (index < 0 || old.Any(v => Mathf.Abs(Mathf.Abs(v.x)-radius)>.02f || Mathf.Abs(Mathf.Abs(v.y)-radius)>.02f))
                    throw new InvalidOperationException("Unexpected square route " + body.StableInstanceId);
                if ((agent.Role == LivingTrafficRole.Person) != (index == 4)) throw new InvalidOperationException("Route role mismatch.");
                var ratio = afterRadii[index] / radius;
                routes.Add(zone, old.Select(v => v * ratio).ToArray());
                var position = body.transform.position;
                var delta = new Vector3(position.x * (ratio - 1), 0, position.z * (ratio - 1));
                planned.Add(body, delta);
                var truck = agent.GetComponent<CargoTruck>();
                if (truck != null) foreach (var cargo in truck.Cargo) planned.Add(cargo, delta);
            }
            var rails = bodies.Where(b => b.StableInstanceId.StartsWith("gd-bridge-",StringComparison.Ordinal) && b.StableInstanceId.Contains("-139.2-")).ToArray();
            var signs = bodies.Where(b => b.StableInstanceId.StartsWith("gd-crossing-stop-",StringComparison.Ordinal)).ToArray();
            if (rails.Length != 16 || signs.Length != 8) throw new InvalidOperationException("Expected16railings and8signs.");
            foreach (var body in rails.Concat(signs))
            {
                var p = body.VisibleWorldBounds.center;
                bool vertical = Mathf.Abs(p.x) > Mathf.Abs(p.z);
                var coordinate = vertical ? p.x : p.z;
                var centre = Mathf.Sign(coordinate) * 139.2f;
                var offset = -2 * Mathf.Sign(coordinate - centre);
                planned.Add(body, vertical ? new Vector3(offset,0,0) : new Vector3(0,0,offset));
            }
            // Preserve source geometry and relative cargo poses, including unparented cargo.
            var transforms = planned.ToDictionary(p => p.Key, p => p.Key.transform.position + p.Value);
            void Resize(Renderer r, float width)
            {
                var scale = r.transform.localScale;
                if (scale.x < scale.y) scale.x = width; else scale.y = width;
                r.transform.localScale = scale;
            }
            foreach (var r in roads) Resize(r,18);
            foreach (var r in walks) Resize(r,24);
            // Retain the old asphalt footprint at the four junctions. Long
            // bodies need its inner corners while the approaches can be narrower.
            foreach(var x in new[]{-139.2f,139.2f}) foreach(var z in new[]{-139.2f,139.2f})
                P.Surface(surface,"RoadSurface",new Vector2(x,z),new Vector2(22,22),roads[0].bounds.center.y,roads[0].sharedMaterial);
            foreach (var p in transforms)
            {
                p.Key.transform.position = p.Value;
                p.Key.Body.position = p.Value;
            }
            foreach (var p in routes)
            {
                var vehicle = p.Key.GetComponent<LivingTrafficAgent>().Role == LivingTrafficRole.Vehicle;
                p.Key.ConfigureRoute(p.Value, vehicle ? 8f : 1.3f, vehicle);
                var so = new SerializedObject(p.Key);
                so.FindProperty("vehicleDeckHalfWidth").floatValue = 8.8f;
                var radius=Mathf.Abs(p.Value[0].x);
                so.FindProperty("vehicleCornerRadius").floatValue = !vehicle ? 0f : radius < 134 ? 8f : radius > 144 ? 32f : 16f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            Physics.SyncTransforms();
            foreach (var body in planned.Keys)
            {
                var so = new SerializedObject(body);
                body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,so.FindProperty("requiredCaptureDiameterOverride").floatValue);
            }
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            var sections = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            recovery.Configure(bindings.session,bodies.Select(b => new GrandDistrictsRecovery.Slot { body=b, section=sections.Single(s => b.transform.IsChildOf(s.transform)), authoredVisualBounds=P.RenderedBounds(b.gameObject), requiredSupports=new[]{bindings.supportCollider} }).ToArray(),new[]{bindings.gameplayCamera});
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Scene save failed.");
            return new { arterials=roads.Length, roadWidth=18, sidewalkWidth=24, agents=agents.Length, movedBodies=planned.Count, bridgeRails=rails.Length, crossingSigns=signs.Length };
        }
    }
}
