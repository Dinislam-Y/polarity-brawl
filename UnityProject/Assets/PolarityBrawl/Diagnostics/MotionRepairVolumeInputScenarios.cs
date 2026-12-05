#if UNITY_EDITOR
using System;
using System.IO;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Input-only development fixtures for master items 042 and 095.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private bool IsVolumeInputScenario => Scenario == "bus-clear-corridor" ||
            Scenario.StartsWith("prop-envelope-", StringComparison.Ordinal);
        private RuntimeCollectibleBody envelopeProp;
        private BoxCollider envelopePropShape;
        private CollectibleDefinitionAsset envelopeDefinition;
        private StreamWriter envelopeTrace;
        private static readonly System.Reflection.MethodInfo EnvelopeBlocking = typeof(LivingTrafficCoordinator).GetMethod(
            "IsBlockingCollider", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.MethodInfo EnvelopeFootprint = typeof(LivingTrafficCoordinator).GetMethod(
            "ReadColliderFootprint", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.FieldInfo EnvelopeSupportTolerance = typeof(LivingTrafficCoordinator).GetField(
            "ProbeSupportTolerance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        private bool envelopeLowWideInput;

        private void PrepareVolumeInputFixture(LivingTrafficAgent[] cars)
        {
            var actor = Scenario == "bus-clear-corridor" ? cars[cars.Length - 1] : cars[0];
            participants = new[] { actor };
            Place(actor, Vector3.zero, 0f);
            if (Scenario == "bus-clear-corridor")
            {
                var innerWidth = 2f * SideHalf(actor) + 0.4f;
                var back = -LongHalf(actor) - 0.5f;
                var front = 12f - LongHalf(actor);
                foreach (var side in new[] { -1f, 1f })
                    Cube(side < 0f ? "QA_BUS_CORRIDOR_LEFT" : "QA_BUS_CORRIDOR_RIGHT",
                        origin + new Vector3(side * (innerWidth * 0.5f + 0.2f), 1f, (front + back) * 0.5f),
                        new Vector3(0.4f, 2f, front - back));
                Event("BUS_CORRIDOR_INPUT savedLongestVehicle=" + actor.StableInstanceId +
                    " footprintWidth=" + F(2f * SideHalf(actor)) + " innerWidth=" + F(innerWidth) +
                    " fullRearExitTravel=12 duration=5 driver=actual-coordinator noVelocityInput=true");
                Physics.SyncTransforms();
                LogSpawnOverlap(actor.GetComponent<BoxCollider>());
                return;
            }
            if (EnvelopeBlocking == null || EnvelopeBlocking.GetParameters().Length != 5 ||
                EnvelopeFootprint == null || EnvelopeFootprint.GetParameters().Length != 1 ||
                EnvelopeSupportTolerance == null || !EnvelopeSupportTolerance.IsLiteral)
                throw new InvalidOperationException("Envelope observation runtime contract missing.");
            var dimensions = new Vector3(0.4f, 0.4f, 0.4f);
            var massRatio = Scenario == "prop-envelope-light-half" ? 0.1f : 0.2f;
            if (Scenario == "prop-envelope-heavy") massRatio = 0.31f;
            if (Scenario == "prop-envelope-tall") dimensions.y = 0.55f;
            if (Scenario == "prop-envelope-wide") dimensions.x = 1.05f;
            envelopeLowWideInput = Scenario == "prop-envelope-wide" &&
                Environment.GetEnvironmentVariable("PB_MOTION_LOW_WIDE_PROP") == "1";
            if (envelopeLowWideInput) dimensions.y = 0.05f;
            var mass = actor.Body.mass * massRatio;
            var actorShape = actor.GetComponent<BoxCollider>();
            var actorCentre = actorShape.transform.TransformPoint(actorShape.center);
            var position = new Vector3(actorCentre.x, dimensions.y * 0.5f + 0.005f,
                actorCentre.z + LongHalf(actor) + 1f + dimensions.z * 0.5f);
            // A physical collectible, not a fake Collision or injected impact. Create
            // inactive so RuntimeCollectibleBody.Awake sees a complete definition.
            var prop = Cube("QA_" + Scenario.ToUpperInvariant().Replace('-', '_'), position, dimensions);
            prop.SetActive(false);
            envelopePropShape = prop.GetComponent<BoxCollider>();
            envelopePropShape.sharedMaterial = floor.GetComponent<Collider>().sharedMaterial;
            var rigidbody = prop.AddComponent<Rigidbody>();
            rigidbody.mass = mass;
            rigidbody.useGravity = true;
            rigidbody.isKinematic = false;
            rigidbody.constraints = RigidbodyConstraints.None;
            var authoring = prop.AddComponent<CollectibleAuthoring>();
            envelopeDefinition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            envelopeDefinition.stableId = Scenario;
            envelopeDefinition.collectibleClass = CollectibleClass.Micro;
            envelopeDefinition.normalizedDimensions = dimensions;
            envelopeDefinition.mass = mass;
            envelopeDefinition.value = 1;
            envelopeDefinition.semanticRole = "development-input-physical-prop";
            authoring.definition = envelopeDefinition;
            envelopeProp = prop.AddComponent<RuntimeCollectibleBody>();
            envelopeProp.Configure(Scenario, CapturePolicy.PhysicalAperture, rigidbody, authoring);
            envelopeProp.ConfigureGroundedMobility(GroundedMobility.Movable);
            prop.SetActive(true);
            Physics.SyncTransforms();
            LogSpawnOverlap(envelopePropShape);
            LogSpawnOverlap(actorShape);
            envelopeTrace = new StreamWriter(Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name),
                "independent-" + Scenario + "-prop.csv"));
            envelopeTrace.WriteLine("time,tick,id,mass,massRatio,x,y,z,vx,vy,vz,wx,wy,wz,minx,miny,minz,maxx,maxy,maxz,sleeping,state,blockingPolicy,lastCarJ,lastCarPartner,lastCarNudgeAt,strictBlockingPolicy,captureMinY,probeSupportTolerance,supportY,physicalMinY,physicalMaxY,sensorMinY,sensorMaxY,propTopAbovePhysicalBottom,propTopAboveSensorBottom,propTopBelowSupport,lowWideInput");
            Event("PROP_ENVELOPE_INPUT actualRuntimeCollectible=true dimensions=" + V(dimensions) +
                " mass=" + F(mass) + " massRatio=" + F(massRatio) + " lowWideInput=" + envelopeLowWideInput +
                " initialBumperGap=1 driver=actual-coordinator noVelocityInput=true noPostSetupBodyAssignment=true");
        }

        private void SampleVolumeInputObservations()
        {
            if (envelopeTrace == null || envelopeProp == null) return;
            var body = envelopeProp.Body;
            var bounds = envelopePropShape.bounds;
            var actor = participants[0];
            var physicalBounds = actor.GetComponent<BoxCollider>().bounds;
            var captureMinY = actor.CollectibleBody.WorldBounds.min.y;
            var supportTolerance = (float)EnvelopeSupportTolerance.GetRawConstantValue();
            var supportY = captureMinY + supportTolerance;
            var sensor = EnvelopeFootprint.Invoke(null, new object[] { actor.GetComponent<BoxCollider>() });
            var sensorType = sensor.GetType();
            var sensorCentre = (Vector3)sensorType.GetProperty("Centre").GetValue(sensor);
            var sensorHalf = (Vector3)sensorType.GetProperty("HalfExtents").GetValue(sensor);
            var sensorRotation = (Quaternion)sensorType.GetProperty("Rotation").GetValue(sensor);
            var sensorVerticalExtent = Mathf.Abs((sensorRotation * Vector3.right).y) * sensorHalf.x +
                Mathf.Abs((sensorRotation * Vector3.up).y) * sensorHalf.y +
                Mathf.Abs((sensorRotation * Vector3.forward).y) * sensorHalf.z;
            var sensorMinY = sensorCentre.y - sensorVerticalExtent;
            var sensorMaxY = sensorCentre.y + sensorVerticalExtent;
            var forward = actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
            // Read-only real policy observation, never substituted into a decision.
            // Reflection cost is outside the measured Coordinator TickFixed call.
            var blocking = (bool)EnvelopeBlocking.Invoke(coordinator, new object[] {
                envelopePropShape, actor, supportY, forward, false });
            var strictBlocking = (bool)EnvelopeBlocking.Invoke(coordinator, new object[] {
                envelopePropShape, actor, supportY, forward, true });
            envelopeTrace.WriteLine(string.Join(",", new[] { F(Elapsed), tick.ToString(), envelopeProp.StableInstanceId,
                F(body.mass), F(body.mass / actor.Body.mass), V(body.position), V(body.linearVelocity), V(body.angularVelocity),
                V(bounds.min), V(bounds.max), B(body.IsSleeping()), envelopeProp.State.ToString(), B(blocking),
                ReadValue(actor, "LastNudgeImpulse"), ReadValue(actor, "LastNudgePartner"), ReadValue(actor, "LastNudgeAt"),
                B(strictBlocking), F(captureMinY), F(supportTolerance), F(supportY),
                F(physicalBounds.min.y), F(physicalBounds.max.y), F(sensorMinY), F(sensorMaxY),
                B(bounds.max.y > physicalBounds.min.y), B(bounds.max.y > sensorMinY),
                B(bounds.max.y < supportY), B(envelopeLowWideInput) }));
        }

        private void CloseVolumeInputObservations()
        {
            if (envelopeTrace != null) { envelopeTrace.Flush(); envelopeTrace.Dispose(); envelopeTrace = null; }
            if (envelopeDefinition != null) { Object.Destroy(envelopeDefinition); envelopeDefinition = null; }
        }
    }
}
#endif
