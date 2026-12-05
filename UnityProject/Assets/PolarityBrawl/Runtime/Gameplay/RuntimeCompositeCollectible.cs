using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class RuntimeCompositeCollectible : MonoBehaviour
    {
        [Serializable]
        public struct PartReference
        {
            [SerializeField] private GameObject prefab;
            [SerializeField] private Vector3 localPosition;
            [SerializeField] private Vector3 localScale;

            public PartReference(GameObject partPrefab, Vector3 position)
            {
                prefab = partPrefab;
                localPosition = position;
                localScale = Vector3.one;
            }

            public GameObject Prefab => prefab;
            public Vector3 LocalPosition => localPosition;
            public Vector3 LocalScale => localScale;
        }

        [SerializeField] private List<PartReference> parts = new List<PartReference>();

        private bool expanded;

        public int PartCount => parts?.Count ?? 0;
        public IReadOnlyList<PartReference> Parts => parts;

        public void Configure(IEnumerable<PartReference> references)
        {
            parts = references == null
                ? new List<PartReference>()
                : new List<PartReference>(references);
            expanded = false;
        }

        public IReadOnlyList<RuntimeCollectibleBody> Expand(RuntimeCollectibleBody sourceBody)
        {
            if (expanded)
                throw new InvalidOperationException(name + " composite collectible was expanded twice.");
            if (sourceBody == null || sourceBody.gameObject != gameObject)
                throw new InvalidOperationException(name + " composite collectible requires its root runtime body.");
            if (parts == null || parts.Count < 2)
                throw new InvalidOperationException(name + " composite collectible requires at least two saved parts.");
            if (Vector3.Distance(transform.localScale, Vector3.one) > 0.0001f)
                throw new InvalidOperationException(name + " composite collectible root must retain scale one.");

            var result = InstantiateElements(
                transform,
                sourceBody.StableInstanceId,
                1f,
                transform.parent,
                gameObject.layer);
            expanded = true;
            sourceBody.gameObject.SetActive(false);
            return result;
        }

        public IReadOnlyList<RuntimeCollectibleBody> InstantiateElements(
            Transform anchor,
            string stableInstanceId,
            float uniformScale,
            Transform parent,
            int layer)
        {
            if (anchor == null) throw new ArgumentNullException(nameof(anchor));
            if (string.IsNullOrWhiteSpace(stableInstanceId))
                throw new ArgumentException("Composite runtime elements require a stable id.", nameof(stableInstanceId));
            if (uniformScale <= 0f || float.IsNaN(uniformScale) || float.IsInfinity(uniformScale))
                throw new ArgumentOutOfRangeException(nameof(uniformScale));
            if (parts == null || parts.Count < 2)
                throw new InvalidOperationException(name + " composite collectible requires at least two saved parts.");

            var result = new List<RuntimeCollectibleBody>(parts.Count);
            for (var index = 0; index < parts.Count; index++)
            {
                var part = parts[index];
                if (part.Prefab == null)
                    throw new InvalidOperationException($"{name} composite part {index + 1} has no prefab.");
                var partScale = part.LocalScale;
                if (partScale.x <= 0f || partScale.y <= 0f || partScale.z <= 0f)
                    throw new InvalidOperationException($"{name} composite part {index + 1} has an invalid scale.");

                var worldPosition = anchor.TransformPoint(part.LocalPosition * uniformScale);
                var clone = Instantiate(part.Prefab, worldPosition, anchor.rotation, parent);
                clone.name = anchor.name + "_Element_" + (index + 1).ToString("00");
                clone.transform.localScale = partScale * uniformScale;
                SetLayerRecursively(clone, layer);

                var body = clone.GetComponent<RuntimeCollectibleBody>();
                var rigidbody = clone.GetComponent<Rigidbody>();
                var authoring = clone.GetComponent<PolarityBrawl.Authoring.CollectibleAuthoring>();
                if (body == null || rigidbody == null || authoring == null)
                    throw new InvalidOperationException(
                        $"{name} composite part prefab {part.Prefab.name} is missing its gameplay root.");
                var scaledCaptureDiameter = body.RequiredCaptureDiameter * uniformScale;
                body.Configure(
                    stableInstanceId + "-element-" + (index + 1).ToString("00"),
                    CapturePolicy.PhysicalAperture,
                    rigidbody,
                    authoring,
                    scaledCaptureDiameter);
                result.Add(body);
            }

            IgnoreElementCollisions(result);
            return result;
        }

        private static void IgnoreElementCollisions(IReadOnlyList<RuntimeCollectibleBody> elements)
        {
            for (var leftIndex = 0; leftIndex < elements.Count; leftIndex++)
            {
                for (var rightIndex = leftIndex + 1; rightIndex < elements.Count; rightIndex++)
                {
                    for (var leftColliderIndex = 0;
                         leftColliderIndex < elements[leftIndex].CachedColliderCount;
                         leftColliderIndex++)
                    {
                        var leftCollider = elements[leftIndex].CachedColliderAt(leftColliderIndex);
                        for (var rightColliderIndex = 0;
                             rightColliderIndex < elements[rightIndex].CachedColliderCount;
                             rightColliderIndex++)
                        {
                            var rightCollider = elements[rightIndex].CachedColliderAt(rightColliderIndex);
                            if (leftCollider != null && rightCollider != null)
                                Physics.IgnoreCollision(leftCollider, rightCollider, true);
                        }
                    }
                }
            }
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            for (var index = 0; index < root.transform.childCount; index++)
                SetLayerRecursively(root.transform.GetChild(index).gameObject, layer);
        }
    }
}
