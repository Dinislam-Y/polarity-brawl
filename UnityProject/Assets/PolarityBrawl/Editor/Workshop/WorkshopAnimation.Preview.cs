using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopAnimation
    {
        static readonly Dictionary<Animator, bool> previewAnimators = new();
        public static AnimationClip WorkingClip => working;
        public static float PreviewTime => time;
        public static AnimationClip BeginEditing(GameObject root, AnimationClip original = null)
        {
            WorkshopWorld.RequireEdit(); Select(root); RequireWorking(); StopPreview();
            if (original != null) WorkshopDocument.TrackSource(AssetDatabase.GetAssetPath(original));
            var replacement = original == null ? new AnimationClip { name = root.name + "_Pose", frameRate = 30 } :
                original.isHumanMotion ? BakeHumanoid(original) : UnityEngine.Object.Instantiate(original);
            if (original != null) replacement.name = original.name + "_Edited";
            if (working != null && !EditorUtility.IsPersistent(working)) UnityEngine.Object.DestroyImmediate(working);
            working = replacement; source = original; saved = null; duration = Mathf.Max(.1f, working.length); time = 0;
            WorkshopJournal.Note(original == null ? "Создан рабочий клип" : "Создана отдельная редактируемая копия клипа");
            CacheWorking(); return working;
        }
        public static void PreviewAt(float value)
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentException("Некорректное время просмотра.");
            time = value; duration = Mathf.Max(duration, value); Sample();
        }
        static AnimationClip BakeHumanoid(AnimationClip clip)
        {
            var animator = animationRoot.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
                throw new InvalidOperationException("Humanoid-клип требует существующего совместимого Avatar. Скелет и веса автоматически не создаются.");
            if (AnimationMode.InAnimationMode()) throw new InvalidOperationException("Завершите просмотр в стандартном Animation Window.");
            if (!float.IsFinite(clip.length) || clip.length <= 0) throw new InvalidOperationException("Клип пуст.");
            var result = new AnimationClip { name = clip.name + "_BonePoses", frameRate = 30 };
            bool enabled = animator.enabled, rootMotion = animator.applyRootMotion, complete = false;
            var samples = new Dictionary<EditorCurveBinding, List<Keyframe>>();
            CaptureOriginals();
            try
            {
                animator.enabled = true; animator.applyRootMotion = false; AnimationMode.StartAnimationMode();
                int frames = Mathf.CeilToInt(clip.length * 30);
                for (int frame = 0; frame <= frames; frame++)
                {
                    if (frame % 20 == 0 && !Application.isBatchMode &&
                        EditorUtility.DisplayCancelableProgressBar("Копия Humanoid в позы существующего скелета", clip.name, (float)frame / frames))
                        throw new OperationCanceledException("Преобразование клипа отменено; оригинал не изменён.");
                    float at = Mathf.Min(frame / 30f, clip.length);
                    AnimationMode.BeginSampling();
                    try { AnimationMode.SampleAnimationClip(animationRoot, clip, at); }
                    finally { AnimationMode.EndSampling(); }
                    foreach (var bone in bones)
                    {
                        string path = AnimationUtility.CalculateTransformPath(bone, animationRoot.transform);
                        var p = bone.localPosition; var q = bone.localRotation; var s = bone.localScale;
                        Add("m_LocalPosition.x", p.x); Add("m_LocalPosition.y", p.y); Add("m_LocalPosition.z", p.z);
                        Add("m_LocalRotation.x", q.x); Add("m_LocalRotation.y", q.y); Add("m_LocalRotation.z", q.z); Add("m_LocalRotation.w", q.w);
                        Add("m_LocalScale.x", s.x); Add("m_LocalScale.y", s.y); Add("m_LocalScale.z", s.z);
                        void Add(string property, float value)
                        {
                            var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), property);
                            if (!samples.TryGetValue(binding, out var list)) { list = new List<Keyframe>(); samples.Add(binding, list); }
                            list.Add(new Keyframe(at, value));
                        }
                    }
                }
                foreach (var sample in samples)
                {
                    var curve = new AnimationCurve(sample.Value.ToArray());
                    for (int i = 0; i < curve.length; i++)
                    { AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                      AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear); }
                    AnimationUtility.SetEditorCurve(result, sample.Key, curve);
                }
                result.EnsureQuaternionContinuity(); ValidateClip(result, animationRoot); complete = true; return result;
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                StopPreview(); animator.enabled = enabled; animator.applyRootMotion = rootMotion;
                EditorUtility.ClearProgressBar(); if (!complete) UnityEngine.Object.DestroyImmediate(result);
            }
        }
        static void AcquirePreviewOwnership()
        {
            foreach (var animator in animationRoot.GetComponentsInChildren<Animator>(true))
            {
                if (!previewAnimators.ContainsKey(animator)) previewAnimators.Add(animator, animator.enabled);
                animator.enabled = false;
            }
        }
        static void ReleasePreviewOwnership()
        {
            foreach (var pair in previewAnimators) if (pair.Key != null) pair.Key.enabled = pair.Value;
            previewAnimators.Clear();
        }
        static void InvalidatePoseGeometry()
        {
            if (selected != null && selected.TryGetComponent<PolarityBrawl.Runtime.RuntimeCollectibleBody>(out var body))
                body.WorkshopInvalidatePose();
        }
    }
}
