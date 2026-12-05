using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    /// <summary>Library poses evaluated only by the existing locomotion owner.</summary>
    [Serializable]
    public sealed class LivingTrafficHumanClipPlayer
    {
        [SerializeField] private Animator animator;
        [SerializeField] private AnimationClip[] clips;
        [SerializeField] private float[] strideMetres;
        private PlayableGraph graph;
        private AnimationMixerPlayable mixer;
        private AnimationClipPlayable[] playables;
        private float[] weights;
        private double phase, idleTime;
        private Transform[] authoredTransforms;
        private Vector3[] authoredPositions;
        private Quaternion[] authoredRotations;

        // Unity may deserialize a field absent from an older scene as an empty
        // inline object. Any authored payload selects strict library validation.
        internal bool HasConfiguration => animator != null || clips != null && clips.Length > 0 ||
            strideMetres != null && strideMetres.Length > 0;

        public Animator Animator => animator;
        public double CyclePhase => phase;
        public float MovementWeight => weights != null ? weights[1] + weights[2] + weights[3] : 0f;

        public LivingTrafficHumanClipPlayer(Animator animator, AnimationClip[] clips, float[] strideMetres)
        {
            this.animator = animator;
            this.clips = clips;
            this.strideMetres = strideMetres;
            ValidateOrThrow();
        }

        public void ValidateOrThrow()
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isValid ||
                !animator.avatar.isHuman || animator.applyRootMotion || animator.runtimeAnimatorController != null)
                throw new InvalidOperationException("Human locomotion requires a valid Humanoid avatar and manual root-motion-free playback.");
            if (clips == null || clips.Length != 4 || strideMetres == null || strideMetres.Length != 4)
                throw new InvalidOperationException("Human locomotion requires idle, walk, jog and sprint bindings.");
            for (var i = 0; i < clips.Length; i++)
                if (clips[i] == null || !clips[i].isHumanMotion || !clips[i].isLooping ||
                    clips[i].length <= 0f || i > 0 && (!float.IsFinite(strideMetres[i]) || strideMetres[i] <= 0f))
                    throw new InvalidOperationException("Invalid library locomotion clip or measured stride at index " + i);
        }

        private void Initialize()
        {
            if (graph.IsValid()) return;
            ValidateOrThrow();
            weights = new float[4];
            authoredTransforms = animator.GetComponentsInChildren<Transform>(true);
            authoredPositions = new Vector3[authoredTransforms.Length];
            authoredRotations = new Quaternion[authoredTransforms.Length];
            for (var i = 0; i < authoredTransforms.Length; i++)
            {
                authoredPositions[i] = authoredTransforms[i].localPosition;
                authoredRotations[i] = authoredTransforms[i].localRotation;
            }
            graph = PlayableGraph.Create("Living human library clips");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, 4);
            playables = new AnimationClipPlayable[4];
            for (var i = 0; i < 4; i++)
            {
                playables[i] = AnimationClipPlayable.Create(graph, clips[i]);
                playables[i].SetApplyFootIK(true);
                playables[i].SetApplyPlayableIK(false);
                playables[i].SetSpeed(0);
                graph.Connect(playables[i], 0, mixer, i);
                weights[i] = i == 0 ? 1f : 0f;
            }
            AnimationPlayableOutput.Create(graph, "Humanoid", animator).SetSourcePlayable(mixer);
        }

        internal void Evaluate(float distanceMetres, float speed, float fleeSpeed, float dt)
        {
            Initialize();
            animator.enabled = true;
            graph.Play();
            var moving = speed > LivingTrafficProfile.PersonMovingSpeedThreshold && distanceMetres > 0f;
            var selected = !moving ? 0 : speed < fleeSpeed * 0.75f ? 1 : speed < fleeSpeed * 0.85f ? 2 : 3;
            var sum = 0f;
            for (var i = 0; i < 4; i++)
            {
                weights[i] = Mathf.MoveTowards(weights[i], i == selected ? 1f : 0f,
                    dt / LivingTrafficProfile.PersonGaitBlendSeconds);
                sum += weights[i];
            }
            var stride = 0f;
            var movingWeight = 0f;
            for (var i = 1; i < 4; i++)
            {
                stride += strideMetres[i] * weights[i];
                movingWeight += weights[i];
            }
            if (moving && movingWeight > 0f)
            {
                var scale = Mathf.Abs(animator.transform.lossyScale.x);
                phase += distanceMetres / Math.Max(0.001f, stride / movingWeight * scale);
                phase -= Math.Floor(phase);
            }
            idleTime += dt;
            for (var i = 0; i < 4; i++)
            {
                mixer.SetInputWeight(i, weights[i] / Mathf.Max(sum, 0.0001f));
                playables[i].SetTime(i == 0 ? idleTime % clips[i].length : phase * clips[i].length);
            }
            graph.Evaluate(0f);
            var authoredPose = animator.GetComponentInParent<Workshop.WorkshopPoseAnimation>();
            if (authoredPose != null && authoredPose.isActiveAndEnabled) authoredPose.SampleOwned(phase);

        }

        internal void Suspend()
        {
            if (graph.IsValid()) graph.Stop();
            if (animator != null) animator.enabled = false;
        }

        internal void RestoreAuthoredSkeleton()
        {
            Suspend();
            if (authoredTransforms == null) return;
            for (var i = 0; i < authoredTransforms.Length; i++)
            {
                authoredTransforms[i].localPosition = authoredPositions[i];
                authoredTransforms[i].localRotation = authoredRotations[i];
            }
        }

        internal void Reset()
        {
            RestoreAuthoredSkeleton();
            phase = idleTime = 0;
            if (weights == null) weights = new float[4];
            for (var i = 0; i < weights.Length; i++) weights[i] = i == 0 ? 1f : 0f;
        }

        internal void Dispose()
        {
            if (graph.IsValid()) graph.Destroy();
        }
    }
}
