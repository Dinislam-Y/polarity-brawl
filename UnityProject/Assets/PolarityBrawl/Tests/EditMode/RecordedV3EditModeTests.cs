using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using PolarityBrawl.Runtime;
using PolarityBrawl.Authoring;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class RecordedV3EditModeTests
    {
        const string Root="Assets/PolarityBrawl/Audio/Project/SemanticCapture/";
        [Test] public void ExactProfilesAndOwnerGainsAreSaved()
        {
            var bank=AssetDatabase.LoadAssetAtPath<CaptureSoundBank>(Root+"SemanticCaptureBank.asset");bank.RebuildIndex();Assert.DoesNotThrow(bank.ValidateOrThrow);
            var rows=new[]{(CaptureSoundFamily.Tree,"TREE_10",.92f),(CaptureSoundFamily.Building,"BUILDING_01",.32f),(CaptureSoundFamily.Box,"BOX_03",.34f),
                (CaptureSoundFamily.Wood,"WOOD_01",.1496f),(CaptureSoundFamily.Metal,"METAL_04",.1672f),(CaptureSoundFamily.Human,"HUMAN_01",.216f),
                (CaptureSoundFamily.Car,"CAR_04",.0884f),(CaptureSoundFamily.HeavyVehicle,"TRUCK_07",.148f),(CaptureSoundFamily.Ambulance,"AMBULANCE_04",.08f),(CaptureSoundFamily.Police,"POLICE_10",.1056f)};
            foreach(var row in rows){var p=bank.GetProfile(row.Item1);CollectionAssert.AreEqual(new[]{row.Item2},p.clips.Select(x=>x.name));Assert.That(p.gain,Is.EqualTo(row.Item3).Within(.00001f));}
        }
        [Test] public void BuildingsAndBoxesHaveDedicatedBindings()
        {
            var bank=AssetDatabase.LoadAssetAtPath<CaptureSoundBank>(Root+"SemanticCaptureBank.asset");var buildings=0;var boxes=0;
            foreach(var guid in AssetDatabase.FindAssets("t:CollectibleDefinitionAsset",new[]{"Assets/PolarityBrawl"}))
            {
                var d=AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(AssetDatabase.GUIDToAssetPath(guid));if(d==null)continue;
                var f=bank.Resolve(d);if(f==CaptureSoundFamily.Building)buildings++;if(f==CaptureSoundFamily.Box)boxes++;
                if(d.semanticRole=="building")Assert.That(f,Is.EqualTo(CaptureSoundFamily.Building),d.name);
            }
            Assert.That(buildings,Is.GreaterThan(0));Assert.That(boxes,Is.GreaterThan(0));
        }
        [Test] public void ActiveSemanticFolderContainsNoLegacyGeneratedObjectClips()
        {
            var files=Directory.GetFiles("../UnityProject/Assets/PolarityBrawl/Audio/Project/SemanticCapture","*.*",SearchOption.TopDirectoryOnly).Select(Path.GetFileName).ToArray();
            Assert.That(files.Any(x=>x.StartsWith("Tree_RustleCrack_")||x.StartsWith("Wood_Impact_")||x.StartsWith("Car_Horn_")||x.StartsWith("Police_Yelp_")),Is.False);
        }
        [Test] public void BuildingCompositeIsShortAndSourceManifestSaysNoGeneratedAudio()
        {
            var clip=AssetDatabase.LoadAssetAtPath<UnityEngine.AudioClip>(Root+"SelectedRecordedV3/BUILDING_01.wav");Assert.That(clip,Is.Not.Null);Assert.That(clip.length,Is.InRange(.7f,.85f));
            StringAssert.Contains("\"generated_audio\": false",File.ReadAllText("../UnityProject/Assets/PolarityBrawl/Audio/Project/SemanticCapture/SelectedRecordedV3/SOURCES.json").ToLowerInvariant());
        }
    }
}
