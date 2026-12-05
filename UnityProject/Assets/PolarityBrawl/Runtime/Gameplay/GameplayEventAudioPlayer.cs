using System;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed partial class GameplayEventAudioPlayer : MonoBehaviour
    {
        [SerializeField] private AudioClip defeatClip;
        [SerializeField] private AudioClip absorptionClip; // Legacy scene fallback.
        [SerializeField, Range(0f, 1f)] private float defeatVolume = 0.8f;
        [SerializeField, Range(0f, 1f)] private float absorptionVolume = 0.32f;
        [Header("Approved prototype cues")]
        [SerializeField] private bool requireApprovedSet;
        [SerializeField] private AudioClip[] smallAbsorptionClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip[] largeAbsorptionClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip[] metalClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip growthClip;
        [SerializeField] private AudioClip rivalEliminationClip;
        [SerializeField] private AudioClip doubleKillClip;
        [SerializeField] private AudioClip tripleKillClip;
        [SerializeField, Min(0.01f)] private float largeCaptureDiameter = 3f;
        [SerializeField, Min(0f)] private float captureCooldownSeconds = 0.075f;
        [SerializeField, Min(0f)] private float accentDuckSeconds = 0.18f;
        [SerializeField, Range(0f, 1f)] private float accentVolume = 0.55f;
        [SerializeField] private bool enableMetalLayers;

        private enum Cue { None, Metal, SmallCapture, LargeCapture, Growth, Kill, DoubleKill, TripleKill }
        private const int CaptureVoiceLimit = 3;
        private readonly System.Random variantRandom = new System.Random();
        private readonly AudioSource[] captureSources = new AudioSource[CaptureVoiceLimit];
        private AudioSource defeatSource;
        private AudioSource accentSource;
        private Cue pendingCue;
        private bool gameplayEnabled = true;
        private float nextCaptureAt = float.NegativeInfinity;
        private float duckUntil = float.NegativeInfinity;
        private int lastSmall = -1, lastLarge = -1, lastMetal = -1;
        private int runDefeats;

        public AudioClip DefeatClip => defeatClip;
        public AudioClip AbsorptionClip => absorptionClip;
        public AudioClip LastPlayedClip { get; private set; }
        public int PlaybackCount { get; private set; }
        public int SuppressedCount { get; private set; }
        public int RunDefeats => runDefeats;
        public int LastSmallVariant => lastSmall;
        public int GameplayVoiceLimit => CaptureVoiceLimit + 1;

        private void Awake()
        {
            ValidateOrThrow();
            if (semanticSoundBank != null) semanticSoundBank.ValidateOrThrow();
            defeatSource = CreateSource(defeatClip, defeatVolume, true);
            accentSource = CreateSource(null, accentVolume, false);
            for (var i = 0; i < captureSources.Length; i++)
                captureSources[i] = CreateSource(null, absorptionVolume, false);
        }

        public void PlayDefeat()
        {
            StopGameplay();
            if (defeatSource == null) return;
            defeatSource.Stop();
            defeatSource.Play();
        }

        public void PlayAbsorption() => PlayAbsorption(0f);
        public void PlayAbsorption(float requiredCaptureDiameter) =>
            Queue(requiredCaptureDiameter >= largeCaptureDiameter ? Cue.LargeCapture : Cue.SmallCapture);
        public void PlayGrowth() => Queue(Cue.Growth);
        public void PlayRivalElimination()
        {
            // The caller already committed the unique defeat. Count even while muted.
            runDefeats++;
            Queue(runDefeats == 2 ? Cue.DoubleKill : runDefeats == 3 ? Cue.TripleKill : Cue.Kill);
        }
        public void PlayMetalImpact()
        {
            if (enableMetalLayers) Queue(Cue.Metal);
        }
        public void SetGameplayActive(bool active)
        {
            gameplayEnabled = active;
            if (!active) StopGameplay();
        }
        public void ResetSession()
        {
            StopGameplay();
            StopDefeat();
            runDefeats = 0;
            fallReactions.Clear();
        }
        public void StopDefeat()
        {
            if (defeatSource != null) defeatSource.Stop();
        }
        public void StopGameplay()
        {
            pendingCue = Cue.None;
            ClearSemanticRequests();
            if (accentSource != null) accentSource.Stop();
            for (var i = 0; i < captureSources.Length; i++)
                if (captureSources[i] != null) captureSources[i].Stop();
            nextCaptureAt = duckUntil = float.NegativeInfinity;
        }
        private void OnDisable()
        {
            StopGameplay();
            StopDefeat();
        }
        private bool CanPlay => isActiveAndEnabled && gameplayEnabled &&
                                !AudioListener.pause && AudioListener.volume > 0f;
        private void Queue(Cue cue)
        {
            if (!CanPlay) { SuppressedCount++; return; }
            // Physics can commit many objects before one rendered frame. Keep one best cue.
            if (cue > pendingCue) pendingCue = cue;
            else SuppressedCount++;
        }
        private void LateUpdate()
        {
            if (!CanPlay) { StopGameplay(); return; }
            FlushBaseCue();
            FlushSemanticCues();
        }
        private void FlushBaseCue()
        {
            var cue = pendingCue;
            pendingCue = Cue.None;
            if (cue == Cue.None) return;
            var now = Time.unscaledTime;
            if (cue < Cue.Growth && (now < nextCaptureAt || now < duckUntil))
            { SuppressedCount++; return; }
            AudioSource source = null;
            if (cue >= Cue.Growth)
            {
                source = accentSource;
                if (semanticSoundBank == null)
                    for (var i = 0; i < captureSources.Length; i++) captureSources[i].Stop();
                duckUntil = now + accentDuckSeconds;
            }
            else
            {
                for (var i = 0; i < captureSources.Length; i++)
                    if (!captureSources[i].isPlaying) { source = captureSources[i]; break; }
                nextCaptureAt = now + captureCooldownSeconds;
            }
            if (source == null) { SuppressedCount++; return; }
            AudioClip clip;
            switch (cue)
            {
                case Cue.Metal: clip = Choose(metalClips, ref lastMetal); break;
                case Cue.SmallCapture: clip = Choose(smallAbsorptionClips, ref lastSmall); break;
                case Cue.LargeCapture: clip = Choose(largeAbsorptionClips, ref lastLarge); break;
                case Cue.Growth: clip = growthClip; break;
                case Cue.Kill: clip = rivalEliminationClip; break;
                case Cue.DoubleKill: clip = doubleKillClip; break;
                default: clip = tripleKillClip; break;
            }
            if (clip == null && cue != Cue.Metal) clip = absorptionClip;
            if (clip == null) return;
            // One clip per reusable source: unlike PlayOneShot this cannot grow unbounded voices.
            ClearSemanticVoiceOwnership(source);
            source.Stop();
            source.clip = clip;
            source.pitch = cue <= Cue.LargeCapture ? 0.97f + (float)variantRandom.NextDouble() * 0.06f : 1f;
            source.volume = cue >= Cue.Growth ? accentVolume : cue == Cue.Metal ? absorptionVolume * 0.4f : absorptionVolume;
            source.Play();
            LastPlayedClip = clip;
            PlaybackCount++;
        }
        private AudioClip Choose(AudioClip[] clips, ref int last)
        {
            if (clips == null || clips.Length == 0) return null;
            if (clips.Length == 1) { last = 0; return clips[0]; }
            var next = variantRandom.Next(last < 0 ? clips.Length : clips.Length - 1);
            if (last >= 0 && next >= last) next++;
            last = next;
            return clips[next];
        }
        public void ValidateOrThrow()
        {
            ValidateClip(defeatClip, "Defeat");
            ValidateClip(absorptionClip, "Absorption fallback");
            if (!requireApprovedSet) return;
            ValidateGroup(smallAbsorptionClips, 3, "Small capture");
            ValidateGroup(largeAbsorptionClips, 2, "Large capture");
            ValidateGroup(metalClips, 3, "Optional metal");
            ValidateClip(growthClip, "Growth");
            ValidateClip(rivalEliminationClip, "Rival elimination");
            ValidateClip(doubleKillClip, "Double kill");
            ValidateClip(tripleKillClip, "Triple kill");
        }
        private static void ValidateGroup(AudioClip[] clips, int count, string label)
        {
            if (clips == null || clips.Length != count)
                throw new InvalidOperationException(label + " audio variants are incomplete.");
            for (var i = 0; i < clips.Length; i++) ValidateClip(clips[i], label);
        }
        private static void ValidateClip(AudioClip clip, string label)
        {
            if (clip == null) throw new InvalidOperationException(label + " AudioClip is missing.");
#if UNITY_EDITOR
            // Avoid asynchronous WebGL sample/duration queries in the Player.
            if (clip.samples <= 0 || clip.channels <= 0)
                throw new InvalidOperationException(label + " AudioClip is empty.");
#endif
        }
        private AudioSource CreateSource(AudioClip clip, float volume, bool ignorePause)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.clip = clip;
            source.volume = volume;
            source.pitch = 1f;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.ignoreListenerPause = ignorePause;
            return source;
        }
    }
}
