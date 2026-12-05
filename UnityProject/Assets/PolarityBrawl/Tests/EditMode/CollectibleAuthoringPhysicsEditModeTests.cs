using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class CollectibleAuthoringPhysicsEditModeTests
    {
        [TestCase(RigidbodyConstraints.None)]
        [TestCase(RigidbodyConstraints.FreezeRotationY)]
        public void InspectingAndRepositioningAnchoredBodyPreservesAuthoredPhysics(RigidbodyConstraints constraints)
        {
            var root=GameObject.CreatePrimitive(PrimitiveType.Cube);
            var definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            try
            {
                definition.value=5;definition.mass=1;definition.normalizedDimensions=Vector3.one;
                definition.requiredCaptureDiameter=2;definition.placementClearanceRadius=1;
                var rigidbody=root.AddComponent<Rigidbody>();
                rigidbody.constraints=constraints;
                rigidbody.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
                rigidbody.interpolation=RigidbodyInterpolation.Interpolate;
                var authoring=root.AddComponent<CollectibleAuthoring>();authoring.definition=definition;
                var body=root.AddComponent<RuntimeCollectibleBody>();
                body.Configure("editor-inspection",CapturePolicy.PhysicalAperture,rigidbody,authoring);
                body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);

                // Recovery receipts and authoring tools inspect these before a scene save.
                Assert.That(body.SpawnPosition,Is.EqualTo(root.transform.position));
                Assert.That(body.AuthoredLocalScale,Is.EqualTo(Vector3.one));
                body.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);
                root.transform.position=new Vector3(20,0,30);
                body.Configure("editor-inspection",CapturePolicy.PhysicalAperture,rigidbody,authoring);

                Assert.That(body.SpawnPosition,Is.EqualTo(root.transform.position));
                Assert.That(rigidbody.constraints,Is.EqualTo(constraints));
                Assert.That(rigidbody.collisionDetectionMode,Is.EqualTo(CollisionDetectionMode.ContinuousDynamic));
                Assert.That(rigidbody.interpolation,Is.EqualTo(RigidbodyInterpolation.Interpolate));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(definition);
            }
        }
    }
}
