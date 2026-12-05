#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEngine;
namespace PolarityBrawl.Tests.PlayMode
{
    // Test-only observation of actual solver contacts, never collision suppression.
    public sealed class StadiumMotorContactProbe : MonoBehaviour
    {
        private readonly Dictionary<RuntimeCollectibleBody, float> contacts = new();
        public readonly List<string> Raw = new() { "time,other,normalY,separation,impulseY" };
        private void OnCollisionStay(Collision collision)
        {
            for (var i = 0; i < collision.contactCount; i++)
            {
                var point = collision.GetContact(i);
                var selfFirst = point.thisCollider.attachedRigidbody == GetComponent<Rigidbody>();
                var shape = selfFirst ? point.otherCollider : point.thisCollider;
                var normal = selfFirst ? point.normal : -point.normal;
                var other = shape.GetComponentInParent<RuntimeCollectibleBody>();
                if (Raw.Count < 12000) Raw.Add(System.FormattableString.Invariant($"{Time.fixedTime:R},{shape.name},{normal.y:R},{point.separation:R},{point.impulse.y:R}"));
                if (other != null && other.gameObject != gameObject && normal.y > .3f && point.separation < .15f)
                    contacts[other] = Time.fixedTime;
            }
        }
        public RuntimeCollectibleBody[] CurrentPartners() => contacts
            .Where(p => p.Key != null && p.Key.gameObject.activeInHierarchy && !p.Key.ScoreCommitted && Time.fixedTime-p.Value < .25f)
            .Select(p => p.Key).OrderBy(p => p.RequiredCaptureDiameter).ThenBy(p => p.StableInstanceId).ToArray();
    }
}
#endif
