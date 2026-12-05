using System.Collections;
using NUnit.Framework;
using PolarityBrawl.Runtime.Acceptance;
using UnityEngine;
using UnityEngine.TestTools;
using InvalidOperationException = System.InvalidOperationException;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class RcAcceptanceScaffoldPlayModeTests
    {
        [UnitySetUp]
        public IEnumerator RemovePublisherFromEarlierTest()
        {
            foreach (var publisher in Resources.FindObjectsOfTypeAll<RcAcceptanceStatusPublisher>())
            {
                if (publisher != null) Object.Destroy(publisher.gameObject);
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RemovePublisherAfterTest()
        {
            foreach (var publisher in Resources.FindObjectsOfTypeAll<RcAcceptanceStatusPublisher>())
            {
                if (publisher != null) Object.Destroy(publisher.gameObject);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator DisabledQueryIsInertAndCreatesNoRuntimeObject()
        {
            var publishersBefore = Resources.FindObjectsOfTypeAll<RcAcceptanceStatusPublisher>().Length;
            var configuration = RcAcceptanceConfiguration.Parse(
                "http://127.0.0.1/index.html?pbRcAcceptance=0&pbRcSoakSeconds=12");

            var publisher = RcAcceptanceBootstrap.TryStartForUrl(
                "http://127.0.0.1/index.html?pbRcAcceptance=0&pbRcSoakSeconds=12");
            yield return null;

            Assert.That(configuration.Enabled, Is.False);
            Assert.That(configuration.SoakSeconds, Is.EqualTo(12f));
            Assert.That(publisher, Is.Null);
            Assert.That(Resources.FindObjectsOfTypeAll<RcAcceptanceStatusPublisher>().Length, Is.EqualTo(publishersBefore));
            Assert.That(GameObject.Find(RcAcceptanceBootstrap.RuntimeObjectName), Is.Null);

            var absentQuery = RcAcceptanceConfiguration.Parse("http://127.0.0.1/index.html");
            Assert.That(absentQuery.Enabled, Is.False);
            Assert.That(absentQuery.SoakSeconds, Is.EqualTo(RcAcceptanceConfiguration.DefaultSoakSeconds));
        }

        [UnityTest]
        public IEnumerator EnabledQueryPublishesValidBootstrapSchemaThroughEditorStub()
        {
            const float configuredSoakSeconds = 12.5f;
            var configuration = RcAcceptanceConfiguration.Parse(
                "http://127.0.0.1/index.html?unrelated=1&pbRcAcceptance=1&pbRcSoakSeconds=12.5#fixture");
            Assert.That(configuration.Enabled, Is.True);
            var publisherObject = new GameObject("PB_RC_PublisherSchemaFixture");
            var publisher = publisherObject.AddComponent<RcAcceptanceStatusPublisher>();
            publisher.Initialize(configuration);
            yield return null;

            publisher.PublishNow();
            var status = publisher.CurrentStatus;
            var json = publisher.LastPublishedJson;
            var roundTrip = JsonUtility.FromJson<RcAcceptanceStatus>(json);

            Assert.That(status.schema, Is.EqualTo(RcAcceptanceStatusPublisher.Schema));
            Assert.That(status.schemaVersion, Is.EqualTo(RcAcceptanceStatusPublisher.SchemaVersion));
            Assert.That(status.phase, Is.EqualTo("bootstrap"));
            Assert.That(status.status, Is.EqualTo("BOOTSTRAP"));
            Assert.That(status.acceptanceEnabled, Is.True);
            Assert.That(status.elapsedSeconds, Is.GreaterThanOrEqualTo(0f));
            Assert.That(status.configuredSoakSeconds, Is.EqualTo(configuredSoakSeconds).Within(0.0001f));
            Assert.That(status.platform, Is.Not.Empty);
            Assert.That(status.device, Is.Not.Empty);
            Assert.That(status.userAgent, Is.EqualTo("unavailable-outside-webgl"));
            Assert.That(status.unityVersion, Is.Not.Empty);
            Assert.That(status.publishedUtc, Is.Not.Empty);
            Assert.That(publisher.VisibleStatusText, Does.Contain("BOOTSTRAP"));

            Assert.That(json, Is.Not.Empty);
            Assert.That(roundTrip, Is.Not.Null);
            Assert.That(roundTrip.schema, Is.EqualTo(RcAcceptanceStatusPublisher.Schema));
            Assert.That(roundTrip.schemaVersion, Is.EqualTo(RcAcceptanceStatusPublisher.SchemaVersion));
            Assert.That(roundTrip.status, Is.EqualTo("BOOTSTRAP"));
            Assert.That(roundTrip.configuredSoakSeconds, Is.EqualTo(configuredSoakSeconds).Within(0.0001f));
            Assert.That(RcAcceptanceWebGlBridge.LastPublishedJson, Is.EqualTo(json));
            var metrics = new RcClusterReplenishmentMetrics
            {
                clusterId = "finite-json-fixture",
                minimumRevealCadenceSeconds = float.PositiveInfinity
            };

            var exception = Assert.Throws<InvalidOperationException>(() =>
                publisher.PublishClusterStatus("CLUSTER_RUNNING", metrics, System.Array.Empty<string>()));
            Assert.That(exception.Message, Does.Contain("status.clusterReplenishment.minimumRevealCadenceSeconds"));
            Assert.That(publisher.LastPublishedJson, Is.EqualTo(json));
            Assert.That(RcAcceptanceWebGlBridge.LastPublishedJson, Is.EqualTo(json));
            Assert.That(json,
                Does.Not.Contain(":NaN").And.Not.Contain(":Infinity").And.Not.Contain(":-Infinity"));

            Object.DestroyImmediate(publisherObject);
        }
    }
}
