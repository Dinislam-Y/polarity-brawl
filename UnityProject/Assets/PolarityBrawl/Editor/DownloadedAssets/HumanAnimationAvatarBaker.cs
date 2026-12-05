using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Creates avatars beside project-owned motion assets. The source prefab and
    /// its importer remain untouched; all reference-pose work uses a preview scene.
    /// </summary>
    internal static class HumanAnimationAvatarBaker
    {
        internal const string AvatarFolder =
            "Assets/PolarityBrawl/Art/Project/LivingTrafficMotion/HumanAvatars";

        private static readonly (HumanBodyBones human, string source)[] HumanMap =
        {
            (HumanBodyBones.Hips, "spine"),
            (HumanBodyBones.Spine, "spine.001"),
            (HumanBodyBones.Chest, "spine.002"),
            (HumanBodyBones.UpperChest, "spine.003"),
            (HumanBodyBones.Neck, "spine.004"),
            (HumanBodyBones.Head, "spine.006"),
            (HumanBodyBones.LeftShoulder, "shoulder.L"),
            (HumanBodyBones.RightShoulder, "shoulder.R"),
            (HumanBodyBones.LeftUpperArm, "upper_arm.L"),
            (HumanBodyBones.RightUpperArm, "upper_arm.R"),
            (HumanBodyBones.LeftLowerArm, "forearm.L"),
            (HumanBodyBones.RightLowerArm, "forearm.R"),
            (HumanBodyBones.LeftHand, "hand.L"),
            (HumanBodyBones.RightHand, "hand.R"),
            (HumanBodyBones.LeftUpperLeg, "thigh.L"),
            (HumanBodyBones.RightUpperLeg, "thigh.R"),
            (HumanBodyBones.LeftLowerLeg, "shin.L"),
            (HumanBodyBones.RightLowerLeg, "shin.R"),
            (HumanBodyBones.LeftFoot, "foot.L"),
            (HumanBodyBones.RightFoot, "foot.R"),
            (HumanBodyBones.LeftToes, "toe.L"),
            (HumanBodyBones.RightToes, "toe.R")
        };

        public static void BakeAvatars()
        {
            RequireEditMode();
            var people = LivingTrafficBakeContract.Roster.Where(item => item.role == "person").ToArray();
            Require(people.Length == 9 && people.Select(item => item.sourceGuid).Distinct().Count() == 9,
                "Human avatar bake requires the nine distinct frozen person sources.");
            foreach (var person in people)
            {
                Require(AssetDatabase.AssetPathToGUID(person.sourcePath) == person.sourceGuid,
                    "Human avatar source GUID differs from the roster: " + person.sourcePath);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(person.sourcePath);
                var avatar = GetOrCreateAvatar(prefab);
                Debug.Log("PB_HUMAN_AVATAR_VALID source=" + person.sourcePath +
                          " avatar=" + AssetDatabase.GetAssetPath(avatar));
            }
            Debug.Log("PB_HUMAN_AVATARS_VALID count=" + people.Length);
        }

        internal static Avatar GetOrCreateAvatar(GameObject sourcePrefab)
        {
            RequireEditMode();
            Require(sourcePrefab != null && EditorUtility.IsPersistent(sourcePrefab),
                "Human avatar bake requires a source prefab asset, not a scene instance.");
            var sourcePath = AssetDatabase.GetAssetPath(sourcePrefab);
            var sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            Require(LivingTrafficBakeContract.Roster.Any(item => item.role == "person" &&
                    item.sourceGuid == sourceGuid && item.sourcePath == sourcePath),
                "Human avatar source is outside the frozen person roster: " + sourcePath);
            var avatarPath = AvatarFolder + "/PB_Human_" + sourceGuid + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(avatarPath);
            if (existing != null)
            {
                var existingAvatar = existing as Avatar;
                ValidateAvatar(existingAvatar, sourcePath);
                return existingAvatar;
            }

            // Destination scene overload avoids creating or dirtying objects in
            // the owner's open scene. The clone is a top-level avatar root.
            var previewScene = EditorSceneManager.NewPreviewScene();
            Avatar createdAvatar = null;
            try
            {
                var clone = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab, previewScene);
                Require(clone != null && clone.transform.parent == null,
                    "Could not create a detached avatar source clone: " + sourcePath);
                // Production uses this name. The original prefab root duplicates
                // its mesh child's name, so it must not be the skeleton root name.
                clone.name = "SourceVisual";
                clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                clone.transform.localScale = Vector3.one;
                var skeleton = clone.GetComponentsInChildren<Transform>(true);
                Require(skeleton.Select(item => item.name).Distinct(StringComparer.Ordinal).Count() == skeleton.Length,
                    "Avatar reference skeleton contains duplicate transform names: " + sourcePath);
                foreach (var mapping in HumanMap) FindUnique(skeleton, mapping.source);

                // Floreswa ships with lowered A-pose arms. Only this temporary
                // reference pose is straightened; animation and vendor bones are
                // never authored by the baker in a gameplay scene.
                PoseArm(skeleton, "L", Vector3.left);
                PoseArm(skeleton, "R", Vector3.right);
                var description = new HumanDescription
                {
                    human = HumanMap.Select(mapping => new HumanBone
                    {
                        humanName = HumanTrait.BoneName[(int)mapping.human],
                        boneName = mapping.source,
                        limit = new HumanLimit { useDefaultValues = true }
                    }).ToArray(),
                    skeleton = skeleton.Select(bone => new SkeletonBone
                    {
                        name = bone.name,
                        position = bone.localPosition,
                        rotation = bone.localRotation,
                        scale = bone.localScale
                    }).ToArray(),
                    upperArmTwist = 0.5f,
                    lowerArmTwist = 0.5f,
                    upperLegTwist = 0.5f,
                    lowerLegTwist = 0.5f,
                    armStretch = 0f,
                    legStretch = 0f,
                    feetSpacing = 0f,
                    hasTranslationDoF = false
                };
                createdAvatar = AvatarBuilder.BuildHumanAvatar(clone, description);
                ValidateAvatar(createdAvatar, sourcePath);
                createdAvatar.name = "PB_Human_" + sourceGuid;
                EnsureFolder(AvatarFolder);
                AssetDatabase.CreateAsset(createdAvatar, avatarPath);
                AssetDatabase.SaveAssetIfDirty(createdAvatar);
                return createdAvatar;
            }
            finally
            {
                if (createdAvatar != null && !AssetDatabase.Contains(createdAvatar))
                    UnityEngine.Object.DestroyImmediate(createdAvatar);
                EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static void PoseArm(Transform[] skeleton, string side, Vector3 direction)
        {
            var upper = FindUnique(skeleton, "upper_arm." + side);
            var lower = FindUnique(skeleton, "forearm." + side);
            var hand = FindUnique(skeleton, "hand." + side);
            var tip = FindUnique(skeleton, "hand." + side + "_end");
            AlignSegment(upper, lower, direction);
            AlignSegment(lower, hand, direction);
            AlignSegment(hand, tip, direction);
        }

        private static void AlignSegment(Transform joint, Transform child, Vector3 direction)
        {
            var segment = child.position - joint.position;
            Require(float.IsFinite(segment.x) && float.IsFinite(segment.y) &&
                    float.IsFinite(segment.z) && segment.sqrMagnitude > 0.000001f,
                "Avatar arm segment is invalid: " + joint.name);
            joint.rotation = Quaternion.FromToRotation(segment, direction) * joint.rotation;
            Require(Vector3.Angle(child.position - joint.position, direction) < 0.1f,
                "Avatar arm did not reach its T-pose direction: " + joint.name);
        }

        private static Transform FindUnique(Transform[] skeleton, string name)
        {
            var matches = skeleton.Where(item => item.name == name).ToArray();
            Require(matches.Length == 1, "Avatar skeleton requires one bone named " + name);
            return matches[0];
        }

        private static void ValidateAvatar(Avatar avatar, string sourcePath)
        {
            Require(avatar != null && avatar.isValid && avatar.isHuman,
                "Human avatar is missing or invalid: " + sourcePath);
            var description = avatar.humanDescription;
            Require(description.human != null && description.human.Length == HumanMap.Length &&
                    description.skeleton != null && description.skeleton.Length > HumanMap.Length &&
                    description.skeleton[0].name == "SourceVisual",
                "Human avatar does not contain the expected reference skeleton: " + sourcePath);
            foreach (var mapping in HumanMap)
                Require(description.human.Count(bone => bone.boneName == mapping.source &&
                        bone.humanName == HumanTrait.BoneName[(int)mapping.human]) == 1,
                    "Human avatar mapping differs for " + mapping.human + ": " + sourcePath);
        }

        private static void RequireEditMode() => Require(!EditorApplication.isPlayingOrWillChangePlaymode,
            "Human avatars must be baked in Edit Mode.");

        private static void EnsureFolder(string folder)
        {
            var parts = folder.Split('/');
            var current = parts[0];
            for (var index = 1; index < parts.Length; index++)
            {
                var next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
