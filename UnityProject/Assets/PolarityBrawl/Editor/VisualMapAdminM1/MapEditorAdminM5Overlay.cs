using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM5Controller
    {
        sealed class OverlayLayer : IDisposable
        {
            public readonly GameObject gameObject;
            readonly Mesh mesh;
            readonly Material material;
            readonly List<Vector3> vertices = new();
            readonly List<int> indices = new();

            public OverlayLayer(Transform parent, string name, Color color)
            {
                gameObject = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer))
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                gameObject.transform.SetParent(parent, false);
                mesh = new Mesh { name = name + " Mesh", hideFlags = HideFlags.HideAndDontSave };
                mesh.MarkDynamic();
                gameObject.GetComponent<MeshFilter>().sharedMesh = mesh;
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ??
                                Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
                if (shader == null) throw new InvalidOperationException("No unlit shader is available for M5 overlays.");
                material = new Material(shader) { name = name + " Material", hideFlags = HideFlags.HideAndDontSave };
                if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
                if (material.HasProperty("_Color")) material.SetColor("_Color", color);
                material.renderQueue = 4000;
                var renderer = gameObject.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            public void Begin(bool visible)
            {
                vertices.Clear();
                indices.Clear();
                gameObject.SetActive(visible);
            }

            public void Segment(Vector3 a, Vector3 b)
            {
                int index = vertices.Count;
                vertices.Add(a); vertices.Add(b);
                indices.Add(index); indices.Add(index + 1);
            }

            public void Cross(Vector3 point, float size)
            {
                Segment(point - Vector3.right * size, point + Vector3.right * size);
                Segment(point - Vector3.up * size, point + Vector3.up * size);
                Segment(point - Vector3.forward * size, point + Vector3.forward * size);
            }

            public void Circle(Vector3 center, Vector3 normal, float radius, int count = 48)
            {
                if (!float.IsFinite(radius) || radius <= 0f) return;
                normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up;
                Vector3 tangent = Vector3.Cross(normal, Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < .9f
                    ? Vector3.up : Vector3.right).normalized;
                Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
                Vector3 previous = center + tangent * radius;
                for (int i = 1; i <= count; i++)
                {
                    float angle = i * Mathf.PI * 2f / count;
                    Vector3 current = center + (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * radius;
                    Segment(previous, current);
                    previous = current;
                }
            }

            public void Bounds(Bounds bounds)
            {
                Vector3 min = bounds.min, max = bounds.max;
                Vector3[] p =
                {
                    new(min.x,min.y,min.z),new(max.x,min.y,min.z),new(max.x,min.y,max.z),new(min.x,min.y,max.z),
                    new(min.x,max.y,min.z),new(max.x,max.y,min.z),new(max.x,max.y,max.z),new(min.x,max.y,max.z)
                };
                int[,] edges =
                {
                    {0,1},{1,2},{2,3},{3,0},{4,5},{5,6},{6,7},{7,4},{0,4},{1,5},{2,6},{3,7}
                };
                for (int i = 0; i < edges.GetLength(0); i++) Segment(p[edges[i,0]], p[edges[i,1]]);
            }

            public void LocalBox(Transform transform, Vector3 center, Vector3 size)
            {
                Vector3 half = size * .5f;
                Vector3[] local =
                {
                    center+new Vector3(-half.x,-half.y,-half.z),center+new Vector3(half.x,-half.y,-half.z),
                    center+new Vector3(half.x,-half.y,half.z),center+new Vector3(-half.x,-half.y,half.z),
                    center+new Vector3(-half.x,half.y,-half.z),center+new Vector3(half.x,half.y,-half.z),
                    center+new Vector3(half.x,half.y,half.z),center+new Vector3(-half.x,half.y,half.z)
                };
                Vector3[] world = local.Select(transform.TransformPoint).ToArray();
                int[,] edges =
                {
                    {0,1},{1,2},{2,3},{3,0},{4,5},{5,6},{6,7},{7,4},{0,4},{1,5},{2,6},{3,7}
                };
                for (int i = 0; i < edges.GetLength(0); i++) Segment(world[edges[i,0]], world[edges[i,1]]);
            }

            public void Commit()
            {
                mesh.Clear(false);
                if (vertices.Count == 0) return;
                mesh.SetVertices(vertices);
                mesh.SetIndices(indices, MeshTopology.Lines, 0, false);
                mesh.RecalculateBounds();
            }

            public void Dispose()
            {
                if (gameObject != null) UnityEngine.Object.DestroyImmediate(gameObject);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        sealed class OverlayMutationGuard
        {
            readonly string physics;
            readonly string colliders;
            readonly int cacheRevision;
            readonly bool captureMaterialized;
            readonly bool colliderMaterialized;
            readonly RuntimeCollectibleBody body;

            public OverlayMutationGuard(GameObject root)
            {
                physics = root != null && root.GetComponent<Rigidbody>() != null
                    ? JsonUtility.ToJson(WorkshopObjects.DescribePhysics(root)) : "none";
                colliders = root != null ? JsonUtility.ToJson(new ColliderList { values = WorkshopObjects.DescribeColliders(root) }) : "none";
                body = root != null ? root.GetComponent<RuntimeCollectibleBody>() : null;
                cacheRevision = body != null ? body.WorkshopCacheRevision : 0;
                captureMaterialized = body != null && body.WorkshopCaptureCacheMaterialized;
                colliderMaterialized = body != null && body.WorkshopColliderCacheMaterialized;
            }

            public void Verify(GameObject root)
            {
                string currentPhysics = root != null && root.GetComponent<Rigidbody>() != null
                    ? JsonUtility.ToJson(WorkshopObjects.DescribePhysics(root)) : "none";
                string currentColliders = root != null ? JsonUtility.ToJson(new ColliderList { values = WorkshopObjects.DescribeColliders(root) }) : "none";
                if (!string.Equals(physics, currentPhysics, StringComparison.Ordinal) ||
                    !string.Equals(colliders, currentColliders, StringComparison.Ordinal) ||
                    (body != null && (body.WorkshopCacheRevision != cacheRevision ||
                                      body.WorkshopCaptureCacheMaterialized != captureMaterialized ||
                                      body.WorkshopColliderCacheMaterialized != colliderMaterialized)))
                    throw new InvalidOperationException("M5 diagnostic overlay attempted to mutate physics/cache state.");
            }

            [Serializable] sealed class ColliderList { public List<WorkshopColliderDescriptor> values; }
        }

        static GameObject overlayRoot;
        static OverlayLayer visualOverlay, colliderOverlay, previewOverlay, captureOverlay,
            supportOverlay, comOverlay, sectionOverlay, skeletonOverlay;
        static PolarityArenaSession observedSession;
        static PolarityArenaSession.WorkshopObservation? latestObservation;
        static string overlayTargetId;
        static string overlayFingerprint;
        static float overlayUpdatedAt;
        static readonly List<Vector3> OverlaySection = new();

        static void BindOverlays()
        {
            UnbindOverlays();
            if (!EditorApplication.isPlaying || target == null) return;
            overlayRoot = new GameObject("[M5 Render Only Overlays]") { hideFlags = HideFlags.HideAndDontSave };
            visualOverlay = new OverlayLayer(overlayRoot.transform, "M5 Visual", new Color(.1f,.9f,1f,1f));
            colliderOverlay = new OverlayLayer(overlayRoot.transform, "M5 Collider", new Color(.2f,1f,.35f,1f));
            previewOverlay = new OverlayLayer(overlayRoot.transform, "M5 Collider Preview", new Color(1f,.62f,.08f,1f));
            captureOverlay = new OverlayLayer(overlayRoot.transform, "M5 Capture", new Color(1f,.15f,.72f,1f));
            supportOverlay = new OverlayLayer(overlayRoot.transform, "M5 Support", new Color(1f,.16f,.12f,1f));
            comOverlay = new OverlayLayer(overlayRoot.transform, "M5 Center Of Mass", new Color(1f,.92f,.1f,1f));
            sectionOverlay = new OverlayLayer(overlayRoot.transform, "M5 Section Hole", new Color(.72f,.28f,1f,1f));
            skeletonOverlay = new OverlayLayer(overlayRoot.transform, "M5 Skeleton", Color.white);
            observedSession = UnityEngine.Object.FindObjectsByType<PolarityArenaSession>(FindObjectsSortMode.None).FirstOrDefault();
            if (observedSession != null)
            {
                observedSession.WorkshopObservedBody = target.GetComponent<RuntimeCollectibleBody>();
                observedSession.WorkshopObserved += ReceiveM5Observation;
            }
            latestObservation = null;
            overlayTargetId = null;
            overlayFingerprint = null;
            UpdateOverlays(true);
        }

        static void UnbindOverlays()
        {
            if (observedSession != null)
            {
                observedSession.WorkshopObserved -= ReceiveM5Observation;
                if (observedSession.WorkshopObservedBody != null && target != null &&
                    observedSession.WorkshopObservedBody.gameObject == target)
                    observedSession.WorkshopObservedBody = null;
            }
            observedSession = null;
            latestObservation = null;
            foreach (var layer in new[] { visualOverlay, colliderOverlay, previewOverlay, captureOverlay,
                         supportOverlay, comOverlay, sectionOverlay, skeletonOverlay }) layer?.Dispose();
            visualOverlay = colliderOverlay = previewOverlay = captureOverlay = supportOverlay = comOverlay =
                sectionOverlay = skeletonOverlay = null;
            if (overlayRoot != null) UnityEngine.Object.DestroyImmediate(overlayRoot);
            overlayRoot = null;
        }

        static void ReceiveM5Observation(PolarityArenaSession.WorkshopObservation value)
        {
            if (target != null && value.Body != null && value.Body.gameObject == target) latestObservation = value;
        }

        static void UpdateOverlays(bool force = false)
        {
            if (overlayRoot == null || target == null || plan == null) return;
            overlayRoot.SetActive(Active);
            if (!Active) return;
            string id = Identity(target);
            string fingerprint = WorkshopFingerprint.ForObject(target);
            if (!force && id == overlayTargetId && fingerprint == overlayFingerprint &&
                Time.realtimeSinceStartup - overlayUpdatedAt < .1f && !WorkshopTrials.Running) return;
            var guard = new OverlayMutationGuard(target);
            try
            {
                visualOverlay.Begin(plan.overlayVisual);
                colliderOverlay.Begin(plan.overlayCollider);
                previewOverlay.Begin(plan.overlayCollider && (plan.colliderPreview || plan.colliderDirty));
                captureOverlay.Begin(plan.overlayCapture);
                supportOverlay.Begin(plan.overlaySupport);
                comOverlay.Begin(plan.overlayCenterOfMass);
                sectionOverlay.Begin(plan.overlaySection);
                skeletonOverlay.Begin(plan.tab == MapAdminM5Tab.Bones && bones.Length > 0);

                if (plan.overlayVisual) visualOverlay.Bounds(WorkshopGeometry.WorldBounds(target));
                if (plan.overlayCollider) DrawActualColliders();
                if (plan.overlayCollider && (plan.colliderPreview || plan.colliderDirty) && plan.colliderDraft != null)
                    DrawDescriptor(previewOverlay, target, plan.colliderDraft);
                if (plan.overlayCapture) DrawCaptureReadOnly();
                if (plan.overlaySupport) DrawSupportAndContact();
                if (plan.overlayCenterOfMass) DrawCenterOfMass();
                if (plan.overlaySection) DrawSectionAndHole();
                if (plan.tab == MapAdminM5Tab.Bones) DrawSkeleton();

                foreach (var layer in new[] { visualOverlay, colliderOverlay, previewOverlay, captureOverlay,
                             supportOverlay, comOverlay, sectionOverlay, skeletonOverlay }) layer?.Commit();
                guard.Verify(target);
                overlayTargetId = id;
                overlayFingerprint = WorkshopFingerprint.ForObject(target);
                overlayUpdatedAt = Time.realtimeSinceStartup;
            }
            catch (Exception e)
            {
                SetStatus("Overlay blocked: " + e.Message);
                foreach (var layer in new[] { visualOverlay, colliderOverlay, previewOverlay, captureOverlay,
                             supportOverlay, comOverlay, sectionOverlay, skeletonOverlay })
                {
                    layer?.Begin(false); layer?.Commit();
                }
            }
        }

        static void DrawActualColliders()
        {
            foreach (var collider in target.GetComponentsInChildren<Collider>(true))
            {
                if (collider is BoxCollider box) colliderOverlay.LocalBox(box.transform, box.center, box.size);
                else if (collider is SphereCollider sphere)
                {
                    Vector3 center = sphere.transform.TransformPoint(sphere.center);
                    float radius = WorkshopColliderOverlay.SphereRadius(sphere);
                    colliderOverlay.Circle(center, Vector3.up, radius);
                    colliderOverlay.Circle(center, Vector3.right, radius);
                    colliderOverlay.Circle(center, Vector3.forward, radius);
                }
                else if (collider is CapsuleCollider capsule) DrawCapsule(colliderOverlay, capsule);
                else colliderOverlay.Bounds(collider.bounds);
            }
        }

        static void DrawDescriptor(OverlayLayer layer, GameObject root, WorkshopColliderDescriptor descriptor)
        {
            Transform owner = string.IsNullOrEmpty(descriptor.childPath)
                ? root.transform : WorkshopJournal.Follow(root.transform, descriptor.childPath);
            if (owner == null) return;
            if (descriptor.kind == "Box") layer.LocalBox(owner, descriptor.center, descriptor.size);
            else if (descriptor.kind == "Sphere")
            {
                Vector3 center = owner.TransformPoint(descriptor.center);
                Vector3 scale = owner.lossyScale;
                float radius = descriptor.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                layer.Circle(center, Vector3.up, radius); layer.Circle(center, Vector3.right, radius); layer.Circle(center, Vector3.forward, radius);
            }
            else if (descriptor.kind == "Capsule")
            {
                Vector3 scale = owner.lossyScale;
                int axisIndex = Mathf.Clamp(descriptor.direction, 0, 2);
                Vector3 axis = owner.rotation * (axisIndex == 0 ? Vector3.right : axisIndex == 1 ? Vector3.up : Vector3.forward);
                float radius = descriptor.radius * Mathf.Max(Mathf.Abs(scale[(axisIndex + 1) % 3]), Mathf.Abs(scale[(axisIndex + 2) % 3]));
                float height = Mathf.Max(descriptor.height * Mathf.Abs(scale[axisIndex]), radius * 2f);
                DrawCapsule(layer, owner.TransformPoint(descriptor.center), axis, radius, height);
            }
        }

        static void DrawCapsule(OverlayLayer layer, CapsuleCollider capsule)
        {
            WorkshopColliderOverlay.CapsuleDimensions(capsule, out var center, out var axis, out float radius, out float height);
            DrawCapsule(layer, center, axis, radius, height);
        }

        static void DrawCapsule(OverlayLayer layer, Vector3 center, Vector3 axis, float radius, float height)
        {
            axis = axis.normalized;
            Vector3 extent = axis * Mathf.Max(0f, height * .5f - radius);
            layer.Circle(center + extent, axis, radius);
            layer.Circle(center - extent, axis, radius);
            Vector3 radial = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) < .9f ? Vector3.up : Vector3.right).normalized;
            Vector3 other = Vector3.Cross(axis, radial).normalized;
            foreach (var direction in new[] { radial, -radial, other, -other })
                layer.Segment(center + extent + direction * radius, center - extent + direction * radius);
        }

        static void DrawCaptureReadOnly()
        {
            var body = target.GetComponent<RuntimeCollectibleBody>();
            if (body == null) return;
            var vertices = WorkshopGeometry.CaptureVerticesReadOnly(body);
            if (vertices.Count == 0) return;
            int step = Mathf.Max(1, vertices.Count / 360);
            float size = Mathf.Clamp(WorkshopGeometry.WorldBounds(target).size.magnitude * .004f, .008f, .05f);
            for (int i = 0; i < vertices.Count; i += step) captureOverlay.Cross(vertices[i], size);
        }

        static void DrawSupportAndContact()
        {
            float size = target != null ? Mathf.Clamp(WorkshopGeometry.WorldBounds(target).size.magnitude * .012f, .02f, .14f) : .05f;
            if (latestObservation.HasValue)
                foreach (var support in latestObservation.Value.Supports)
                {
                    supportOverlay.Cross(support.point, size);
                    supportOverlay.Segment(support.point, support.point + support.normal * size * 5f);
                }
            if (contactProbe != null)
                for (int i = 0; i < contactProbe.Count; i++)
                {
                    ContactPoint point = contactProbe.points[i];
                    supportOverlay.Cross(point.point, size * .75f);
                    supportOverlay.Segment(point.point, point.point + point.normal * size * 4f);
                }
        }

        static void DrawCenterOfMass()
        {
            var rb = target.GetComponent<Rigidbody>();
            if (rb == null) return;
            float size = Mathf.Clamp(WorkshopGeometry.WorldBounds(target).size.magnitude * .05f, .05f, .5f);
            comOverlay.Cross(rb.worldCenterOfMass, size);
        }

        static void DrawSectionAndHole()
        {
            var body = target.GetComponent<RuntimeCollectibleBody>();
            if (body == null) return;
            float surface = latestObservation?.SurfaceY ?? observedSession?.WorkshopSupportY ?? WorkshopGeometry.WorldBounds(target).min.y;
            WorkshopGeometry.CopyCaptureSectionReadOnly(body, surface, OverlaySection);
            for (int i = 0; i + 1 < OverlaySection.Count; i += 2)
                sectionOverlay.Segment(OverlaySection[i], OverlaySection[i + 1]);
            if (latestObservation.HasValue)
            {
                var observation = latestObservation.Value;
                sectionOverlay.Circle(new Vector3(observation.Centre.x, observation.SurfaceY, observation.Centre.z), Vector3.up, observation.Radius, 64);
                sectionOverlay.Cross(observation.Centre, Mathf.Max(.03f, observation.Radius * .08f));
            }
        }

        static void DrawSkeleton()
        {
            if (animationRoot == null) return;
            float size = Mathf.Clamp(WorkshopGeometry.WorldBounds(target).size.magnitude * .01f, .015f, .1f);
            foreach (var bone in bones)
            {
                if (bone == null) continue;
                skeletonOverlay.Cross(bone.position, bone == SelectedBone ? size * 1.8f : size);
                Transform parent = bone.parent;
                if (parent != null && (parent == animationRoot.transform || parent.IsChildOf(animationRoot.transform)))
                    skeletonOverlay.Segment(parent.position, bone.position);
            }
        }
    }
}
