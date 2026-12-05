using System;
using System.Collections.Generic;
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
    public static class GrandDistrictsBridgeBaker
    {
        private const string Source = "c617929266cbabc4aa67a68f0e569b27";
        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth map in Edit Mode required.");
            var roots = scene.GetRootGameObjects();
            var layout = roots.SelectMany(r => r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            var binding = roots.SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var bodies = binding.collectibleBodies.ToList();
            var instances = layout.Instances.ToList();
            var present = bodies.Count(b => b.StableInstanceId.StartsWith("gd-bridge-", StringComparison.Ordinal));
            if (present == 64) return new { saved = true, alreadyPresent = true };
            if (present != 0) throw new InvalidOperationException("Partial bridge authoring.");
            if (bodies.Count + 64 > 1800) throw new InvalidOperationException("Full-map root budget exceeded.");
            var source = instances.First(i => i.sourceGuid == Source).body;
            var size = source.Collectible.definition.normalizedDimensions;
            var boatGuids = new[] { "e6e50a3df58977742a60bd31ec35aff3", "419bd110239ee1c4996d6097333d0fa3", "e4836be59ccc04a4cbd1f7b42387a24a" };
            var boats = boatGuids.Select(g => instances.Single(i => i.sourceGuid == g).body).ToArray();
            var boatStops = new[] { 60f, 110f, 224f };
            var planned = new List<(string id, Vector2 position, float yaw)>();
            for (var axis = 0; axis < 2; axis++)
                foreach (var road in new[] { 81.6f, 139.2f, 196.8f, 254.4f })
                    foreach (var side in new[] { -1, 1 })
                        for (var piece = 0; piece < 4; piece++)
                        {
                            var halfRoad = Mathf.Abs(road - 139.2f) < .1f ? 11f : 5.5f;
                            var bank = road + side * (halfRoad + 3.5f);
                            var across = 13f + piece * 4f;
                            var position = axis == 0 ? new Vector2(across, bank) : new Vector2(bank, across);
                            planned.Add(($"gd-bridge-{axis}-{road:F1}-{side}-{piece}", position, axis == 0 ? 0 : 90));
                        }
            // Check every site before adding roots or changing any saved receipt.
            foreach (var p in planned)
            {
                var centre = new Vector3(p.position.x, P.GroundY + size.y * .5f, p.position.y);
                foreach (var collider in Physics.OverlapBox(centre, size * .5f, Quaternion.Euler(0, p.yaw, 0), ~0, QueryTriggerInteraction.Ignore))
                    if (collider.bounds.max.y > P.GroundY + .02f && !boats.Contains(collider.GetComponentInParent<RuntimeCollectibleBody>()))
                        throw new InvalidOperationException(p.id + " bridge railing overlaps " + collider.name);
            }
            for (var i = 0; i < boats.Length; i++)
            {
                var bounds = boats[i].VisibleWorldBounds;
                bounds.center += new Vector3(19, P.GroundY, boatStops[i]) - boats[i].transform.position;
                foreach (var collider in Physics.OverlapBox(bounds.center, bounds.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                    if (collider.bounds.max.y > P.GroundY + .02f && !boats.Contains(collider.GetComponentInParent<RuntimeCollectibleBody>()))
                        throw new InvalidOperationException(boats[i].StableInstanceId + " water berth overlaps " + collider.name);
                foreach (var p in planned)
                {
                    var bridgeSize = p.yaw == 0 ? size : new Vector3(size.z, size.y, size.x);
                    if (bounds.Intersects(new Bounds(new Vector3(p.position.x, P.GroundY + size.y * .5f, p.position.y), bridgeSize)))
                        throw new InvalidOperationException("Water berth obstructs " + p.id);
                }
            }
            for (var i = 0; i < boats.Length; i++)
            {
                boats[i].transform.position = new Vector3(19, P.GroundY, boatStops[i]);
                boats[i].Body.position = boats[i].transform.position;
            }
            var holder = new GameObject("IndependentBridgeParts");
            SceneManager.MoveGameObjectToScene(holder, scene);
            holder.transform.SetParent(layout.transform, false);
            var surfaces = new GameObject("BridgeSurfaceReceipt");
            surfaces.transform.SetParent(holder.transform, false);
            var section = holder.AddComponent<ArenaMicroScene>();
            P.HelperInitializeFolders();
            foreach (var p in planned)
            {
                var body = P.CreateBody(scene, section.transform, p.id, AssetDatabase.GUIDToAssetPath(Source), p.position,
                    p.yaw, source.Collectible.definition.value, binding.supportCollider.sharedMaterial, 1);
                bodies.Add(body);
                instances.Add(new GrandDistrictsWorldLayout.Instance { sourceGuid = Source, district = "desert", colorVariant = "dry-crossing-railing", body = body });
            }
            section.Configure("gd-bridges", "Eight dry river crossings with independent edible railings and persistent floor", surfaces.transform,
                bodies.Where(b => b.transform.IsChildOf(section.transform)));
            section.ConfigureReplenishment(false);
            binding.collectibleBodies = bodies;
            layout.Configure(layout.SourceManifestSha256, layout.SpawnAnchors.ToArray(), instances.ToArray(), layout.PortalAnchors.ToArray());
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Bridge scene save failed.");
            return new { saved = true, crossings = 8, independentParts = 64, traffic = GrandDistrictsTrafficBaker.Bake() };
        }
    }
}
