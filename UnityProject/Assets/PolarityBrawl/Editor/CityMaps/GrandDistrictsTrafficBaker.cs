using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.DownloadedAssets;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using P = PolarityBrawl.Editor.CityMaps.GrandDistrictsAuthoringPrimitives;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsTrafficBaker
    {
        [Serializable] private sealed class Manifest { public RegistryEntry[] registry; }
        [Serializable] private sealed class RegistryEntry
        { public string sourceGuid, name, status, role; public float[] dimensions; }

        public static object Bake()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved Grand Districts scene in Edit Mode required.");
            var roots = scene.GetRootGameObjects();
            var layout = roots.SelectMany(r => r.GetComponentsInChildren<GrandDistrictsWorldLayout>(true)).Single();
            var bindings = roots.SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var manifestPath = Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/fourth-map/layout/full-map-manifest.json"));
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
            var trafficSources = new Dictionary<string, RegistryEntry>();
            foreach (var entry in manifest.registry)
                if (entry.status == "GAMEPLAY" && (entry.role == "vehicle" || entry.role == "person"))
                    trafficSources[entry.sourceGuid] = entry;
            var bodies = bindings.collectibleBodies.ToList();
            foreach(var body in bodies)
            {
                var serialized=new SerializedObject(body);
                body.Configure(body.StableInstanceId,CapturePolicy.PhysicalAperture,body.Body,body.Collectible,serialized.FindProperty("requiredCaptureDiameterOverride").floatValue);
            }
            var instances = layout.Instances.ToList();
            var agents = roots.SelectMany(r => r.GetComponentsInChildren<LivingTrafficAgent>(true)).OrderBy(a=>a.CoordinatorOrder).ToList();
            var nextOrder = agents.Count;
            foreach (var instance in instances)
            {
                if (!trafficSources.TryGetValue(instance.sourceGuid, out var source) || instance.body == null) continue;
                var wrapper = instance.body.gameObject;
                var agent = wrapper.GetComponent<LivingTrafficAgent>();
                if (agent == null)
                {
                    var pivot = wrapper.transform.Find("VisualPivot");
                    if (pivot == null || pivot.childCount != 1) throw new InvalidOperationException("Traffic body requires one VisualPivot source child: " + wrapper.name);
                    var visual = pivot.GetChild(0);
                    BindProvenance(instance.body,source,Array.IndexOf(manifest.registry,source));
                    var role = source.role == "person" ? LivingTrafficRole.Person : LivingTrafficRole.Vehicle;
                    var expected = role == LivingTrafficRole.Person ? "humanoid" : ExpectedVehicleRig(source.sourceGuid);
                    var dimensions=instance.body.Collectible.definition.normalizedDimensions;
                    var rig = LivingTrafficMotionRigBaker.Configure(wrapper, pivot, visual, role, expected, dimensions,Mathf.Max(.42f,dimensions.y*.5f));
                    agent = wrapper.AddComponent<LivingTrafficAgent>();
                    agent.Configure(nextOrder++, role, instance.body, instance.body.Body, pivot);
                    agents.Add(agent);
                }
                agent.ConfigureAuthoredBalance();
                if (agent.Role == LivingTrafficRole.Vehicle)
                    agent.GetComponent<BoxCollider>().sharedMaterial = RollingContact();
            }
            var routeAgents = agents.GroupBy(a => a.Role == LivingTrafficRole.Person ? 151.7f : VehicleRadius(a.CoordinatorOrder % 4)).ToList();
            foreach (var group in routeAgents)
            {
                var radius = group.Key; var outer = radius >= 141.9f && group.First().Role == LivingTrafficRole.Vehicle;
                var route = new[] { new Vector2(-radius, -radius), new Vector2(-radius, radius), new Vector2(radius, radius), new Vector2(radius, -radius) };
                if (outer) Array.Reverse(route);
                var ordered = group.OrderBy(a => a.CoordinatorOrder).ToArray();
                for (var i = 0; i < ordered.Length; i++)
                {
                    var t = (float)i / ordered.Length * 4f; var seg = Mathf.FloorToInt(t) % 4; var u = t - Mathf.Floor(t);
                    var p = Vector2.Lerp(route[seg], route[(seg + 1) % 4], u); var q = route[(seg + 1) % 4];
                    var forward=ordered[i].MotionRig.WorldPlanarForward(Quaternion.identity);
                    MovePreservingCargo(ordered[i], new Vector3(p.x, P.GroundY, p.y), Quaternion.LookRotation(new Vector3(q.x - p.x, 0, q.y - p.y))*Quaternion.Inverse(Quaternion.LookRotation(forward)));
                    var zone = ordered[i].GetComponent<GrandDistrictsTrafficZone>() ?? ordered[i].gameObject.AddComponent<GrandDistrictsTrafficZone>();
                    zone.Configure(new[] { new Vector2(-318, -318), new Vector2(318, -318), new Vector2(318, 318), new Vector2(-318, 318) });
                    zone.ConfigureRoute(route, ordered[i].Role == LivingTrafficRole.Vehicle ? 8f : 1.3f, ordered[i].Role == LivingTrafficRole.Vehicle);
                }
            }
            var traffic = roots.SelectMany(r => r.GetComponentsInChildren<LivingTrafficCoordinator>(true)).SingleOrDefault() ?? layout.gameObject.AddComponent<LivingTrafficCoordinator>();
            traffic.Configure(agents.OrderBy(a => a.CoordinatorOrder).ToArray(), Physics.DefaultRaycastLayers);
            traffic.ConfigureGrandDistrictsRoster(agents.Count(a => a.Role == LivingTrafficRole.Vehicle), agents.Count(a => a.Role == LivingTrafficRole.Person));
            var geometry = P.BakeCaptureGeometry(bodies);
            foreach(var instance in instances)
                if(trafficSources.TryGetValue(instance.sourceGuid,out var source))BindProvenance(instance.body,source,Array.IndexOf(manifest.registry,source));
            foreach (var body in bodies)
            {
                body.ConfigureCaptureGeometry(geometry);
                var serialized = new SerializedObject(body);
                body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible, serialized.FindProperty("requiredCaptureDiameterOverride").floatValue);
            }
            Physics.SyncTransforms();
            var sections = roots.SelectMany(r => r.GetComponentsInChildren<ArenaMicroScene>(true)).ToList();
            bindings.collectibleBodies = bodies; bindings.scenicClusters = sections.Select(s => s.transform).ToList(); bindings.session.ConfigureGrandDistrictsGameplay(bodies);
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            if (recovery == null) recovery = bindings.session.gameObject.AddComponent<GrandDistrictsRecovery>();
            recovery.Configure(bindings.session, bodies.Select(body => new GrandDistrictsRecovery.Slot { body = body, section = sections.Single(s => body.transform.IsChildOf(s.transform)), authoredVisualBounds = P.RenderedBounds(body.gameObject), requiredSupports = new[] { bindings.supportCollider } }).ToArray(), new[] { bindings.gameplayCamera });
            layout.Configure(layout.SourceManifestSha256, layout.SpawnAnchors.ToArray(), instances.ToArray(), layout.PortalAnchors.ToArray());
            typeof(PolarityArenaSession).GetMethod("DiscoverMicroScenes", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bindings.session, null);
            Canvas.ForceUpdateCanvases();
            bindings.ValidateOrThrow(); traffic.ValidateOrThrow(); AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Traffic scene save failed.");
            return new { saved = true, vehicles = agents.Count(a => a.Role == LivingTrafficRole.Vehicle), people = agents.Count(a => a.Role == LivingTrafficRole.Person), bodies = bodies.Count };
        }

        private static string ExpectedVehicleRig(string guid)
        { return LivingTrafficBakeContract.TryGetBySourceGuid(guid, out var roster, out _) ? LivingTrafficBakeContract.ExpectedVisualRig(roster) : "proxy_wheels"; }
        internal static void AddVehicle(RuntimeCollectibleBody body,string guid,int order)
        {
            if(Application.isPlaying || body.GetComponent<LivingTrafficAgent>()!=null)throw new InvalidOperationException("New saved vehicle root required.");
            var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/fourth-map/layout/full-map-manifest.json"))));
            var source=manifest.registry.Single(r=>r.sourceGuid==guid && r.status=="GAMEPLAY" && r.role=="vehicle");
            var pivot=body.transform.Find("VisualPivot");var visual=pivot.GetChild(0);
            BindProvenance(body,source,Array.IndexOf(manifest.registry,source));
            var dimensions=body.Collectible.definition.normalizedDimensions;
            LivingTrafficMotionRigBaker.Configure(body.gameObject,pivot,visual,LivingTrafficRole.Vehicle,ExpectedVehicleRig(guid),dimensions,Mathf.Max(.42f,dimensions.y*.5f));
            var agent=body.gameObject.AddComponent<LivingTrafficAgent>();
            agent.Configure(order,LivingTrafficRole.Vehicle,body,body.Body,pivot);agent.ConfigureAuthoredBalance();
        }
        private static void BindProvenance(RuntimeCollectibleBody body,RegistryEntry source,int ordinal)
        {
            if(!LivingTrafficBakeContract.TryGetBySourceGuid(source.sourceGuid,out var roster,out _))throw new InvalidOperationException("Traffic source has no existing motion authority: "+source.sourceGuid);
            var marker=body.GetComponent<DownloadedAssetPlacementMarker>()??body.gameObject.AddComponent<DownloadedAssetPlacementMarker>();
            var path=AssetDatabase.GUIDToAssetPath(source.sourceGuid);var pivot=body.transform.Find("VisualPivot");var visual=pivot.GetChild(0);
            marker.Configure(ordinal,roster.packageId,source.sourceGuid,path,AssetDatabase.LoadAssetAtPath<GameObject>(path),"gd-routes","grand-districts",source.role,"independent-route-root","ground",body.transform.position,body.transform.eulerAngles.y,body.transform.position,visual.localEulerAngles,pivot.localPosition.y,1,body.RequiredCaptureDiameter,body.Collectible.definition.normalizedDimensions,Array.Empty<string>());
        }
        private static float VehicleRadius(int slot) { return new[] { 131f, 136.5f, 141.9f, 147.4f }[slot]; }
        private static PhysicsMaterial RollingContact()
        {
            const string path = P.AssetRoot + "/Materials/VehicleRollingContact.physicMaterial";
            var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (material == null)
            {
                material = new PhysicsMaterial("GrandDistrictsVehicleRollingContact");
                AssetDatabase.CreateAsset(material, path);
            }
            // The root hull stands in for rolling wheel contacts. Default box
            // friction can hold an otherwise free truck after loose cargo lands
            // back in its bed. Side grip and steering remain force-driven; bed
            // support materials keep their original cargo contact behaviour.
            material.staticFriction = .05f;
            material.dynamicFriction = .04f;
            material.frictionCombine = PhysicsMaterialCombine.Minimum;
            material.bounciness = 0;
            material.bounceCombine = PhysicsMaterialCombine.Minimum;
            EditorUtility.SetDirty(material);
            return material;
        }
        private static void MovePreservingCargo(LivingTrafficAgent agent, Vector3 position, Quaternion rotation)
        {
            var truck = agent.GetComponent<CargoTruck>(); var cargo = truck == null ? Array.Empty<RuntimeCollectibleBody>() : truck.Cargo.ToArray();
            var old = agent.transform.localToWorldMatrix; var locals = cargo.Select(c => old.inverse.MultiplyPoint3x4(c.transform.position)).ToArray(); var rots = cargo.Select(c => Quaternion.Inverse(agent.transform.rotation) * c.transform.rotation).ToArray();
            agent.transform.SetPositionAndRotation(position, rotation); agent.Body.position = position; agent.Body.rotation = rotation;
            for (var i = 0; i < cargo.Length; i++) { cargo[i].transform.SetPositionAndRotation(agent.transform.TransformPoint(locals[i]), agent.transform.rotation * rots[i]); cargo[i].Body.position = cargo[i].transform.position; cargo[i].Body.rotation = cargo[i].transform.rotation; }
        }
    }
}
