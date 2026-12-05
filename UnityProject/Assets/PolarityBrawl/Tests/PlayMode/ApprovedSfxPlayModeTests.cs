using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class ApprovedSfxPlayModeTests
    {
        private GameObject root;
        private GameplayEventAudioPlayer player;
        private readonly List<AudioClip> clips = new List<AudioClip>();
        private float volume;
        private bool paused;
        private AudioClip growth, kill, doubleKill, tripleKill;
        private void Set(string name, object value) => typeof(GameplayEventAudioPlayer)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(player, value);
        private AudioClip Clip(string name)
        {
            // Synthetic silent payload tests routing, not audible similarity or mixing.
            var clip = AudioClip.Create(name, 9600, 1, 48000, false);
            clips.Add(clip);
            return clip;
        }
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            volume = AudioListener.volume; paused = AudioListener.pause;
            AudioListener.volume = 1f; AudioListener.pause = false;
            root = new GameObject("Approved SFX test"); root.SetActive(false);
            player = root.AddComponent<GameplayEventAudioPlayer>();
            Set("defeatClip", Clip("defeat")); Set("absorptionClip", Clip("legacy"));
            Set("smallAbsorptionClips", new[] { Clip("pop1"), Clip("pop2"), Clip("pop3") });
            Set("largeAbsorptionClips", new[] { Clip("thud2"), Clip("thud3") });
            Set("metalClips", new[] { Clip("metal1"), Clip("metal2"), Clip("metal3") });
            growth = Clip("growth"); kill = Clip("kill");
            doubleKill = Clip("double"); tripleKill = Clip("triple");
            Set("growthClip", growth); Set("rivalEliminationClip", kill);
            Set("doubleKillClip", doubleKill); Set("tripleKillClip", tripleKill);
            Set("requireApprovedSet", true);
            root.SetActive(true);
            yield return null;
        }
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(root);
            foreach (var clip in clips) Object.Destroy(clip);
            clips.Clear();
            AudioListener.volume = volume; AudioListener.pause = paused;
            yield return null;
        }
        [UnityTest]
        public IEnumerator BurstIsCoalescedAndVoiceCountIsBounded()
        {
            for (var i = 0; i < 100; i++) player.PlayAbsorption();
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.EqualTo(1));
            Assert.That(player.SuppressedCount, Is.GreaterThanOrEqualTo(99));
            Assert.That(root.GetComponents<AudioSource>().Length, Is.EqualTo(5));
            Assert.That(player.GameplayVoiceLimit, Is.EqualTo(4));
        }
        [UnityTest]
        public IEnumerator VariantsDoNotRepeatAndLargeObjectsUseThuds()
        {
            var previous = -1;
            for (var i = 0; i < 6; i++)
            {
                player.PlayAbsorption(0.5f);
                yield return null; yield return null;
                Assert.That(player.LastSmallVariant, Is.Not.EqualTo(previous));
                StringAssert.StartsWith("pop", player.LastPlayedClip.name);
                previous = player.LastSmallVariant;
                yield return new WaitForSecondsRealtime(0.09f);
            }
            player.PlayAbsorption(3f);
            yield return null; yield return null;
            StringAssert.StartsWith("thud", player.LastPlayedClip.name);
        }
        [UnityTest]
        public IEnumerator KillWinsOverGrowthAndCaptureInSameFrame()
        {
            player.PlayAbsorption(); player.PlayGrowth(); player.PlayRivalElimination();
            yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(kill));
            Assert.That(player.PlaybackCount, Is.EqualTo(1));
        }
        [UnityTest]
        public IEnumerator RunDefeatsChooseSecondThirdAndReset()
        {
            player.PlayRivalElimination(); yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(kill));
            player.PlayRivalElimination(); yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(doubleKill));
            player.PlayRivalElimination(); yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(tripleKill));
            player.ResetSession(); Assert.That(player.RunDefeats, Is.Zero);
            player.PlayRivalElimination(); yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(kill));
        }
        [UnityTest]
        public IEnumerator MutingDoesNotLoseRunDefeatCountOrQueueOldAudio()
        {
            AudioListener.volume = 0f;
            player.PlayRivalElimination(); player.PlayRivalElimination();
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
            AudioListener.volume = 1f;
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
            player.PlayRivalElimination(); yield return null; yield return null;
            Assert.That(player.LastPlayedClip, Is.SameAs(tripleKill));
        }
        [UnityTest]
        public IEnumerator PauseDisableAndOptionalMetalCannotLeakQueuedAudio()
        {
            player.PlayGrowth(); player.SetGameplayActive(false);
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
            player.SetGameplayActive(true); player.PlayMetalImpact();
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
            player.PlayAbsorption(); root.SetActive(false); root.SetActive(true);
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
            AudioListener.pause = true; player.PlayGrowth();
            yield return null; yield return null;
            AudioListener.pause = false;
            yield return null; yield return null;
            Assert.That(player.PlaybackCount, Is.Zero);
        }
        [UnityTest]
        public IEnumerator AudioDoesNotConsumeGameplayRandomSequence()
        {
            var saved = Random.state;
            Random.InitState(9187); var before = Random.state; var expected = Random.value;
            Random.state = before;
            player.PlayAbsorption(); yield return null; yield return null;
            Assert.That(Random.value, Is.EqualTo(expected));
            Random.state = saved;
        }
    }
}
