using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Core.GhostBattle;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// Async-arena visual hierarchy reuse: the same slot may adopt a predecessor's
    /// root only while the predecessor releases ownership. Observable identity,
    /// naming, reset state and single destruction are asserted through the scene.
    /// </summary>
    public sealed class GhostActorVisualReusePlayModeTests
    {
        private const float RootY = 0.42f;
        private static readonly Color NormalColor = new Color(.2f, .7f, .3f, 1f);

        private static readonly Type ActorType =
            typeof(GhostBattleFlowController).GetNestedType("GhostReplayActor", BindingFlags.NonPublic);
        private static readonly FieldInfo RootField =
            ActorType.GetField("root", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VisualField =
            ActorType.GetField("visual", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ProgressField =
            ActorType.GetField("progressSegments", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo TintedField =
            ActorType.GetField("tintedRenderers", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo ApplyArenaFrameMethod = ActorType.GetMethod("ApplyArenaFrame");

        private readonly List<GameObject> ownedObjects = new List<GameObject>();
        private GameObject container;
        private GameObject sourceVisual;

        [SetUp]
        public void CreatePresentationFixtures()
        {
            container = Track(new GameObject("GhostContainer"));
            sourceVisual = Track(new GameObject("SourceVisual"));
            sourceVisual.transform.localScale = Vector3.one * .5f;
            var rim = Track(new GameObject("Rim"));
            rim.transform.SetParent(sourceVisual.transform, false);
            rim.AddComponent<SpriteRenderer>();
            for (var i = 0; i < 2; i++)
            {
                var segment = Track(new GameObject("Progress_" + i));
                segment.transform.SetParent(sourceVisual.transform, false);
            }
        }

        [TearDown]
        public void DestroyPresentationFixtures()
        {
            foreach (var item in ownedObjects)
                if (item != null) UnityEngine.Object.Destroy(item);
            ownedObjects.Clear();
        }

        private GameObject Track(GameObject item)
        {
            ownedObjects.Add(item);
            return item;
        }

        private static GhostReplayTrack NewTrack() => new GhostReplayTrack("track",
            new GhostRecording(new[]
            {
                new GhostSample(0f, 0f, 0f, 1f, 0, false),
                new GhostSample(5f, 2f, 2f, 1f, 4, true)
            }));

        private object NewActor(string id, object reusable, Color color)
        {
            Assert.That(ActorType, Is.Not.Null);
            var ctor = ActorType.GetConstructors();
            Assert.That(ctor.Length, Is.EqualTo(1));
            return ctor[0].Invoke(new object[]
            {
                id, 1, 0f, NewTrack(), container.transform, sourceVisual.transform,
                color, RootY, GrowthProfileId.City, reusable
            });
        }

        private static GameObject Root(object actor) => (GameObject)RootField.GetValue(actor);
        private static Transform Visual(object actor) => (Transform)VisualField.GetValue(actor);
        private static List<GameObject> Progress(object actor) =>
            (List<GameObject>)ProgressField.GetValue(actor);
        private static List<Renderer> Tinted(object actor) =>
            (List<Renderer>)TintedField.GetValue(actor);

        private static void ApplyArenaFrame(object actor, float diameter, int score, bool turbo) =>
            ApplyArenaFrameMethod.Invoke(actor,
                new object[] { new Vector3(3f, RootY, -2f), diameter, score, turbo, true, true, .016f });

        [UnityTest]
        public IEnumerator ReusedHierarchySurvivesRepeatedRespawnOwnershipTransfers()
        {
            var first = NewActor("actor-a", null, NormalColor);
            var firstRoot = Root(first);
            ApplyArenaFrame(first, 3f, 100, true);
            Assert.That(firstRoot.activeSelf, Is.True);

            var second = NewActor("actor-b", first, NormalColor);
            Assert.That(Root(second), Is.SameAs(firstRoot));
            Assert.That(firstRoot.name, Is.EqualTo("Ghost_actor-b"));
            Assert.That(firstRoot.activeSelf, Is.False);
            Assert.That(firstRoot.transform.parent, Is.SameAs(container.transform));
            Assert.That(firstRoot.transform.position, Is.EqualTo(new Vector3(0f, RootY, 0f)));

            ((IDisposable)first).Dispose();
            ((IDisposable)first).Dispose();
            yield return null;
            Assert.That(firstRoot == null, Is.False);

            var third = NewActor("actor-c", second, NormalColor);
            Assert.That(Root(third), Is.SameAs(firstRoot));
            ((IDisposable)second).Dispose();
            yield return null;
            Assert.That(firstRoot == null, Is.False);

            ((IDisposable)third).Dispose();
            yield return null;
            Assert.That(firstRoot == null, Is.True);
        }

        [UnityTest]
        public IEnumerator ActorWithoutReusableBuildsAndDestroysOwnRoot()
        {
            var alone = NewActor("solo-a", null, NormalColor);
            var other = NewActor("solo-b", null, NormalColor);
            Assert.That(Root(alone), Is.Not.SameAs(Root(other)));

            ((IDisposable)alone).Dispose();
            yield return null;
            Assert.That(Root(alone) == null, Is.True);
            Assert.That(Root(other) == null, Is.False);
            ((IDisposable)other).Dispose();
        }

        [UnityTest]
        public IEnumerator TransferredHierarchyRestoresFreshPresentationState()
        {
            var first = NewActor("state-a", null, NormalColor);
            ApplyArenaFrame(first, 3f, 100, true);
            Assert.That(Visual(first).localScale, Is.Not.EqualTo(sourceVisual.transform.localScale));
            var activated = 0;
            foreach (var segment in Progress(first))
                if (segment.activeSelf) activated++;
            Assert.That(activated, Is.GreaterThan(0));

            var successorColor = new Color(.9f, .2f, .4f, 1f);
            var second = NewActor("state-b", first, successorColor);
            Assert.That(Visual(second), Is.SameAs(Visual(first)));
            Assert.That(Visual(second).localScale, Is.EqualTo(sourceVisual.transform.localScale));
            foreach (var segment in Progress(second))
                Assert.That(segment.activeSelf, Is.False);

            var block = new MaterialPropertyBlock();
            Tinted(second)[0].GetPropertyBlock(block);
            // MaterialPropertyBlock color roundtrip can introduce sub-display
            // float error; 1e-3 stays far below any real tint mixup.
            var actualTint = block.GetColor("_BaseColor");
            Assert.That(actualTint.r, Is.EqualTo(successorColor.r).Within(0.001f));
            Assert.That(actualTint.g, Is.EqualTo(successorColor.g).Within(0.001f));
            Assert.That(actualTint.b, Is.EqualTo(successorColor.b).Within(0.001f));
            Assert.That(actualTint.a, Is.EqualTo(successorColor.a).Within(0.001f));

            ((IDisposable)first).Dispose();
            ((IDisposable)second).Dispose();
            yield return null;
            Assert.That(Root(second) == null, Is.True);
        }
    }
}
