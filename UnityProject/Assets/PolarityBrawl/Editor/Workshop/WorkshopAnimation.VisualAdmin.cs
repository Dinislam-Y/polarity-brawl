using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopAnimation
    {
        public static GameObject ResolveAnimationRoot(GameObject root)
        {
            if (root == null) return null;
            var pose = root.GetComponent<WorkshopPoseAnimation>();
            if (pose != null && pose.animationRoot != null &&
                (pose.animationRoot == root || pose.animationRoot.transform.IsChildOf(root.transform)))
                return pose.animationRoot;
            var animator = root.GetComponentInChildren<Animator>(true);
            return animator != null ? animator.gameObject : root;
        }

        public static Transform[] EditableBones(GameObject root)
        {
            var animationRoot = ResolveAnimationRoot(root);
            if (animationRoot == null) return Array.Empty<Transform>();
            // Only transforms referenced by a SkinnedMeshRenderer are editable bones.
            // Falling back to arbitrary children made props and helper nodes look like a
            // skeleton and could serialize meaningless transform curves.
            return root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(x => x.bones ?? Array.Empty<Transform>())
                .Where(x => x != null && x != animationRoot.transform && x.IsChildOf(animationRoot.transform))
                .Distinct().OrderBy(x => AnimationUtility.CalculateTransformPath(x, animationRoot.transform), StringComparer.Ordinal)
                .ToArray();
        }

        public static string[] EditableBonePaths(GameObject root)
        {
            var animationRoot = ResolveAnimationRoot(root);
            if (animationRoot == null) return Array.Empty<string>();
            return EditableBones(root)
                .Select(x => AnimationUtility.CalculateTransformPath(x, animationRoot.transform))
                .Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }

        public static Transform ResolveBone(GameObject root, string path)
        {
            var animationRoot = ResolveAnimationRoot(root);
            return animationRoot == null || string.IsNullOrEmpty(path)
                ? null
                : animationRoot.transform.Find(path);
        }

        public static AnimationClip CreateVisualDraft(GameObject root, AnimationClip sourceClip = null)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var animationRoot = ResolveAnimationRoot(root) ?? throw new InvalidOperationException("Нет анимационного корня.");
            var bones = EditableBones(root);
            if (bones.Length == 0) throw new InvalidOperationException("Нет доступных дочерних костей/узлов.");
            AnimationClip clip;
            if (sourceClip == null)
            {
                clip = new AnimationClip { name = root.name + "_VisualM5", frameRate = 30f };
            }
            else
            {
                if (EditorUtility.IsPersistent(sourceClip))
                {
                    clip = UnityEngine.Object.Instantiate(sourceClip);
                    clip.name = sourceClip.name + "_VisualM5_Copy";
                }
                else clip = UnityEngine.Object.Instantiate(sourceClip);
                ValidateClipBindingsOnly(clip, animationRoot);
            }
            clip.hideFlags = HideFlags.DontSave;
            return clip;
        }

        public static void DeleteKeysAt(AnimationClip clip, float at, float epsilon = .0001f)
        {
            if (clip == null || !float.IsFinite(at) || at < 0) throw new ArgumentException("Невалидный момент ключа.");
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null) continue;
                for (int i = curve.length - 1; i >= 0; i--)
                    if (Mathf.Abs(curve[i].time - at) <= epsilon) curve.RemoveKey(i);
                AnimationUtility.SetEditorCurve(clip, binding, curve.length == 0 ? null : curve);
            }
        }

        public static float[] KeyTimes(AnimationClip clip)
        {
            if (clip == null) return Array.Empty<float>();
            return AnimationUtility.GetCurveBindings(clip)
                .SelectMany(x => AnimationUtility.GetEditorCurve(clip, x)?.keys ?? Array.Empty<Keyframe>())
                .Select(x => x.time).Distinct().OrderBy(x => x).ToArray();
        }

        public static string ApplyVisualAdminClip(GameObject root, WorkshopClipData data,
            bool fixedPose, float fixedTime, bool loop, float speed, string preferredName = null)
        {
            WorkshopWorld.RequireEdit();
            WorkshopObjects.RequireEditable(root);
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!float.IsFinite(fixedTime) || fixedTime < 0 || !float.IsFinite(speed) || speed < 0)
                throw new ArgumentException("Время и скорость анимации должны быть конечными и неотрицательными.");
            var animationRoot = ResolveAnimationRoot(root) ?? throw new InvalidOperationException("Нет анимационного корня.");
            var clip = RestoreClip(data);
            string path = null;
            try
            {
                ValidateClip(clip, animationRoot);
                const string folder = "Assets/PolarityBrawl/WorkshopContent/GeneratedAnimations";
                WorkshopPaths.EnsureFolder(folder);
                string baseName = string.IsNullOrWhiteSpace(preferredName)
                    ? root.name + "_M5"
                    : preferredName.Trim();
                path = WorkshopPaths.NewAsset(folder, Sanitize(baseName), ".anim");
                clip.name = Path.GetFileNameWithoutExtension(path);
                clip.hideFlags = HideFlags.None;
                AssetDatabase.CreateAsset(clip, path);
                AssetDatabase.SaveAssetIfDirty(clip);
                WorkshopDocument.TrackSource(path);

                var component = WorkshopObjects.Component<WorkshopPoseAnimation>(root);
                WorkshopJournal.Edit("Применить анимацию M5", component, () =>
                {
                    component.animationRoot = animationRoot;
                    component.clip = clip;
                    component.overrideEnabled = true;
                    component.fixedPose = fixedPose;
                    component.fixedTime = Mathf.Clamp(fixedTime, 0, clip.length);
                    component.loop = loop;
                    component.speed = speed;
                });
                WorkshopObjects.Invalidate(root, true);
                WorkshopJournal.Note("Visual Admin M5 clip: " + path);
                return path;
            }
            catch
            {
                if (!string.IsNullOrEmpty(path) && AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
                    AssetDatabase.DeleteAsset(path);
                else if (clip != null && !EditorUtility.IsPersistent(clip))
                    UnityEngine.Object.DestroyImmediate(clip);
                throw;
            }
        }

        public static void ConfigureVisualAdminPoseMode(GameObject root, bool fixedPose, float fixedTime)
        {
            WorkshopWorld.RequireEdit();
            WorkshopObjects.RequireEditable(root);
            var component = root.GetComponent<WorkshopPoseAnimation>() ??
                throw new InvalidOperationException("Сначала примените сохранённый M5-клип к персонажу.");
            if (!float.IsFinite(fixedTime) || fixedTime < 0)
                throw new ArgumentException("Время фиксированной позы должно быть конечным и неотрицательным.");
            WorkshopJournal.Edit("Режим позы M5", component, () =>
            {
                component.fixedPose = fixedPose;
                component.fixedTime = component.clip != null ? Mathf.Clamp(fixedTime, 0, component.clip.length) : fixedTime;
            });
            WorkshopObjects.Invalidate(root, true);
        }

        static void ValidateClipBindingsOnly(AnimationClip clip, GameObject animationRoot)
        {
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                if (binding.type != typeof(Transform) || string.IsNullOrEmpty(binding.path) ||
                    animationRoot.transform.Find(binding.path) == null)
                    throw new InvalidOperationException("Исходный клип содержит несовместимые или не-Transform кривые.");
        }

        static string Sanitize(string value)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars()) value = value.Replace(invalid, '_');
            return string.IsNullOrWhiteSpace(value) ? "VisualAdminM5" : value;
        }
    }
}
