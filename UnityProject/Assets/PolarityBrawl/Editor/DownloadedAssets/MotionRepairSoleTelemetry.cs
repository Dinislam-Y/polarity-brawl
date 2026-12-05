// Editor-only observation helper. Copy into the task's Editor harness after the
// current Unity process exits. This never changes a pose, collider or motor.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    internal sealed class MotionRepairSoleTelemetry : IDisposable
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly FieldInfo ClipPlayer = typeof(LivingTrafficMotionRig).GetField("humanClipPlayer", Private);
        private static readonly FieldInfo HumanBinding = typeof(LivingTrafficMotionRig).GetField("humanoidBinding", Private);
        private readonly List<ActorObservation> people = new List<ActorObservation>();
        private readonly List<Vector3> vertices = new List<Vector3>(16384);
        private readonly Mesh snapshot = new Mesh { name = "MotionRepairSoleObservation_EDITOR_ONLY" };
        private readonly StreamWriter csv;

        private sealed class ActorObservation
        {
            internal int traceOrder;
            internal LivingTrafficAgent actor;
            internal SkinnedMeshRenderer[] skins;
            internal BoxCollider collider;
            internal Transform[] joints;
            internal Transform animatorRoot, head, leftShoulder, rightShoulder;
        }

        internal MotionRepairSoleTelemetry(string outputPath, LivingTrafficAgent[] observedActors)
        {
            csv = new StreamWriter(outputPath) { AutoFlush = true };
            csv.Write("time,phase,order,ordinal,id,generation,state,libraryCyclePhase,libraryMovementWeight," +
                      "rootX,rootY,rootZ,supportCorrection,skinMinX,skinMinY,skinMinZ," +
                      "skinSoleGap,colliderBottomY,floorY");
            var jointNames = new[] { "pelvis", "leftThigh", "rightThigh", "leftShin", "rightShin",
                "leftFoot", "rightFoot", "leftToe", "rightToe", "reactionLeftHand", "reactionRightHand", "reactionLeftHandEnd", "reactionRightHandEnd" };
            foreach (var name in jointNames) csv.Write("," + name + "X," + name + "Y," + name + "Z");
            csv.Write(",sourceForwardX,sourceForwardY,sourceForwardZ,headForwardX,headForwardY,headForwardZ,leftShoulderX,leftShoulderY,leftShoulderZ,rightShoulderX,rightShoulderY,rightShoulderZ,headAvailable,leftShoulderAvailable,rightShoulderAvailable");
            csv.WriteLine();
            for (var index = 0; index < observedActors.Length; index++)
            {
                var actor = observedActors[index];
                if (actor.Role != LivingTrafficRole.Person) continue;
                var binding = HumanBinding.GetValue(actor.MotionRig);
                if (binding == null) throw new InvalidOperationException("Missing human binding: " + actor.StableInstanceId);
                var joints = new Transform[jointNames.Length];
                for (var bone = 0; bone < joints.Length; bone++)
                {
                    joints[bone] = (Transform)binding.GetType().GetField(jointNames[bone], Private).GetValue(binding);
                    if (joints[bone] == null) throw new InvalidOperationException("Missing observed joint: " + jointNames[bone]);
                }
                var skins = actor.MotionRig.VisualsRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (skins.Length == 0) throw new InvalidOperationException("Missing observed skin: " + actor.StableInstanceId);
                // Imported rigs need not place their Animator below VisualsRoot.
                // Observe the exact bound playback source instead of guessing hierarchy.
                var player = ClipPlayer.GetValue(actor.MotionRig) as LivingTrafficHumanClipPlayer;
                var animator = player != null ? player.Animator : null;
                if (animator == null || !animator.isHuman)
                    throw new InvalidOperationException("Missing observed playback Animator: " + actor.StableInstanceId);
                people.Add(new ActorObservation { traceOrder = index, actor = actor,
                    collider = actor.GetComponent<BoxCollider>(), joints = joints, skins = skins,
                    animatorRoot = animator.transform, head = animator.GetBoneTransform(HumanBodyBones.Head),
                    leftShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder),
                    rightShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder) });
            }
        }

        // floorY must be read from the actual dedicated test floor's Collider.bounds.max.y.
        // It is intentionally explicit: a body/culling AABB is not proof of ground height.
        // Call after the existing post-physics Sample, at the SAME time/phase as its CSV.
        internal void Sample(float time, int phase, float floorY)
        {
            foreach (var observation in people)
            {
                var actor = observation.actor;
                if (!actor.gameObject.activeInHierarchy) continue;
                var lowest = new Vector3(0f, float.PositiveInfinity, 0f);
                foreach (var skin in observation.skins)
                {
                    if (!skin.enabled || !skin.gameObject.activeInHierarchy || skin.sharedMesh == null) continue;
                    snapshot.Clear();
                    // Unity 6000.3 compensates renderer scale with useScale=true.
                    // The renderer matrix maps this snapshot to the actual world
                    // skin once. The previous false+TransformPoint shrank it twice.
                    skin.BakeMesh(snapshot, true);
                    snapshot.GetVertices(vertices);
                    for (var index = 0; index < vertices.Count; index++)
                    {
                        var point = skin.localToWorldMatrix.MultiplyPoint3x4(vertices[index]);
                        if (point.y < lowest.y) lowest = point;
                    }
                }
                if (!float.IsFinite(lowest.y))
                    throw new InvalidOperationException("No finite skin sole sample: " + actor.StableInstanceId);
                var rig = actor.MotionRig;
                csv.Write(F(time) + "," + phase + "," + observation.traceOrder + "," + actor.CoordinatorOrder +
                          "," + actor.StableInstanceId + "," + actor.CollectibleBody.Generation + "," +
                          actor.CollectibleBody.State + "," + F((float)rig.LibraryGaitPhase) + "," +
                          F(rig.LibraryGaitWeight));
                Write(actor.Body.position);
                csv.Write("," + F(rig.GroundSupportCorrectionMetres));
                Write(lowest);
                csv.Write("," + F(lowest.y - floorY) + "," + F(observation.collider.bounds.min.y) + "," + F(floorY));
                foreach (var joint in observation.joints) Write(joint.position);
                Write(observation.animatorRoot.forward);
                WriteObservedBone(observation.head, true);
                WriteObservedBone(observation.leftShoulder, false);
                WriteObservedBone(observation.rightShoulder, false);
                csv.Write("," + (observation.head != null ? "1" : "0") + "," +
                          (observation.leftShoulder != null ? "1" : "0") + "," +
                          (observation.rightShoulder != null ? "1" : "0"));
                csv.WriteLine();
            }
        }

        private void WriteObservedBone(Transform bone, bool forward)
        {
            if (bone == null) { csv.Write(",NaN,NaN,NaN"); return; }
            Write(forward ? bone.forward : bone.position);
        }
        private void Write(Vector3 point) => csv.Write("," + F(point.x) + "," + F(point.y) + "," + F(point.z));
        private static string F(float value) => value.ToString("R", Inv);
        public void Dispose()
        {
            csv.Dispose();
            Object.DestroyImmediate(snapshot);
        }
    }
}
