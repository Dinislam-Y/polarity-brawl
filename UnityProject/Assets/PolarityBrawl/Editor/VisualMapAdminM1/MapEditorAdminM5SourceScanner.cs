using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static class MapEditorAdminM5SourceScanner
    {
        public static MapAdminM5SourceCatalogue Capture(Scene scene, string sourceScenePath, string sourceHash,
            string workingScenePath = null)
        {
            WorkshopWorld.RequireEdit();
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("M5 source scene is not loaded.");
            if (string.IsNullOrWhiteSpace(sourceScenePath))
                throw new ArgumentException("M5 source scene path is empty.");
            if (string.IsNullOrWhiteSpace(sourceHash))
                sourceHash = WorkshopPaths.FileHash(sourceScenePath);

            var catalogue = new MapAdminM5SourceCatalogue
            {
                sourceScenePath = sourceScenePath,
                sourceSceneHash = sourceHash,
                workingScenePath = workingScenePath,
                capturedUtc = DateTime.UtcNow.ToString("O"),
                revision = (MapEditorAdminM5State.LoadCatalogue()?.revision ?? 0) + 1
            };

            var roots = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .Select(x => x.gameObject)
                .Concat(WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene).Select(x => x.gameObject))
                .Distinct()
                .OrderBy(Identity, StringComparer.Ordinal)
                .ToArray();

            foreach (var root in roots)
            {
                string id = Identity(root);
                if (string.IsNullOrEmpty(id)) continue;
                catalogue.objects.Add(CaptureObject(root, id, sourceScenePath, sourceHash));
            }
            return catalogue;
        }

        public static MapAdminM5SourceSnapshot CaptureObject(GameObject root, string sourceScenePath,
            string sourceHash)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            string id = Identity(root);
            if (string.IsNullOrEmpty(id))
                throw new InvalidOperationException("M5 target has no stable identity.");
            return CaptureObject(root, id, sourceScenePath, sourceHash);
        }

        static MapAdminM5SourceSnapshot CaptureObject(GameObject root, string id,
            string sourceScenePath, string sourceHash)
        {
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            var body = root.GetComponent<RuntimeCollectibleBody>();
            var rb = root.GetComponent<Rigidbody>();
            string fingerprint = WorkshopFingerprint.ForObject(root);
            var pose = root.GetComponent<WorkshopPoseAnimation>();
            string clipPath = pose != null && pose.clip != null ? AssetDatabase.GetAssetPath(pose.clip) : null;
            string clipHash = !string.IsNullOrEmpty(clipPath) ? WorkshopPaths.FileHash(clipPath) : null;
            var animationRoot = WorkshopAnimation.ResolveAnimationRoot(root);
            float projectedDiameter = float.PositiveInfinity;
            string captureReadSource = "UNAVAILABLE: RuntimeCollectibleBody missing";
            if (body != null)
            {
                // The source catalogue is a read operation. It intentionally uses the
                // editor mesh reader instead of materialising RuntimeCollectibleBody's
                // lazy production cache merely to draw diagnostics.
                projectedDiameter = WorkshopGeometry.ProjectedDiameterReadOnly(body);
                captureReadSource = body.WorkshopCaptureCacheMaterialized
                    ? "read-only mesh sample; production cache already materialized"
                    : "read-only mesh sample; production cache not materialized";
            }

            var snapshot = new MapAdminM5SourceSnapshot
            {
                id = id,
                displayName = WorkshopCatalogue.DisplayName(root.name),
                sourceScenePath = sourceScenePath,
                sourceSceneHash = sourceHash,
                objectFingerprint = fingerprint,
                physicsOwner = rb == null
                    ? "UNAVAILABLE: Rigidbody missing"
                    : body != null
                        ? "saved: Rigidbody + WorkshopObjectAuthoring; runtime policy: RuntimeCollectibleBody"
                        : "saved/effective: Rigidbody",
                cacheOwner = body != null
                    ? "RuntimeCollectibleBody.captureGeometry/collider cache (non-serialized)"
                    : "UNAVAILABLE: RuntimeCollectibleBody missing",
                cacheGeneration = body != null ? body.WorkshopCacheRevision : 0,
                captureCacheMaterialized = body != null && body.WorkshopCaptureCacheMaterialized,
                colliderCacheMaterialized = body != null && body.WorkshopColliderCacheMaterialized,
                cacheRevision = "generation:" + (body != null ? body.WorkshopCacheRevision : 0) +
                                "|profile:" + (author != null ? author.revision : 0) +
                                "|fingerprint:" + Short(fingerprint),
                captureReadSource = captureReadSource,
                physicsAvailable = rb != null,
                physics = rb != null ? WorkshopObjects.DescribePhysics(root) : null,
                colliders = WorkshopObjects.DescribeColliders(root),
                manualColliders = author != null && author.manualColliders,
                profileRevision = author != null ? author.revision : 0,
                authoredDimensions = author != null ? author.dimensions : Vector3.zero,
                placementRadius = author != null ? author.placementRadius : 0f,
                captureDiameter = author != null ? author.captureDiameter : 0f,
                projectedDiameter = projectedDiameter,
                animationRoot = animationRoot != null
                    ? AnimationUtility.CalculateTransformPath(animationRoot.transform, root.transform)
                    : null,
                bonePaths = WorkshopAnimation.EditableBonePaths(root).ToList(),
                sourceClipPath = clipPath,
                sourceClipHash = clipHash,
                sourceClipName = pose != null && pose.clip != null ? pose.clip.name : null,
                animationOverrideEnabled = pose != null && pose.overrideEnabled,
                fixedPose = pose != null && pose.fixedPose,
                fixedTime = pose != null ? pose.fixedTime : 0f,
                loop = pose == null || pose.loop,
                speed = pose != null ? pose.speed : 1f
            };

            if (body != null && snapshot.physics != null)
            {
                snapshot.physics.useGravity = body.WorkshopAuthoredGravity;
                snapshot.physics.isKinematic = body.WorkshopAuthoredKinematic;
                snapshot.physics.constraints = (int)body.WorkshopAuthoredConstraints;
            }
            if (author != null && snapshot.physics != null && author.hasBalanceOverride)
                snapshot.physics.mass = author.mass;
            return snapshot;
        }

        public static string Identity(GameObject root) =>
            root != null
                ? root.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId ??
                  root.GetComponent<WorkshopObjectAuthoring>()?.authoringId
                : null;

        static string Short(string value) => string.IsNullOrEmpty(value)
            ? "missing"
            : value.Substring(0, Math.Min(12, value.Length));
    }
}
