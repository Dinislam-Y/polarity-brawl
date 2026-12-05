using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public sealed partial class GameplayEventAudioPlayer
    {
        [Header("Object-specific capture sounds")]
        [SerializeField] private CaptureSoundBank semanticSoundBank;
        private readonly Dictionary<RuntimeCollectibleBody, int> fallReactions = new Dictionary<RuntimeCollectibleBody, int>();
        private readonly RuntimeCollectibleBody[] semanticPending = new RuntimeCollectibleBody[CaptureSoundBank.FamilyCount];
        private readonly string[] semanticPhases = new string[CaptureSoundBank.FamilyCount];
        private readonly bool[] semanticRequested = new bool[CaptureSoundBank.FamilyCount];
        private readonly float[] nextFamilyAt = new float[CaptureSoundBank.FamilyCount];
        private readonly int[] lastFamilyVariant = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        private readonly CaptureSoundFamily[] voiceFamilies = new CaptureSoundFamily[CaptureVoiceLimit];
        private readonly float[] voiceGains = new float[CaptureVoiceLimit];
        private static readonly CaptureSoundFamily[] FamilyPriority = {
            CaptureSoundFamily.Ambulance, CaptureSoundFamily.Police, CaptureSoundFamily.Human,
            CaptureSoundFamily.HeavyVehicle, CaptureSoundFamily.Car, CaptureSoundFamily.Building, CaptureSoundFamily.Tree,
            CaptureSoundFamily.Box, CaptureSoundFamily.Wood, CaptureSoundFamily.Metal };
        public CaptureSoundBank SemanticSoundBank => semanticSoundBank;
        public int SemanticPlayedCount { get; private set; }
        public CaptureSoundFamily LastCaptureFamily { get; private set; }
        // Observers are opt-in. Normal play allocates no log strings per capture.
        public event Action<RuntimeCollectibleBody, CaptureSoundFamily, AudioClip, string> SemanticPlayed;

        public void PlayObjectFalling(RuntimeCollectibleBody body)
        {
            if (body == null || semanticSoundBank == null) return;
            var family = semanticSoundBank.Resolve(body.Collectible.definition);
            if (!CaptureSoundBank.ReactsWhileFalling(family)) return;
            if (fallReactions.TryGetValue(body, out var generation) && generation == body.Generation) return;
            fallReactions[body] = body.Generation;
            QueueSemantic(body, family, "falling");
        }
        public void PlayObjectCapture(RuntimeCollectibleBody body)
        {
            if (body == null) return;
            var family = semanticSoundBank == null ? CaptureSoundFamily.Default : semanticSoundBank.Resolve(body.Collectible.definition);
            if (family == CaptureSoundFamily.Default) { PlayAbsorption(body.RequiredCaptureDiameter); return; }
            // A human/vehicle already reacted when it actually began falling, even if muted/voice-limited.
            if (CaptureSoundBank.ReactsWhileFalling(family) && fallReactions.TryGetValue(body, out var generation) && generation == body.Generation) return;
            QueueSemantic(body, family, "committed");
        }
        private void QueueSemantic(RuntimeCollectibleBody body, CaptureSoundFamily family, string phase)
        {
            if (!CanPlay) { SuppressedCount++; return; }
            var i = (int)family;
            if (semanticRequested[i]) { SuppressedCount++; return; }
            semanticRequested[i] = true; semanticPending[i] = body; semanticPhases[i] = phase;
        }
        private void ClearSemanticRequests()
        {
            Array.Clear(semanticRequested, 0, semanticRequested.Length);
            Array.Clear(semanticPending, 0, semanticPending.Length);
            Array.Clear(semanticPhases, 0, semanticPhases.Length);
            Array.Clear(voiceFamilies, 0, voiceFamilies.Length);
            Array.Clear(nextFamilyAt, 0, nextFamilyAt.Length);
        }
        private void ClearSemanticVoiceOwnership(AudioSource source)
        {
            for (var i = 0; i < captureSources.Length; i++)
                if (captureSources[i] == source) voiceFamilies[i] = CaptureSoundFamily.Default;
        }
        private void FlushSemanticCues()
        {
            if (semanticSoundBank == null) return;
            var now = Time.unscaledTime;
            var starts = 0;
            for (var i = 0; i < captureSources.Length; i++)
                if (captureSources[i] != null && voiceFamilies[i] != CaptureSoundFamily.Default)
                    captureSources[i].volume = voiceGains[i] * (now < duckUntil ? 0.6f : 1f);
            foreach (var family in FamilyPriority)
            {
                var index = (int)family;
                if (!semanticRequested[index]) continue;
                var body = semanticPending[index]; var phase = semanticPhases[index];
                semanticRequested[index] = false; semanticPending[index] = null; semanticPhases[index] = null;
                if (starts >= 2 || now < nextFamilyAt[index]) { SuppressedCount++; continue; }
                var slot = -1; var sameFamily = false;
                for (var i = 0; i < captureSources.Length; i++)
                {
                    var source = captureSources[i];
                    if (source == null) continue;
                    if (!source.isPlaying) { if (slot < 0) slot = i; }
                    else if (voiceFamilies[i] == family) sameFamily = true;
                }
                if (sameFamily) { SuppressedCount++; continue; }
                // A rare human/vehicle reaction can replace a mundane material voice, never another reaction.
                if (slot < 0 && CaptureSoundBank.ReactsWhileFalling(family))
                    for (var i = 0; i < captureSources.Length; i++)
                        if (!CaptureSoundBank.ReactsWhileFalling(voiceFamilies[i])) { slot = i; break; }
                if (slot < 0) { SuppressedCount++; continue; }
                var profile = semanticSoundBank.GetProfile(family);
                if (profile == null) continue;
                var clip = Choose(profile.clips, ref lastFamilyVariant[index]);
                if (clip == null) continue;
                var target = captureSources[slot];
                target.Stop(); target.clip = clip;
                target.pitch = family == CaptureSoundFamily.Ambulance || family == CaptureSoundFamily.Police ? 1f : 0.98f + (float)variantRandom.NextDouble() * 0.04f;
                voiceFamilies[slot] = family; voiceGains[slot] = profile.gain;
                target.volume = profile.gain * (now < duckUntil ? 0.6f : 1f);
                target.Play();
                nextFamilyAt[index] = now + profile.cooldown; starts++;
                SemanticPlayedCount++; PlaybackCount++; LastCaptureFamily = family; LastPlayedClip = clip;
                SemanticPlayed?.Invoke(body, family, clip, phase);
            }
        }
    }
}
