using System;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class StadiumPartsEditModeTests
    {
        private const string Prefix = "gd-00b78b03851c-00-section-";
        private RuntimeCollectibleBody[] parts;
        [SetUp] public void LoadSavedScene()
        {
            EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
            parts = Object.FindFirstObjectByType<ArenaSceneBindings>().collectibleBodies
                .Where(b => b.StableInstanceId.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(b => b.StableInstanceId).ToArray();
            Assert.That(parts.Length, Is.EqualTo(14));
        }
        [TearDown] public void DiscardTestState()
        { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); }
        [Test] public void SavedSectionsHaveIndependentPhysicsAndConservedReward()
        {
            Assert.That(parts.Select(b => b.Body).Distinct().Count(), Is.EqualTo(14));
            Assert.That(parts.Sum(b => b.ValueHalfUnits), Is.EqualTo(895));
            Assert.That(parts.Sum(b => b.Body.mass), Is.EqualTo(2228.16424f).Within(.01f));
            foreach (var part in parts)
            {
                Assert.That(part.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(1));
                var shapes = part.GetComponentsInChildren<Collider>(true);
                Assert.That(shapes.Length, Is.InRange(1, 12));
                Assert.That(shapes.All(c => c is MeshCollider mesh && mesh.convex && mesh.sharedMesh != null && !c.isTrigger), Is.True);
                Assert.That(shapes.All(c => c.attachedRigidbody == part.Body), Is.True);
                Assert.That(part.RequiredCaptureDiameter, Is.LessThan(15));
                Assert.That(part.IsCaptureEligible(15), Is.True, part.StableInstanceId);
                Assert.That(part.IsCaptureEligible(1), Is.False, part.StableInstanceId);
                Assert.That(part.Body.collisionDetectionMode, Is.EqualTo(CollisionDetectionMode.ContinuousSpeculative));
                Assert.That(part.Body.interpolation, Is.EqualTo(RigidbodyInterpolation.Interpolate));
                part.ValidateOrThrow();
            }
        }
        [Test] public void SavedRegistriesAndRecoveryCoverEverySectionExactlyOnce()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var layout = Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            var recovery = bindings.session.GetComponent<GrandDistrictsRecovery>();
            foreach (var part in parts)
            {
                Assert.That(bindings.session.CollectibleBodies.Count(b => b == part), Is.EqualTo(1));
                Assert.That(layout.Instances.Count(i => i.body == part), Is.EqualTo(1));
                Assert.That(recovery.Slots.Count(s => s.body == part), Is.EqualTo(1));
            }
            Assert.That(bindings.collectibleBodies.Any(b => b.StableInstanceId == "gd-00b78b03851c-00"), Is.False);
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow(); layout.ValidateOrThrow(); recovery.ValidateOrThrow();
        }
        [Test] public void PoolAndResetOneSectionDoNotResetItsNeighbours()
        {
            foreach (var part in parts) part.InitializeIfNeeded();
            var target = parts[0]; var neighbourPoses = parts.Skip(1).Select(b => b.transform.position).ToArray();
            target.TransitionTo(CaptureLifecycleState.RimContact, 1);
            target.TransitionTo(CaptureLifecycleState.Falling, 2);
            target.TransitionTo(CaptureLifecycleState.CaptureCommitted, 3);
            target.Pool(4);
            Assert.That(target.gameObject.activeSelf, Is.False);
            Assert.That(target.ScoreCommitted, Is.True);
            Assert.Throws<InvalidOperationException>(() => target.TransitionTo(CaptureLifecycleState.CaptureCommitted, 5));
            target.ResetToSpawn(6);
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.ScoreCommitted, Is.False);
            Assert.That(target.gameObject.activeSelf, Is.True);
            for (var i = 1; i < parts.Length; i++)
            {
                Assert.That(parts[i].State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(parts[i].ScoreCommitted, Is.False);
                Assert.That(parts[i].Generation, Is.Zero);
                Assert.That(parts[i].transform.position, Is.EqualTo(neighbourPoses[i - 1]));
                Assert.That(parts[i].gameObject.activeSelf, Is.True);
            }
        }
    }
}
