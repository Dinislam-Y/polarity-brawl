using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class CapturePerformanceEditModeTests
    {
        private readonly List<Object> owned = new();
        private int frame;

        [TearDown]
        public void Cleanup()
        {
            for (var i = owned.Count - 1; i >= 0; i--)
                if (owned[i] != null) Object.DestroyImmediate(owned[i]);
            owned.Clear();
        }

        private RuntimeCollectibleBody Body(Vector3 position)
        {
            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            owned.Add(definition);
            definition.value = 5; definition.mass = 1;
            definition.normalizedDimensions = Vector3.one;
            definition.requiredCaptureDiameter = 2; definition.placementClearanceRadius = 1;
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            owned.Add(root);
            root.transform.position = position;
            var rigidbody = root.AddComponent<Rigidbody>();
            var authoring = root.AddComponent<CollectibleAuthoring>();
            authoring.definition = definition;
            var body = root.AddComponent<RuntimeCollectibleBody>();
            body.Configure("capture-performance", CapturePolicy.PhysicalAperture, rigidbody, authoring);
            return body;
        }

        private PolarityArenaSession Session(List<RuntimeCollectibleBody> roster)
        {
            var root = new GameObject("food-query fixture");
            owned.Add(root);
            root.SetActive(false);
            var session = root.AddComponent<PolarityArenaSession>();
            typeof(PolarityArenaSession).GetField("collectibleBodies", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, roster);
            return session;
        }

        private void BeginUnclockedFrame(BotFoodSearchBudget budget)
        {
            Assert.That(budget.BeginFrame(++frame), Is.True);
            // Isolate the deterministic work cap from machine speed in these tests.
            typeof(BotFoodSearchBudget).GetField("deadline", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(budget, long.MaxValue);
        }

        [Test]
        public void ChildTransformAndVisibilityInvalidateWithinTheSameFrame()
        {
            var body = Body(Vector3.zero);
            var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            child.transform.SetParent(body.transform, false);
            child.transform.localPosition = Vector3.right * 3;
            using var geometry = new CollectibleCaptureGeometry(body);
            Assert.That(geometry.WorldBounds.max.x, Is.EqualTo(3.5f).Within(.0001f));
            child.transform.localPosition = Vector3.right * 5;
            Assert.That(geometry.WorldBounds.max.x, Is.EqualTo(5.5f).Within(.0001f));
            child.GetComponent<Renderer>().enabled = false;
            Assert.That(geometry.WorldBounds.max.x, Is.EqualTo(.5f).Within(.0001f));
            child.GetComponent<Renderer>().enabled = true;
            body.transform.localScale = Vector3.one * 2;
            Assert.That(geometry.WorldBounds.max.x, Is.EqualTo(11f).Within(.0001f));
            child.SetActive(false);
            Assert.That(geometry.ProjectedDiameter, Is.EqualTo(Mathf.Sqrt(8f)).Within(.0001f));
        }

        [Test]
        public void InvisibleGeometryCannotBeAdmittedBeforeFirstVisibleSample()
        {
            var body = Body(Vector3.zero);
            body.GetComponent<Renderer>().enabled = false;
            using var geometry = new CollectibleCaptureGeometry(body);
            Assert.That(geometry.HasGeometry, Is.False);
            Assert.That(geometry.ProjectedDiameter, Is.EqualTo(float.PositiveInfinity));
            body.GetComponent<Renderer>().enabled = true;
            Assert.That(geometry.ProjectedDiameter, Is.EqualTo(Mathf.Sqrt(2f)).Within(.0001f));
        }

        [Test]
        public void SupportScratchDoesNotAllocateAfterWarmupOrMutatePreviousResults()
        {
            var body = Body(Vector3.zero);
            using var geometry = new CollectibleCaptureGeometry(body);
            var first = geometry.SurfaceSupport(Vector3.zero, .4f, -.48f, out var supported);
            var original = first.ToArray();
            for (var i = 0; i < 10; i++) geometry.SurfaceSupport(Vector3.right * .3f, .4f, -.48f, out _);
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) geometry.SurfaceSupport(Vector3.right * .3f, .4f, -.48f, out _);
            var allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero, "Support queries allocated after their scratch buffers warmed up.");
            Assert.That(first.Count, Is.GreaterThan(0));
            Assert.That(first.ToArray(), Is.EqualTo(original));
            Assert.That(supported, Is.True, "A cube bridging the opening lost real floor support.");
        }

        [Test]
        public void PublishedSupportRemainsImmutableAndLookupHandlesBothEnds()
        {
            var root = new GameObject("support snapshot fixture"); owned.Add(root);
            var modifier = root.AddComponent<ApertureContactModifier>();
            var points = new[] { new CaptureSurfaceContact(Vector3.one, Vector3.up, -.02f) };
            var supports = new List<ApertureContactModifier.SurfaceSupport>
            {
                new(12, points, true), new(-25, points, true), new(4, points, false)
            };
            modifier.SetSurfaceSupports(supports);
            var field = typeof(ApertureContactModifier).GetField("surfaceSupports", BindingFlags.Instance | BindingFlags.NonPublic);
            var previous = (ApertureContactModifier.SurfaceSupport[])field.GetValue(modifier);
            points[0] = new CaptureSurfaceContact(Vector3.zero, Vector3.down, 0);
            Assert.That(previous[0].points[0].point, Is.EqualTo(Vector3.one));
            modifier.SetSurfaceSupports(supports);
            Assert.That(field.GetValue(modifier), Is.SameAs(previous));
            Assert.That(ApertureContactModifier.FindSurfaceSupport(previous, -25), Is.EqualTo(0));
            Assert.That(ApertureContactModifier.FindSurfaceSupport(previous, 12), Is.EqualTo(2));
            Assert.That(ApertureContactModifier.FindSurfaceSupport(previous, 5), Is.EqualTo(-1));
            supports[0] = new(-25, points, true);
            modifier.SetSurfaceSupports(supports);
            Assert.That(field.GetValue(modifier), Is.Not.SameAs(previous));
            Assert.That(previous[0].points[0].point, Is.EqualTo(Vector3.one));
        }

        [Test]
        public void ArraySurfaceSupportPreservesMoreThanFourContacts()
        {
            var contacts = new CaptureSurfaceContact[6];
            for (var i = 0; i < contacts.Length; i++)
                contacts[i] = new CaptureSurfaceContact(new Vector3(i, 0, 0), Vector3.up, -i * .01f);
            var support = new ApertureContactModifier.SurfaceSupport(7, contacts, true);
            Assert.That(support.points.Count, Is.EqualTo(6));
            for (var i = 0; i < contacts.Length; i++)
            {
                Assert.That(support.points[i].point, Is.EqualTo(contacts[i].point));
                Assert.That(support.points[i].normal, Is.EqualTo(contacts[i].normal));
                Assert.That(support.points[i].separation, Is.EqualTo(contacts[i].separation));
            }
            // The snapshot owns its tail: mutating the caller's array cannot rewrite it.
            contacts[5] = new CaptureSurfaceContact(Vector3.zero, Vector3.down, 0);
            Assert.That(support.points[5].point, Is.EqualTo(new Vector3(5, 0, 0)));
            Assert.That(support.points.ToArray(), Has.Length.EqualTo(6));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => _ = support.points[6]);
        }

        [Test]
        public void LongFallbackResumesAndReturnsTheNearestEligibleFood()
        {
            var far = Body(Vector3.right * 100);
            var near = Body(Vector3.right * 10);
            var roster = new List<RuntimeCollectibleBody>();
            for (var i = 0; i < 1000; i++) roster.Add(far);
            roster.Add(near);
            var session = Session(roster);
            var query = new PolarityArenaSession.BotFoodQuery();
            query.Begin(Vector3.zero, 4, null);
            var budget = new BotFoodSearchBudget();
            var visits = 0;
            do
            {
                BeginUnclockedFrame(budget);
                session.AdvanceBotFoodQuery(query, budget, 4);
                Assert.That(budget.Used, Is.LessThanOrEqualTo(64));
                Assert.That(++visits, Is.LessThan(30), "Fallback restarted instead of resuming.");
            } while (query.Pending);
            Assert.That(visits, Is.GreaterThan(15));
            Assert.That(query.Result, Is.SameAs(near));
        }

        [Test]
        public void WarmFoodQueriesAllocateNoManagedScratchAndExpiredBudgetDoesNoWork()
        {
            var food = Body(Vector3.right * 10);
            var session = Session(new List<RuntimeCollectibleBody> { food });
            var query = new PolarityArenaSession.BotFoodQuery();
            var budget = new BotFoodSearchBudget();
            query.Begin(Vector3.zero, 4, null);
            BeginUnclockedFrame(budget);
            session.AdvanceBotFoodQuery(query, budget, 4);
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                budget.BeginFrame(++frame);
                query.Begin(Vector3.zero, 4, null);
                session.AdvanceBotFoodQuery(query, budget, 4);
            }
            var allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            BeginUnclockedFrame(budget);
            typeof(BotFoodSearchBudget).GetField("deadline", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(budget, 0L);
            query.Begin(Vector3.zero, 4, null);
            session.AdvanceBotFoodQuery(query, budget, 4);
            Assert.That(query.Pending, Is.True);
            Assert.That(budget.Used, Is.Zero);
        }

        [Test]
        public void SharedBudgetCapsEmptyQueriesAndCannotRefillInTheSameFrame()
        {
            var session = Session(new List<RuntimeCollectibleBody>(new RuntimeCollectibleBody[4000]));
            var budget = new BotFoodSearchBudget();
            BeginUnclockedFrame(budget);
            for (var bot = 0; bot < 29; bot++)
            {
                var query = new PolarityArenaSession.BotFoodQuery();
                query.Begin(Vector3.zero, 4, null);
                session.AdvanceBotFoodQuery(query, budget, 4);
                Assert.That(query.Pending, Is.True);
            }
            Assert.That(budget.Used, Is.EqualTo(512));
            Assert.That(budget.BeginFrame(frame), Is.False);
            Assert.That(budget.TrySpend(), Is.False);
        }

        // TEMPORARY diagnosis benchmark (owner playtest lifecycle spikes) —
        // not a regression gate; reports ms/call for the three O(verts/edges)
        // queries on building-scale geometry.
        [Test]
        [Explicit("Diagnostic microbenchmark — run manually, not a regression gate")]
        public void GeometryQueryCostBenchmark()
        {
            const int grid = 32; // 33x33 verts = 1089, ~6336 edges — building-scale
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (var x = 0; x <= grid; x++)
            for (var z = 0; z <= grid; z++)
                verts.Add(new Vector3(x * 0.5f, (x + z) % 3 == 0 ? 0f : 0.05f, z * 0.5f));
            for (var x = 0; x < grid; x++)
            for (var z = 0; z < grid; z++)
            {
                var a = x * (grid + 1) + z;
                tris.AddRange(new[] { a, a + 1, a + grid + 1, a + 1, a + grid + 2, a + grid + 1 });
            }
            var mesh = new Mesh { name = "bench-dense" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            owned.Add(mesh);
            var body = Body(Vector3.zero);
            var child = new GameObject("dense");
            child.transform.SetParent(body.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            owned.Add(child);
            using var geometry = new CollectibleCaptureGeometry(body);
            var centre = new Vector3(8f, 0f, 8f);
            geometry.FitsInside(centre, 40f); // warm: transform verts once
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 2000; i++) geometry.FitsInside(centre, 40f);
            sw.Stop();
            TestContext.Out.WriteLine($"BENCH FitsInside-all-inside V={verts.Count}: {sw.Elapsed.TotalMilliseconds / 2000d:F4} ms/call");
            sw.Restart();
            for (var i = 0; i < 2000; i++) geometry.FitsInside(centre, 2f);
            sw.Stop();
            TestContext.Out.WriteLine($"BENCH FitsInside-early-out: {sw.Elapsed.TotalMilliseconds / 2000d:F4} ms/call");
            sw.Restart();
            for (var i = 0; i < 2000; i++) geometry.SurfaceSectionFits(centre, 40f, 0.02f);
            sw.Stop();
            TestContext.Out.WriteLine($"BENCH SurfaceSectionFits-inside V+E: {sw.Elapsed.TotalMilliseconds / 2000d:F4} ms/call");
            sw.Restart();
            for (var i = 0; i < 500; i++) geometry.SurfaceSupport(centre, 5f, 0.02f, out _);
            sw.Stop();
            TestContext.Out.WriteLine($"BENCH SurfaceSupport-partial V+E: {sw.Elapsed.TotalMilliseconds / 500d:F4} ms/call");
            // cube-scale body for comparison (12 verts, 18 edges)
            var small = Body(new Vector3(50f, 0f, 0f));
            using var smallGeo = new CollectibleCaptureGeometry(small);
            smallGeo.FitsInside(new Vector3(50f, 0f, 0f), 40f);
            sw.Restart();
            for (var i = 0; i < 2000; i++) smallGeo.FitsInside(new Vector3(50f, 0f, 0f), 40f);
            sw.Stop();
            TestContext.Out.WriteLine($"BENCH FitsInside-cube(12v+mesh): {sw.Elapsed.TotalMilliseconds / 2000d:F4} ms/call");
            Assert.Pass("benchmark only");
        }

        // Behaviour regression for the deferred surface-support gate: drives the
        // real EvaluateCollectibleLifecycle once per scenario and counts actual
        // CaptureSurfaceSupport calls via the editor-only diagnostic counter.
        // SUPPORT_CALLS lines are compared across candidate/original runs.
        [Test]
        public void LifecycleSkipsUnusedSupportSweepButKeepsConsumers()
        {
            // Owner's 70.8 m is VisibleOpeningDiameter = OuterRadius*visualDiameter/
            // BaseDiameter*2, so visualDiameter = 70.8*1.40/(2*0.59) = 84 gives the
            // real ArenaCaptureSource.Radius = 35.4.
            const float visibleOpening = 70.8f;
            const float diameter = visibleOpening * 1.40f / (2f * 0.59f);
            const float radius = 0.59f * diameter / 1.40f; // = 35.4
            var session = Session(new List<RuntimeCollectibleBody>());
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PolarityArenaSession).GetField("visualDiameter", flags).SetValue(session, diameter);
            // RimContact→Falling audio path needs a non-null player; an empty
            // component no-ops (semanticSoundBank == null).
            var audio = session.gameObject.AddComponent<GameplayEventAudioPlayer>();
            typeof(PolarityArenaSession).GetField("eventAudio", flags).SetValue(session, audio);

            // passageClear via section fit, !fullyInside: bottom disc inside the
            // opening plus a tall arm outside it; centre over opening, at surface.
            var leaner = Body(Vector3.zero);
            var railBody = Body(Vector3.zero); // same pose: rail membership must keep the sweep
            railBody.gameObject.AddComponent<Runtime.CityMaps.GrandDistrictsRailPart>();
            var blocked = Body(new Vector3(radius + .2f, 0f, 0f)); // rim straddle
            var farInside = Body(new Vector3(10f, 0f, 0f));        // fully inside
            AddLeaningGeometry(leaner);
            AddLeaningGeometry(railBody);
            foreach (var b in new[] { leaner, railBody, blocked, farInside })
                ((List<RuntimeCollectibleBody>)typeof(PolarityArenaSession)
                    .GetField("collectibleBodies", flags).GetValue(session)).Add(b);
            typeof(PolarityArenaSession).GetMethod("RebuildCollectibleSpatialIndex", flags)
                .Invoke(session, null);
            // Fixture preconditions against the real query API — fail here, not
            // inside the lifecycle loop.
            Assert.That(leaner.IsCaptureEligible(visibleOpening), Is.True, "leaner must fit");
            Assert.That(leaner.IsFullyInsideAperture(Vector3.zero, radius), Is.False, "leaner must straddle");
            Assert.That(leaner.IsSurfaceSectionInsideAperture(Vector3.zero, radius, 0.12f), Is.True,
                "leaner section must clear");
            Assert.That(railBody.IsSurfaceSectionInsideAperture(Vector3.zero, radius, 0.12f), Is.True);
            Assert.That(blocked.IsFullyInsideAperture(Vector3.zero, radius), Is.False);
            Assert.That(blocked.IsSurfaceSectionInsideAperture(Vector3.zero, radius, 0.12f), Is.False,
                "blocked body must keep the passage blocked");
            Assert.That(farInside.IsFullyInsideAperture(Vector3.zero, radius), Is.True);
            RuntimeCollectibleBody.SurfaceSupportQueryCount = 0;
            var args = new object[] { Vector3.zero, false, 0, 0, 0, 0 };
            typeof(PolarityArenaSession).GetMethod("EvaluateCollectibleLifecycle", flags)
                .Invoke(session, args);
            var calls = RuntimeCollectibleBody.SurfaceSupportQueryCount;
            TestContext.Out.WriteLine($"SUPPORT_CALLS scenario1={calls} cand={args[2]} boundsQ={args[3]} fitQ={args[4]} overlaps={args[5]}");
            Assert.That(leaner.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            Assert.That(railBody.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            Assert.That(farInside.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            Assert.That(blocked.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            var scratch = (List<ApertureContactModifier.SurfaceSupport>)typeof(PolarityArenaSession)
                .GetField("surfaceSupportScratch", flags).GetValue(session);
            Assert.That(scratch.Count, Is.GreaterThan(0), "blocked passage still publishes supports");
            // Moving input: lift the leaner off the surface — the section no
            // longer fits, the passage is blocked, and the sweep must run again
            // (RimContact keeps its real support work while airborne).
            leaner.transform.position = new Vector3(0f, 1.5f, 0f);
            RuntimeCollectibleBody.SurfaceSupportQueryCount = 0;
            typeof(PolarityArenaSession).GetMethod("EvaluateCollectibleLifecycle", flags)
                .Invoke(session, new object[] { Vector3.zero, false, 0, 0, 0, 0 });
            TestContext.Out.WriteLine($"SUPPORT_CALLS scenario2-moving={RuntimeCollectibleBody.SurfaceSupportQueryCount}");
            Assert.That(leaner.State, Is.EqualTo(CaptureLifecycleState.RimContact));
        }

        private void AddLeaningGeometry(RuntimeCollectibleBody body)
        {
            // Bottom ring inside the opening + tall arm beyond it at height.
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (var i = 0; i < 16; i++)
            {
                var a = i * Mathf.PI * 2f / 16f;
                verts.Add(new Vector3(Mathf.Cos(a) * 4f, 0f, Mathf.Sin(a) * 4f));
            }
            verts.Add(Vector3.zero);
            for (var i = 0; i < 16; i++)
                tris.AddRange(new[] { 16, i, (i + 1) % 16 });
            var arm = verts.Count;
            for (var i = 0; i < 8; i++)
                verts.Add(new Vector3(50f + i, 10f, 0f));
            for (var i = 0; i + 2 < 8; i += 3)
                tris.AddRange(new[] { arm + i, arm + i + 1, arm + i + 2 });
            var mesh = new Mesh { name = "leaning" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            owned.Add(mesh);
            var child = new GameObject("lean");
            child.transform.SetParent(body.transform, false);
            child.transform.localPosition = Vector3.zero;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            owned.Add(child);
        }

        [Test]
        public void DiameterWithinMatchesExactProjectedDiameterOnEveryBranch()
        {
            // Diamond plate: the AABB XZ diagonal (120) far exceeds the true
            // projected diameter (~84.8), so boundary diameters exercise both
            // the conservative fast-accept and the exact fallback.
            var body = Body(Vector3.zero);
            var mesh = new Mesh { name = "diamond" };
            mesh.SetVertices(new List<Vector3>
            {
                new Vector3(42.4f, 0f, 0f), new Vector3(-42.4f, 0f, 0f),
                new Vector3(0f, 0f, 42.4f), new Vector3(0f, 0f, -42.4f)
            });
            mesh.SetTriangles(new List<int> { 0, 2, 1, 1, 2, 3 }, 0);
            owned.Add(mesh);
            var child = new GameObject("diamond");
            child.transform.SetParent(body.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>();
            owned.Add(child);
            using var geometry = new CollectibleCaptureGeometry(body);
            var exact = geometry.ProjectedDiameter;
            var half = Mathf.Sqrt(geometry.WorldBounds.extents.x * geometry.WorldBounds.extents.x +
                                  geometry.WorldBounds.extents.z * geometry.WorldBounds.extents.z);
            Assert.That(half * 2f, Is.GreaterThan(exact * 1.05f),
                "fixture must force the exact fallback between exact diameter and diagonal");
            var diagonal = half * 2f;
            foreach (var d in new[]
                     {
                         -1f, 0f, float.NaN, float.PositiveInfinity,
                         exact * .99f, exact, exact * 1.01f,
                         diagonal * .9f, diagonal * 1.1f, 1e6f
                     })
                Assert.That(geometry.IsDiameterWithin(d), Is.EqualTo(exact <= d), "d=" + d);
            foreach (var d in new[] { exact * .99f, exact, diagonal * .9f, diagonal * 1.1f })
                Assert.That(body.IsCaptureEligible(d), Is.EqualTo(exact <= d), "eligible d=" + d);
            // Empty geometry keeps the original +Inf semantics on every input.
            body.GetComponent<Renderer>().enabled = false;
            child.SetActive(false);
            Assert.That(geometry.HasGeometry, Is.False);
            foreach (var d in new[] { 10f, float.PositiveInfinity })
                Assert.That(geometry.IsDiameterWithin(d), Is.EqualTo(float.PositiveInfinity <= d), "empty d=" + d);
        }

        [Test]
        public void NonFiniteVertexRejectsGeometryAndRecoversOnValidPose()
        {
            var body = Body(Vector3.zero);
            var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            child.transform.SetParent(body.transform, false);
            child.transform.localPosition = Vector3.right * 2f;
            owned.Add(child);
            using var geometry = new CollectibleCaptureGeometry(body);
            Assert.That(geometry.HasGeometry, Is.True);
            Assert.That(geometry.IsDiameterWithin(10f), Is.True);
            // Inject corruption into the test-owned static vertex copy
            // (mesh.vertices returns a fresh array per access, so Unity's
            // shared primitive mesh is never touched; restored in finally).
            var childVerts = SourceVertices(geometry, 1);
            var bodyVerts = SourceVertices(geometry, 0);
            var saved = childVerts[0];
            var savedBody = bodyVerts[0];
            try
            {
                foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                {
                    childVerts[0] = new Vector3(bad, saved.y, saved.z);
                    geometry.InvalidateWorkshopPose();
                    Assert.That(geometry.HasGeometry, Is.False, "one " + bad + " vertex must fail admission");
                    Assert.That(geometry.IsDiameterWithin(1e6f), Is.False, "diameter " + bad);
                    Assert.That(geometry.FitsInside(Vector3.zero, 1e6f), Is.False, "inside " + bad);
                    Assert.That(geometry.SurfaceSectionFits(Vector3.zero, 1e6f, 0f), Is.False, "section " + bad);
                    var contacts = geometry.SurfaceSupport(Vector3.zero, 1e6f, 0f, out var supported);
                    Assert.That(supported, Is.False, "supported " + bad);
                    Assert.That(contacts.Count, Is.EqualTo(0), "no contacts from " + bad + " data");
                }
                // All-invalid: corrupt the remaining source too.
                bodyVerts[0] = new Vector3(float.NaN, savedBody.y, savedBody.z);
                geometry.InvalidateWorkshopPose();
                Assert.That(geometry.HasGeometry, Is.False, "all sources corrupt");
                Assert.That(geometry.IsDiameterWithin(1e6f), Is.False);
            }
            finally
            {
                childVerts[0] = saved;
                bodyVerts[0] = savedBody;
                geometry.InvalidateWorkshopPose();
            }
            // Valid data later restores normal admission — no sticky flag.
            Assert.That(geometry.HasGeometry, Is.True);
            Assert.That(geometry.IsDiameterWithin(10f), Is.True);
        }

        private static Vector3[] SourceVertices(CollectibleCaptureGeometry geometry, int index)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var sources = (System.Collections.IList)typeof(CollectibleCaptureGeometry)
                .GetField("sources", flags).GetValue(geometry);
            var source = sources[index];
            var data = source.GetType().GetField("data").GetValue(source);
            return (Vector3[])data.GetType().GetField("vertices").GetValue(data);
        }

        [Test]
        public void CompletionRevalidatesFoodAndCancelledQueryCanBeReused()
        {
            var food = Body(Vector3.right * 10);
            var session = Session(new List<RuntimeCollectibleBody> { food });
            var budget = new BotFoodSearchBudget();
            var query = new PolarityArenaSession.BotFoodQuery();
            query.Begin(Vector3.zero, 4, null);
            query.Best = food;
            query.Validate = true;
            food.gameObject.SetActive(false);
            BeginUnclockedFrame(budget);
            session.AdvanceBotFoodQuery(query, budget, 4);
            Assert.That(query.Result, Is.Null);
            food.gameObject.SetActive(true);
            query.Begin(Vector3.zero, 4, null);
            query.Cancel();
            Assert.That(query.Pending, Is.False);
            query.Begin(Vector3.zero, 4, food);
            BeginUnclockedFrame(budget);
            session.AdvanceBotFoodQuery(query, budget, 4);
            Assert.That(query.Pending, Is.False);
            Assert.That(query.Result, Is.Null, "Excluded recovery target was selected again.");
        }
    }
}
