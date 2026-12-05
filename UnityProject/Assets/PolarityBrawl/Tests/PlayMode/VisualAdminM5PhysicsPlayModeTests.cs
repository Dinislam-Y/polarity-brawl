using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class VisualAdminM5PhysicsPlayModeTests
    {
        [UnityTest]
        public IEnumerator ManualCenterOfMass_BecomesEffectiveOnLivePhysicsBody()
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = "M5 Manual COM Live Body";
            var rb = root.AddComponent<Rigidbody>();
            var expected = new Vector3(.1f, .2f, .3f);
            try
            {
                rb.useGravity = false;
                rb.constraints = RigidbodyConstraints.FreezeAll;
                root.transform.SetPositionAndRotation(new Vector3(3f, 2f, -4f),
                    Quaternion.Euler(0f, 35f, 0f));
                Physics.SyncTransforms();
                // Let Unity register the newly-created collider/body first. Authored M5
                // objects have already crossed this boundary before gameplay begins.
                yield return new WaitForFixedUpdate();
                rb.centerOfMass = expected;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();

                Assert.IsFalse(rb.automaticCenterOfMass);
                Assert.That(Vector3.Distance(rb.centerOfMass, expected), Is.LessThan(.0001f));
                Assert.That(Vector3.Distance(rb.worldCenterOfMass, root.transform.TransformPoint(expected)),
                    Is.LessThan(.0001f));
            }
            finally
            {
                Object.Destroy(root);
            }
            yield return null;
        }
    }
}
