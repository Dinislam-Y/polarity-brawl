using System;
using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools.Utils;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class VisualAdminM5PhysicsEditModeTests
    {
        readonly List<GameObject> owned = new();

        [SetUp]
        public void SetUp() => WorkshopJournal.Clear();

        [TearDown]
        public void TearDown()
        {
            Undo.ClearAll();
            WorkshopJournal.Clear();
            foreach (var go in owned)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            owned.Clear();
        }

        [Test]
        public void DescribePhysics_ReportsSavedRigidbodyPolicy()
        {
            var root = Root("Physics");
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 7.5f;
            rb.linearDamping = .3f;
            rb.angularDamping = .7f;
            rb.useGravity = false;
            rb.isKinematic = true;
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezePositionZ;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var expectedCenterOfMass = new Vector3(.2f, .4f, -.1f);
            var serialized = new SerializedObject(rb);
            serialized.Update();
            serialized.FindProperty("m_ImplicitCom").boolValue = false;
            serialized.FindProperty("m_CenterOfMass").vector3Value = expectedCenterOfMass;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var value = WorkshopObjects.DescribePhysics(root);

            Assert.AreEqual(7.5f, value.mass);
            Assert.AreEqual(.3f, value.linearDamping);
            Assert.AreEqual(.7f, value.angularDamping);
            Assert.IsFalse(value.useGravity);
            Assert.IsTrue(value.isKinematic);
            Assert.AreEqual((int)rb.constraints, value.constraints);
            Assert.AreEqual((int)CollisionDetectionMode.ContinuousSpeculative, value.collisionDetectionMode);
            Assert.AreEqual((int)RigidbodyInterpolation.Interpolate, value.interpolation);
            Assert.IsFalse(value.automaticCenterOfMass);
            Assert.Less(Vector3.Distance(value.centerOfMass, expectedCenterOfMass), .0001f);
        }

        [Test]
        public void DescribeAndResolveColliders_PreserveTypePathAndIndex()
        {
            var root = Root("Compound");
            var child = new GameObject("Child");
            owned.Add(child);
            child.transform.SetParent(root.transform, false);
            var first = child.AddComponent<BoxCollider>();
            var second = child.AddComponent<BoxCollider>();
            second.center = new Vector3(1, 2, 3);
            var sphere = root.AddComponent<SphereCollider>();
            sphere.radius = 2.25f;

            var values = WorkshopObjects.DescribeColliders(root);
            var secondDescriptor = values.Find(x => x.kind == "Box" && x.componentIndex == 1);
            var sphereDescriptor = values.Find(x => x.kind == "Sphere");

            Assert.NotNull(secondDescriptor);
            Assert.AreEqual("0", secondDescriptor.childPath);
            Assert.AreSame(second, WorkshopObjects.ResolveCollider(root, secondDescriptor));
            Assert.AreSame(sphere, WorkshopObjects.ResolveCollider(root, sphereDescriptor));
            Assert.AreNotSame(first, WorkshopObjects.ResolveCollider(root, secondDescriptor));
        }

        [Test]
        public void ConfigureCollider_WritesPrimitiveAndMarksManualOwnership()
        {
            var root = Root("Manual");
            var author = Author(root);
            var box = root.AddComponent<BoxCollider>();
            var descriptor = WorkshopObjects.DescribeColliders(root)[0];
            descriptor.center = new Vector3(.5f, 1f, -.5f);
            descriptor.size = new Vector3(2f, 3f, 4f);
            descriptor.trigger = true;

            WorkshopObjects.ConfigureCollider(root, descriptor);

            Assert.Less(Vector3.Distance(box.center, descriptor.center), .0001f);
            Assert.Less(Vector3.Distance(box.size, descriptor.size), .0001f);
            Assert.IsTrue(box.isTrigger);
            Assert.IsTrue(author.manualColliders);
            Assert.Greater(author.revision, 0);
        }

        [Test]
        public void ProtectedAutofit_RefusesManualProfileUntilExplicitConfirmation()
        {
            var root = Root("Protected");
            var author = Author(root);
            author.manualColliders = true;
            var original = root.AddComponent<BoxCollider>();
            original.size = Vector3.one;
            var proposal = new Bounds(Vector3.zero, new Vector3(4, 5, 6));

            Assert.Throws<InvalidOperationException>(() =>
                WorkshopObjects.ApplyColliderProposalProtected(root, proposal, false));
            Assert.AreSame(original, root.GetComponent<BoxCollider>());
            Assert.Less(Vector3.Distance(original.size, Vector3.one), .0001f);

            WorkshopObjects.ApplyColliderProposalProtected(root, proposal, true);
            var replacement = root.GetComponent<BoxCollider>();
            Assert.NotNull(replacement);
            Assert.Less(Vector3.Distance(replacement.size, proposal.size), .0001f);
            Assert.IsTrue(author.manualColliders);
        }

        [Test]
        public void SetPhysics_RejectsInvalidMassWithoutMutatingRigidbody()
        {
            var root = Root("Invalid");
            Author(root);
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 3f;
            var descriptor = WorkshopObjects.DescribePhysics(root);
            descriptor.mass = 0f;

            Assert.Throws<ArgumentException>(() => WorkshopObjects.SetPhysics(root, descriptor));
            Assert.AreEqual(3f, rb.mass);
        }

        [Test]
        public void DirectRigidbodyCenterOfMass_RoundTripsInEditMode()
        {
            var root = Root("Direct COM");
            var rb = root.AddComponent<Rigidbody>();
            var expected = new Vector3(.1f, .2f, .3f);
            rb.centerOfMass = expected;
            Physics.SyncTransforms();

            Assert.IsFalse(rb.automaticCenterOfMass);
            Assert.Less(Vector3.Distance(expected, rb.centerOfMass), .0001f);
        }

        GameObject Root(string name)
        {
            var go = new GameObject("M5 Test " + name);
            owned.Add(go);
            return go;
        }

        static WorkshopObjectAuthoring Author(GameObject root)
        {
            var author = root.AddComponent<WorkshopObjectAuthoring>();
            author.authoringId = Guid.NewGuid().ToString("N");
            author.referenceWorldScale = Vector3.one;
            author.referenceMass = 1f;
            author.referenceValueHalfUnits = 1;
            author.referenceDimensions = Vector3.one;
            author.mass = 1f;
            return author;
        }
    }
}
