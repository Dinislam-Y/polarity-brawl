using System;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Authoring;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class SemanticCaptureSoundEditModeTests
    {
        private const string BankPath="Assets/PolarityBrawl/Audio/Project/SemanticCapture/SemanticCaptureBank.asset";
        [Test] public void TenActiveClipsAreMonoShortPreloadedAndNonSilent()
        {
            var bank=AssetDatabase.LoadAssetAtPath<CaptureSoundBank>(BankPath); Assert.That(bank,Is.Not.Null);bank.RebuildIndex();Assert.DoesNotThrow(bank.ValidateOrThrow);
            var clips=bank.profiles.SelectMany(x=>x.clips).ToArray(); Assert.That(clips.Length,Is.EqualTo(10));Assert.That(clips.Distinct().Count(),Is.EqualTo(10));
            foreach(var clip in clips)
            {
                Assert.That(clip.channels,Is.EqualTo(1));Assert.That(clip.length,Is.InRange(.1f,.9f));
                var importer=(AudioImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip));
                Assert.That(importer.defaultSampleSettings.preloadAudioData,Is.True);Assert.That(importer.defaultSampleSettings.compressionFormat,Is.EqualTo(AudioCompressionFormat.PCM));
                clip.LoadAudioData();var data=new float[clip.samples];Assert.That(clip.GetData(data,0),Is.True);
                Assert.That(data.All(x=>!float.IsNaN(x)&&!float.IsInfinity(x)),Is.True);
                Assert.That(data.Max(x=>Mathf.Abs(x)),Is.InRange(.01f,.99f));Assert.That(data.Sum(x=>(double)x*x),Is.GreaterThan(.01));
                Assert.That(Mathf.Abs(data[0]),Is.LessThan(.002));Assert.That(Mathf.Abs(data[data.Length-1]),Is.LessThan(.002));
            }
        }
        [TestCase("PolarityArena_RC.unity")]
        [TestCase("CityMaps/CityDowntown.unity")]
        [TestCase("CityMaps/CityGardens.unity")]
        [TestCase("CityMaps/CityHarbor.unity")]
        [TestCase("CityMaps/CityGrandDistricts.unity")]
        public void SavedProductionSceneReopensWithRealBank(string name)
        {
            var scene=EditorSceneManager.OpenScene("Assets/PolarityBrawl/Scenes/"+name,OpenSceneMode.Single);
            var audio=scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<GameplayEventAudioPlayer>(true)).Single();
            Assert.That(audio.SemanticSoundBank,Is.Not.Null);Assert.That(AssetDatabase.GetAssetPath(audio.SemanticSoundBank),Is.EqualTo(BankPath));
            audio.SemanticSoundBank.RebuildIndex();Assert.DoesNotThrow(audio.SemanticSoundBank.ValidateOrThrow);
        }
        [TestCase("person",CaptureSoundFamily.Human)]
        [TestCase("ambulance",CaptureSoundFamily.Ambulance)]
        [TestCase("bus",CaptureSoundFamily.HeavyVehicle)]
        [TestCase("truck",CaptureSoundFamily.HeavyVehicle)]
        [TestCase("pickup",CaptureSoundFamily.Car)]
        [TestCase("metal-fence",CaptureSoundFamily.Metal)]
        [TestCase("wood-fence",CaptureSoundFamily.Wood)]
        [TestCase("stadium-tree",CaptureSoundFamily.Tree)]
        [TestCase("traffic-cone",CaptureSoundFamily.Default)]
        public void KnownAuthoredTypesUseExpectedFamily(string semantic,CaptureSoundFamily expected)
        {
            var bank=AssetDatabase.LoadAssetAtPath<CaptureSoundBank>(BankPath);int checkedCount=0;
            foreach(var id in AssetDatabase.FindAssets("t:CollectibleDefinitionAsset",new[]{"Assets/PolarityBrawl"}))
            {
                var def=AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(AssetDatabase.GUIDToAssetPath(id));
                if(def.semanticClass!=semantic) continue; checkedCount++;
                Assert.That(bank.Resolve(def),Is.EqualTo(expected),def.name);
            }
            Assert.That(checkedCount,Is.GreaterThan(0),"A zero-case audit is not a pass.");
        }
        [Test] public void GeneratedTreesAndBushesNeverUseVehicleHorns()
        {
            var bank=AssetDatabase.LoadAssetAtPath<CaptureSoundBank>(BankPath);var count=0;
            foreach(var id in AssetDatabase.FindAssets("t:CollectibleDefinitionAsset",new[]{"Assets/PolarityBrawl/Art/Project/GrandDistricts"}))
            {
                var def=AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(AssetDatabase.GUIDToAssetPath(id));
                var source=(def.balanceRationale??"").ToLowerInvariant();
                if(!source.Contains("source scale:")||(!source.Contains("/trees/")&&!source.Contains("/plants/")&&!source.Contains("bush"))) continue;
                if(source.Contains("buildings")) continue;
                count++;Assert.That(new[]{CaptureSoundFamily.Car,CaptureSoundFamily.HeavyVehicle,CaptureSoundFamily.Ambulance,CaptureSoundFamily.Police}.Contains(bank.Resolve(def)),Is.False,def.name);
            }
            Assert.That(count,Is.GreaterThan(100));
        }
        [Test] public void UnknownIdKeepsNeutralFallbackAndDuplicateBindingsCannotSilentlyChangeType()
        {
            var bank=ScriptableObject.CreateInstance<CaptureSoundBank>();
            try
            {
                bank.bindings=new[]{new CaptureSoundBank.Binding{definitionId="same",family=CaptureSoundFamily.Human},new CaptureSoundBank.Binding{definitionId="same",family=CaptureSoundFamily.Car}};
                Assert.Throws<InvalidOperationException>(bank.RebuildIndex);Assert.Throws<InvalidOperationException>(bank.RebuildIndex);
                bank.bindings=Array.Empty<CaptureSoundBank.Binding>();bank.RebuildIndex();Assert.That(bank.ResolveId("unmapped"),Is.EqualTo(CaptureSoundFamily.Default));
            } finally {UnityEngine.Object.DestroyImmediate(bank);}
        }
    }
}
