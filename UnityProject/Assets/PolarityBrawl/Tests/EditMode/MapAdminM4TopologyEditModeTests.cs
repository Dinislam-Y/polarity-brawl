using System;
using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.VisualMapAdminM1.Editor;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class MapAdminM4TopologyEditModeTests
    {
        private readonly List<GameObject> owned = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in owned)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            owned.Clear();
        }

        private WorkshopRoadNetwork Network(params WorkshopRoadEdge[] edges)
        {
            var go = new GameObject("M4 Test Network");
            owned.Add(go);
            var network = go.AddComponent<WorkshopRoadNetwork>();
            network.networkId = "test-network";
            network.edges = edges ?? Array.Empty<WorkshopRoadEdge>();
            network.turns = Array.Empty<WorkshopTurnRule>();
            return network;
        }

        private static WorkshopRoadEdge Edge(string id, string road, string from, string to) =>
            new() { id = id, roadId = road, from = from, to = to, width = 6f };

        private static MapAdminM4RouteDraft Route(params string[] edges) =>
            new() { vehicleId = "veh-1", edges = edges, assigned = true };

        [Test]
        public void RemoveEdgeDeletesLastOccurrenceOnly()
        {
            var route = Route("a", "b", "a", "c");
            route.loop = true;
            Assert.That(MapAdminM4RouteOps.RemoveEdge(route, "a"), Is.EqualTo(2));
            Assert.That(route.edges, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(route.loop, Is.False, "edge-list change must clear the loop flag like AddRouteEdge");
        }

        [Test]
        public void RemoveEdgeKeepsRouteUntouchedWhenEdgeMissing()
        {
            var route = Route("a", "b");
            route.loop = true;
            Assert.That(MapAdminM4RouteOps.RemoveEdge(route, "zzz"), Is.EqualTo(-1));
            Assert.That(route.edges, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(route.loop, Is.True);
            Assert.That(MapAdminM4RouteOps.RemoveEdge(route, null), Is.EqualTo(-1));
            Assert.That(MapAdminM4RouteOps.RemoveEdge(null, "a"), Is.EqualTo(-1));
        }

        [Test]
        public void RemoveEdgeSingleEntryLeavesEmptyRouteNotClear()
        {
            var route = Route("a");
            Assert.That(MapAdminM4RouteOps.RemoveEdge(route, "a"), Is.EqualTo(0));
            Assert.That(route.edges, Is.Empty);
            Assert.That(route.assigned, Is.True, "empty manual route means automatic, not unassigned");
        }

        [Test]
        public void TurnOverrideReflectsDraftThenSceneThenDefault()
        {
            var network = Network(Edge("in", "r1", "a", "b"), Edge("out", "r2", "b", "c"));
            var drafts = new List<MapAdminM4TurnDraft>();
            Assert.That(MapAdminM4RouteOps.TurnOverride(drafts, network, "in", "out"),
                Is.EqualTo(MapAdminM4TurnOverride.None));

            network.turns = new[] { new WorkshopTurnRule { incoming = "in", outgoing = "out", allowed = false } };
            Assert.That(MapAdminM4RouteOps.TurnOverride(drafts, network, "in", "out"),
                Is.EqualTo(MapAdminM4TurnOverride.Forbidden));

            drafts.Add(new MapAdminM4TurnDraft { incoming = "in", outgoing = "out", allowed = true });
            Assert.That(MapAdminM4RouteOps.TurnOverride(drafts, network, "in", "out"),
                Is.EqualTo(MapAdminM4TurnOverride.Allowed));

            drafts[^1].deleted = true;
            Assert.That(MapAdminM4RouteOps.TurnOverride(drafts, network, "in", "out"),
                Is.EqualTo(MapAdminM4TurnOverride.None),
                "deleted draft means the override is gone — back to default allowed");
        }

        [Test]
        public void HasResettableOverrideTracksDraftAndSceneRule()
        {
            var network = Network(Edge("in", "r1", "a", "b"), Edge("out", "r2", "b", "c"));
            var drafts = new List<MapAdminM4TurnDraft>();
            Assert.That(MapAdminM4RouteOps.HasResettableOverride(drafts, network, "in", "out"), Is.False);
            Assert.That(MapAdminM4RouteOps.HasResettableOverride(drafts, network, null, "out"), Is.False);

            network.turns = new[] { new WorkshopTurnRule { incoming = "in", outgoing = "out", allowed = false } };
            Assert.That(MapAdminM4RouteOps.HasResettableOverride(drafts, network, "in", "out"), Is.True);

            drafts.Add(new MapAdminM4TurnDraft { incoming = "in", outgoing = "out", deleted = true });
            Assert.That(MapAdminM4RouteOps.HasResettableOverride(drafts, network, "in", "out"), Is.False,
                "reset already pending in the draft — pressing reset again must not resurrect it");
        }

        [Test]
        public void StaleTurnDraftsFlagsMissingDisconnectedAndRemovedRoadEdges()
        {
            var network = Network(
                Edge("in", "r1", "a", "b"), Edge("out", "r2", "b", "c"),
                Edge("other", "r3", "b", "d"));
            var drafts = new List<MapAdminM4TurnDraft>
            {
                new() { incoming = "in", outgoing = "out" },
                new() { incoming = "in", outgoing = "ghost" },
                new() { incoming = "in", outgoing = "other", deleted = true },
            };
            var removing = new HashSet<string>(StringComparer.Ordinal) { "r2" };
            var stale = MapAdminM4RouteOps.StaleTurnDrafts(drafts, network, removing);
            Assert.That(stale, Has.Count.EqualTo(2), "connected-pair rule on a deleted road and ghost edge are stale");
            Assert.That(MapAdminM4RouteOps.StaleTurnDrafts(drafts, network, null), Has.Count.EqualTo(1),
                "without pending deletions only the ghost edge is stale");
            Assert.That(MapAdminM4RouteOps.StaleTurnDrafts(drafts, null, removing), Is.Empty,
                "no network — nothing can be proven stale");
        }

        [Test]
        public void DescribeRouteReportsStatesTruthfully()
        {
            var network = Network(
                Edge("e1", "r1", "a", "b"), Edge("e2", "r2", "b", "c"), Edge("e3", "r3", "c", "a"));
            var removing = new HashSet<string>(StringComparer.Ordinal);

            Assert.That(MapAdminM4RouteOps.DescribeRoute(null, null, network, removing, out var broken),
                Is.EqualTo("Маршрут: не назначен"));
            Assert.That(broken, Is.False);

            var auto = Route();
            Assert.That(MapAdminM4RouteOps.DescribeRoute(auto, null, network, removing, out broken),
                Is.EqualTo("Маршрут: автоматический"));
            Assert.That(broken, Is.False);

            var valid = Route("e1", "e2", "e3");
            valid.loop = true;
            Assert.That(MapAdminM4RouteOps.DescribeRoute(valid, null, network, removing, out broken),
                Is.EqualTo("Маршрут: 3 ребр. · цикл"));
            Assert.That(broken, Is.False);
        }

        [Test]
        public void DescribeRouteSurfacesStaleBreakForbiddenAndLoopProblems()
        {
            var network = Network(
                Edge("e1", "r1", "a", "b"), Edge("e2", "r2", "b", "c"), Edge("e3", "r3", "x", "y"));
            network.turns = new[] { new WorkshopTurnRule { incoming = "e1", outgoing = "e2", allowed = false } };
            var removing = new HashSet<string>(StringComparer.Ordinal) { "r3" };

            var stale = Route("e1", "ghost");
            var text = MapAdminM4RouteOps.DescribeRoute(stale, null, network, removing, out var broken);
            StringAssert.Contains("устаревших рёбер: 1", text);
            Assert.That(broken, Is.True);

            var forbidden = Route("e1", "e2");
            text = MapAdminM4RouteOps.DescribeRoute(forbidden, null, network, removing, out broken);
            StringAssert.Contains("запрет 1>2", text);
            Assert.That(broken, Is.True);

            var disconnected = Route("e1", "e3");
            text = MapAdminM4RouteOps.DescribeRoute(disconnected, null, network, removing, out broken);
            StringAssert.Contains("разрыв 1>2", text);
            StringAssert.Contains("удаляемой улицы", text);
            Assert.That(broken, Is.True);

            var unclosable = Route("e1", "e2");
            unclosable.loop = true;
            text = MapAdminM4RouteOps.DescribeRoute(unclosable, null, network, removing, out broken);
            StringAssert.Contains("цикл не замкнётся", text);
            Assert.That(broken, Is.True);
        }

        [Test]
        public void DescribeRoutePassesFollowerNoticeAndStaleStartEdge()
        {
            var network = Network(Edge("e1", "r1", "a", "b"));
            var go = new GameObject("M4 Test Follower");
            owned.Add(go);
            var follower = go.AddComponent<WorkshopRoadFollower>();
            follower.network = network;
            follower.validationNotice = "Ручной маршрут разорван. Машина остановлена до исправления.";

            var auto = Route();
            follower.startEdgeId = "gone";
            var text = MapAdminM4RouteOps.DescribeRoute(auto, follower, network, null, out var broken);
            StringAssert.Contains("стартовое ребро устарело", text);
            StringAssert.Contains("Ручной маршрут разорван", text);
            Assert.That(broken, Is.True);

            follower.startEdgeId = "e1";
            text = MapAdminM4RouteOps.DescribeRoute(auto, follower, network, null, out broken);
            StringAssert.Contains("Ручной маршрут разорван", text);
            Assert.That(broken, Is.True);
        }
    }
}
