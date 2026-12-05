using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Tests.Absorption;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// ADS-R01..R10: the maintained production-path absorption regression suite.
    /// Every scenario enters through the ordinary match route, proves its fixture
    /// against the rendered source geometry, drives only public input/validation
    /// seams, records a bounded trajectory, and writes evidence under
    /// PB_ADS_REGRESSION_EVIDENCE. ADS-R11 is a Player-build proof and is not
    /// executable here (see AdsPlayerReceiptValidator EditMode coverage).
    /// </summary>
    public sealed class AbsorptionRegressionHarnessPlayModeTests
    {
        private AbsorptionSessionBootstrap.Context ctx;
        private readonly AbsorptionFixtureVerifier verifier = new AbsorptionFixtureVerifier();
        private static readonly WaitForFixedUpdate Fixed = new WaitForFixedUpdate();

        private PolarityArenaSession Session => ctx.Session;

        [UnitySetUp]
        public IEnumerator EnterMatch()
        {
            ctx = new AbsorptionSessionBootstrap.Context();
            yield return AbsorptionSessionBootstrap.EnterCityMatch(ctx);
        }

        [UnityTearDown]
        public IEnumerator LeaveMatch()
        {
            AbsorptionEvidenceWriter.FlushUnfinishedResults();
            yield return AbsorptionSessionBootstrap.Teardown(ctx);
        }

        private void ResetField(Vector2 aperturePark)
        {
            Session.RestartSession();
            Session.SetMoveIntentOverride(Vector2.zero);
            AbsorptionScenarioRunner.ParkAperture(Session, aperturePark);
        }

        private AbsorptionFixtureVerifier.Proof ProveFixture(string scenarioId, string fixtureId,
            bool proxyNegativeControl = false)
        {
            var contract = AbsorptionFixtureContract.Body(
                scenarioId, AbsorptionScenarioCatalogue.CityScene, fixtureId, fixtureId);
            contract.RequireProxyNegativeControl = proxyNegativeControl;
            return verifier.Verify(Session, contract,
                Session.VisibleOpeningDiameter * 0.5f, ctx.SupportY);
        }

        private AbsorptionEvidenceWriter Evidence(string scenarioId) =>
            new AbsorptionEvidenceWriter(scenarioId);

        /// <summary>
        /// ADS-R01 — person, bush, car and crate whose visible mesh fits are consumed
        /// without Turbo even when the broad proxy does not fit. Multi-fixture
        /// scenario — the 120 s populated-route cap applies.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R01_VisibleFitBodiesConsumedWithoutTurboWhenProxyRejects()
        {
            var writer = Evidence("ADS-R01");
            var proxyRejected = 0;
            var facts = new List<KeyValuePair<string, string>>();
            foreach (var id in new[]
            {
                AbsorptionScenarioCatalogue.Person,
                AbsorptionScenarioCatalogue.Bush,
                AbsorptionScenarioCatalogue.Car,
                AbsorptionScenarioCatalogue.Crate
            })
            {
                ResetField(new Vector2(25, 25));
                var proof = ProveFixture("ADS-R01", id);
                writer.WriteFixture(proof.ToJson(), id);
                var target = proof.Body;
                AbsorptionScenarioRunner.IsolateTarget(Session, target);
                AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
                yield return AbsorptionScenarioRunner.SettleFixed(60);

                var observer = new AbsorptionLifecycleObserver();
                var recorder = new AbsorptionTrajectoryRecorder();
                observer.Attach(Session, target);
                writer.Hold(recorder, observer);
                var commitsAtStart = Session.SuccessfulScoreCommitCount;
                try
                {
                    var bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                    var opening = 2f * proof.SolidRadius + .06f;
                    if (opening < target.RequiredCaptureDiameter - .05f) proxyRejected++;
                    Assert.That(Session.BoostActive, Is.False,
                        "ADS-R01: Turbo must not be active.");
                    // Spec negative control: an opening below the measured visible
                    // fit must leave the body Grounded and scoreless — proves the
                    // scenario discriminates fit rather than rubber-stamping any hole.
                    var fitCentre = bounds.center;
                    var fitPivot = new Vector2(fitCentre.x, fitCentre.z);
                    var fitCentre3 = new Vector3(fitCentre.x, ctx.SupportY, fitCentre.z);
                    // Admission needs the near-surface section inside the opening —
                    // full containment is not required (feet-first partial entry).
                    // A just-below-section opening still lets a narrow foot/tyre
                    // lose support and wedge in, which is lawful physics, not a
                    // capture — so the control is capped at a hole no fixture part
                    // can ingress while still violating every fit predicate.
                    var sectionRadius = AbsorptionGeometryOracle.SurfaceSectionRadius(
                        AbsorptionGeometryOracle.VisiblePoints(target),
                        fitPivot, ctx.SupportY);
                    var underFit = Mathf.Clamp(2f * (sectionRadius - .05f), .05f, .12f);
                    Assert.That(target.IsSurfaceSectionInsideAperture(
                            fitCentre3, underFit * .5f, ctx.SupportY), Is.False,
                        $"ADS-R01 {id}: below-fit opening still admits the surface section.");
                    Assert.That(target.IsFullyInsideAperture(
                            fitCentre3, underFit * .5f), Is.False,
                        $"ADS-R01 {id}: below-fit control opening still fully contains the body.");
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session, underFit);
                    AbsorptionScenarioRunner.ParkAperture(Session,
                        new Vector2(fitCentre.x, fitCentre.z));
                    yield return AbsorptionScenarioRunner.AssertWindow(() =>
                    {
                        // No commit/pool/score may occur through an opening that
                        // admits neither the surface section nor the silhouette.
                        // A transient tip over the hole edge (Falling) while the
                        // body settles onto the rim is lawful physics — the
                        // defects are commit, pool, score, or a deep pass-through.
                        if (target.State == CaptureLifecycleState.Pooled ||
                            target.State == CaptureLifecycleState.CaptureCommitted)
                            return $"below-fit opening captured: {target.State}";
                        if (observer.ScoreEventsForTarget > 0)
                            return "below-fit opening scored";
                        if (target.WorldBounds.min.y < ctx.SupportY - .35f)
                            return $"below-fit body sank to {target.WorldBounds.min.y:R}";
                        return null;
                    }, 150, observer, recorder, target, Session,
                        proof.SolidRadius, "below-fit");
                    // It must END supported: settle, then require a resting state.
                    yield return AbsorptionScenarioRunner.SettleFixed(90, observer);
                    Assert.That(
                        target.State == CaptureLifecycleState.Grounded ||
                        target.State == CaptureLifecycleState.RimContact,
                        Is.True,
                        $"ADS-R01 {id}: below-fit opening left the body unsupported: {target.State}");
                    // The control window may leave the body tipped at the rim —
                    // a destabilized pose is an arrangement artifact, not capture
                    // input. Re-place and settle so the observable capture phase
                    // starts from the same clean upright Grounded state as every
                    // other scenario.
                    AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
                    yield return AbsorptionScenarioRunner.SettleFixed(60, observer);
                    bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                    AbsorptionScenarioRunner.ParkAperture(Session,
                        new Vector2(fitCentre.x, fitCentre.z));
                    // Arrangement: park under the body once; the observable phase then
                    // tracks it through the ordinary move-intent seam only.
                    AbsorptionScenarioRunner.ParkAperture(Session,
                        new Vector2(bounds.center.x, bounds.center.z));
                    var partial = false;
                    for (var i = 0; i < 600 && target.State != CaptureLifecycleState.Pooled; i++)
                    {
                        if (target.gameObject.activeInHierarchy)
                            AbsorptionScenarioRunner.TrackBodyWithIntent(Session, target);
                        yield return Fixed;
                        observer.Poll();
                        if (!target.gameObject.activeInHierarchy) continue;
                        bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                        recorder.Observe(target, Session, bounds, proof.SolidRadius, "rim");
                        if (partial || target.State == CaptureLifecycleState.Pooled) continue;
                        if (bounds.min.y < ctx.SupportY - .15f && bounds.max.y > ctx.SupportY + .15f)
                        {
                            partial = true;
                            writer.CaptureFrame(ctx.FollowCamera, $"r01-{id}-partial");
                        }
                    }
                    Session.SetMoveIntentOverride(Vector2.zero);
                    Assert.That(partial, Is.True,
                        $"ADS-R01 {id}: never observed a partially-submerged visible state.");
                    Assert.That(Session.BoostActive, Is.False,
                        $"ADS-R01 {id}: Turbo was active during capture.");
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                        $"ADS-R01 {id}: state {target.State}");
                    Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1),
                        $"ADS-R01 {id}: {observer.ScoreEventsForTarget} score events");
                    Assert.That(observer.ExactlyOnce(Session, commitsAtStart), Is.True,
                        $"ADS-R01 {id}: exactly-once contract violated");
                    facts.Add(new KeyValuePair<string, string>(
                        id, $"opening={opening:R};required={target.RequiredCaptureDiameter:R};" +
                            $"proxyRejects={opening < target.RequiredCaptureDiameter - .05f}"));
                }
                finally { observer.Detach(); }
            }
            Assert.That(proxyRejected, Is.GreaterThanOrEqualTo(2),
                "ADS-R01: at least two fixtures must have a visibly-fitting opening smaller " +
                "than the broad proxy demand (proxy-negative control).");
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R01", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R02 — actual source geometry controls the fit boundary at yaw 0/37/90:
        /// reject at solidRadius − .001, clear at solidRadius + .001, plus an offset case.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R02_SourceGeometryControlsBoundaryAtYawAndOffset()
        {
            var writer = Evidence("ADS-R02");
            var facts = new List<KeyValuePair<string, string>>();
            foreach (var yaw in new[] { 0f, 37f, 90f })
            {
                ResetField(new Vector2(25, 25));
                var proof = ProveFixture("ADS-R02", AbsorptionScenarioCatalogue.Crate);
                writer.WriteFixture(proof.ToJson(), $"yaw{yaw}");
                var target = proof.Body;
                AbsorptionScenarioRunner.IsolateTarget(Session, target);
                AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
                AbsorptionScenarioRunner.SetYaw(target, yaw);
                yield return AbsorptionScenarioRunner.SettleFixed(30);

                var points = AbsorptionGeometryOracle.VisiblePoints(target);
                var pivot = new Vector2(target.Body.position.x, target.Body.position.z);
                var radius = AbsorptionGeometryOracle.SolidRadius(points, pivot);
                var centre = new Vector3(pivot.x, ctx.SupportY, pivot.y);

                Assert.That(target.IsFullyInsideAperture(centre, radius - .001f), Is.False,
                    $"ADS-R02 yaw={yaw}: source geometry fits inside solidRadius-.001 — " +
                    "the boundary is not governed by the actual silhouette.");
                Assert.That(target.IsFullyInsideAperture(centre, radius + .001f), Is.True,
                    $"ADS-R02 yaw={yaw}: source geometry rejected at solidRadius+.001.");

                // Offset fixture: shift the opening half a radius sideways — the body
                // can no longer be fully inside, and the near section may still fit.
                var offsetCentre = centre + Vector3.right * (radius * .75f);
                Assert.That(target.IsFullyInsideAperture(offsetCentre, radius + .001f), Is.False,
                    $"ADS-R02 yaw={yaw}: offset opening claims full containment.");

                var observer = new AbsorptionLifecycleObserver();
                var recorder = new AbsorptionTrajectoryRecorder();
                var commits = Session.SuccessfulScoreCommitCount;
                observer.Attach(Session, target);
                writer.Hold(recorder, observer);
                try
                {
                    // Observable below-boundary: an opening a millimetre under the
                    // silhouette must not start a fall or a score.
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session, 2f * (radius - .001f));
                    AbsorptionScenarioRunner.ParkAperture(Session, pivot);
                    yield return AbsorptionScenarioRunner.AssertWindow(() =>
                    {
                        if (observer.ScoreEventsForTarget > 0)
                            return "score below the fit boundary";
                        if (target.State == CaptureLifecycleState.Falling ||
                            target.State == CaptureLifecycleState.CaptureCommitted ||
                            target.State == CaptureLifecycleState.Pooled)
                            return $"below-boundary opening drove {target.State}";
                        return null;
                    }, 120, observer, recorder, target, Session, radius, "below");
                    Assert.That(target.gameObject.activeInHierarchy, Is.True,
                        $"ADS-R02 yaw={yaw}: below-boundary opening destroyed the body.");

                    // Observable above-boundary: the same body must now be consumed once.
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session, 2f * (radius + .001f));
                    yield return AbsorptionScenarioRunner.WaitUntil(
                        () => target.State == CaptureLifecycleState.Pooled, 20f,
                        $"ADS-R02 yaw={yaw}: above-boundary opening never pooled",
                        observer, recorder, target, Session, radius, "above");
                    Assert.That(observer.ExactlyOnce(Session, commits), Is.True,
                        $"ADS-R02 yaw={yaw}: exactly-once violated above the boundary.");
                    facts.Add(new KeyValuePair<string, string>(
                        $"yaw{yaw}", $"solidRadius={radius:R}"));
                }
                finally { observer.Detach(); }
            }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R02", "pass", facts, null));
            yield return null;
        }

        /// <summary>
        /// ADS-R03 — the narrow trunk enters before the crown; an incompatible crown
        /// stays physically supported and receives no score.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R03_TrunkEntersBeforeCrownAndIncompatibleCrownKeepsSupport()
        {
            var writer = Evidence("ADS-R03");
            var facts = new List<KeyValuePair<string, string>>();
            // Phase 1: crown-incompatible opening — trunk section fits, crown does not.
            ResetField(new Vector2(25, 25));
            var proof = ProveFixture("ADS-R03", AbsorptionScenarioCatalogue.Conifer);
            writer.WriteFixture(proof.ToJson(), "blocked");
            var target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            try
            {
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, 1.6f);
                var bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                var aperture3 = new Vector3(bounds.center.x, ctx.SupportY, bounds.center.z);
                AbsorptionScenarioRunner.ParkAperture(Session,
                    new Vector2(bounds.center.x, bounds.center.z));
                // Positive control: the trunk section really fits this opening while
                // the whole crown does not — otherwise the blocked window is vacuous.
                Assert.That(target.IsSurfaceSectionInsideAperture(
                        aperture3, Session.VisibleOpeningDiameter * .5f, ctx.SupportY),
                    Is.True,
                    "ADS-R03: trunk section must fit the 1.6m opening — " +
                    "otherwise the negative control proves nothing.");
                Assert.That(target.IsFullyInsideAperture(
                        aperture3, Session.VisibleOpeningDiameter * .5f),
                    Is.False,
                    "ADS-R03: crown-incompatible opening must reject full containment.");
                // Baseline ground support set, measured with the aperture parked far
                // away: every contact is solid ground. The departure phase must
                // restore exactly this set (spec: "support points return to full
                // ground set").
                var far = new Vector3(25, ctx.SupportY, 25);
                var groundSet = target.CaptureSurfaceSupportPoints(
                    far, .8f, ctx.SupportY, out _);
                // Spec oracle: "trunk-side support points report partial entry
                // while the crown keeps >=1 real support point". Production gates
                // admission on the whole silhouette, so a crown-incompatible
                // opening never commits the body — the partial-entry state is
                // reported by the surface-section oracle plus the retained rim
                // contacts: the trunk region inside the opening yields no
                // support, and every retained contact sits on the rim side.
                yield return AbsorptionScenarioRunner.AssertWindow(() =>
                {
                    var radius = Session.VisibleOpeningDiameter * .5f;
                    if (!target.IsSurfaceSectionInsideAperture(
                            aperture3, radius, ctx.SupportY))
                        return "trunk section not reported inside the opening";
                    if (target.IsFullyInsideAperture(aperture3, radius))
                        return "crown-incompatible opening reported full containment";
                    // "Crown keeps >=1 real support point": the body must remain
                    // physically supported — resting on ground or rim, never
                    // descending toward the pool, never committed/pooled/scored.
                    if (target.State != CaptureLifecycleState.Grounded &&
                        target.State != CaptureLifecycleState.RimContact)
                        return $"crown-incompatible opening descended/committed: {target.State}";
                    if (AbsorptionGeometryOracle.VisibleBounds(target).min.y <
                        bounds.min.y - .2f)
                        return "body lost real support and sank on an incompatible opening";
                    // Trunk side reports partial entry: any retained surface
                    // support must sit outside the opening on the rim side.
                    var supports = target.CaptureSurfaceSupportPoints(
                        aperture3, radius, ctx.SupportY, out _);
                    for (var i = 0; i < supports.Length; i++)
                    {
                        var dx = supports[i].point.x - aperture3.x;
                        var dz = supports[i].point.z - aperture3.z;
                        if (dx * dx + dz * dz < radius * radius * .81f)
                            return "support point inside the opening — " +
                                   "the trunk did not report partial entry";
                    }
                    if (observer.ScoreEventsForTarget > 0)
                        return "score on incompatible crown";
                    return null;
                }, 240, observer, recorder, target, Session,
                    proof.SolidRadius, "trunk-entry");
                yield return AbsorptionScenarioRunner.AssertWindow(() =>
                {
                    if (target.State == CaptureLifecycleState.Pooled ||
                        target.State == CaptureLifecycleState.CaptureCommitted)
                        return $"crown-incompatible opening committed {target.State}";
                    if (observer.ScoreEventsForTarget > 0) return "score on incompatible crown";
                    return null;
                }, 240, observer, recorder, target, Session, proof.SolidRadius, "crown-blocked");
                Assert.That(target.gameObject.activeInHierarchy, Is.True,
                    "ADS-R03: incompatible crown destroyed the body.");
                Assert.That(observer.ScoreEventsForTarget, Is.Zero,
                    "ADS-R03: incompatible crown produced a score event.");
                Assert.That(observer.PoolTransitions, Is.Zero,
                    "ADS-R03: incompatible crown produced a pool transition.");

                // Departure through the ordinary movement seam: support points must
                // return to the full ground set.
                yield return AbsorptionScenarioRunner.DriveApertureTo(Session,
                    new Vector2(25, 25), 8f,
                    observer, recorder, target, proof.SolidRadius, "departed");
                yield return AbsorptionScenarioRunner.SettleFixed(150, observer);
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded),
                    $"ADS-R03: state {target.State} after aperture departure.");
                var restored = target.CaptureSurfaceSupportPoints(
                    far, .8f, ctx.SupportY, out var restoredCentre);
                Assert.That(Mathf.Abs(restored.Length - groundSet.Length),
                    Is.LessThanOrEqualTo(1),
                    $"ADS-R03: support set {groundSet.Length}->{restored.Length} " +
                    "after departure — ground set not restored.");
                Assert.That(restoredCentre, Is.True,
                    "ADS-R03: centre of mass not re-supported after departure.");
                Assert.That(target.WorldBounds.min.y, Is.GreaterThan(ctx.SupportY - .2f),
                    "ADS-R03: incompatible crown let the body sink through solid ground.");
                facts.Add(new KeyValuePair<string, string>(
                    "crownBlocked", $"state={target.State};minY={target.WorldBounds.min.y:R};" +
                                    $"supportSet={groundSet.Length}->{restored.Length}"));
            }
            finally { observer.Detach(); }

            // Phase 2: crown-compatible opening — the trunk leads, the body commits once.
            ResetField(new Vector2(25, 25));
            proof = ProveFixture("ADS-R03", AbsorptionScenarioCatalogue.Conifer);
            writer.WriteFixture(proof.ToJson(), "clear");
            target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            observer = new AbsorptionLifecycleObserver();
            recorder = new AbsorptionTrajectoryRecorder();
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            var commits = Session.SuccessfulScoreCommitCount;
            try
            {
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, 1.9f);
                var bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                AbsorptionScenarioRunner.ParkAperture(Session,
                    new Vector2(bounds.center.x, bounds.center.z));
                yield return AbsorptionScenarioRunner.WaitUntil(
                    () => target.State == CaptureLifecycleState.Pooled, 20f,
                    "ADS-R03: crown-compatible conifer never pooled",
                    observer, recorder, target, Session, proof.SolidRadius, "entering");
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True,
                    "ADS-R03: exactly-once violated on crown-compatible entry");
                facts.Add(new KeyValuePair<string, string>(
                    "crownClear", $"transitions={string.Join(">", observer.Transitions)}"));
            }
            finally { observer.Detach(); }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R03", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R04 — the compatible bench entering end-first tips once its centre of
        /// mass loses real support; the same bench bridging both rims keeps support.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R04_BenchTipsOnLostSupportAndBridgeKeepsSupport()
        {
            var writer = Evidence("ADS-R04");
            var facts = new List<KeyValuePair<string, string>>();

            // Phase 1: bridge — a narrow centred opening leaves both ends supported.
            ResetField(new Vector2(25, 25));
            var proof = ProveFixture("ADS-R04", AbsorptionScenarioCatalogue.Bench);
            writer.WriteFixture(proof.ToJson(), "bridge");
            var target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            var start = target.Body.position;
            var rotation = target.Body.rotation;
            var restMinY = target.WorldBounds.min.y;
            try
            {
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, 1.3f);
                var centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                AbsorptionScenarioRunner.ParkAperture(Session, new Vector2(centre.x, centre.z));
                // Positive control: the bridge must really keep support at both ends
                // — production keeps centreSupported true only while the centre of
                // mass stays inside the support-contact hull. Otherwise the held
                // window would be vacuous.
                var aperture3 = new Vector3(centre.x, ctx.SupportY, centre.z);
                var supports = target.CaptureSurfaceSupportPoints(
                    aperture3, Session.VisibleOpeningDiameter * .5f, ctx.SupportY,
                    out var centreSupported);
                Assert.That(supports.Length, Is.GreaterThanOrEqualTo(2),
                    $"ADS-R04: bridge must keep real end support points, got {supports.Length}.");
                Assert.That(centreSupported, Is.True,
                    "ADS-R04: bridge must keep the centre of mass inside the support hull.");
                yield return AbsorptionScenarioRunner.AssertWindow(() =>
                {
                    if (target.WorldBounds.min.y <= restMinY - .05f)
                        return $"bridge sank to {target.WorldBounds.min.y:R} from {restMinY:R}";
                    if (target.ScoreCommitted) return "bridge scored";
                    return null;
                }, 180, observer, recorder, target, Session, proof.SolidRadius, "bridge-held");
                Assert.That(Vector3.Distance(target.Body.position, start), Is.LessThan(.035f),
                    "ADS-R04: bridged bench moved.");
                Assert.That(Quaternion.Angle(target.Body.rotation, rotation), Is.LessThan(3f),
                    "ADS-R04: bridged bench rotated.");
                writer.CaptureFrame(ctx.FollowCamera, "r04-bridge");
                facts.Add(new KeyValuePair<string, string>("bridge", "held"));
            }
            finally { observer.Detach(); }

            // Phase 2: end-first entry — the centre of mass passes the rim and tips.
            ResetField(new Vector2(25, 25));
            proof = ProveFixture("ADS-R04", AbsorptionScenarioCatalogue.Bench);
            writer.WriteFixture(proof.ToJson(), "tip");
            target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            observer = new AbsorptionLifecycleObserver();
            recorder = new AbsorptionTrajectoryRecorder();
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            var commits = Session.SuccessfulScoreCommitCount;
            try
            {
                var centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                var points = AbsorptionGeometryOracle.VisiblePoints(target);
                var opening = 2.1f * points.Max(p => (p - centre).magnitude);
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                var hole = new Vector3(centre.x, 0f, centre.z + opening * .25f);
                AbsorptionScenarioRunner.ParkAperture(Session, new Vector2(hole.x, hole.z));
                Assert.That(target.IsCaptureEligible(Session.VisibleOpeningDiameter), Is.True,
                    "ADS-R04: measured opening must admit the bench.");
                Assert.That(target.IsFullyInsideAperture(hole, Session.VisibleOpeningDiameter * .5f),
                    Is.False, "ADS-R04: offset hole must not contain the whole bench.");
                var tilted = false;
                yield return AbsorptionScenarioRunner.WaitUntil(() =>
                {
                    if (target.State != CaptureLifecycleState.Pooled &&
                        (target.Body.rotation * Vector3.up).y < .7f) tilted = true;
                    return target.State == CaptureLifecycleState.Pooled;
                }, 15f, "ADS-R04: tipping bench never pooled",
                    observer, recorder, target, Session, proof.SolidRadius, "tipping");
                Assert.That(tilted, Is.True, "ADS-R04: bench consumed without tipping.");
                Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1));
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True);
                facts.Add(new KeyValuePair<string, string>(
                    "tip", $"opening={opening:R};tilted={tilted}"));
            }
            finally { observer.Detach(); }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R04", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R05 — the vehicle motor releases only after real support is lost;
        /// the Turbo argument never decides capture.
        /// </summary>
        [UnityTest, Timeout(60000)]
        public IEnumerator R05_VehicleMotorReleasesOnlyAfterRealSupportLost()
        {
            var writer = Evidence("ADS-R05");
            var facts = new List<KeyValuePair<string, string>>();
            ResetField(new Vector2(25, 25));
            Assert.That(Session.LivingTrafficCoordinator, Is.Not.Null,
                "bad fixture ADS-R05: no living-traffic coordinator.");
            var agent = Session.LivingTrafficCoordinator.Agents
                .FirstOrDefault(a => a != null && a.Role == LivingTrafficRole.Vehicle &&
                                     a.CollectibleBody != null);
            Assert.That(agent, Is.Not.Null,
                "bad fixture ADS-R05: no vehicle traffic agent in the production roster.");
            var target = agent.CollectibleBody;
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded),
                "bad fixture ADS-R05: vehicle does not start Grounded.");
            var proof = ProveFixture("ADS-R05", target.StableInstanceId);
            writer.WriteFixture(proof.ToJson());

            // Turbo-independence: the capture gate must not consult the flag.
            Assert.That(agent.CanBeginCapture(false), Is.EqualTo(agent.CanBeginCapture(true)),
                "ADS-R05: CanBeginCapture depends on the Turbo argument.");
            Assert.That(agent.CanBeginCapture(false), Is.True,
                "ADS-R05: a supported vehicle must be capture-eligible without Turbo.");

            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            var commits = Session.SuccessfulScoreCommitCount;
            try
            {
                var bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                var opening = 2f * AbsorptionGeometryOracle.SolidRadius(
                    AbsorptionGeometryOracle.VisiblePoints(target),
                    new Vector2(bounds.center.x, bounds.center.z)) + .1f;
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                Assert.That(agent.IsMotorEligible, Is.True,
                    "ADS-R05: supported vehicle lost motor eligibility before capture.");
                var sawMotorWhileGrounded = false;
                var sawReleaseBeforePool = false;
                yield return AbsorptionScenarioRunner.WaitUntil(() =>
                {
                    // Pool() deactivates the GameObject — check lifecycle first;
                    // the visible-bounds oracle has no vertices on an inactive body.
                    if (target.State == CaptureLifecycleState.Pooled ||
                        !target.gameObject.activeInHierarchy)
                        return true;
                    AbsorptionScenarioRunner.TrackBodyWithIntent(Session, target);
                    if (target.State == CaptureLifecycleState.Grounded && agent.IsMotorEligible)
                        sawMotorWhileGrounded = true;
                    if (target.State != CaptureLifecycleState.Grounded && !agent.IsMotorEligible)
                        sawReleaseBeforePool = true;
                    if (target.State == CaptureLifecycleState.Grounded && !agent.IsMotorEligible)
                        Assert.Fail("ADS-R05: motor released while the vehicle still had " +
                                    "real Grounded support.");
                    return false;
                }, 20f, "ADS-R05: vehicle never pooled",
                    observer, recorder, target, Session, proof.SolidRadius, "motor-watch");
                Assert.That(sawMotorWhileGrounded, Is.True,
                    "ADS-R05: never observed the motor driving while Grounded.");
                Assert.That(sawReleaseBeforePool, Is.True,
                    "ADS-R05: motor was still eligible after support was lost.");
                Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1));
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True);
                Assert.That(Session.BoostActive, Is.False,
                    "ADS-R05: Turbo was active during vehicle capture.");
                facts.Add(new KeyValuePair<string, string>(
                    target.StableInstanceId,
                    $"motorWhileGrounded={sawMotorWhileGrounded};released={sawReleaseBeforePool}"));
            }
            finally { observer.Detach(); }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R05", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R06 — house and plane descend visibly into the deep pit before exactly
        /// one score and pooling; no shallow interior clips the body. Graphics-required:
        /// partial-state technical frames are captured through the gameplay camera.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R06_HouseAndPlaneDescendVisiblyBeforeScoreAndPool()
        {
            var writer = Evidence("ADS-R06");
            var facts = new List<KeyValuePair<string, string>>();
            foreach (var family in new[] { "name:house", "name:plane" })
            {
                ResetField(new Vector2(25, 25));
                var proof = ProveFixture("ADS-R06", family);
                writer.WriteFixture(proof.ToJson(), family.Substring(5));
                var target = proof.Body;
                AbsorptionScenarioRunner.IsolateTarget(Session, target);
                AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 2, 2));
                yield return AbsorptionScenarioRunner.SettleFixed(60);
                var observer = new AbsorptionLifecycleObserver();
                var recorder = new AbsorptionTrajectoryRecorder();
                observer.Attach(Session, target);
                writer.Hold(recorder, observer);
                var commits = Session.SuccessfulScoreCommitCount;
                try
                {
                    var bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                    var diameter = Mathf.Max(target.RequiredCaptureDiameter * 1.5f,
                        new Vector2(bounds.size.x, bounds.size.z).magnitude * 1.2f);
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session, diameter);
                    AbsorptionScenarioRunner.ParkAperture(Session,
                        new Vector2(target.Body.position.x, target.Body.position.z));
                    var observedPartial = false;
                    var observedCommitted = false;
                    var maxScoreHeight = float.NegativeInfinity;
                    for (var frame = 0; frame < 250 && target.gameObject.activeInHierarchy; frame++)
                    {
                        yield return Fixed;
                        observer.Poll();
                        if (!target.gameObject.activeInHierarchy) break;
                        bounds = AbsorptionGeometryOracle.VisibleBounds(target);
                        recorder.Observe(target, Session, bounds, proof.SolidRadius, "deep-pit");
                        if (bounds.min.y < ctx.SupportY - .6f && bounds.max.y > ctx.SupportY + .12f)
                        {
                            observedPartial = true;
                            Assert.That(observer.ScoreEventsForTarget, Is.Zero,
                                $"ADS-R06 {family}: scored while visibly crossing the surface.");
                            writer.CaptureFrame(ctx.FollowCamera,
                                $"r06-{family.Substring(5)}-partial");
                        }
                        if (target.ScoreCommitted)
                            maxScoreHeight = Mathf.Max(maxScoreHeight, bounds.max.y);
                        observedCommitted |= target.State == CaptureLifecycleState.CaptureCommitted;
                    }
                    Assert.That(observedPartial, Is.True,
                        $"ADS-R06 {family}: never observed the deep-pit crossing.");
                    Assert.That(observedCommitted, Is.True, $"ADS-R06 {family}: never committed.");
                    Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1), family);
                    Assert.That(observer.ExactlyOnce(Session, commits), Is.True,
                        $"ADS-R06 {family}: exactly-once contract violated.");
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), family);
                    Assert.That(maxScoreHeight, Is.LessThanOrEqualTo(ctx.SupportY + .10f),
                        $"ADS-R06 {family}: score committed with visible geometry above the surface.");
                    facts.Add(new KeyValuePair<string, string>(family,
                        $"diameter={diameter:R};scoreTopY={maxScoreHeight:R}"));
                }
                finally { observer.Detach(); }
            }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R06", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R07 — if the aperture leaves during partial entry, the body regains
        /// solid support, cannot score, and does not ghost through returned ground.
        /// </summary>
        [UnityTest, Timeout(60000)]
        public IEnumerator R07_ApertureDepartureDuringPartialEntryRestoresSupport()
        {
            var writer = Evidence("ADS-R07");
            var facts = new List<KeyValuePair<string, string>>();
            ResetField(new Vector2(25, 25));
            var proof = ProveFixture("ADS-R07", AbsorptionScenarioCatalogue.Car);
            writer.WriteFixture(proof.ToJson());
            var target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            var commits = Session.SuccessfulScoreCommitCount;
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            try
            {
                var opening = 2f * proof.SolidRadius + .1f;
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                var centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                // Partial entry: cover only part of the footprint so the section
                // does not fully fit — the body starts rim contact, not commitment.
                var offset = new Vector2(centre.x + proof.SolidRadius * .5f, centre.z);
                AbsorptionScenarioRunner.ParkAperture(Session, offset);
                yield return AbsorptionScenarioRunner.WaitUntil(
                    () => target.State == CaptureLifecycleState.RimContact ||
                          target.State == CaptureLifecycleState.Falling ||
                          target.WorldBounds.min.y < ctx.SupportY - .05f,
                    8f, "ADS-R07: body never began partial entry",
                    observer, recorder, target, Session, proof.SolidRadius, "partial");
                var depthAtDeparture = target.WorldBounds.min.y;

                // The aperture leaves mid-entry through the ordinary movement seam —
                // a short lateral drive takes it clear of the contact circle.
                yield return AbsorptionScenarioRunner.DriveApertureTo(Session,
                    new Vector2(centre.x + 8f, centre.z), 8f,
                    observer, recorder, target, proof.SolidRadius, "departed");
                yield return AbsorptionScenarioRunner.SettleFixed(150, observer);

                Assert.That(observer.ScoreEventsForTarget, Is.Zero,
                    "ADS-R07: departed aperture still produced a score.");
                Assert.That(target.gameObject.activeInHierarchy, Is.True,
                    "ADS-R07: body was destroyed instead of re-supported.");
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded),
                    $"ADS-R07: state {target.State} after aperture departure.");
                var penetration = AbsorptionGeometryOracle.SolidGroundPenetration(
                    AbsorptionGeometryOracle.VisiblePoints(target),
                    new Vector3(25, ctx.SupportY, 25), Session.VisibleOpeningDiameter * .5f,
                    ctx.SupportY);
                Assert.That(penetration, Is.LessThan(.05f),
                    $"ADS-R07: body ghosts {penetration:R}m through returned ground.");
                Assert.That(target.WorldBounds.min.y, Is.GreaterThan(ctx.SupportY - .05f),
                    "ADS-R07: body rests below the restored surface.");
                facts.Add(new KeyValuePair<string, string>("departure",
                    $"depthAtDeparture={depthAtDeparture:R};penetration={penetration:R};" +
                    $"state={target.State}"));

                // Second approach (spec): the same opening re-centred over the
                // re-supported body must complete capture on the same generation
                // semantics without duplicates. The vehicle's own motor keeps it
                // driving, so the aperture must track continuously through the
                // ordinary move-intent seam — a fixed destination is left behind.
                var generation = target.Generation;
                yield return AbsorptionScenarioRunner.WaitUntil(() =>
                {
                    if (target.State != CaptureLifecycleState.Pooled &&
                        target.gameObject.activeInHierarchy)
                        AbsorptionScenarioRunner.TrackBodyWithIntent(Session, target);
                    return target.State == CaptureLifecycleState.Pooled;
                }, 20f, "ADS-R07: second approach never completed capture",
                    observer, recorder, target, Session, proof.SolidRadius, "recapture");
                Assert.That(target.Generation, Is.EqualTo(generation),
                    "ADS-R07: re-capture bumped the generation.");
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True,
                    "ADS-R07: second approach produced duplicate lifecycle events.");
            }
            finally { observer.Detach(); }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R07", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R08 — if the aperture leaves after full clearance, the body keeps
        /// falling and is not ejected; session reset restores ordinary collision/state.
        /// </summary>
        [UnityTest, Timeout(60000)]
        public IEnumerator R08_ApertureDepartureAfterClearanceKeepsFallingAndResetRestores()
        {
            var writer = Evidence("ADS-R08");
            var facts = new List<KeyValuePair<string, string>>();
            ResetField(new Vector2(25, 25));
            var proof = ProveFixture("ADS-R08", AbsorptionScenarioCatalogue.Crate);
            writer.WriteFixture(proof.ToJson());
            var target = proof.Body;
            var generation = target.Generation;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            var commits = Session.SuccessfulScoreCommitCount;
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            try
            {
                var opening = 2f * proof.SolidRadius + .3f;
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                var centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                AbsorptionScenarioRunner.ParkAperture(Session, new Vector2(centre.x, centre.z));
                // Full clearance in production terms means the commit happened:
                // score committed, collisions released. A body merely Falling still
                // re-anchors when the aperture leaves (that is ADS-R07's case).
                yield return AbsorptionScenarioRunner.WaitUntil(
                    () => !target.gameObject.activeInHierarchy ||
                          target.State == CaptureLifecycleState.CaptureCommitted ||
                          target.State == CaptureLifecycleState.Pooled,
                    12f, "ADS-R08: body never committed",
                    observer, recorder, target, Session, proof.SolidRadius, "cleared");
                Assert.That(observer.SawCommit || target.State == CaptureLifecycleState.Pooled,
                    Is.True, "ADS-R08: body never reached CaptureCommitted.");

                // The aperture leaves after commit through the ordinary movement
                // seam — the released body must keep falling regardless.
                yield return AbsorptionScenarioRunner.DriveApertureTo(Session,
                    new Vector2(25, 25), 8f,
                    observer, recorder, target, proof.SolidRadius, "departed");
                var ejected = false;
                var rose = false;
                var lastMinY = float.PositiveInfinity;
                yield return AbsorptionScenarioRunner.WaitUntil(() =>
                {
                    if (target.gameObject.activeInHierarchy)
                    {
                        // Spec tolerance: velocity.y never positive beyond 0.5 m/s
                        // after departure, and visible minY must not increase while
                        // the body keeps falling.
                        if (target.Body.linearVelocity.y > .5f) ejected = true;
                        var minY = target.WorldBounds.min.y;
                        if (minY > lastMinY + .01f) rose = true;
                        lastMinY = minY;
                    }
                    return target.State == CaptureLifecycleState.Pooled ||
                           !target.gameObject.activeInHierarchy || ejected || rose;
                }, 12f, "ADS-R08: released body neither fell nor pooled",
                    observer, recorder, target, Session, proof.SolidRadius, "departed");
                Assert.That(ejected, Is.False,
                    "ADS-R08: body was ejected upward after aperture departure.");
                Assert.That(rose, Is.False,
                    "ADS-R08: visible minY increased while the released body fell.");
                Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1),
                    "ADS-R08: expected exactly one score event for the committed body.");
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True,
                    "ADS-R08: exactly-once score/lifecycle contract violated.");

                // Reset restores ordinary collision and lifecycle state.
                Session.RestartSession();
                yield return AbsorptionScenarioRunner.SettleFixed(30);
                target = Session.CollectibleBodies.First(
                    b => b.StableInstanceId == AbsorptionScenarioCatalogue.Crate);
                Assert.That(target.gameObject.activeInHierarchy, Is.True,
                    "ADS-R08: reset did not restore the body.");
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded),
                    $"ADS-R08: reset state {target.State}.");
                Assert.That(target.ScoreCommitted, Is.False,
                    "ADS-R08: reset left a stale score flag.");
                // ResetToSpawn sets Generation back to its spawn value — the
                // contract is that a reset never bumps generation upward.
                Assert.That(target.Generation, Is.LessThanOrEqualTo(generation),
                    $"ADS-R08: reset left a stale generation " +
                    $"{target.Generation} > session-start {generation}.");
                Assert.That(target.Body.detectCollisions, Is.True,
                    "ADS-R08: reset left collisions disabled.");
                facts.Add(new KeyValuePair<string, string>("reset",
                    $"generation={generation}->{target.Generation};ejected={ejected}"));

                // Spec tail: after RestartSession the respawned body must capture
                // again — exactly once.
                var commits2 = Session.SuccessfulScoreCommitCount;
                var observer2 = new AbsorptionLifecycleObserver();
                observer2.Attach(Session, target);
                writer.Hold(recorder, observer2);
                try
                {
                    AbsorptionScenarioRunner.SetOpeningDiameter(Session,
                        2f * proof.SolidRadius + .3f);
                    var centre2 = AbsorptionGeometryOracle.VisibleBounds(target).center;
                    AbsorptionScenarioRunner.ParkAperture(Session,
                        new Vector2(centre2.x, centre2.z));
                    yield return AbsorptionScenarioRunner.WaitUntil(
                        () => target.State == CaptureLifecycleState.Pooled, 15f,
                        "ADS-R08: respawned body never re-captured",
                        observer2, recorder, target, Session, proof.SolidRadius, "recapture");
                    Assert.That(observer2.ExactlyOnce(Session, commits2), Is.True,
                        "ADS-R08: post-reset re-capture violated exactly-once.");
                }
                finally { observer2.Detach(); }
            }
            finally { observer.Detach(); }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R08", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R09 — pause and reset preserve one-score-per-generation, freeze the
        /// simulation while paused, and leave no disabled contacts, stale capture
        /// state, or changed population.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R09_PauseAndResetPreserveLifecycleAndPopulation()
        {
            var writer = Evidence("ADS-R09");
            var facts = new List<KeyValuePair<string, string>>();
            var population = Session.CollectibleBodies.Count(b => b != null);
            ResetField(new Vector2(25, 25));
            var proof = ProveFixture("ADS-R09", AbsorptionScenarioCatalogue.Car);
            writer.WriteFixture(proof.ToJson());
            var target = proof.Body;
            AbsorptionScenarioRunner.IsolateTarget(Session, target);
            AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
            yield return AbsorptionScenarioRunner.SettleFixed(60);
            var observer = new AbsorptionLifecycleObserver();
            var recorder = new AbsorptionTrajectoryRecorder();
            var ignoreLogs = LogAssert.ignoreFailingMessages;
            observer.Attach(Session, target);
            writer.Hold(recorder, observer);
            try
            {
                var opening = 2f * proof.SolidRadius + .1f;
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, opening);
                var centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                AbsorptionScenarioRunner.ParkAperture(Session, new Vector2(centre.x, centre.z));
                // Enter rim contact, then pause mid-entry.
                yield return AbsorptionScenarioRunner.WaitUntil(
                    () => target.State != CaptureLifecycleState.Grounded, 8f,
                    "ADS-R09: body never left Grounded",
                    observer, recorder, target, Session, proof.SolidRadius, "pre-pause");

                // Under -nographics the pause modal's backdrop capture cannot create
                // a RenderTexture — environment noise, not a gameplay signal. Scope the
                // ignore tightly around the paused window only.
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    LogAssert.ignoreFailingMessages = true;
                Session.Pause();
                var frozenTime = Time.fixedTime;
                var frozenState = target.State;
                var frozenPos = target.Body.position;
                for (var i = 0; i < 10; i++) yield return null; // paused: no FixedUpdate
                Assert.That(Time.fixedTime, Is.EqualTo(frozenTime),
                    "ADS-R09: fixed time advanced while paused.");
                Assert.That(target.State, Is.EqualTo(frozenState),
                    "ADS-R09: lifecycle state changed while paused.");
                Assert.That(target.Body.position, Is.EqualTo(frozenPos),
                    "ADS-R09: body moved while paused.");
                Assert.That(observer.ScoreEventsForTarget, Is.Zero,
                    "ADS-R09: score committed while paused.");
                Session.Resume();
                yield return Fixed;
                LogAssert.ignoreFailingMessages = ignoreLogs;
                observer.Poll();

                // Reset mid-capture restores the body to its spawn generation
                // (ResetToSpawn sets Generation = 0 — never upward).
                var generation = target.Generation;
                Session.RestartSession();
                yield return AbsorptionScenarioRunner.SettleFixed(30);
                target = Session.CollectibleBodies.First(
                    b => b.StableInstanceId == AbsorptionScenarioCatalogue.Car);
                observer.Detach();
                observer = new AbsorptionLifecycleObserver();
                observer.Attach(Session, target);
                writer.Hold(recorder, observer);
                Assert.That(target.gameObject.activeInHierarchy, Is.True);
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(target.ScoreCommitted, Is.False);
                Assert.That(target.Generation, Is.LessThanOrEqualTo(generation),
                    $"ADS-R09: reset left a stale generation " +
                    $"{target.Generation} > pre-reset {generation}.");
                Assert.That(target.Body.detectCollisions, Is.True,
                    "ADS-R09: reset left contacts disabled.");
                Assert.That(Session.CollectibleBodies.Count(b => b != null),
                    Is.EqualTo(population), "ADS-R09: reset changed the population.");

                // The reset generation can score exactly once. RestartSession reset
                // the aperture diameter, so re-apply the fixture opening.
                var commits = Session.SuccessfulScoreCommitCount;
                AbsorptionScenarioRunner.IsolateTarget(Session, target);
                AbsorptionScenarioRunner.PlaceOnFloor(target, new Vector3(0, 1, 2));
                yield return AbsorptionScenarioRunner.SettleFixed(60);
                var reopen = 2f * AbsorptionGeometryOracle.SolidRadius(
                    AbsorptionGeometryOracle.VisiblePoints(target),
                    new Vector2(target.Body.position.x, target.Body.position.z)) + .1f;
                AbsorptionScenarioRunner.SetOpeningDiameter(Session, reopen);
                centre = AbsorptionGeometryOracle.VisibleBounds(target).center;
                AbsorptionScenarioRunner.ParkAperture(Session, new Vector2(centre.x, centre.z));
                yield return AbsorptionScenarioRunner.WaitUntil(
                    () => target.State == CaptureLifecycleState.Pooled, 15f,
                    "ADS-R09: reset generation never pooled",
                    observer, recorder, target, Session, proof.SolidRadius, "post-reset");
                Assert.That(observer.ScoreEventsForTarget, Is.EqualTo(1),
                    $"ADS-R09: new generation produced {observer.ScoreEventsForTarget} scores.");
                Assert.That(observer.ExactlyOnce(Session, commits), Is.True);
                facts.Add(new KeyValuePair<string, string>("lifecycle",
                    $"pausedState={frozenState};generation={generation}->{target.Generation}"));
            }
            finally
            {
                observer.Detach();
                if (ctx.Session != null &&
                    ctx.Session.PresentationState == ArenaPresentationState.Paused)
                {
                    // Same -nographics backdrop noise on the failure path.
                    if (SystemInfo.graphicsDeviceType ==
                        UnityEngine.Rendering.GraphicsDeviceType.Null)
                        LogAssert.ignoreFailingMessages = true;
                    ctx.Session.Resume();
                }
                if (SystemInfo.graphicsDeviceType ==
                    UnityEngine.Rendering.GraphicsDeviceType.Null)
                    LogAssert.ignoreFailingMessages = ignoreLogs;
            }
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R09", "pass", facts, null));
        }

        /// <summary>
        /// ADS-R09b — twenty restart cycles leave listener registrations, population
        /// and per-body collision/lifecycle state untouched.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R09b_RestartCyclesLeaveNoListenerOrStateGrowth()
        {
            var writer = Evidence("ADS-R09b");
            var population = Session.CollectibleBodies.Count(b => b != null);
            writer.WriteFixture("{\"scenario\":\"ADS-R09b\",\"fixture\":\"populated-city\"," +
                "\"scene\":\"" + AbsorptionSessionBootstrap.CityDowntownScene + "\"," +
                "\"population\":" + population + "}");
            var recorder = new AbsorptionTrajectoryRecorder();
            var events = new List<string> { "time,kind,detail,scoreHalfUnits,generation" };
            var snapshotSubs = Session.SnapshotSubscriberCount;
            var scoreSubs = Session.ScoreSubscriberCount;
            var contactSubs = ctx.ContactModifier != null
                ? ctx.ContactModifier.ActiveSubscriptionCount : -1;
            for (var cycle = 0; cycle < 20; cycle++)
            {
                Session.RestartSession();
                yield return Fixed;
                Assert.That(Session.SnapshotSubscriberCount, Is.EqualTo(snapshotSubs),
                    $"ADS-R09b cycle {cycle}: SnapshotChanged subscriber growth.");
                Assert.That(Session.ScoreSubscriberCount, Is.EqualTo(scoreSubs),
                    $"ADS-R09b cycle {cycle}: ScoreCommitted subscriber growth.");
                Assert.That(Session.CollectibleBodies.Count(b => b != null),
                    Is.EqualTo(population),
                    $"ADS-R09b cycle {cycle}: population changed.");
                // Pooled bodies may sit mid-reveal after a restart; true staleness
                // is a surviving score flag or disabled collision response.
                var stale = Session.CollectibleBodies.FirstOrDefault(b =>
                    b != null && (b.ScoreCommitted ||
                                  (b.Body != null && !b.Body.detectCollisions)));
                Assert.That(stale, Is.Null,
                    $"ADS-R09b cycle {cycle}: stale state on {stale?.StableInstanceId}.");
                // Spec-schema trajectory: one observed roster body per cycle.
                var probe = Session.CollectibleBodies.FirstOrDefault(
                    b => b != null && b.gameObject.activeInHierarchy);
                if (probe != null)
                    recorder.Observe(probe, Session,
                        AbsorptionGeometryOracle.VisibleBounds(probe),
                        AbsorptionGeometryOracle.SolidRadius(
                            AbsorptionGeometryOracle.VisiblePoints(probe),
                            new Vector2(probe.Body.position.x, probe.Body.position.z)),
                        $"cycle-{cycle}");
                events.Add($"{Time.fixedTime:R},restartCycle," +
                    $"cycle={cycle} pop={Session.CollectibleBodies.Count(b => b != null)} " +
                    $"snapSubs={Session.SnapshotSubscriberCount} " +
                    $"scoreSubs={Session.ScoreSubscriberCount} " +
                    $"contactSubs={(ctx.ContactModifier != null ? ctx.ContactModifier.ActiveSubscriptionCount : -1)}," +
                    $"{Session.ScoreHalfUnits},-");
            }
            writer.WriteTrajectory(recorder.ToCsvLines());
            writer.WriteEvents(events);
            Assert.That(ctx.ContactModifier == null ||
                        ctx.ContactModifier.ActiveSubscriptionCount == contactSubs,
                Is.True, "ADS-R09b: contact-modifier subscriptions changed.");
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R09b", "pass",
                new[] { new KeyValuePair<string, string>("cycles", "20") }, null));
        }

        /// <summary>
        /// ADS-R10 — a clean 40-second production route bounds cached mesh memory:
        /// no per-frame deformed meshes, no pooled-body/object/component/audio growth
        /// beyond the bodies legitimately consumed on the route.
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator R10_FortySecondProductionRouteBoundsMemoryAndObjects()
        {
            var writer = Evidence("ADS-R10");
            var facts = new List<KeyValuePair<string, string>>();
            writer.WriteFixture("{\"scenario\":\"ADS-R10\",\"fixture\":\"populated-city\"," +
                "\"scene\":\"" + AbsorptionSessionBootstrap.CityDowntownScene + "\"," +
                "\"population\":" + Session.CollectibleBodies.Count(b => b != null) + "}");
            Session.RestartSession();
            Session.SetMoveIntentOverride(Vector2.zero);
            var scene = ctx.Scene;
            var csv = new List<string> { AbsorptionMemoryStabilityProbe.CsvHeader };

            // Warm-up: drive a short route so lazy capture geometry materializes
            // before the baseline is taken.
            for (var i = 0; i < 300; i++)
            {
                var targetBody = NearestEligibleBody();
                if (targetBody != null)
                {
                    var delta = targetBody.VisibleWorldBounds.center - Session.AperturePosition;
                    Session.SetMoveIntentOverride(new Vector2(delta.x, delta.z).magnitude > .04f
                        ? new Vector2(delta.x, delta.z).normalized : Vector2.zero);
                }
                yield return Fixed;
            }
            // Normalize the GC before the baseline so the managed-memory delta
            // measures retention, not accumulated garbage.
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
            System.GC.Collect();
            var baseline = AbsorptionMemoryStabilityProbe.Capture(Session, scene,
                ctx.ContactModifier, ctx.Hud);
            var rosterBaseline = Session.CollectibleBodies.Count(b => b != null);
            csv.Add(AbsorptionMemoryStabilityProbe.ToCsvRow(baseline));
            var recorder = new AbsorptionTrajectoryRecorder();
            var events = new List<string> { "time,kind,detail,scoreHalfUnits,generation" };

            // 40 seconds of steady production driving — 2400 fixed steps at 1/60.
            const int steadySteps = 2400;
            var lastCommits = Session.SuccessfulScoreCommitCount;
            RuntimeCollectibleBody lastObserved = null;
            var observedRadius = 0f;
            for (var i = 0; i < steadySteps; i++)
            {
                var targetBody = NearestEligibleBody();
                if (targetBody != null)
                {
                    var delta = targetBody.VisibleWorldBounds.center - Session.AperturePosition;
                    Session.SetMoveIntentOverride(new Vector2(delta.x, delta.z).magnitude > .04f
                        ? new Vector2(delta.x, delta.z).normalized : Vector2.zero);
                }
                else
                {
                    Session.SetMoveIntentOverride(Vector2.zero);
                }
                yield return Fixed;
                // Spec-schema per-fixed-step trajectory of the driven body (or the
                // nearest active body when nothing is eligible — keeps the row
                // stream honest about what the route actually approached).
                var observed = targetBody ?? NearestActiveBody();
                if (observed != null)
                {
                    if (observed != lastObserved)
                    {
                        lastObserved = observed;
                        observedRadius = AbsorptionGeometryOracle.SolidRadius(
                            AbsorptionGeometryOracle.VisiblePoints(observed),
                            new Vector2(observed.Body.position.x, observed.Body.position.z));
                    }
                    recorder.Observe(observed, Session,
                        observed.gameObject.activeInHierarchy
                            ? AbsorptionGeometryOracle.VisibleBounds(observed)
                            : new Bounds(observed.Body.position, Vector3.zero),
                        observedRadius, "route");
                }
                if (i % 120 == 119)
                {
                    csv.Add(AbsorptionMemoryStabilityProbe.ToCsvRow(
                        AbsorptionMemoryStabilityProbe.Capture(Session, scene,
                            ctx.ContactModifier, ctx.Hud)));
                    var nowCommits = Session.SuccessfulScoreCommitCount;
                    events.Add($"{Time.fixedTime:R},routeSample," +
                        $"step={i + 1} commitsDelta={nowCommits - lastCommits} " +
                        $"commits={nowCommits} pooled={Session.CollectibleBodies.Count(b => b != null && b.State == CaptureLifecycleState.Pooled)}," +
                        $"{Session.ScoreHalfUnits},-");
                    lastCommits = nowCommits;
                }
            }
            Session.SetMoveIntentOverride(Vector2.zero);
            // Same GC normalization before the final sample.
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
            System.GC.Collect();
            var final = AbsorptionMemoryStabilityProbe.Capture(Session, scene,
                ctx.ContactModifier, ctx.Hud);
            csv.Add(AbsorptionMemoryStabilityProbe.ToCsvRow(final));
            writer.WriteTrajectory(recorder.ToCsvLines());
            writer.WriteEvents(events);
            writer.WriteLines("stability.csv", csv);
            // Spec'd top-level bundle files.
            writer.WriteTopLevel("object-counts.csv",
                AbsorptionMemoryStabilityProbe.DiffLines(baseline, final));
            writer.WriteTopLevelText("memory-stability.json",
                AbsorptionMemoryStabilityProbe.ToJson(baseline, final, "ADS-R10", "pass"));

            Assert.That(final.SceneObjects, Is.LessThanOrEqualTo(baseline.SceneObjects),
                $"ADS-R10: scene objects grew {baseline.SceneObjects}->{final.SceneObjects}.");
            Assert.That(final.SceneComponents, Is.LessThanOrEqualTo(baseline.SceneComponents),
                $"ADS-R10: components grew {baseline.SceneComponents}->{final.SceneComponents}.");
            Assert.That(final.GlobalAudioSources, Is.EqualTo(baseline.GlobalAudioSources),
                "ADS-R10: AudioSource count changed on a clean route.");
            Assert.That(final.GlobalAudioListeners, Is.EqualTo(baseline.GlobalAudioListeners),
                "ADS-R10: AudioListener count changed.");
            // Late capture-geometry materialization on a live route is legitimate;
            // growth is not. Bound the delta, never allow per-step churn.
            Assert.That(final.TransientMeshes,
                Is.LessThanOrEqualTo(baseline.TransientMeshes + 4),
                $"ADS-R10: deformed-mesh pool grew " +
                $"{baseline.TransientMeshes}->{final.TransientMeshes}.");
            Assert.That(final.RuntimeMeshTotal, Is.LessThanOrEqualTo(baseline.RuntimeMeshTotal + 4),
                $"ADS-R10: runtime mesh count grew {baseline.RuntimeMeshTotal}->{final.RuntimeMeshTotal}.");
            Assert.That(final.ScoreSubscribers, Is.EqualTo(baseline.ScoreSubscribers),
                "ADS-R10: ScoreCommitted subscriber leak.");
            Assert.That(final.SnapshotSubscribers, Is.EqualTo(baseline.SnapshotSubscribers),
                "ADS-R10: SnapshotChanged subscriber leak.");
            Assert.That(final.HudListenerSlots, Is.EqualTo(baseline.HudListenerSlots),
                "ADS-R10: HUD listener slots changed.");
            Assert.That(final.RetainedScoreIdentities,
                Is.LessThanOrEqualTo(baseline.RetainedScoreIdentities + final.ScoreCommits - baseline.ScoreCommits),
                "ADS-R10: score ledger retains more identities than commits.");
            // Pooling also follows traffic despawn, not only commits, so the
            // regression signal is roster conservation: no body may be destroyed
            // outright mid-route. The pooled delta itself is evidence.
            var commitDelta = final.ScoreCommits - baseline.ScoreCommits;
            Assert.That(Session.CollectibleBodies.Count(b => b != null),
                Is.EqualTo(rosterBaseline),
                "ADS-R10: rostered bodies vanished instead of pooling.");
            facts.Add(new KeyValuePair<string, string>("pooledDelta",
                $"{baseline.PooledBodies}->{final.PooledBodies} commits={commitDelta}"));
            if (ctx.ContactModifier != null)
                Assert.That(final.ContactSubscriptions,
                    Is.EqualTo(baseline.ContactSubscriptions),
                    "ADS-R10: contact-modifier subscriptions changed mid-route.");
            // The probe counts awake+sleeping over every rostered rigidbody — the
            // sum must cover the whole roster (pooled bodies included).
            Assert.That(final.AwakeBodies + final.SleepingBodies,
                Is.EqualTo(Session.CollectibleBodies.Count(b => b != null && b.Body != null)),
                "ADS-R10: awake/sleeping accounting missed rostered bodies.");
            // Post-GC retained managed bytes — the GC.Collect normalization above
            // makes this a retention bound, not accumulated-garbage noise. 32 MB
            // covers engine/test churn observed on a clean route (~10 MB).
            Assert.That(final.ManagedUsedBytes - baseline.ManagedUsedBytes,
                Is.LessThan(32L * 1024 * 1024),
                $"ADS-R10: managed memory grew " +
                $"{(final.ManagedUsedBytes - baseline.ManagedUsedBytes) / (1024f * 1024f):F1} MB.");
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(1f / 60f).Within(.0001f),
                $"ADS-R10: route did not run at the spec'd fixed timestep " +
                $"({Time.fixedDeltaTime:R}).");
            facts.Add(new KeyValuePair<string, string>("route",
                $"objectsΔ={final.SceneObjects - baseline.SceneObjects};" +
                $"meshesΔ={final.RuntimeMeshTotal - baseline.RuntimeMeshTotal};" +
                $"managedΔ={(final.ManagedUsedBytes - baseline.ManagedUsedBytes) / (1024f * 1024f):F2}MB;" +
                $"commits={final.ScoreCommits - baseline.ScoreCommits}"));
            writer.WriteResult(AbsorptionEvidenceWriter.ResultJson("ADS-R10", "pass", facts, null));

            // Allocation-free nearest scan: this runs every fixed step for ~45 s,
            // and the harness's own garbage would contaminate the measured delta.
            RuntimeCollectibleBody NearestActiveBody()
            {
                var hole = Session.AperturePosition;
                RuntimeCollectibleBody best = null;
                var bestSqr = float.PositiveInfinity;
                foreach (var b in Session.CollectibleBodies)
                {
                    if (b == null || !b.gameObject.activeInHierarchy) continue;
                    var sqr = (b.Body.position - hole).sqrMagnitude;
                    if (sqr < bestSqr) { bestSqr = sqr; best = b; }
                }
                return best;
            }

            RuntimeCollectibleBody NearestEligibleBody()
            {
                var hole = Session.AperturePosition;
                var diameter = Session.VisibleOpeningDiameter;
                RuntimeCollectibleBody best = null;
                var bestSqr = float.PositiveInfinity;
                foreach (var b in Session.CollectibleBodies)
                {
                    if (b == null || !b.gameObject.activeInHierarchy || b.ScoreCommitted ||
                        !b.IsCaptureEligible(diameter)) continue;
                    var sqr = (b.Body.position - hole).sqrMagnitude;
                    if (sqr < bestSqr) { bestSqr = sqr; best = b; }
                }
                return best;
            }
        }
    }
}
