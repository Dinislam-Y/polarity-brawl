using System;
using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class VisualAdminM5AnimationEditModeTests
    {
        readonly List<GameObject> owned = new();
        readonly List<string> assets = new();
        readonly List<AnimationClip> transient = new();

        [TearDown]
        public void TearDown()
        {
            foreach (string path in assets)
                if (!string.IsNullOrEmpty(path)) AssetDatabase.DeleteAsset(path);
            assets.Clear();
            foreach (var clip in transient)
                if (clip != null && !EditorUtility.IsPersistent(clip)) UnityEngine.Object.DestroyImmediate(clip);
            transient.Clear();
            foreach (var go in owned)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            owned.Clear();
        }

        [Test]
        public void EditableBones_UsesRealSkinnedMeshBonesOnly()
        {
            var root = Skeleton(out var bone, out var helper);
            var bones = WorkshopAnimation.EditableBones(root);

            CollectionAssert.AreEqual(new[] { bone }, bones);
            CollectionAssert.AreEqual(new[] { "Bone" }, WorkshopAnimation.EditableBonePaths(root));
            Assert.AreSame(bone, WorkshopAnimation.ResolveBone(root, "Bone"));
            Assert.IsFalse(Array.Exists(bones, x => x == helper));
        }

        [Test]
        public void KeyCopyMoveDeleteAndRoundTrip_PreserveTransformCurves()
        {
            var root = Skeleton(out var bone, out _);
            var clip = WorkshopAnimation.CreateVisualDraft(root);
            transient.Add(clip);
            WorkshopAnimation.SetBoneKey(clip, root, bone, 0f);
            bone.localPosition = new Vector3(1, 2, 3);
            bone.localRotation = Quaternion.Euler(10, 20, 30);
            WorkshopAnimation.SetBoneKey(clip, root, bone, 1f);

            CollectionAssert.AreEqual(new[] { 0f, 1f }, WorkshopAnimation.KeyTimes(clip));
            WorkshopAnimation.TransferKeys(clip, 0f, .5f, false, false);
            CollectionAssert.AreEqual(new[] { 0f, .5f, 1f }, WorkshopAnimation.KeyTimes(clip));
            WorkshopAnimation.DeleteKeysAt(clip, .5f);
            CollectionAssert.AreEqual(new[] { 0f, 1f }, WorkshopAnimation.KeyTimes(clip));

            var data = WorkshopAnimation.CaptureClip(clip);
            var restored = WorkshopAnimation.RestoreClip(data);
            transient.Add(restored);
            CollectionAssert.AreEqual(WorkshopAnimation.KeyTimes(clip), WorkshopAnimation.KeyTimes(restored));
            Assert.AreEqual(clip.frameRate, restored.frameRate);
        }

        [Test]
        public void PersistentSourceClip_IsCopiedAndNeverMutatedByDraftEdits()
        {
            var root = Skeleton(out var bone, out _);
            var source = new AnimationClip { name = "M5 Source", frameRate = 30f };
            WorkshopAnimation.SetBoneKey(source, root, bone, 0f);
            string path = AssetDatabase.GenerateUniqueAssetPath(
                "Assets/PolarityBrawl/Tests/EditMode/M5_Source_Protection.anim");
            AssetDatabase.CreateAsset(source, path);
            AssetDatabase.SaveAssets();
            assets.Add(path);
            int sourceBindings = AnimationUtility.GetCurveBindings(source).Length;
            float[] sourceTimes = WorkshopAnimation.KeyTimes(source);

            var draft = WorkshopAnimation.CreateVisualDraft(root, source);
            transient.Add(draft);
            bone.localPosition = Vector3.one * 3f;
            WorkshopAnimation.SetBoneKey(draft, root, bone, 1f);

            Assert.AreNotSame(source, draft);
            Assert.AreEqual(sourceBindings, AnimationUtility.GetCurveBindings(source).Length);
            CollectionAssert.AreEqual(sourceTimes, WorkshopAnimation.KeyTimes(source));
            CollectionAssert.Contains(WorkshopAnimation.KeyTimes(draft), 1f);
        }

        [Test]
        public void PoseCaptureApply_RestoresOnlyCompatibleBoneData()
        {
            var root = Skeleton(out var bone, out _);
            bone.localPosition = new Vector3(1, 2, 3);
            bone.localRotation = Quaternion.Euler(15, 25, 35);
            var pose = WorkshopAnimation.CapturePose(root, new[] { bone }, "Pose A");
            bone.localPosition = Vector3.zero;
            bone.localRotation = Quaternion.identity;

            WorkshopAnimation.ApplyPose(pose, root);

            Assert.Less(Vector3.Distance(bone.localPosition, new Vector3(1, 2, 3)), .0001f);
            Assert.Less(Quaternion.Angle(bone.localRotation, Quaternion.Euler(15, 25, 35)), .01f);
            pose.bones[0].path = "Missing/Bone";
            Assert.Throws<InvalidOperationException>(() => WorkshopAnimation.ApplyPose(pose, root));
        }

        GameObject Skeleton(out Transform bone, out Transform helper)
        {
            var root = new GameObject("M5 Skeleton");
            owned.Add(root);
            bone = new GameObject("Bone").transform;
            bone.SetParent(root.transform, false);
            helper = new GameObject("Helper").transform;
            helper.SetParent(root.transform, false);
            var skin = root.AddComponent<SkinnedMeshRenderer>();
            skin.rootBone = bone;
            skin.bones = new[] { bone };
            return root;
        }
    }
}
