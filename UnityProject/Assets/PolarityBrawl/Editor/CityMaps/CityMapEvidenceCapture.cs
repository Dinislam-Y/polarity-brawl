using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// BAL-09 saved geometry in disposable preview scenes. No runtime body initialization,
    /// session setters, contact binding, simulation, Player build or scene saving.
    /// </summary>
    public static class CityMapEvidenceCapture
    {
        private const string TaskDirectory = "docs/tasks/city-object-balance";
        private static readonly Vector2Int[] Sizes =
            { new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844) };
        private static readonly string[] PreviewNames = { "Downtown", "Harbor", "Gardens" };
        private static readonly string[] StateNames = { "spawn", "route", "grown-static", "maximum-static" };
        private static readonly int[] StateLevels = { 1, 1, 5, GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.City).Count };
        private static float StartingDiameter => GrowthCurve.DiameterForLevel(1, GrowthProfileId.City);
        private static readonly int[] BodyCounts = { 363, 359, 364 };

        [MenuItem("Polarity Brawl/City Maps/Capture Complete Editor Packet")]
        public static void CaptureCollection()
        {
            CaptureAll();
            CityMapCatalogEvidence.CaptureAll();
        }

        [MenuItem("Polarity Brawl/City Maps/Refresh Preview Assets And Editor Packet")]
        public static void RefreshPreviewsAndCapture()
        {
            CaptureViews(true);
            CityMapCatalogEvidence.CaptureAll();
        }

        [MenuItem("Polarity Brawl/City Maps/Capture Saved Editor Views")]
        public static void CaptureAll() => CaptureViews(false);

        [MenuItem("Polarity Brawl/City Maps/Capture Downtown Editor Views")]
        public static void CaptureDowntown() => CaptureViews(false, true);

        [MenuItem("Polarity Brawl/City Maps/Capture Expanded Downtown")]
        public static void CaptureExpandedDowntown()
        {
            CaptureViews(false, true, true);
            CaptureExpandedFacades();
        }

        [MenuItem("Polarity Brawl/City Maps/Capture Downtown Alignment")]
        public static void CaptureDowntownAlignment()
        {
            CaptureDowntown();
            CityMapCatalogEvidence.CaptureAll();
        }

        private static void CaptureViews(bool refreshPreviewAssets, bool firstMapOnly = false, bool expandedDowntown = false)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Static city evidence requires Edit Mode.");
            Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null,
                "Static camera evidence requires a graphics device; run batchmode without -nographics.");
            if (expandedDowntown) VerifyExpansion(); else VerifyFreeze();
            var output = Environment.GetEnvironmentVariable("PB_CITY_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(output)) output = RepoPath("artifacts/city-object-balance/editor/cities");
            output = Path.GetFullPath(output);
            Directory.CreateDirectory(output);
            var receiptName = firstMapOnly ? "city-view-downtown-receipt.json" : "city-view-editor-receipt.json";
            var receipt = new Receipt
            {
                createdUtc = DateTime.UtcNow.ToString("O"), unityVersion = Application.unityVersion,
                candidate = Environment.GetEnvironmentVariable("PB_CITY_CANDIDATE") ?? "not-provided",
                scope = firstMapOnly ? "Downtown early static alignment gate" : "Three saved cities, complete BAL-09 static view set",
                specSha256 = HashFile(RepoPath((expandedDowntown ? "docs/tasks/downtown-expansion" : TaskDirectory) + "/SPEC.md")),
                catalogSha256 = HashFile(RepoPath(TaskDirectory + "/OBJECT_CATALOG.json")),
                cameraSourceSha256 = HashFile(UnityPath("Assets/PolarityBrawl/Runtime/CityMaps/CityMapCameraProfile.cs")),
                followSourceSha256 = HashFile(UnityPath("Assets/PolarityBrawl/Runtime/Gameplay/ArenaFollowCamera.cs")),
                growthSourceSha256 = HashFile(UnityPath("Assets/PolarityBrawl/Core/GameplayContracts.cs")),
                limitations = "Только статические кадры сохранённых сцен в Unity Editor. Нет Play Mode, прохождения, движения, столкновений, поглощения, начисления очков или проверки темпа роста. HUD скрыт. Размеры viewport не доказывают работу браузера, планшета или телефона. Максимум L12 установлен геометрически; все предметы остаются в исходных позах, включая предметы внутри отверстия."
            };
            var previousCut = Shader.GetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName);
            try
            {
                if (refreshPreviewAssets) CityMapCollectionBaker.EnsureFolder("Assets/PolarityBrawl/Resources/CityMaps");
                var catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(RepoPath(TaskDirectory + "/OBJECT_CATALOG.json")));
                Require(catalog != null && catalog.objects != null, "Frozen city object catalog is missing.");
                for (var map = 0; map < (firstMapOnly ? 1 : 3); map++)
                {
                    var mapId = CityMapCollectionBaker.MapIds[map];
                    var path = CityMapCollectionBaker.SceneFolder + "/" + CityMapCollectionBaker.SceneNames[map] + ".unity";
                    var digest = HashFile(UnityPath(path));
                    var scene = EditorSceneManager.OpenPreviewScene(path);
                    try
                    {
                        Require(scene.IsValid() && scene.isLoaded, "Could not open saved City preview " + path);
                        var bindings = CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
                        if (expandedDowntown) DowntownExpansionBaker.Validate(scene);
                        else ValidateSavedMembership(bindings, catalog, map, scene);
                        var bounds = bindings.collectibleBodies.Select(MeasureBody).ToArray();
                        PreparePreviewScene(scene, bindings);
                        var camera = bindings.gameplayCamera;
                        if (expandedDowntown) camera.backgroundColor = new Color(.24f,.29f,.28f);
                        var presentation = new StaticPresentation(bindings);
                        var folder = Path.Combine(output, mapId);
                        Directory.CreateDirectory(folder);
                        receipt.scenes.Add(new SceneRecord
                        {
                            mapId = mapId, path = path, sha256 = digest, bodyCount = bounds.Length,
                            initialBodyBounds = bounds
                        });

                        presentation.Apply(presentation.Spawn, StartingDiameter, 1);
                        var extent = expandedDowntown ? DowntownExpansionBaker.HalfExtent * 2f : 112f;
                        var cityBounds = new Bounds(Vector3.zero, new Vector3(extent, 2f, extent));
                        foreach (var body in bounds) cityBounds.Encapsulate(body.Bounds);
                        foreach (var size in Sizes)
                        {
                            FrameOverview(camera, cityBounds, size);
                            Warm(camera);
                            var file = mapId + "/overview-" + size.x + "x" + size.y + ".png";
                            Capture(camera, size.x, size.y, Path.Combine(output, file));
                            receipt.frames.Add(DescribeFrame(mapId, "overview", file, output, camera, size,
                                presentation.Spawn, StartingDiameter, 1, bounds));
                            if (size.x == 1440)
                            {
                                File.Copy(Path.Combine(output, file), Path.Combine(folder, "overview.png"), true);
                                if (refreshPreviewAssets)
                                    Capture(camera, 960, 600, "Assets/PolarityBrawl/Resources/CityMaps/" + PreviewNames[map] + ".png");
                            }
                        }

                        for (var state = 0; state < StateNames.Length; state++)
                        {
                            var level = StateLevels[state];
                            var diameter = GrowthCurve.DiameterForLevel(level, GrowthProfileId.City);
                            if (state == 3) Require(level == 12 && Mathf.Abs(diameter - 24f) < .00001f,
                                "Maximum evidence must use the actual City L12 rim diameter 24.");
                            var desired = map == 0 ? new Vector3(15f, presentation.Spawn.y, 25f) :
                                map == 1 ? new Vector3(31f, presentation.Spawn.y, -20f) :
                                new Vector3(-16f, presentation.Spawn.y, 16f);
                            var point = state == 0 ? presentation.Spawn : state == 3 ? desired :
                                ClearRoutePoint(bounds, desired, state == 2 ? 2.4f : .8f);
                            presentation.Apply(point, diameter, level);
                            foreach (var size in Sizes)
                            {
                                FrameGameplayStatic(bindings.followCamera, camera, point, diameter, size);
                                Warm(camera);
                                var file = mapId + "/" + StateNames[state] + "-" + size.x + "x" + size.y + ".png";
                                Capture(camera, size.x, size.y, Path.Combine(output, file));
                                receipt.frames.Add(DescribeFrame(mapId, StateNames[state], file, output,
                                    camera, size, point, diameter, level, bounds));
                            }
                        }
                        WriteReceipt(output, receiptName, receipt);
                        if (expandedDowntown)
                        {
                            var courts = new[] { new Vector3(-30f,.138f,35f),new Vector3(34f,.138f,-30f),new Vector3(-65f,.138f,0f),new Vector3(0f,.138f,65f) };
                            for (var n=0;n<courts.Length;n++) foreach(var size in Sizes)
                            {
                                var point=ClearRoutePoint(bounds, courts[n], StartingDiameter, DowntownExpansionBaker.HalfExtent - 5f);
                                presentation.Apply(point,StartingDiameter,1);
                                FrameGameplayStatic(bindings.followCamera,camera,point,StartingDiameter,size);
                                Warm(camera);
                                var file=mapId+"/market-route-"+n+"-"+size.x+"x"+size.y+".png";
                                Capture(camera,size.x,size.y,Path.Combine(output,file));
                                receipt.frames.Add(DescribeFrame(mapId,"market-route-"+n,file,output,camera,size,point,StartingDiameter,1,bounds));
                            }
                            // The fixed narrow camera reveals a court while traversing it. Preserve zoom;
                            // companion lateral positions show corner stalls that naturally sit outside one frame.
                            for(var n=0;n<courts.Length;n++) foreach(var side in new[]{-1,1})
                            {
                                var size=new Vector2Int(390,844);
                                var desired=courts[n]+new Vector3(.5f,0f,-.8660254f)*(side*5.5f);
                                var point=ClearRoutePoint(bounds,desired,StartingDiameter,DowntownExpansionBaker.HalfExtent-5f);
                                presentation.Apply(point,StartingDiameter,1);
                                FrameGameplayStatic(bindings.followCamera,camera,point,StartingDiameter,size);Warm(camera);
                                var state="market-route-"+n+"-side-"+(side<0?"left":"right");
                                var file=mapId+"/"+state+"-390x844.png";
                                Capture(camera,size.x,size.y,Path.Combine(output,file));
                                receipt.frames.Add(DescribeFrame(mapId,state,file,output,camera,size,point,StartingDiameter,1,bounds));
                            }
                            WriteReceipt(output,receiptName,receipt);
                        }
                    }
                    finally
                    {
                        if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                        // Stencil OnDestroy clears this global even in Edit Mode.
                        Shader.SetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName, previousCut);
                        Require(HashFile(UnityPath(path)) == digest, "Static evidence changed a saved scene: " + path);
                    }
                    Debug.Log("PB CITY BAL-09 STATIC CAPTURE " + mapId + " source=" + digest);
                }
                if (refreshPreviewAssets) RefreshPreviewImporters();
                receipt.complete = true;
                WriteReceipt(output, receiptName, receipt);
                Debug.Log("PB CITY BAL-09 STATIC CAPTURE COMPLETE " + output + " frames=" + receipt.frames.Count);
            }
            catch (Exception error)
            {
                receipt.failure = error.ToString();
                WriteReceipt(output, receiptName, receipt);
                throw;
            }
            finally { Shader.SetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName, previousCut); }
        }

        private static void ValidateSavedMembership(ArenaSceneBindings bindings, Catalog catalog, int map, Scene scene)
        {
            Require(bindings.session != null && bindings.session.GrowthProfile == GrowthProfileId.City,
                "Static balance evidence requires a saved City growth profile.");
            Require(bindings.gameplayCamera != null && bindings.followCamera != null && bindings.aperture != null,
                "Saved camera/aperture bindings are missing.");
            var expected = catalog.objects.Where(row => row.rosterDisposition == "keep-and-normalize" &&
                    row.maps.Contains(CityMapCollectionBaker.MapIds[map])).SelectMany(row => row.instanceIds).ToArray();
            var bodies = CityMapCollectionBaker.Roots<RuntimeCollectibleBody>(scene);
            Require(expected.Length == BodyCounts[map] && bodies.Length == expected.Length &&
                    bindings.collectibleBodies.Count == expected.Length &&
                    new HashSet<RuntimeCollectibleBody>(bindings.collectibleBodies).SetEquals(bodies) &&
                    new HashSet<string>(bodies.Select(body => body.StableInstanceId), StringComparer.Ordinal).SetEquals(expected),
                "Saved City roster does not match the new frozen per-map catalog.");
            foreach (var body in bodies)
                Require(body.Collectible != null && body.Collectible.definition != null &&
                        AssetDatabase.GetAssetPath(body.Collectible.definition).StartsWith(
                            "Assets/PolarityBrawl/Settings/CityMaps/Definitions/PB_CITY_DEF_", StringComparison.Ordinal),
                    "Saved body still uses a definition outside the City balance catalog: " + body.StableInstanceId);
        }

        internal static void PreparePreviewScene(Scene scene, ArenaSceneBindings bindings)
        {
            foreach (var behaviour in CityMapCollectionBaker.Roots<MonoBehaviour>(scene)) behaviour.enabled = false;
            foreach (var canvas in CityMapCollectionBaker.Roots<Canvas>(scene)) canvas.enabled = false;
            foreach (var animator in CityMapCollectionBaker.Roots<Animator>(scene)) animator.enabled = false;
            foreach (var particle in CityMapCollectionBaker.Roots<ParticleSystemRenderer>(scene)) particle.enabled = false;
            foreach (var other in CityMapCollectionBaker.Roots<Camera>(scene)) other.enabled = false;
            foreach (var skin in CityMapCollectionBaker.Roots<SkinnedMeshRenderer>(scene))
            {
                skin.forceMatrixRecalculationPerRender = true;
                skin.updateWhenOffscreen = true;
            }
            var camera = bindings.gameplayCamera;
            camera.scene = scene;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.19f, .36f, .39f);
            camera.useOcclusionCulling = false;
            ApplySavedSurfaceMaterials(bindings, scene);
        }

        private static void ApplySavedSurfaceMaterials(ArenaSceneBindings bindings, Scene scene)
        {
            var controller = bindings.aperture.GetComponent<ApertureSurfaceStencilController>();
            Require(controller != null, "Saved aperture stencil configuration is missing.");
            var serialized = new SerializedObject(controller);
            var sources = serialized.FindProperty("sourceMaterials");
            var masked = serialized.FindProperty("maskedSurfaceMaterials");
            Require(sources != null && masked != null && sources.arraySize == masked.arraySize && sources.arraySize > 0,
                "Saved stencil material pairs are incomplete.");
            var replacements = new Dictionary<Material, Material>();
            for (var index = 0; index < sources.arraySize; index++)
            {
                var source = sources.GetArrayElementAtIndex(index).objectReferenceValue as Material;
                var target = masked.GetArrayElementAtIndex(index).objectReferenceValue as Material;
                Require(source != null && target != null && target.shader.name == ApertureVisualContract.MaskedSurfaceShaderName,
                    "Missing saved surface material pair.");
                replacements[source] = target;
            }
            Require(bindings.supportCollider != null, "Saved City support is missing.");
            var support = bindings.supportCollider.transform.parent ?? bindings.supportCollider.transform;
            var surfaces = support.GetComponentsInChildren<Renderer>(true).AsEnumerable();
            foreach (var micro in CityMapCollectionBaker.Roots<ArenaMicroScene>(scene))
                if (micro.SurfacePatch != null) surfaces = surfaces.Concat(micro.SurfacePatch.GetComponentsInChildren<Renderer>(true));
            foreach (var renderer in surfaces.Distinct())
            {
                var materials = renderer.sharedMaterials;
                for (var index = 0; index < materials.Length; index++)
                    if (materials[index] != null && replacements.TryGetValue(materials[index], out var maskedMaterial)) materials[index] = maskedMaterial;
                renderer.sharedMaterials = materials;
            }
        }

        private sealed class StaticPresentation
        {
            public readonly Vector3 Spawn;
            private readonly ArenaSceneBindings bindings;
            private readonly Transform visual;
            private readonly Renderer rim, chevron, underlay;
            private readonly Material normalRim;
            private readonly GameObject[] progress;

            public StaticPresentation(ArenaSceneBindings bindings)
            {
                this.bindings = bindings;
                var saved = new SerializedObject(bindings.session);
                visual = ReadReference<Transform>(saved, "apertureVisualRoot");
                rim = ReadReference<Renderer>(saved, "apertureRimRenderer");
                chevron = ReadReference<Renderer>(saved, "controlChevronRenderer");
                underlay = ReadReference<Renderer>(saved, "controlChevronUnderlayRenderer");
                normalRim = ReadReference<Material>(saved, "normalRimMaterial");
                var entries = saved.FindProperty("progressSegments");
                Require(entries != null && entries.arraySize == 24, "Saved aperture needs 24 progress segments.");
                progress = Enumerable.Range(0, entries.arraySize)
                    .Select(index => entries.GetArrayElementAtIndex(index).objectReferenceValue as GameObject).ToArray();
                Require(progress.All(item => item != null), "Missing saved progress segment.");
                var spawn = saved.FindProperty("spawnXZ").vector2Value;
                Spawn = new Vector3(spawn.x, bindings.aperture.position.y, spawn.y);
            }

            public void Apply(Vector3 position, float diameter, int level)
            {
                bindings.aperture.position = position;
                // The saved horizontal visual contract, not a session growth setter.
                var ratio = diameter / GrowthCurve.BaseDiameter;
                visual.localScale = new Vector3(ratio, 1f, ratio);
                rim.sharedMaterial = normalRim;
                underlay.transform.localPosition = new Vector3(0f, .069f, diameter * .5f + .55f);
                chevron.transform.localPosition = new Vector3(0f, .072f, diameter * .5f + .55f);
                SetIdleColor(underlay, new Color32(68, 72, 74, 255), .26f * .32f);
                SetIdleColor(chevron, new Color32(112, 118, 120, 255), .26f);
                // L1/L5 are at the threshold (0 progress); the maximum has full ticks.
                foreach (var segment in progress) segment.SetActive(level == 12);
                var radius = ApertureVisualContract.OuterRadius * ratio;
                var center = visual.position;
                Shader.SetGlobalVector(ApertureVisualContract.ShadowCutShaderPropertyName,
                    new Vector4(center.x, center.z, radius, radius * radius));
            }
        }

        private static T ReadReference<T>(SerializedObject source, string field) where T : Object
        {
            var property = source.FindProperty(field);
            var value = property != null ? property.objectReferenceValue as T : null;
            Require(value != null, "Saved presentation reference missing: " + field);
            return value;
        }

        private static void SetIdleColor(Renderer renderer, Color color, float alpha)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            color.a = alpha;
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            renderer.SetPropertyBlock(block);
        }

        internal static void FrameGameplayStatic(ArenaFollowCamera follow, Camera camera, Vector3 point, float diameter, Vector2Int size)
        {
            // Mirrors CityMapCameraProfile.ResolveSize and ArenaFollowCamera.RecalculatePose
            // using saved read-only framing data; no Awake/Snap/session call.
            var landscape = size.x > size.y;
            var baseSize = landscape ? CityMapCameraProfile.LandscapeBaseSize : CityMapCameraProfile.PortraitBaseSize;
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Min(baseSize + Mathf.Max(0f, diameter - GrowthCurve.BaseDiameter) * 1.35f,
                landscape ? 40f : 44f);
            camera.aspect = (float)size.x / size.y;
            var offset = landscape ? follow.LandscapeRelativeOffset : follow.PortraitRelativeOffset;
            var restY = landscape ? follow.LandscapeRestViewportY : follow.PortraitRestViewportY;
            var rotation = Quaternion.Euler(follow.FixedEulerAngles);
            var right = rotation * Vector3.right;
            var up = rotation * Vector3.up;
            var desiredVertical = (restY - .5f) * camera.orthographicSize * 2f;
            var correction = right * Vector3.Dot(-offset, right) + up * (Vector3.Dot(-offset, up) - desiredVertical);
            camera.transform.SetPositionAndRotation(point + offset + correction, rotation);
        }

        internal static void FrameOverview(Camera camera, Bounds bounds, Vector2Int size)
        {
            camera.orthographic = true;
            camera.aspect = (float)size.x / size.y;
            camera.transform.position = new Vector3(-78f, 96f, -70f);
            camera.transform.LookAt(Vector3.zero);
            var extent = 0f;
            for (var x = -1; x <= 1; x += 2)
            for (var y = -1; y <= 1; y += 2)
            for (var z = -1; z <= 1; z += 2)
            {
                var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                var local = camera.transform.InverseTransformPoint(corner);
                extent = Mathf.Max(extent, Mathf.Abs(local.y), Mathf.Abs(local.x) / camera.aspect);
            }
            camera.orthographicSize = Mathf.Max(66f, extent * 1.04f);
        }

        private static BodyBounds MeasureBody(RuntimeCollectibleBody body)
        {
            // RuntimeCollectibleBody.WorldBounds can initialize gameplay; fresh renderers do not.
            var renderers = body.GetComponentsInChildren<Renderer>(true)
                .Where(item => item.enabled && item.gameObject.activeInHierarchy && !(item is ParticleSystemRenderer)).ToArray();
            Require(renderers.Length > 0, "Saved body has no visible geometry: " + body.StableInstanceId);
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return new BodyBounds { stableInstanceId = body.StableInstanceId, center = bounds.center, size = bounds.size };
        }

        private static Vector3 ClearRoutePoint(BodyBounds[] bodies, Vector3 desired, float clearance, float halfExtent = 49f)
        {
            var best = desired;
            var bestDistance = float.PositiveInfinity;
            for (var z = -100; z <= 100; z++)
            for (var x = -100; x <= 100; x++)
            {
                var point = desired + new Vector3(x * .5f, 0f, z * .5f);
                if (Mathf.Abs(point.x) > halfExtent || Mathf.Abs(point.z) > halfExtent) continue;
                var distance = (point - desired).sqrMagnitude;
                if (distance >= bestDistance || bodies.Any(body => DistanceXZ(body.Bounds, point) < clearance)) continue;
                best = point;
                bestDistance = distance;
            }
            Require(!float.IsPositiveInfinity(bestDistance), "No unobstructed static route sample near " + desired);
            return best;
        }

        private static float DistanceXZ(Bounds bounds, Vector3 point)
        {
            var nearest = bounds.ClosestPoint(new Vector3(point.x, bounds.center.y, point.z));
            return Vector2.Distance(new Vector2(point.x, point.z), new Vector2(nearest.x, nearest.z));
        }

        private static FrameRecord DescribeFrame(string map, string state, string file, string output, Camera camera,
            Vector2Int size, Vector3 point, float diameter, int level, BodyBounds[] bodies)
        {
            var opening = 2f * ApertureVisualContract.OuterRadius * diameter / GrowthCurve.BaseDiameter;
            var maximum = state == "maximum-static";
            return new FrameRecord
            {
                mapId = map, state = state, file = file, sha256 = HashFile(Path.Combine(output, file)),
                width = size.x, height = size.y, stagedCityLevel = level, rimDiameter = diameter,
                physicalOpeningDiameter = opening, aperturePosition = point,
                cameraPosition = camera.transform.position, cameraRotation = camera.transform.rotation,
                orthographicSize = camera.orthographicSize, apertureViewportPoint = camera.WorldToViewportPoint(point),
                labelRu = state == "overview" ? "Unity Editor · статический обзор сохранённой карты · HUD скрыт" :
                    "Unity Editor · " + (state == "spawn" ? "старт" : state == "route" ? "участок маршрута" : maximum ? "максимальный размер" : "увеличенный размер") +
                    " · геометрия L" + level + " · обод " + diameter.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " м · без симуляции",
                placementMethod = state == "spawn" || state == "overview" ? "Saved session spawnXZ and aperture root Y" :
                    maximum ? "Fixed scenic point; no empty-radius search. All saved bodies remain present, including inside the opening." :
                    "Nearest half-metre static point to district route target, checked against fresh visual XZ bounds; no pathfinding or traversal claim.",
                cameraMethod = state == "overview" ? "Overview fit to the saved district bounds, independent of gameplay framing" :
                    "Direct static reconstruction of saved follow offset/rotation/rest anchor and City diameter framing; no follow/session methods or smoothing",
                bodiesOverlappingOpening = bodies.Where(body => DistanceXZ(body.Bounds, point) < opening * .5f)
                    .Select(body => body.stableInstanceId).OrderBy(id => id, StringComparer.Ordinal).ToArray()
            };
        }

        private static void RefreshPreviewImporters()
        {
            AssetDatabase.Refresh();
            foreach (var name in PreviewNames)
            {
                var importer = AssetImporter.GetAtPath("Assets/PolarityBrawl/Resources/CityMaps/" + name + ".png") as TextureImporter;
                if (importer == null) continue;
                importer.textureType = TextureImporterType.Default;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.Compressed;
                importer.SaveAndReimport();
            }
        }

        private static void VerifyFreeze()
        {
            var freeze = File.ReadAllText(RepoPath(TaskDirectory + "/OWNER_FREEZE.md"));
            Require(freeze.Contains("Status: OWNER_FROZEN"), "City balance evidence requires the frozen specification.");
            foreach (var file in new[] { "SPEC.md", "BALANCE_MODEL.md", "OBJECT_CATALOG.json" })
                Require(Regex.IsMatch(freeze, Regex.Escape(file) + @" SHA-256:\s*" + HashFile(RepoPath(TaskDirectory + "/" + file))),
                    "City balance frozen hash mismatch: " + file);
        }

        private static void VerifyExpansion()
        {
            var spec = RepoPath("docs/tasks/downtown-expansion/SPEC.md");
            var freeze = File.ReadAllText(RepoPath("docs/tasks/downtown-expansion/OWNER_FREEZE.md"));
            Require(freeze.Contains("Status: OWNER_FROZEN") && freeze.Contains(HashFile(spec)), "Expansion spec is not frozen.");
            var receipt = JsonUtility.FromJson<DowntownExpansionBaker.Receipt>(File.ReadAllText(UnityPath(DowntownExpansionBaker.ReceiptPath)));
            Require(receipt.sceneSha256 == HashFile(UnityPath(DowntownExpansionBaker.ScenePath)), "Expanded scene differs from its saved roster receipt.");
        }

        private static void CaptureExpandedFacades()
        {
            var output = Environment.GetEnvironmentVariable("PB_CITY_EVIDENCE_DIR");
            if(string.IsNullOrEmpty(output)) output=RepoPath("artifacts/downtown-threefold/after");
            output=Path.Combine(output,"facades"); Directory.CreateDirectory(output);
            var scene=EditorSceneManager.OpenPreviewScene(DowntownExpansionBaker.ScenePath);
            try
            {
                var bindings=CityMapCollectionBaker.Roots<ArenaSceneBindings>(scene).Single();
                PreparePreviewScene(scene,bindings);
                var camera=bindings.gameplayCamera;
                camera.backgroundColor=new Color(.24f,.29f,.28f);
                var bodies=bindings.collectibleBodies;
                var choices=bodies.GroupBy(b=>b.Collectible.definition.stableId+"/"+Mathf.RoundToInt(b.transform.eulerAngles.y))
                    .Select(g=>g.First()).OrderBy(b=>b.StableInstanceId,StringComparer.Ordinal).ToArray();
                foreach(var b in bodies) foreach(var r in b.GetComponentsInChildren<Renderer>(true)) r.enabled=false;
                var rows=new List<string>{"file\tid\tdefinition\tyaw\tframing"};
                for(var n=0;n<choices.Length;n++)
                {
                    var b=choices[n];
                    foreach(var r in b.GetComponentsInChildren<Renderer>(true)) r.enabled=true;
                    var bounds=CityObjectBalanceAuthoring.RenderBounds(b);
                    camera.orthographic=true;camera.aspect=1f;
                    camera.orthographicSize=Mathf.Max(1.5f,bounds.size.y*.55f+new Vector2(bounds.size.x,bounds.size.z).magnitude*.35f);
                    camera.transform.rotation=Quaternion.Euler(40f,60f,0f);
                    camera.transform.position=bounds.center-camera.transform.forward*65f;
                    var file=n.ToString("000")+"-"+Regex.Replace(b.StableInstanceId,"[^a-zA-Z0-9_-]","_")+".png";
                    Warm(camera);Capture(camera,640,640,Path.Combine(output,file));
                    rows.Add(file+"\t"+b.StableInstanceId+"\t"+b.Collectible.definition.stableId+"\t"+b.transform.eulerAngles.y+"\tisolated saved object; gameplay camera rotation; static Editor");
                    foreach(var r in b.GetComponentsInChildren<Renderer>(true)) r.enabled=false;
                }
                File.WriteAllLines(Path.Combine(output,"index.tsv"),rows);
            }
            finally {EditorSceneManager.ClosePreviewScene(scene);}
        }

        private static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "../..", relative));
        private static string UnityPath(string relative) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private static string HashFile(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        private static void WriteReceipt(string output, string name, Receipt receipt) => File.WriteAllText(Path.Combine(output, name), JsonUtility.ToJson(receipt, true));

        internal static void Warm(Camera camera)
        {
            var batching = GraphicsSettings.useScriptableRenderPipelineBatching;
            try
            {
                GraphicsSettings.useScriptableRenderPipelineBatching = false;
                Object.DestroyImmediate(Render(camera, 384, 240));
                GraphicsSettings.useScriptableRenderPipelineBatching = batching;
                Object.DestroyImmediate(Render(camera, 384, 240));
            }
            finally { GraphicsSettings.useScriptableRenderPipelineBatching = batching; }
        }

        internal static void Capture(Camera camera, int width, int height, string path)
        {
            var texture = Render(camera, width, height);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(texture); }
        }

        private static Texture2D Render(Camera camera, int width, int height)
        {
            var active = RenderTexture.active;
            var target = camera.targetTexture;
            var aspect = camera.aspect;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            var result = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                Require(rt.Create(), "Could not create the camera evidence render texture.");
                camera.aspect = (float)width / height;
                camera.targetTexture = rt;
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = rt });
                RenderTexture.active = rt;
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                result.Apply(false, false);
                return result;
            }
            catch { Object.DestroyImmediate(result); throw; }
            finally
            {
                camera.targetTexture = target;
                camera.aspect = aspect;
                RenderTexture.active = active;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }

        [Serializable] private sealed class Catalog { public CatalogRow[] objects; }
        [Serializable] private sealed class CatalogRow { public string rosterDisposition; public string[] maps, instanceIds; }
        [Serializable] private sealed class BodyBounds
        {
            public string stableInstanceId;
            public Vector3 center, size;
            public Bounds Bounds => new Bounds(center, size);
        }
        [Serializable] private sealed class SceneRecord
        {
            public string mapId, path, sha256;
            public int bodyCount;
            public BodyBounds[] initialBodyBounds;
        }
        [Serializable] private sealed class Receipt
        {
            public string schema = "pb-city-bal09-static-evidence-v2";
            public string createdUtc, unityVersion, candidate, scope, limitations, failure;
            public string specSha256, catalogSha256, cameraSourceSha256, followSourceSha256, growthSourceSha256;
            public string renderMethod = "EditorSceneManager.OpenPreviewScene; RenderPipeline.SubmitRenderRequest / UniversalRenderPipeline.SingleCameraRequest; source scenes discarded without SaveScene";
            public bool complete;
            public List<SceneRecord> scenes = new List<SceneRecord>();
            public List<FrameRecord> frames = new List<FrameRecord>();
        }
        [Serializable] private sealed class FrameRecord
        {
            public string mapId, state, file, sha256, labelRu, placementMethod, cameraMethod;
            public int width, height, stagedCityLevel;
            public float rimDiameter, physicalOpeningDiameter, orthographicSize;
            public Vector3 aperturePosition, cameraPosition, apertureViewportPoint;
            public Quaternion cameraRotation;
            public string[] bodiesOverlappingOpening;
        }
    }
}
