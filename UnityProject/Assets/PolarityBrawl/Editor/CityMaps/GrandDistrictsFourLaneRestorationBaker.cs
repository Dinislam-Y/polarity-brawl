using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsFourLaneRestorationBaker
    {
        [Serializable] private class Route { public string id, role; public float beforeRadius, afterRadius, cornerRadius, deckHalfWidth; }
        [Serializable] private class Move { public string id, sourceGuid, targetSection; public float[] before, after, dimensions; }
        [Serializable] private class Plan { public float asphaltWidth, supportWidth; public Route[] routes; public Move[] moves; }
        [Serializable] private class Relocations { public Move[] moves; public string[] failedIds; }

        public static object Bake(string transportPath, string relocationPath, bool preflightOnly = true)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth-map Edit Mode required.");
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(transportPath));
            var relocations = JsonUtility.FromJson<Relocations>(File.ReadAllText(relocationPath));
            if (plan.asphaltWidth != 18 || plan.supportWidth != 24 || plan.routes == null || plan.routes.Length != 50 || plan.moves == null || plan.moves.Length != 366 || relocations.moves == null || relocations.failedIds == null || relocations.failedIds.Length != 0)
                throw new InvalidOperationException("Require the frozen four-lane target and a complete relocation candidate.");
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var layout = Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            var bodies = bindings.collectibleBodies.ToDictionary(b => b.StableInstanceId);
            if (bodies.Count != 3438 || layout.Instances.Select(i => i.sourceGuid).Distinct().Count() != 618)
                throw new InvalidOperationException("Unexpected source/identity baseline.");
            var sources = layout.Instances.ToDictionary(i => i.body.StableInstanceId, i => i.sourceGuid);
            var sections = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<ArenaMicroScene>(true)).ToDictionary(s => s.name);
            var affectedSections = new HashSet<ArenaMicroScene>();
            var moves = plan.moves.Concat(relocations.moves).ToArray();
            if (moves.Select(m => m.id).Distinct().Count() != moves.Length || plan.routes.Select(r => r.id).Distinct().Count() != 50)
                throw new InvalidOperationException("Duplicate planned identity.");
            var future = bodies.ToDictionary(p => p.Key, p => P.RenderedBounds(p.Value.gameObject));
            foreach (var m in moves)
            {
                if (!bodies.ContainsKey(m.id) || sources[m.id] != m.sourceGuid || m.before == null || m.before.Length != 2 || m.after == null || m.after.Length != 2 || m.dimensions == null || m.dimensions.Length != 3 || m.before.Concat(m.after).Concat(m.dimensions).Any(v => !float.IsFinite(v)))
                    throw new InvalidOperationException("Invalid move " + m.id);
                var b = future[m.id];
                affectedSections.Add(sections.Values.Single(s => bodies[m.id].transform.IsChildOf(s.transform)));
                if (!string.IsNullOrEmpty(m.targetSection))
                {
                    if (!sections.TryGetValue(m.targetSection, out var target)) throw new InvalidOperationException("Unknown target section " + m.id);
                    var district = layout.Instances.Single(i => i.body == bodies[m.id]).district;
                    if (!m.targetSection.StartsWith("gd-"+district+"-", StringComparison.Ordinal)) throw new InvalidOperationException("Target section changes district " + m.id);
                    affectedSections.Add(target);
                }
                if (Vector2.Distance(new Vector2(b.center.x, b.center.z), new Vector2(m.before[0], m.before[1])) > .05f || Vector3.Distance(b.size, new Vector3(m.dimensions[0], m.dimensions[1], m.dimensions[2])) > .05f)
                    throw new InvalidOperationException("Stale geometry " + m.id);
                b.center = new Vector3(m.after[0], b.center.y, m.after[1]); future[m.id] = b;
            }
            string Family(RuntimeCollectibleBody b) => b.CargoCarrier != null ? b.CargoCarrier.Carrier.StableInstanceId : b.GetComponent<LivingTrafficAgent>() != null ? b.StableInstanceId : null;
            var families = bodies.ToDictionary(p => p.Key, p => Family(p.Value));
            foreach (var m in moves) foreach (var pair in future)
            {
                if (m.id == pair.Key) continue;
                var fa = families[m.id]; var fb = families[pair.Key];
                if (fa != null && fa == fb) continue;
                float gap = fa != null && fb != null ? .15f : .99f;
                if (m.id.StartsWith("gd-bridge-", StringComparison.Ordinal) && pair.Key.StartsWith("gd-bridge-", StringComparison.Ordinal) && m.id.Substring(0, m.id.LastIndexOf('-')) == pair.Key.Substring(0, pair.Key.LastIndexOf('-'))) gap = .01f;
                var a = future[m.id]; var b = pair.Value;
                if (Mathf.Abs(a.center.x-b.center.x) < a.extents.x+b.extents.x+gap && Mathf.Abs(a.center.z-b.center.z) < a.extents.z+b.extents.z+gap)
                    throw new InvalidOperationException("Future neighbour overlap " + m.id + " / " + pair.Key);
            }
            var root = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Single(t => t.name == "PermanentSurfaces");
            var renderers = root.GetComponentsInChildren<Renderer>();
            bool Near(float a, float b) => Mathf.Abs(a-b) < .02f;
            float Width(Renderer r) => Mathf.Min(r.bounds.size.x, r.bounds.size.z);
            float Length(Renderer r) => Mathf.Max(r.bounds.size.x, r.bounds.size.z);
            var roads = renderers.Where(r => r.name == "RoadSurface" && Length(r) > 600 && Near(Width(r), 9)).ToArray();
            var walks = renderers.Where(r => r.name == "SidewalkAndBridgeSupport" && Length(r) > 600 && Near(Width(r), 15)).ToArray();
            var junctionRoads = renderers.Where(r => r.name == "RoadSurface" && Near(r.bounds.size.x, 9) && Near(r.bounds.size.z, 9) && Near(Mathf.Abs(r.bounds.center.x), 139.2f) && Near(Mathf.Abs(r.bounds.center.z), 139.2f)).ToArray();
            var junctionWalks = renderers.Where(r => r.name == "SidewalkAndBridgeSupport" && Near(r.bounds.size.x, 15) && Near(r.bounds.size.z, 15) && Near(Mathf.Abs(r.bounds.center.x), 139.2f) && Near(Mathf.Abs(r.bounds.center.z), 139.2f)).ToArray();
            var fillet = root.Find("ArterialCornerFillets");
            if (roads.Length != 4 || walks.Length != 4 || junctionRoads.Length != 4 || junctionWalks.Length != 4 || fillet == null)
                throw new InvalidOperationException("Unexpected two-lane surface baseline.");
            var mesh = fillet.GetComponent<MeshFilter>().sharedMesh;
            if (mesh == null || mesh.vertexCount != 264 || !AssetDatabase.Contains(mesh)) throw new InvalidOperationException("Missing authored fillet mesh.");
            var futureSupports = walks.Select(r => { var b = r.bounds; var s = b.size; if (s.x < s.z) s.x = 24; else s.z = 24; b.size = s; return b; }).ToArray();
            foreach (var pair in future.Where(p => families[p.Key] == null && !p.Key.StartsWith("gd-bridge-", StringComparison.Ordinal) && !p.Key.StartsWith("gd-crossing-", StringComparison.Ordinal)))
                foreach (var support in futureSupports)
                    if (Mathf.Abs(pair.Value.center.x-support.center.x) < pair.Value.extents.x+support.extents.x+1 && Mathf.Abs(pair.Value.center.z-support.center.z) < pair.Value.extents.z+support.extents.z+1)
                        throw new InvalidOperationException("Static body enters restored arterial support " + pair.Key);
            foreach (var m in relocations.moves)
                if (Mathf.Sign(m.before[0]) != Mathf.Sign(m.after[0]) || Mathf.Sign(m.before[1]) != Mathf.Sign(m.after[1]) || Mathf.Abs(m.after[0])-m.dimensions[0]/2 < 30 || Mathf.Abs(m.after[1])-m.dimensions[2]/2 < 30)
                    throw new InvalidOperationException("Static relocation changes district " + m.id);
            var futureJunctions = junctionWalks.Select(r => { var b = r.bounds; b.center = new Vector3(Mathf.Sign(b.center.x)*137.7f, b.center.y, Mathf.Sign(b.center.z)*137.7f); b.size = new Vector3(27, b.size.y, 27); return b; }).ToArray();
            foreach (var pair in future.Where(p => families[p.Key] == null))
                foreach (var junction in futureJunctions)
                    if (Mathf.Abs(pair.Value.center.x-junction.center.x) < pair.Value.extents.x+junction.extents.x+.25f && Mathf.Abs(pair.Value.center.z-junction.center.z) < pair.Value.extents.z+junction.extents.z+.25f)
                        throw new InvalidOperationException("Static body enters restored junction " + pair.Key);
            var routes = new Dictionary<GrandDistrictsTrafficZone, Vector2[]>();
            foreach (var r in plan.routes)
            {
                var body = bodies[r.id]; var agent = body.GetComponent<LivingTrafficAgent>(); var zone = body.GetComponent<GrandDistrictsTrafficZone>();
                if (agent == null || zone == null || agent.Role.ToString() != r.role) throw new InvalidOperationException("Route role mismatch " + r.id);
                var prop = new SerializedObject(zone).FindProperty("pedestrianRoute");
                if (prop.arraySize != 4) throw new InvalidOperationException("Unexpected route shape.");
                var points = Enumerable.Range(0, 4).Select(i => prop.GetArrayElementAtIndex(i).vector2Value).ToArray();
                if (points.Any(p => !Near(Mathf.Abs(p.x), r.beforeRadius) || !Near(Mathf.Abs(p.y), r.beforeRadius))) throw new InvalidOperationException("Stale route " + r.id);
                routes.Add(zone, points.Select(p => p * (r.afterRadius/r.beforeRadius)).ToArray());
            }
            if (preflightOnly) return new { validatedMoves = moves.Length, roots = bodies.Count, authoringChecksPassed = true };
            // All identity, pose, route and neighbour checks precede authored mutations.
            foreach (var m in moves)
            {
                var body = bodies[m.id]; var before = P.RenderedBounds(body.gameObject);
                body.transform.position += future[m.id].center-before.center; body.Body.position = body.transform.position;
                if (!string.IsNullOrEmpty(m.targetSection)) body.transform.SetParent(sections[m.targetSection].transform, true);
            }
            void Resize(Renderer r, float width) { var s = r.transform.localScale; if (s.x < s.y) s.x = width; else s.y = width; r.transform.localScale = s; }
            foreach (var r in roads) Resize(r, 18); foreach (var r in walks) Resize(r, 24);
            foreach (var r in junctionRoads.Concat(junctionWalks))
            {
                var p = r.transform.position; r.transform.position = new Vector3(Mathf.Sign(p.x)*137.7f, p.y, Mathf.Sign(p.z)*137.7f);
                var s = r.transform.localScale; s.x = s.y = r.name == "RoadSurface" ? 25 : 27; r.transform.localScale = s;
            }
            foreach (var r in plan.routes)
            {
                var zone = bodies[r.id].GetComponent<GrandDistrictsTrafficZone>(); zone.ConfigureRoute(routes[zone], r.role == "Vehicle" ? 8.8f : 1.45f, r.role == "Vehicle");
                var so = new SerializedObject(zone); so.FindProperty("vehicleDeckHalfWidth").floatValue = r.deckHalfWidth; so.FindProperty("vehicleCornerRadius").floatValue = r.cornerRadius; so.ApplyModifiedPropertiesWithoutUndo();
            }
            var vertices = new List<Vector3>(); var triangles = new List<int>(); float y = roads[0].bounds.center.y;
            for (int q = 0; q < 4; q++)
            {
                int sx = q%2 == 0 ? 1 : -1, sz = q < 2 ? 1 : -1, start = vertices.Count;
                vertices.Add(new Vector3(sx*130.2f, y, sz*130.2f));
                for (int i = 0; i <= 64; i++) { float t = i*Mathf.PI*.5f/64; vertices.Add(new Vector3(sx*(113.95f+16.25f*Mathf.Cos(t)), y, sz*(113.95f+16.25f*Mathf.Sin(t)))); }
                for (int i = 0; i < 64; i++) { int a = start+1+i, b = start+2+i; triangles.Add(start); if (Vector3.Cross(vertices[a]-vertices[start], vertices[b]-vertices[start]).y >= 0) { triangles.Add(a); triangles.Add(b); } else { triangles.Add(b); triangles.Add(a); } }
            }
            mesh.Clear(); mesh.SetVertices(vertices.Select(v => fillet.InverseTransformPoint(v)).ToList()); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds(); EditorUtility.SetDirty(mesh);
            Physics.SyncTransforms();
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            foreach (var m in moves)
            {
                var body = bodies[m.id]; var so = new SerializedObject(body);
                body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible, so.FindProperty("requiredCaptureDiameterOverride").floatValue);
                var slot = recovery.Slots.Single(s => s.body == body); slot.authoredVisualBounds = P.RenderedBounds(body.gameObject);
                if (!string.IsNullOrEmpty(m.targetSection)) slot.section = sections[m.targetSection];
            }
            EditorUtility.SetDirty(recovery);
            foreach (var section in affectedSections)
                section.Configure(section.ClusterId, section.Story, section.SurfacePatch, bodies.Values.Where(b => b.transform.IsChildOf(section.transform)));
            GrandDistrictsRoadMarkingsBaker.Bake(false);
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow(); AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Scene save failed.");
            return new { roads = 4, lanesPerRoad = 4, asphaltWidth = 18, supportWidth = 24, moved = moves.Length, parcelAccessRebuildRequired = true };
        }
    }
}
