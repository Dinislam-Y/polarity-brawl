using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ApprovedSfxEditModeTests
    {
        private const string Root = "Assets/PolarityBrawl/";
        [TestCase("PolarityArena_RC.unity")]
        [TestCase("CityMaps/CityDowntown.unity")]
        [TestCase("CityMaps/CityGardens.unity")]
        [TestCase("CityMaps/CityHarbor.unity")]
        [TestCase("CityMaps/CityGrandDistricts.unity")]
        public void ProductionSceneHasCompleteApprovedAudio(string scene)
        {
            EditorSceneManager.OpenScene(Root + "Scenes/" + scene, OpenSceneMode.Single);
            var players = Object.FindObjectsByType<GameplayEventAudioPlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Assert.That(players.Length, Is.EqualTo(1));
            Assert.DoesNotThrow(players[0].ValidateOrThrow);
            var data = new SerializedObject(players[0]);
            Assert.That(data.FindProperty("requireApprovedSet").boolValue, Is.True);
            Assert.That(data.FindProperty("smallAbsorptionClips").arraySize, Is.EqualTo(3));
            Assert.That(data.FindProperty("largeAbsorptionClips").arraySize, Is.EqualTo(2));
            Assert.That(data.FindProperty("enableMetalLayers").boolValue, Is.False);
            Assert.That(data.FindProperty("growthClip").objectReferenceValue.name, Is.EqualTo("gmae"));
            Assert.That(data.FindProperty("rivalEliminationClip").objectReferenceValue.name, Is.EqualTo("erase_0"));
            Assert.That(data.FindProperty("doubleKillClip").objectReferenceValue.name, Is.EqualTo("completetask_0"));
            Assert.That(data.FindProperty("tripleKillClip").objectReferenceValue.name, Is.EqualTo("gmae"));
        }
        [TestCase("pop1.wav")]
        [TestCase("pop2.wav")]
        [TestCase("pop3.wav")]
        [TestCase("thud2.wav")]
        [TestCase("thud3.wav")]
        [TestCase("clink1_0.wav")]
        [TestCase("clink2.wav")]
        [TestCase("clink3.wav")]
        [TestCase("erase_0.wav")]
        [TestCase("completetask_0.mp3")]
        [TestCase("gmae.wav")]
        public void ActualDownloadedClipImportsWithSamples(string name)
        {
            var path = Root + "Audio/ThirdParty/OpenGameArt/" + name;
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.samples, Is.GreaterThan(0));
            Assert.That(clip.channels, Is.EqualTo(1));
            var importer = (AudioImporter)AssetImporter.GetAtPath(path);
            Assert.That(importer.defaultSampleSettings.loadType, Is.EqualTo(AudioClipLoadType.DecompressOnLoad));
            Assert.That(importer.defaultSampleSettings.preloadAudioData, Is.True);
        }
        [Test]
        public void SessionUsesAuthoritativeEventsWithoutChangingLedger()
        {
            var source = File.ReadAllText(Root + "Runtime/Gameplay/PolarityArenaSession.cs");
            StringAssert.Contains("eventAudio.PlayObjectCapture(collectibleBody)", source);
            StringAssert.Contains("eventAudio.PlayRivalElimination()", source);
            StringAssert.Contains("if (newTarget > tweenTargetDiameter) eventAudio.PlayGrowth()", source);
            StringAssert.Contains("eventAudio.SetGameplayActive(GameplaySimulationActive)", source);
            StringAssert.Contains("eventAudio.ResetSession()", source);
            StringAssert.Contains("if (!scoreLedger.TryCommit(ledgerId, 0, rewardHalfUnits)) return false", source);
        }
    }
}
