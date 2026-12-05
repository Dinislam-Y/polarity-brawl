#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class SemanticCaptureSoundPlayModeTests
    {
        private GameObject root;private GameplayEventAudioPlayer audio;private AudioClip fallback;private float volume;private bool pause;
        private void Set(string name,object value)=>typeof(GameplayEventAudioPlayer).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(audio,value);
        private void Request(CaptureSoundFamily f)=>typeof(GameplayEventAudioPlayer).GetMethod("QueueSemantic",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(audio,new object[]{null,f,"unit-routing"});
        [UnitySetUp] public IEnumerator Setup()
        {
            volume=AudioListener.volume;pause=AudioListener.pause;AudioListener.volume=1;AudioListener.pause=false;
            root=new GameObject("Semantic audio unit fixture");root.SetActive(false);audio=root.AddComponent<GameplayEventAudioPlayer>();
            fallback=AudioClip.Create("fallback",4410,1,44100,false);Set("defeatClip",fallback);Set("absorptionClip",fallback);
            Set("semanticSoundBank",AssetDatabase.LoadAssetAtPath<CaptureSoundBank>("Assets/PolarityBrawl/Audio/Project/SemanticCapture/SemanticCaptureBank.asset"));root.SetActive(true);yield return null;
        }
        [UnityTearDown] public IEnumerator Teardown()
        {
            Object.Destroy(root);Object.Destroy(fallback);AudioListener.volume=volume;AudioListener.pause=pause;yield return null;
        }
        [UnityTest] public IEnumerator DifferentFamiliesRetainDifferentClipsWithinVoiceBudget()
        {
            Request(CaptureSoundFamily.Tree);Request(CaptureSoundFamily.Human);yield return null;yield return null;
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(2));Assert.That(root.GetComponents<AudioSource>().Length,Is.EqualTo(5));
            foreach(var source in root.GetComponents<AudioSource>()) if(source.isPlaying) Assert.That(source.clip.name,Is.EqualTo("TREE_10").Or.EqualTo("HUMAN_01"));
        }
        [UnityTest] public IEnumerator HundredPeopleRequestsDoNotCreateAHundredVoices()
        {
            for(int i=0;i<100;i++)Request(CaptureSoundFamily.Human);yield return null;yield return null;
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));Assert.That(audio.SuppressedCount,Is.GreaterThanOrEqualTo(99));
            Request(CaptureSoundFamily.Human);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator AmbulanceAndPoliceStayDistinctWithoutContinuousSiren()
        {
            Request(CaptureSoundFamily.Ambulance);yield return null;yield return null;Assert.That(audio.LastPlayedClip.name,Is.EqualTo("AMBULANCE_04"));
            Request(CaptureSoundFamily.Police);yield return null;yield return null;Assert.That(audio.LastPlayedClip.name,Is.EqualTo("POLICE_10"));
            foreach(var source in root.GetComponents<AudioSource>())Assert.That(source.loop,Is.False);
        }
        [UnityTest] public IEnumerator GrowthDoesNotDiscardAHumanFallInSameFrame()
        {
            Request(CaptureSoundFamily.Human);audio.PlayGrowth();yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator PauseMuteAndDisableDropPendingReactions()
        {
            Request(CaptureSoundFamily.Car);audio.SetGameplayActive(false);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.Zero);
            audio.SetGameplayActive(true);AudioListener.volume=0;Request(CaptureSoundFamily.Human);yield return null;AudioListener.volume=1;yield return null;Assert.That(audio.SemanticPlayedCount,Is.Zero);
            Request(CaptureSoundFamily.Police);root.SetActive(false);root.SetActive(true);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.Zero);
        }
        [UnityTest] public IEnumerator SelectedHumanClipStaysFixedWithoutChangingGameplayRandom()
        {
            var state=Random.state;Random.InitState(621);var initial=Random.state;var expected=Random.value;Random.state=initial;
            Request(CaptureSoundFamily.Human);yield return null;yield return null;var first=audio.LastPlayedClip;
            Assert.That(Random.value,Is.EqualTo(expected));Random.state=state;
            yield return new WaitForSecondsRealtime(.85f);Request(CaptureSoundFamily.Human);yield return null;yield return null;Assert.That(audio.LastPlayedClip,Is.SameAs(first));Assert.That(first.name,Is.EqualTo("HUMAN_01"));
        }
        [UnityTest] public IEnumerator BoxDoesNotLayerLegacyWoodOrGenericAbsorption()
        {
            Request(CaptureSoundFamily.Box);yield return null;yield return null;
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));
            Assert.That(audio.PlaybackCount,Is.EqualTo(1));
            Assert.That(audio.LastPlayedClip.name,Is.EqualTo("BOX_03"));
            foreach(var source in root.GetComponents<AudioSource>())
                if(source.isPlaying)Assert.That(source.clip.name,Is.EqualTo("BOX_03"));
            Assert.That(CaptureSoundBank.ReactsWhileFalling(CaptureSoundFamily.Box),Is.False);
        }
        [UnityTest] public IEnumerator BoxAndOtherWoodRemainDifferentProfiles()
        {
            var played=new System.Collections.Generic.List<string>();
            audio.SemanticPlayed+=(body,family,clip,phase)=>played.Add(clip.name);
            Request(CaptureSoundFamily.Box);Request(CaptureSoundFamily.Wood);yield return null;yield return null;
            CollectionAssert.AreEquivalent(new[]{"BOX_03","WOOD_01"},played);
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(2));
        }

        [UnityTest] public IEnumerator BuildingUsesDedicatedCompositeOneShot()
        {
            Request(CaptureSoundFamily.Building);yield return null;yield return null;
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));Assert.That(audio.LastPlayedClip.name,Is.EqualTo("BUILDING_01"));
            Assert.That(CaptureSoundBank.ReactsWhileFalling(CaptureSoundFamily.Building),Is.False);
        }
        private RuntimeCollectibleBody HumanFixture()
        {
            var go=new GameObject("Inactive unit body, not production gameplay");go.SetActive(false);go.transform.SetParent(root.transform);
            var author=go.AddComponent<PolarityBrawl.Authoring.CollectibleAuthoring>();
            author.definition=AssetDatabase.LoadAssetAtPath<PolarityBrawl.Authoring.CollectibleDefinitionAsset>("Assets/PolarityBrawl/Settings/CityMaps/Definitions/PB_CITY_DEF_37bbbb489c971f94882d3ae7bcbd90e4.asset");
            Assert.That(author.definition,Is.Not.Null);
            var body=go.AddComponent<RuntimeCollectibleBody>();
            typeof(RuntimeCollectibleBody).GetField("collectible",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(body,author);return body;
        }
        [UnityTest] public IEnumerator OneFallReactionPerGenerationNoReplayOnCommitAndResetClearsGuard()
        {
            var body=HumanFixture();audio.PlayObjectFalling(body);audio.PlayObjectFalling(body);yield return null;yield return null;
            Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));yield return new WaitForSecondsRealtime(.85f);
            audio.PlayObjectCapture(body);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.EqualTo(1));
            typeof(RuntimeCollectibleBody).GetField("generation",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(body,1);
            audio.PlayObjectFalling(body);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.EqualTo(2));
            audio.ResetSession();audio.PlayObjectFalling(body);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.EqualTo(3));
        }
        [UnityTest] public IEnumerator MutedFallCannotBecomeALateCryAtCommit()
        {
            var body=HumanFixture();AudioListener.volume=0;audio.PlayObjectFalling(body);yield return null;yield return null;
            AudioListener.volume=1;audio.PlayObjectCapture(body);yield return null;yield return null;Assert.That(audio.SemanticPlayedCount,Is.Zero);
        }
    }
}
#endif
