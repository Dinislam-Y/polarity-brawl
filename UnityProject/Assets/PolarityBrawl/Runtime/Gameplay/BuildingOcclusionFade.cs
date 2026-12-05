using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Runtime
{
    /// <summary>Shared world-space rule; camera overlap alone does not mean the hole is under an object.</summary>
    public static class UnderObjectOpacity
    {
        private static readonly HashSet<string> RoadVehicleClasses = new()
        {
            "car", "truck", "bus", "pickup", "container-truck", "monster-truck", "military-vehicle"
        };

        public static bool IsLargeOccluder(RuntimeCollectibleBody body)
        {
            if (body == null || body.Collectible == null || body.Collectible.definition == null) return false;
            // Vehicles remain opaque, including parked models without a traffic motor.
            if (body.TryGetComponent<LivingTraffic.LivingTrafficAgent>(out var agent) &&
                agent.Role == LivingTraffic.LivingTrafficRole.Vehicle) return false;
            var semanticClass = body.Collectible.definition.semanticClass;
            if (semanticClass != null && (RoadVehicleClasses.Contains(semanticClass) ||
                semanticClass.StartsWith("Vehicle_", System.StringComparison.Ordinal))) return false;
            return body.IsIndependentStadiumSection || body.WorldBounds.size.y > 3f;
        }

        public static bool CanFade(RuntimeCollectibleBody body, Vector3 holeCenter, float openingDiameter, Collider[] colliders)
        {
            if (body == null || !body.isActiveAndEnabled || body.ScoreCommitted || body.IsTransportCarried ||
                body.State != Core.CaptureLifecycleState.Grounded || !IsLargeOccluder(body)) return false;
            if (body.IsCaptureEligible(openingDiameter)) return false;
            foreach (var collider in colliders)
            {
                if (IsDirectlyAbove(collider, holeCenter)) return true;
                if (!body.IsIndependentStadiumSection) continue;
                // Adjacent field tiles can cover the rim even when the centre
                // is under another tile. Reveal the actual opening footprint.
                for (var i = 0; i < 8; i++)
                {
                    var angle = i * Mathf.PI * .25f;
                    var sample = holeCenter + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (openingDiameter * .5f);
                    if (IsDirectlyAbove(collider, sample)) return true;
                }
            }
            return false;
        }

        public static bool IsDirectlyAbove(Collider collider, Vector3 holeCenter)
        {
            if (collider == null || !collider.enabled || collider.isTrigger || !collider.gameObject.activeInHierarchy) return false;
            var bounds = collider.bounds;
            if (holeCenter.x < bounds.min.x || holeCenter.x > bounds.max.x ||
                holeCenter.z < bounds.min.z || holeCenter.z > bounds.max.z || bounds.max.y <= holeCenter.y) return false;
            // Start outside the collider; querying its real shape rejects empty corners of rotated bounds.
            var origin = new Vector3(holeCenter.x, bounds.max.y + .01f, holeCenter.z);
            return collider.Raycast(new Ray(origin, Vector3.down), out _, origin.y - holeCenter.y);
        }
    }

    // Presentation only: never changes collision, support, capture or reward state.
    [DefaultExecutionOrder(1000)]
    public sealed class BuildingOcclusionFade : MonoBehaviour
    {
        public const float OccludedAlpha = .30f;
        public const float FadeSeconds = .15f;
        public const float RestoreSeconds = .20f;
        private readonly List<Entry> entries = new();
        private readonly Ray[] rays = new Ray[9];
        private readonly float[] rayLengths = new float[9];
        private PolarityArenaSession session;
        public int FadedBuildingCount { get; private set; }

        public void Bind(PolarityArenaSession owner)
        {
            session = owner;
            var districtOcclusion = owner.GameplayCamera != null
                ? owner.GameplayCamera.GetComponent<CityMaps.GrandDistrictsCameraOcclusion>() : null;
            foreach (var body in owner.CollectibleBodies)
            {
                if (!UnderObjectOpacity.IsLargeOccluder(body)) continue;
                // One owner per renderer: the district camera handles tall objects.
                // Otherwise either component can cache the other's faded material
                // as its original and leave an eligible target transparent.
                if (districtOcclusion != null) continue;
                entries.Add(new Entry(body));
            }
        }

        private void LateUpdate()
        {
            if (session == null || session.GameplayCamera == null) return;
            var camera = session.GameplayCamera;
            var center = session.ApertureVisualRoot.position;
            var radius = session.VisibleOpeningDiameter * .5f;
            for (var i = 0; i < rays.Length; i++)
            {
                var angle = (i - 1) * Mathf.PI * .25f;
                var point = center + (i == 0 ? Vector3.zero :
                    new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius * .85f);
                rays[i] = camera.ScreenPointToRay(camera.WorldToScreenPoint(point));
                rayLengths[i] = Vector3.Dot(point - rays[i].origin, rays[i].direction);
            }
            FadedBuildingCount = 0;
            foreach (var entry in entries)
            {
                var body = entry.Body;
                var fade = session.GameplaySimulationActive &&
                    UnderObjectOpacity.CanFade(body, session.AperturePosition, session.VisibleOpeningDiameter, entry.Colliders) &&
                    Occludes(entry);
                var target = fade ? OccludedAlpha : 1f;
                var duration = fade ? FadeSeconds : RestoreSeconds;
                var alpha = Mathf.MoveTowards(entry.Alpha, target,
                    (1f - OccludedAlpha) * Time.unscaledDeltaTime / duration);
                // No residual transparency while beside the object or after it becomes edible.
                if (!fade) alpha = 1f;
                if (!Mathf.Approximately(entry.Alpha, alpha)) entry.Apply(alpha);
                if (entry.Alpha < 1f) FadedBuildingCount++;
            }
        }

        private bool Occludes(Entry entry)
        {
            foreach (var renderer in entry.Renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                var bounds = renderer.bounds;
                for (var i = 0; i < rays.Length; i++)
                {
                    if (!bounds.IntersectRay(rays[i], out var distance) || distance >= rayLengths[i]) continue;
                    foreach (var collider in entry.Colliders)
                        if (collider != null && collider.enabled && !collider.isTrigger &&
                            collider.Raycast(rays[i], out _, rayLengths[i])) return true;
                }
            }
            return false;
        }

        private void OnDisable()
        {
            foreach (var entry in entries) entry.Apply(1f);
            FadedBuildingCount = 0;
        }

        private void OnDestroy()
        {
            foreach (var entry in entries) entry.Dispose();
            entries.Clear();
        }

        private sealed class Entry
        {
            public readonly RuntimeCollectibleBody Body;
            public readonly Renderer[] Renderers;
            public readonly Collider[] Colliders;
            public float Alpha = 1f;
            private Material[][] originals;
            private Material[][] transparent;

            public Entry(RuntimeCollectibleBody body)
            {
                Body = body;
                Renderers = body.GetComponentsInChildren<Renderer>(true);
                Colliders = body.GetComponentsInChildren<Collider>(true);
            }

            public void Apply(float alpha)
            {
                if (alpha >= 1f)
                {
                    if (originals != null && Alpha < 1f)
                        for (var r = 0; r < Renderers.Length; r++)
                            if (Renderers[r] != null) Renderers[r].sharedMaterials = originals[r];
                    Alpha = 1f;
                    return;
                }
                if (originals == null)
                {
                    originals = new Material[Renderers.Length][];
                    transparent = new Material[Renderers.Length][];
                    for (var r = 0; r < Renderers.Length; r++)
                    {
                        originals[r] = Renderers[r].sharedMaterials;
                        transparent[r] = new Material[originals[r].Length];
                        for (var m = 0; m < originals[r].Length; m++)
                        {
                            var source = originals[r][m];
                            if (source == null) continue;
                            var clone = new Material(source) { name = source.name + " (hole visibility)" };
                            clone.SetOverrideTag("RenderType", "Transparent");
                            clone.SetFloat("_Surface", 1f);
                            clone.SetFloat("_Blend", 0f);
                            clone.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                            clone.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                            clone.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                            clone.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                            clone.SetFloat("_ZWrite", 0f);
                            clone.SetFloat("_AlphaClip", 0f);
                            clone.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                            clone.DisableKeyword("_ALPHATEST_ON");
                            clone.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                            clone.DisableKeyword("_ALPHAMODULATE_ON");
                            clone.SetShaderPassEnabled("ShadowCaster", false);
                            clone.SetShaderPassEnabled("DepthOnly", false);
                            clone.SetShaderPassEnabled("DepthNormals", false);
                            clone.renderQueue = (int)RenderQueue.Transparent;
                            transparent[r][m] = clone;
                        }
                    }
                }
                for (var r = 0; r < Renderers.Length; r++)
                {
                    if (Renderers[r] == null) continue;
                    for (var m = 0; m < transparent[r].Length; m++)
                    {
                        var material = transparent[r][m];
                        if (material == null) continue;
                        if (material.HasProperty("_BaseColor"))
                        {
                            var color = originals[r][m].GetColor("_BaseColor");
                            color.a *= alpha;
                            material.SetColor("_BaseColor", color);
                        }
                    }
                    if (Alpha >= 1f) Renderers[r].sharedMaterials = transparent[r];
                }
                Alpha = alpha;
            }

            public void Dispose()
            {
                Apply(1f);
                if (transparent == null) return;
                foreach (var materials in transparent)
                    foreach (var material in materials)
                        if (material != null) Object.Destroy(material);
            }
        }
    }
}
