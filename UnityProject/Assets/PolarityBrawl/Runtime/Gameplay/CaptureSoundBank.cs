using System;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum CaptureSoundFamily { Default, Human, Tree, Wood, Metal, Car, HeavyVehicle, Ambulance, Police, Box, Building }

    [CreateAssetMenu(menuName = "Polarity Brawl/Capture Sound Bank")]
    public sealed class CaptureSoundBank : ScriptableObject
    {
        public const int FamilyCount = (int)CaptureSoundFamily.Building + 1;
        [Serializable] public sealed class Profile
        {
            public CaptureSoundFamily family;
            public AudioClip[] clips = Array.Empty<AudioClip>();
            [Range(0f, 1f)] public float gain = 0.4f;
            [Min(0f)] public float cooldown = 0.15f;
        }
        [Serializable] public sealed class Binding
        {
            public string definitionId;
            public CaptureSoundFamily family;
        }
        public Profile[] profiles = Array.Empty<Profile>();
        public Binding[] bindings = Array.Empty<Binding>();
        [NonSerialized] private Dictionary<string, CaptureSoundFamily> families;
        [NonSerialized] private Profile[] indexedProfiles;
        public int BindingCount => bindings.Length;
        public static bool ReactsWhileFalling(CaptureSoundFamily family) =>
            family == CaptureSoundFamily.Human || family == CaptureSoundFamily.Car ||
            family == CaptureSoundFamily.HeavyVehicle || family == CaptureSoundFamily.Ambulance || family == CaptureSoundFamily.Police;
        public CaptureSoundFamily Resolve(CollectibleDefinitionAsset definition) =>
            definition == null ? CaptureSoundFamily.Default : ResolveId(definition.stableId);
        public CaptureSoundFamily ResolveId(string id)
        {
            EnsureIndex();
            return id != null && families.TryGetValue(id, out var family) ? family : CaptureSoundFamily.Default;
        }
        public Profile GetProfile(CaptureSoundFamily family)
        {
            EnsureIndex();
            var index = (int)family;
            return index >= 0 && index < indexedProfiles.Length ? indexedProfiles[index] : null;
        }
        private void OnEnable() { families = null; indexedProfiles = null; }
#if UNITY_EDITOR
        private void OnValidate() { families = null; indexedProfiles = null; }
#endif
        private void EnsureIndex()
        {
            if (families != null) return;
            var nextFamilies = new Dictionary<string, CaptureSoundFamily>(bindings.Length, StringComparer.Ordinal);
            var nextProfiles = new Profile[FamilyCount];
            foreach (var binding in bindings)
            {
                if (binding == null || string.IsNullOrWhiteSpace(binding.definitionId))
                    throw new InvalidOperationException("Capture sound binding requires a stable definition ID.");
                if (nextFamilies.TryGetValue(binding.definitionId, out var existing) && existing != binding.family)
                    throw new InvalidOperationException("Conflicting capture sound binding: " + binding.definitionId);
                nextFamilies[binding.definitionId] = binding.family;
            }
            foreach (var profile in profiles)
            {
                if (profile == null || profile.family <= CaptureSoundFamily.Default || (int)profile.family >= FamilyCount)
                    throw new InvalidOperationException("Capture sound profile family is invalid.");
                if (nextProfiles[(int)profile.family] != null)
                    throw new InvalidOperationException("Duplicate capture sound profile.");
                nextProfiles[(int)profile.family] = profile;
            }
            families = nextFamilies; indexedProfiles = nextProfiles;
        }
        public void RebuildIndex() { families = null; indexedProfiles = null; EnsureIndex(); }
        public void ValidateOrThrow()
        {
            EnsureIndex();
            var expected = new[] { 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 };
            for (var i = 1; i < expected.Length; i++)
            {
                var profile = indexedProfiles[i];
                if (profile == null || profile.clips == null || profile.clips.Length != expected[i] ||
                    profile.gain <= 0f || profile.gain > 1f || profile.cooldown < 0f)
                    throw new InvalidOperationException("Incomplete semantic sound profile: " + (CaptureSoundFamily)i);
                foreach (var clip in profile.clips)
                {
                    if (clip == null) throw new InvalidOperationException("Semantic AudioClip is missing.");
#if UNITY_EDITOR
                    if (clip.samples <= 0 || clip.length > 0.9f) throw new InvalidOperationException("Semantic clip must be a short nonempty one-shot: " + clip.name);
#endif
                }
            }
        }
    }
}
