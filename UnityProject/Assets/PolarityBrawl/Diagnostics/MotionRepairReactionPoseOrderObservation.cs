#if UNITY_EDITOR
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
    // Read-only developer diagnostic: genuine skinned world geometry before and
    // after the normal runtime LateUpdate pass. It never calls the pose solver.
    // Install once per fixture, dispose before destroying that fixture's actors.
    public sealed class MotionRepairReactionPoseOrderObservation : IDisposable
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly List<Actor> actors = new List<Actor>();
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly Mesh snapshot = new Mesh { name = "ReactionOrderActualSkin_EDITOR_ONLY" };
        private readonly StreamWriter csv;
        private readonly GameObject host;
        private readonly float startedAt;
        private int beforeFrame = -1;
        private sealed class Skin
        {
            internal SkinnedMeshRenderer renderer;
            internal bool[] left, right;
        }
        private sealed class Actor
        {
            internal LivingTrafficAgent actor;
            internal Skin[] skins;
            internal bool observed;
            internal float supportY, phase, cachedLeft, cachedRight;
            internal Vector3 root;
            internal float min, left, right;
        }

        public MotionRepairReactionPoseOrderObservation(string path, LivingTrafficAgent[] source)
        {
            csv = new StreamWriter(path) { AutoFlush = true };
            csv.WriteLine("time,fixedTime,frame,id,state,phaseBefore,phaseAfter,supportY," +
                "rootBeforeX,rootBeforeY,rootBeforeZ,rootAfterX,rootAfterY,rootAfterZ," +
                "cachedLeftBefore,cachedRightBefore,actualLeftBefore,actualRightBefore,skinMinBefore," +
                "cachedLeftAfter,cachedRightAfter,actualLeftAfter,actualRightAfter,skinMinAfter");
            startedAt = Time.fixedTime;
            foreach (var actor in source)
            {
                if (actor.Role != LivingTrafficRole.Person) continue;
                var binding = typeof(LivingTrafficMotionRig).GetField("humanoidBinding", Private).GetValue(actor.MotionRig);
                var left = (Transform)binding.GetType().GetField("reactionLeftHand", Private).GetValue(binding);
                var right = (Transform)binding.GetType().GetField("reactionRightHand", Private).GetValue(binding);
                var renderers = actor.MotionRig.VisualsRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var skins = new Skin[renderers.Length];
                for (var n = 0; n < renderers.Length; n++)
                {
                    var renderer = renderers[n];
                    var weights = renderer.sharedMesh.boneWeights;
                    var skin = new Skin { renderer = renderer, left = new bool[weights.Length], right = new bool[weights.Length] };
                    var bones = renderer.bones;
                    for (var i = 0; i < weights.Length; i++)
                    {
                        var w = weights[i];
                        skin.left[i] = Weight(w, bones, left) >= .499f;
                        skin.right[i] = Weight(w, bones, right) >= .499f;
                    }
                    skins[n] = skin;
                }
                actors.Add(new Actor { actor = actor, skins = skins });
            }
            host = new GameObject("ReactionPoseOrderObservation_EDITOR_ONLY");
            host.AddComponent<MotionRepairReactionPoseBefore>().Owner = this;
            host.AddComponent<MotionRepairReactionPoseAfter>().Owner = this;
        }

        private static float Weight(BoneWeight w, Transform[] bones, Transform hand) =>
            Part(w.weight0, w.boneIndex0, bones, hand) + Part(w.weight1, w.boneIndex1, bones, hand) +
            Part(w.weight2, w.boneIndex2, bones, hand) + Part(w.weight3, w.boneIndex3, bones, hand);
        private static float Part(float w, int index, Transform[] bones, Transform hand) =>
            w > 0f && index >= 0 && index < bones.Length && bones[index] != null &&
            bones[index].IsChildOf(hand) ? w : 0f;

        internal void Before()
        {
            beforeFrame = Time.frameCount;
            foreach (var item in actors)
            {
                var actor = item.actor;
                item.observed = actor != null && actor.isActiveAndEnabled && actor.PersonReaction != null && actor.PersonReaction.IsActive;
                if (!item.observed) continue;
                item.phase = actor.PersonReaction.Phase;
                item.supportY = actor.PersonReaction.SupportY;
                item.root = actor.transform.position;
                item.cachedLeft = actor.MotionRig.ReactionLeftPalmGapMetres;
                item.cachedRight = actor.MotionRig.ReactionRightPalmGapMetres;
                Measure(item, out item.min, out item.left, out item.right);
            }
        }

        internal void After()
        {
            if (beforeFrame != Time.frameCount) return;
            foreach (var item in actors)
            {
                if (!item.observed) continue;
                var actor = item.actor;
                Measure(item, out var min, out var left, out var right);
                csv.WriteLine(F(Time.fixedTime - startedAt) + "," + F(Time.fixedTime) + "," + Time.frameCount + "," +
                    actor.StableInstanceId + "," + actor.PersonReaction.State + "," + F(item.phase) + "," +
                    F(actor.PersonReaction.Phase) + "," + F(item.supportY) + "," + V(item.root) + "," + V(actor.transform.position) + "," +
                    F(item.cachedLeft) + "," + F(item.cachedRight) + "," + F(item.left - item.supportY) + "," + F(item.right - item.supportY) + "," + F(item.min) + "," +
                    F(actor.MotionRig.ReactionLeftPalmGapMetres) + "," + F(actor.MotionRig.ReactionRightPalmGapMetres) + "," +
                    F(left - item.supportY) + "," + F(right - item.supportY) + "," + F(min));
            }
        }

        private void Measure(Actor item, out float minimum, out float left, out float right)
        {
            minimum = left = right = float.PositiveInfinity;
            foreach (var skin in item.skins)
            {
                var renderer = skin.renderer;
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                snapshot.Clear();
                renderer.BakeMesh(snapshot, true);
                snapshot.GetVertices(vertices);
                var world = renderer.localToWorldMatrix;
                if (vertices.Count != skin.left.Length) throw new InvalidOperationException("Reaction observation skin vertex mismatch.");
                for (var i = 0; i < vertices.Count; i++)
                {
                    var y = world.MultiplyPoint3x4(vertices[i]).y;
                    minimum = Mathf.Min(minimum, y);
                    if (skin.left[i]) left = Mathf.Min(left, y);
                    if (skin.right[i]) right = Mathf.Min(right, y);
                }
            }
            if (!float.IsFinite(minimum) || !float.IsFinite(left) || !float.IsFinite(right))
                throw new InvalidOperationException("Reaction observation requires rendered skin and both weighted palm regions.");
        }
        private static string F(float value) => value.ToString("R", Inv);
        private static string V(Vector3 value) => F(value.x) + "," + F(value.y) + "," + F(value.z);
        public void Dispose() { Object.DestroyImmediate(host); csv.Dispose(); Object.DestroyImmediate(snapshot); }
    }

    [DefaultExecutionOrder(-10000)]
    public sealed class MotionRepairReactionPoseBefore : MonoBehaviour
    {
        internal MotionRepairReactionPoseOrderObservation Owner;
        private void LateUpdate() => Owner?.Before();
    }
    [DefaultExecutionOrder(10000)]
    public sealed class MotionRepairReactionPoseAfter : MonoBehaviour
    {
        internal MotionRepairReactionPoseOrderObservation Owner;
        private void LateUpdate() => Owner?.After();
    }
}
#endif
