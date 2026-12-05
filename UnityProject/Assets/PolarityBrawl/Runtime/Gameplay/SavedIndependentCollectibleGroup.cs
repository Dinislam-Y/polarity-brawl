using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// A saved editor-baked resource group. Every child remains its own physical capture body;
    /// only collisions between authored siblings are ignored so a dense tree/rock source does
    /// not explode apart when the production scene starts.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SavedIndependentCollectibleGroup : MonoBehaviour
    {
        [SerializeField] private string groupId;
        [SerializeField] private List<RuntimeCollectibleBody> bodies = new List<RuntimeCollectibleBody>();

        public string GroupId => groupId;
        public IReadOnlyList<RuntimeCollectibleBody> Bodies => bodies;

        public void Configure(string id, IEnumerable<RuntimeCollectibleBody> savedBodies)
        {
            groupId = id;
            bodies = savedBodies == null
                ? new List<RuntimeCollectibleBody>()
                : savedBodies.ToList();
        }

        private void Awake()
        {
            ValidateOrThrow();
            for (var leftIndex = 0; leftIndex < bodies.Count; leftIndex++)
            for (var rightIndex = leftIndex + 1; rightIndex < bodies.Count; rightIndex++)
            for (var leftColliderIndex = 0;
                 leftColliderIndex < bodies[leftIndex].CachedColliderCount;
                 leftColliderIndex++)
            for (var rightColliderIndex = 0;
                 rightColliderIndex < bodies[rightIndex].CachedColliderCount;
                 rightColliderIndex++)
            {
                var left = bodies[leftIndex].CachedColliderAt(leftColliderIndex);
                var right = bodies[rightIndex].CachedColliderAt(rightColliderIndex);
                if (left != null && right != null) Physics.IgnoreCollision(left, right, true);
            }
        }

        public void ValidateOrThrow()
        {
            if (string.IsNullOrWhiteSpace(groupId))
                throw new InvalidOperationException(name + " has no saved independent-group id.");
            if (bodies == null || bodies.Count < 2 || bodies.Any(body => body == null))
                throw new InvalidOperationException(groupId + " has an incomplete saved body list.");
            if (bodies.Distinct().Count() != bodies.Count ||
                bodies.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count() != bodies.Count)
                throw new InvalidOperationException(groupId + " repeats a saved body or stable id.");
            if (bodies.Any(body => body.GetComponent<RuntimeCompositeCollectible>() != null ||
                                   body.GetComponent<RuntimeScenicCollectible>() != null))
                throw new InvalidOperationException(groupId + " still contains a runtime expansion marker.");
        }
    }
}
