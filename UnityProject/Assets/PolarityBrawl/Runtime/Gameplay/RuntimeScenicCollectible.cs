using System;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Turns an authored scenic repeat into the same physical runtime collectible as its source.
    /// Composite repeats instantiate their saved elements; atomic repeats retain one whole body.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RuntimeScenicCollectible : MonoBehaviour
    {
        private const float CaptureMargin = 0.12f;

        [SerializeField] private string stableInstanceId;
        [SerializeField] private RuntimeCollectibleBody sourceBody;
        [SerializeField, Min(0.01f)] private float scaleMultiplier = 1f;

        public string StableInstanceId => stableInstanceId;
        public RuntimeCollectibleBody SourceBody => sourceBody;
        public float ScaleMultiplier => scaleMultiplier;
        public int RuntimeElementCount =>
            sourceBody == null ? 0 : sourceBody.GetComponent<RuntimeCompositeCollectible>()?.PartCount ?? 1;

        public void Configure(string instanceId, RuntimeCollectibleBody templateBody, float uniformScale)
        {
            stableInstanceId = instanceId;
            sourceBody = templateBody;
            scaleMultiplier = uniformScale;
        }

        public IReadOnlyList<RuntimeCollectibleBody> InstantiateRuntimeBodies(Transform parent)
        {
            ValidateOrThrow();
            var composite = sourceBody.GetComponent<RuntimeCompositeCollectible>();
            if (composite != null)
            {
                gameObject.SetActive(false);
                return composite.InstantiateElements(
                    transform,
                    stableInstanceId,
                    scaleMultiplier,
                    parent,
                    gameObject.layer);
            }

            return new[] { InstantiateAtomicBody(parent) };
        }

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(stableInstanceId))
                throw new InvalidOperationException(name + " scenic collectible has no stable id.");
            if (sourceBody == null || sourceBody.Collectible == null || sourceBody.Collectible.definition == null)
                throw new InvalidOperationException(name + " scenic collectible has no gameplay source body.");
            if (scaleMultiplier <= 0f || float.IsNaN(scaleMultiplier) || float.IsInfinity(scaleMultiplier))
                throw new InvalidOperationException(name + " scenic collectible has an invalid scale multiplier.");
            if (GetComponent<Rigidbody>() != null || GetComponent<RuntimeCollectibleBody>() != null)
                throw new InvalidOperationException(name + " scenic marker must remain authoring-only.");
            if (sourceBody.GetComponent<RuntimeCompositeCollectible>() == null &&
                GetComponents<BoxCollider>().Length != 1)
                throw new InvalidOperationException(name + " atomic scenic collectible requires one saved box collider.");
        }

        private RuntimeCollectibleBody InstantiateAtomicBody(Transform parent)
        {
            var sourceCollider = GetComponent<BoxCollider>();
            var sourceRigidbody = sourceBody.Body;
            var runtimeRoot = new GameObject(name + "_RuntimeBody");
            runtimeRoot.SetActive(false);
            runtimeRoot.transform.SetParent(parent, true);
            runtimeRoot.transform.SetPositionAndRotation(transform.position, transform.rotation);
            runtimeRoot.transform.localScale = Vector3.one;
            for (var childIndex = 0; childIndex < transform.childCount; childIndex++)
            {
                var child = Instantiate(transform.GetChild(childIndex).gameObject, runtimeRoot.transform, false);
                child.name = transform.GetChild(childIndex).name;
            }

            var collider = runtimeRoot.AddComponent<BoxCollider>();
            collider.sharedMaterial = sourceCollider.sharedMaterial;
            collider.center = sourceCollider.center;
            collider.size = sourceCollider.size;
            collider.isTrigger = sourceCollider.isTrigger;
            collider.enabled = sourceCollider.enabled;

            var authoring = runtimeRoot.AddComponent<CollectibleAuthoring>();
            authoring.definition = sourceBody.Collectible.definition;
            var rigidbody = runtimeRoot.AddComponent<Rigidbody>();
            rigidbody.mass = Mathf.Max(0.01f,
                sourceBody.Collectible.definition.mass * scaleMultiplier * scaleMultiplier * scaleMultiplier);
            rigidbody.linearDamping = sourceRigidbody.linearDamping;
            rigidbody.angularDamping = sourceRigidbody.angularDamping;
            rigidbody.useGravity = true;
            rigidbody.isKinematic = false;
            rigidbody.interpolation = sourceRigidbody.interpolation;
            rigidbody.collisionDetectionMode = sourceRigidbody.collisionDetectionMode;
            rigidbody.constraints = sourceRigidbody.constraints;

            var body = runtimeRoot.AddComponent<RuntimeCollectibleBody>();
            var captureDiameter = Mathf.Sqrt(
                collider.size.x * collider.size.x + collider.size.z * collider.size.z) + CaptureMargin;
            body.Configure(stableInstanceId, CapturePolicy.PhysicalAperture, rigidbody, authoring, captureDiameter);
            SetLayerRecursively(runtimeRoot, gameObject.layer);
            gameObject.SetActive(false);
            runtimeRoot.SetActive(true);
            body.InitializeIfNeeded();
            return body;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            for (var index = 0; index < root.transform.childCount; index++)
                SetLayerRecursively(root.transform.GetChild(index).gameObject, layer);
        }
    }
}
